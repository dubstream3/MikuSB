using System.Text.Json;
using MikuSB.Data;
using MikuSB.Database.Character;
using MikuSB.Database.Player;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Quest;
using MikuSB.Util.Extensions;

namespace MikuSB.GameServer.Game.Admin;

public static partial class AccountAdminService
{
    private static readonly string[] Modules = ["levels", "guides", "player_level", "inventory", "characters", "currencies", "misc"];
    private static readonly string[] InventoryParts = ["supplies", "weapons", "supports", "skins"];
    private static readonly HashSet<uint> LevelGroups = [21, 22, 23, 24];

    private sealed record ModuleChange(string Mode, JsonElement Options = default, string? Scope = null);

    private static Dictionary<string, ModuleChange> Preset(JsonElement body) => String(body, "preset") switch
    {
        "fresh_start" => Modules.Where(module => module != "currencies" || !Bool(body, "keep_currencies"))
            .ToDictionary(module => module, _ => new ModuleChange("zero")),
        "story_replay" => new() { ["levels"] = new("zero", Scope: "chapter") },
        "clean_bag_keep_currency" => new() { ["inventory"] = new("zero") },
        "full_sandbox" => Modules.ToDictionary(module => module, module => new ModuleChange("full",
            module == "characters" ? JsonSerializer.SerializeToElement(new { max_out = true }) : default)),
        _ => throw new ArgumentException("Unknown account preset.")
    };

    private static Dictionary<string, ModuleChange> ModuleSelection(JsonElement body)
    {
        var selection = Field(body, "modules");
        if (selection.ValueKind != JsonValueKind.Object) throw new ArgumentException("modules must be an object.");
        var changes = new Dictionary<string, ModuleChange>();
        foreach (var entry in selection.EnumerateObject())
        {
            if (!Modules.Contains(entry.Name)) throw new ArgumentException($"Unknown module: {entry.Name}.");
            var options = entry.Value;
            var mode = Mode(options.ValueKind == JsonValueKind.String ? options.GetString() : String(options, "mode") ?? "keep");
            changes[entry.Name] = new ModuleChange(mode, options, String(options, "scope"));
        }
        return changes;
    }

    private static string Mode(string? value) => value is "keep" or "zero" or "full" ? value :
        throw new ArgumentException("Module mode must be keep, zero or full.");

    private static string PartMode(ModuleChange change, string part) =>
        String(change.Options, part) is { } selected ? Mode(selected) : change.Mode;

    private static async Task ApplyModules(PlayerInstance player, Dictionary<string, ModuleChange> modules, JsonElement body)
    {
        var rikiMode = modules.TryGetValue("misc", out var misc) ? PartMode(misc, "riki") : "keep";
        modules.TryGetValue("characters", out var characters);
        modules.TryGetValue("inventory", out var inventory);
        var changesCharacters = characters is { Mode: not "keep" };
        var changesInventory = inventory != null && InventoryParts.Any(part => PartMode(inventory, part) != "keep");
        var changesEquipment = changesCharacters || changesInventory;
        var previousRiki = rikiMode == "keep" && changesEquipment
            ? player.Data.Attrs.Where(attr => attr.Gid == AttrIds.Riki.TaskGroupId).Select(attr => (attr.Sid, attr.Val)).ToArray()
            : [];

        if (modules.TryGetValue("guides", out var guides) && guides.Mode != "keep") ChangeGuides(player, guides);
        else if (player.Attributes.GetValue(4, 0) < 3 &&
                 (characters is { Mode: "full" } ||
                  inventory != null && InventoryParts.Any(part => PartMode(inventory, part) == "full") ||
                  modules.TryGetValue("levels", out var lvCheck) && lvCheck.Mode == "full"))
        {
            // Granting full sandbox items/characters/levels to a brand-new account should skip
            // the forced new-prologue combat loop (Guide.lua:1194 checks attr(4,0) < 3).
            foreach (var (gid, sid, value) in PlayerInstance.BuildGuideBootstrapAttrs())
                player.Attributes.Set(gid, sid, gid == 4 && sid == 0 ? 5u : value);
        }
        if (modules.TryGetValue("levels", out var levels) && levels.Mode != "keep") ChangeLevels(player, levels);
        if (modules.TryGetValue("player_level", out var profile) && profile.Mode != "keep")
        {
            player.Data.Level = profile.Mode == "zero" ? 1u : 100u;
            player.Data.Exp = 0;
            SetVigor(player, profile.Mode == "zero" ? VigorService.GetMaxVigor(player) : 240);
        }

        if (changesCharacters) await ChangeCharacters(player, characters!);
        if (changesInventory) await ChangeInventory(player, inventory!);
        if (modules.TryGetValue("currencies", out var currencies) && currencies.Mode != "keep")
            ChangeCurrencies(player, currencies, body);
        if (misc != null) ChangeMisc(player, misc);

        if (changesEquipment) await RepairReferences(player);
        if (rikiMode == "full")
        {
            player.RikiManager.EnsureOwnedItemsUnlocked();
            player.RikiManager.UnlockAllSupports();
            player.RikiManager.UnlockAllSouvenirs();
        }
        else if (rikiMode == "zero" || changesEquipment)
        {
            player.Attributes.RemoveWhere(attr => attr.Gid == AttrIds.Riki.TaskGroupId);
            if (rikiMode == "keep")
                foreach (var (sid, value) in previousRiki)
                    player.Attributes.Set(AttrIds.Riki.TaskGroupId, sid, value);
        }
    }

    private static void ChangeLevels(PlayerInstance player, ModuleChange change)
    {
        if (change.Scope is not (null or "chapter" or "all")) throw new ArgumentException("Invalid level scope.");
        var chapterOnly = change.Scope == "chapter";
        if (change.Mode == "full")
        {
            var prologueCompleted = player.Attributes.GetValue(4, 0) >= 3;
            player.QuestManager.SeedAllLevelStates(chapterOnly, includeNewPrologue: prologueCompleted);
            return;
        }

        var chapters = GameData.ChapterData.Values.Select(chapter => (chapter.ID << 8) | chapter.Difficult).ToHashSet();
        var owners = QuestManager.ResolveSeedOwners();
        player.Attributes.RemoveWhere(attr =>
            LevelGroups.Contains(attr.Gid) && (!chapterOnly || owners.TryGetValue(attr.Sid, out var owner) && owner == QuestManager.SeedLevelType.Chapter) ||
            attr.Gid == AttrIds.Quest.ChapterStarAwardGid && attr.Sid != AttrIds.Quest.ChapterStarAwardMaskVersionSid &&
            (chapters.Contains(attr.Sid) || !chapterOnly && GameData.DlcChapterData.ContainsKey(attr.Sid)));
        player.Data.CompleteAllQuestLevels = false;
    }

    private static void ChangeGuides(PlayerInstance player, ModuleChange change)
    {
        if (change.Scope is not (null or "prologue" or "all")) throw new ArgumentException("Invalid guide scope.");
        if (change.Scope == "prologue")
        {
            player.Attributes.Set(4, 0, change.Mode == "full" ? 5u : 0u);
            if (change.Mode == "zero")
                ClearNewPrologueLevels(player);
            return;
        }
        if (change.Mode == "zero")
        {
            player.Attributes.RemoveWhere(attr => attr.Gid == 4 || (attr.Gid, attr.Sid) is
                (187, 1) or (40, 1500) or (0, 201) or (11, 1) or (57, 0) or (110, 1));
            ClearNewPrologueLevels(player);
            // The classifier's eligibility date comes from the player creation attribute.
            player.Attributes.Set(178, 1, (uint)Extensions.GetUnixSec());
        }
        else
        {
            foreach (var (gid, sid, value) in PlayerInstance.BuildGuideBootstrapAttrs())
                player.Attributes.Set(gid, sid, gid == 4 && sid == 0 ? 5u : value);
        }
    }

    private static void ClearNewPrologueLevels(PlayerInstance player)
    {
        player.Attributes.RemoveWhere(attr =>
            (attr.Gid == 21 || attr.Gid == 22) && QuestManager.NewPrologueLevelIds.Contains(attr.Sid));
    }

    private static async Task ChangeCharacters(PlayerInstance player, ModuleChange change)
    {
        var characters = player.CharacterManager.CharacterData.Characters;
        if (change.Mode == "zero")
        {
            characters.Clear();
            player.LineupManager.LineupData.LineupInfo.Clear();
            await player.GrantStarterCharacters();
            var starter = characters.Select(row => row.Guid).Concat(new uint[3]).Take(3).ToArray();
            await player.LineupManager.UpdateLineup(1, starter[0], starter[1], starter[2], false);
            return;
        }
        var owned = characters.GroupBy(row => row.TemplateId).ToDictionary(group => group.Key, group => group.First());
        foreach (var card in GameData.CardData.Values)
        {
            var template = GameResourceTemplateId.FromGdpl(card.Genre, card.Detail, card.Particular, 1);
            if (!owned.TryGetValue(template, out var character))
            {
                character = await player.CharacterManager.AddCharacter((ItemTypeEnum)card.Genre, card.Detail,
                    card.Particular, star: Math.Max(1, card.InitBreak), sendPacket: false);
                if (character == null) continue;
                owned[template] = character;
            }
            if (!Bool(change.Options, "max_out")) continue;
            character.Level = 80;
            character.Exp = 0;
            character.Break = 5;
            character.Evolue = 5;
        }
    }

    private static async Task ChangeInventory(PlayerInstance player, ModuleChange change)
    {
        var manager = player.InventoryManager;
        var inventory = manager.InventoryData;
        if (PartMode(change, "supplies") == "zero") inventory.Items.Clear();
        if (PartMode(change, "supplies") == "full")
            foreach (var row in GameData.AllSuppliesData)
            {
                var templateId = GameResourceTemplateId.FromGdpl(row.Genre, row.Detail, row.Particular, row.Level);
                var current = inventory.Items.Values.FirstOrDefault(item => item.TemplateId == templateId)?.ItemCount ?? 0;
                if (current < 90_000) await manager.AddSuppliesItem(row, 90_000 - current, false);
            }

        if (PartMode(change, "weapons") == "zero")
        {
            var equipped = player.CharacterManager.CharacterData.Characters.Select(row => row.WeaponUniqueId).ToHashSet();
            foreach (var id in inventory.Weapons.Keys.Where(id => !equipped.Contains(id)).ToArray())
                inventory.Weapons.Remove(id);
        }
        if (PartMode(change, "weapons") == "full")
            foreach (var row in GameData.WeaponData.Values)
                if (manager.GetWeaponItemGDPL((ItemTypeEnum)row.Genre, row.Detail, row.Particular, row.Level) == null)
                    await manager.AddWeaponItem((ItemTypeEnum)row.Genre, row.Detail, row.Particular, row.Level, sendPacket: false);

        if (PartMode(change, "supports") == "zero") inventory.SupportCards.Clear();
        if (PartMode(change, "supports") == "full")
            foreach (var row in GameData.SupportCardData)
                if (manager.GetSupportCardItemGDPL((ItemTypeEnum)row.Genre, row.Detail, row.Particular, row.Level) == null)
                    await manager.AddSupportCardItem(row.Detail, row.Particular, row.Level, sendPacket: false);

        if (PartMode(change, "skins") == "zero")
        {
            inventory.Skins.Clear();
            inventory.SkinTypesBySkinId.Clear();
        }
        if (PartMode(change, "skins") == "full")
            foreach (var row in GameData.CardSkinData.Values)
                if (manager.GetSkinItemGDPL((ItemTypeEnum)row.Genre, row.Detail, row.Particular, row.Level) == null)
                    await manager.AddSkinItem((ItemTypeEnum)row.Genre, row.Detail, row.Particular, row.Level, false);
    }

    private static void ChangeCurrencies(PlayerInstance player, ModuleChange change, JsonElement body)
    {
        var preserveIds = Field(change.Options, "preserve_ids");
        if (preserveIds.ValueKind == JsonValueKind.Undefined) preserveIds = Field(body, "preserve_ids");
        if (preserveIds.ValueKind is not (JsonValueKind.Array or JsonValueKind.Undefined))
            throw new ArgumentException("preserve_ids must be an array.");
        var preserve = preserveIds.ValueKind == JsonValueKind.Array ? preserveIds.EnumerateArray()
            .Select(id => AttrIds.Currency.GetSid(MoneyId(id.ToString()))).ToHashSet() : [];

        player.Attributes.RemoveWhere(attr => attr.Gid == AttrIds.Currency.GroupId &&
            attr.Sid >= 3 && attr.Sid % 2 == 1 && attr.Sid < AttrIds.Shop.GoodsStartSid && !preserve.Contains(attr.Sid));
        player.Data.CurrencySeeded = change.Mode == "zero";
        if (change.Mode == "full") CurrencyBootstrap.Seed(player);
    }

    private static void ChangeMisc(PlayerInstance player, ModuleChange change)
    {
        if (PartMode(change, "achievements") == "zero")
            player.Attributes.RemoveWhere(attr => attr.Gid is 2 or 7 or 8 or 14 or 133);
        if (PartMode(change, "gacha") == "zero")
        {
            player.Attributes.RemoveWhere(attr => attr.Gid == 5);
            player.Data.StrAttrs.RemoveAll(attr => attr.Gid == 42);
        }
        if (PartMode(change, "shop") == "zero")
        {
            player.Data.ShopWindows.Clear();
            player.Attributes.RemoveWhere(attr => attr.Gid is AttrIds.Shop.PurchaseGid or AttrIds.Shop.RedDotGid);
        }
        if (PartMode(change, "dorm") == "zero") player.Attributes.RemoveWhere(attr => attr.Gid == 101);
        if (PartMode(change, "dorm") == "full")
            foreach (var (gid, sid, value) in PlayerInstance.BuildDormBootstrapAttrs())
                player.Attributes.Set(gid, sid, value);
    }

    private static async Task SeedNewAccount(PlayerInstance player)
    {
        await player.GrantStarterCharacters();
        await ChangeInventory(player, new ModuleChange("keep", JsonSerializer.SerializeToElement(new { supplies = "full", skins = "full" })));
        foreach (var row in GameData.ArItemData.Values)
            await player.InventoryManager.AddArItem((ItemTypeEnum)row.Genre, row.Detail, row.Particular, row.Level, false);
        foreach (var row in GameData.ManifestationData.Values)
            await player.InventoryManager.AddManifestationItem((ItemTypeEnum)row.Genre, row.Detail, row.Particular, row.Level, false);
        player.QuestManager.SeedAllLevelStates(includeNewPrologue: false);
        player.ApplyInitialSandboxAttrs();
        player.BuildPlayerAttr();
        player.Attributes.Set(4, 0, 0);
        CurrencyBootstrap.Seed(player);
        player.Data.InitialBootstrapSeeded = true;
        SetVigor(player, player.Data.Vigor);
        var starter = player.CharacterManager.CharacterData.Characters.Select(row => row.Guid).Concat(new uint[3]).Take(3).ToArray();
        await player.LineupManager.UpdateLineup(1, starter[0], starter[1], starter[2], false);
    }
}
