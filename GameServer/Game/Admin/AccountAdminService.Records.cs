using System.Text.Json;
using MikuSB.Data;
using MikuSB.Database.Account;
using MikuSB.Database.Character;
using MikuSB.Database.Inventory;
using MikuSB.Database.Player;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Quest;
using MikuSB.Util;
using MikuSB.Util.Extensions;

namespace MikuSB.GameServer.Game.Admin;

public static partial class AccountAdminService
{
    private static object Read(AccountAdminRequest request, AccountData account, Snapshot? snapshot, bool online)
    {
        var player = WorkingPlayer(snapshot ?? EmptySnapshot(account));
        var inventory = player.InventoryManager.InventoryData;
        var characters = player.CharacterManager.CharacterData.Characters;
        var data = player.Data;
        return request.Operation switch
        {
            "get_state" => new
            {
                uid = account.Uid, username = account.Username, online, initialized = snapshot != null,
                data.Name, data.Signature, data.Level, data.Exp, data.Vigor, data.InitialBootstrapSeeded, data.CurrencySeeded,
                chapter_total = GameData.ChapterLevelData.Count,
                chapter_cleared = GameData.ChapterLevelData.Keys.Count(id => player.Attributes.GetValue(22, id) != 0),
                prologue = player.Attributes.GetValue(4, 0), beginner = player.Attributes.GetValue(187, 1),
                vircapture_level = player.Attributes.GetValue(128, 3), vircapture_exp = player.Attributes.GetValue(128, 2),
                characters = characters.Count, items = inventory.Items.Count, weapons = inventory.Weapons.Count,
                skins = inventory.Skins.Count, supports = inventory.SupportCards.Count,
                currency_count = data.Attrs.Count(attr => attr.Gid == AttrIds.Currency.GroupId && attr.Sid is >= 3 and < AttrIds.Shop.GoodsStartSid && attr.Sid % 2 == 1 && attr.Val != 0),
                misc = new { shop_windows = data.ShopWindows.Count, dorm = data.Attrs.Count(attr => attr.Gid == 101) },
                backups = ListBackups(account.Uid).Length
            },
            "get_characters" => new
            {
                items = characters.Select(row => CharacterRow(player, row, request.Lang)).ToArray(),
                lineups = player.LineupManager.LineupData.LineupInfo.Values.OrderBy(row => row.Index).ToArray()
            },
            "get_inventory" => GetInventoryPage(inventory, request),
            "get_progress" => Page(Progress(player, request.Key ?? "chapter", request.Query, request.Lang), request),
            "get_currencies" => new { items = GetCurrencies(player, request.Lang) },
            "get_attrs" => new
            {
                items = data.Attrs.Where(row => MatchesAttr(request, row.Gid, row.Sid)).OrderBy(row => row.Gid).ThenBy(row => row.Sid).ToArray(),
                strings = data.StrAttrs.Where(row => MatchesAttr(request, row.Gid, row.Sid)).OrderBy(row => row.Gid).ThenBy(row => row.Sid).ToArray()
            },
            _ => throw new ArgumentException("Unknown account view.")
        };
    }

    private static bool MatchesAttr(AccountAdminRequest request, uint gid, uint sid) =>
        (request.Gid == null || request.Gid == gid) && (request.Sid == null || request.Sid == sid);

    private static object Page(IEnumerable<object> rows, AccountAdminRequest request)
    {
        var items = rows.ToList();
        var size = Math.Clamp(request.Size, 1, 200);
        var page = Math.Clamp(request.Page, 1, Math.Max(1, (items.Count + size - 1) / size));
        return new { total = items.Count, page, size, items = items.Skip((page - 1) * size).Take(size).ToArray() };
    }

    private static object CharacterRow(PlayerInstance player, CharacterInfo row, string? lang)
    {
        var template = ItemNameCatalog.Find(row.TemplateId, lang);
        var inventory = player.InventoryManager.InventoryData;
        var weapon = inventory.Weapons.GetValueOrDefault(row.WeaponUniqueId);
        var skin = inventory.Skins.GetValueOrDefault(row.SkinId);
        return new
        {
            row.Guid, template_id = row.TemplateId.ToString(), name = template?.Name ?? row.TemplateId.ToString(),
            sub_title = template?.SubTitle, gdpl = template?.Gdpl, color = template?.Color ?? 0,
            row.Level, row.Exp, row.Break, row.Evolue, row.ProLevel, row.Trust, row.WeaponUniqueId, row.SkinId,
            weapon_name = weapon == null ? null : ItemNameCatalog.Name(weapon.TemplateId, lang),
            skin_name = skin == null ? null : ItemNameCatalog.Name(skin.TemplateId, lang),
            supports = row.SupportSlots.Select(pair => new
            {
                slot = pair.Key, id = pair.Value,
                name = inventory.SupportCards.TryGetValue(pair.Value, out var support) ? ItemNameCatalog.Name(support.TemplateId, lang) : null
            }).ToArray()
        };
    }

    private static IEnumerable<BaseGameItemInfo> InventoryTab(InventoryData inventory, string tab) => tab switch
    {
        "items" => inventory.Items.Values,
        "weapons" => inventory.Weapons.Values,
        "supports" => inventory.SupportCards.Values,
        "skins" => inventory.Skins.Values,
        _ => throw new ArgumentException("Unknown inventory tab.")
    };

    private static bool ItemMatches(BaseGameItemInfo item, string? query, string? lang) =>
        string.IsNullOrWhiteSpace(query) || item.UniqueId.ToString().Contains(query.Trim()) ||
        (ItemNameCatalog.Find(item.TemplateId, lang)?.Matches(query.Trim()) ?? item.TemplateId.ToString().Contains(query.Trim()));

    private static object GetInventoryPage(InventoryData inventory, AccountAdminRequest request)
    {
        var tab = request.Key ?? "items";
        var rows = InventoryTab(inventory, tab).OrderBy(item => item.UniqueId)
            .Where(item => ItemMatches(item, request.Query, request.Lang))
            .Select(item => InventoryRow(item, request.Lang))
            .ToList();
        var size = Math.Clamp(request.Size, 1, 200);
        var page = Math.Clamp(request.Page, 1, Math.Max(1, (rows.Count + size - 1) / size));
        var paged = rows.Skip((page - 1) * size).Take(size).ToArray();
        if (tab == "supports")
        {
            return new
            {
                total = rows.Count,
                page,
                size,
                items = paged,
                affix_catalog = ItemNameCatalog.SupportAffixes(request.Lang)
            };
        }
        return new { total = rows.Count, page, size, items = paged };
    }

    private static object InventoryRow(BaseGameItemInfo item, string? lang)
    {
        var template = ItemNameCatalog.Find(item.TemplateId, lang);
        var gear = item as GrowableItemInfo;
        object[]? affixes = item is GameSupportCardInfo support
            ? Enumerable.Range(1, Support.SupportAffixStateService.ActiveThirdAffixSlot).Select(slot =>
            {
                var (id, tier) = Support.SupportAffixStateService.GetAffix(support, slot);
                return (object)new { slot, id, tier };
            }).ToArray()
            : null;
        return new
        {
            item.UniqueId, template_id = item.TemplateId.ToString(), name = template?.Name ?? item.TemplateId.ToString(),
            category = template?.Category, gdpl = template?.Gdpl, color = template?.Color ?? 0,
            count = item.ItemCount, level = gear?.Level ?? item.Level, exp = gear?.Exp ?? item.Exp,
            @break = gear?.Break, evolue = gear?.Evolue, locked = item.Flag.HasFlag(ItemFlagEnum.FLAG_LOCK),
            equip_avatar_id = gear?.EquipAvatarId,
            affixes
        };
    }

    private static IEnumerable<object> Progress(PlayerInstance player, string scope, string? query, string? lang)
    {
        if (scope == "guide")
        {
            var zh = ItemNameCatalog.IsChinese(lang);
            var prologueLabel = zh ? "序章" : "Prologue";
            var beginnerLabel = zh ? "新老手选择" : "Beginner classification";
            var guides = player.Attributes.All.Where(attr => attr.Gid == 4).Select(attr => attr.Sid)
                .Concat(GameData.GuideData.Values.Select(guide => guide.ID)).Append(0u);
            var rows = guides.Distinct().Order().Select(id => new
            {
                id, gid = 4u, name = id == 0 ? prologueLabel : $"#{id}", value = player.Attributes.GetValue(4, id)
            }).Append(new { id = 1u, gid = 187u, name = beginnerLabel, value = player.Attributes.GetValue(187, 1) });
            return rows.Where(row => Matches(query, row.id, row.name));
        }
        if (scope == "vircapture")
        {
            var zh = ItemNameCatalog.IsChinese(lang);
            var rows = new[]
            {
                new { id = 3u, gid = 128u, name = zh ? "新星开拓等级" : "VirCapture level", value = player.Attributes.GetValue(128, 3) },
                new { id = 2u, gid = 128u, name = zh ? "新星开拓经验" : "VirCapture EXP", value = player.Attributes.GetValue(128, 2) },
                new { id = 8u, gid = 128u, name = zh ? "新星开拓每日经验" : "VirCapture daily EXP", value = player.Attributes.GetValue(128, 8) }
            };
            return rows.Where(row => Matches(query, row.id, row.name));
        }
        if (scope is not ("chapter" or "dlc" or "daily" or "role")) throw new ArgumentException("Unknown progress scope.");
        return ItemNameCatalog.LevelIds(scope).Order().Select(id => new
        {
            id, name = ItemNameCatalog.LevelName(scope, id, lang), chapter = ItemNameCatalog.ChapterName(scope, id, lang),
            stars = player.Attributes.GetValue(21, id) & 7u, state = player.Attributes.GetValue(21, id),
            passes = player.Attributes.GetValue(22, id)
        }).Where(row => Matches(query, row.id, row.name, row.chapter));
    }

    private static bool Matches(string? query, uint id, string name, string chapter = "") =>
        string.IsNullOrWhiteSpace(query) || id.ToString().Contains(query.Trim()) ||
        name.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase) || chapter.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase);

    private static object[] GetCurrencies(PlayerInstance player, string? lang) => CurrencyService.GetCatalog().Select(entry => entry.Id)
        .Concat(player.Data.Attrs.Where(attr => attr.Gid == AttrIds.Currency.GroupId &&
            attr.Sid is >= 3 and < AttrIds.Shop.GoodsStartSid && attr.Sid % 2 == 1).Select(attr => (attr.Sid - 1) / 2))
        .Distinct().Order().Select(id => new
        {
            id, name = ItemNameCatalog.Currency(id, lang), amount = id == AttrIds.Currency.Vigor
                ? player.Data.Vigor : player.Attributes.GetValue(AttrIds.Currency.GroupId, AttrIds.Currency.GetSid(id))
        }).Cast<object>().ToArray();

    private static async Task<object?> Edit(AccountAdminRequest request, PlayerInstance player)
    {
        var body = request.Body;
        switch (request.Operation)
        {
            case "add_character":
                var card = Template(body);
                if (card.Category != "character") throw new ArgumentException("Expected a character template.");
                var character = await player.CharacterManager.AddCharacter((ItemTypeEnum)card.Genre, card.Detail,
                    card.Particular, sendPacket: false) ?? throw new ArgumentException("The character is already owned or unavailable.");
                return CharacterRow(player, character, request.Lang);
            case "edit_character": return CharacterRow(player, EditCharacter(player, Id(request.Id, "guid"), body), request.Lang);
            case "delete_character":
                var characters = player.CharacterManager.CharacterData.Characters;
                var selected = Character(player, Id(request.Id, "guid"));
                if (characters.Count <= 1) throw new ArgumentException("The last character cannot be removed.");
                characters.Remove(selected);
                return new { deleted = selected.Guid };
            case "add_inventory": return InventoryRow(await AddItem(player, Template(body), body), request.Lang);
            case "edit_inventory": return InventoryRow(EditItem(FindInventoryItem(player, request), body), request.Lang);
            case "delete_inventory":
                var item = FindInventoryItem(player, request);
                DeleteItem(player.InventoryManager.InventoryData, request.Key!, item);
                return new { deleted = item.UniqueId };
            case "edit_level": SetLevel(player, Id(request.Id, "levelId"), body); break;
            case "edit_guide": SetGuide(player, Id(request.Id, "guideId"), body); break;
            case "edit_profile": SetProfile(player, body); break;
            case "edit_currency":
                var money = MoneyId(request.Id);
                var amount = UInt(body, "amount") ?? throw new ArgumentException("amount is required.");
                if (money == AttrIds.Currency.Vigor) SetVigor(player, amount);
                else
                {
                    player.Attributes.Set(AttrIds.Currency.GroupId, AttrIds.Currency.GetSid(money), amount);
                    player.Data.CurrencySeeded = true;
                }
                break;
            case "put_attr":
                player.Attributes.Set(request.Gid!.Value, request.Sid!.Value, UInt(body, "value") ??
                    throw new ArgumentException("value is required."));
                break;
            case "delete_attr":
                if (!player.Attributes.Remove(request.Gid!.Value, request.Sid!.Value))
                    throw new KeyNotFoundException("Attribute not found.");
                break;
            default: throw new ArgumentException("Unknown edit operation.");
        }
        return null;
    }

    private static CatalogEntry Template(JsonElement body)
    {
        var token = Field(body, "template_id");
        if (!ulong.TryParse(token.ToString(), out var id)) throw new ArgumentException("template_id is required.");
        return ItemNameCatalog.Find(id) ?? throw new KeyNotFoundException("Template not found.");
    }

    private static CharacterInfo Character(PlayerInstance player, uint guid) =>
        player.CharacterManager.GetCharacterByGUID(guid) ?? throw new KeyNotFoundException("Character not found.");

    private static CharacterInfo EditCharacter(PlayerInstance player, uint guid, JsonElement body)
    {
        var row = Character(player, guid);
        row.Level = Bounded(body, "level", 1, 80) ?? row.Level;
        row.Exp = (int)(Bounded(body, "exp", 0, int.MaxValue) ?? (uint)Math.Max(0, row.Exp));
        row.Break = Bounded(body, "break", 1, 10) ?? row.Break;
        row.Evolue = (int)(Bounded(body, "evolue", 0, 5) ?? (uint)Math.Max(0, row.Evolue));
        row.ProLevel = UInt(body, "proLevel") ?? row.ProLevel;
        row.Trust = (int)(Bounded(body, "trust", 0, int.MaxValue) ?? (uint)Math.Max(0, row.Trust));
        var inventory = player.InventoryManager.InventoryData;
        if (UInt(body, "skinId") is { } skin && skin != row.SkinId)
        {
            if (skin != 0 && (!inventory.Skins.TryGetValue(skin, out var template) || !SkinFits(row, template)))
                throw new ArgumentException("The skin must be owned and match the character.");
            row.SkinId = skin;
        }
        if (UInt(body, "weaponUniqueId") is { } weapon && weapon != row.WeaponUniqueId)
        {
            if (weapon != 0 && (!inventory.Weapons.TryGetValue(weapon, out var template) ||
                (template.TemplateId >> 16 & 0xffff) != DefaultWeaponType(row) ||
                player.CharacterManager.CharacterData.Characters.Any(other => other.Guid != guid && other.WeaponUniqueId == weapon)))
                throw new ArgumentException("The weapon must be owned, compatible and unequipped.");
            row.WeaponUniqueId = weapon;
        }
        return row;
    }

    private static ulong DefaultWeaponType(CharacterInfo row) => GameData.CardData.Values.FirstOrDefault(card =>
        GameResourceTemplateId.FromGdpl(card.Genre, card.Detail, card.Particular, card.Level) == row.TemplateId)
        ?.DefaultWeaponGPDL.ElementAtOrDefault(1) ?? 0;

    private static BaseGameItemInfo FindInventoryItem(PlayerInstance player, AccountAdminRequest request)
    {
        var id = Id(request.Id, "uniqueId");
        var inventory = player.InventoryManager.InventoryData;
        BaseGameItemInfo? item = request.Key switch
        {
            "items" => inventory.Items.GetValueOrDefault(id),
            "weapons" => inventory.Weapons.GetValueOrDefault(id),
            "skins" => inventory.Skins.GetValueOrDefault(id),
            "supports" => inventory.SupportCards.GetValueOrDefault(id),
            _ => throw new ArgumentException("Unknown inventory tab.")
        };
        return item ?? throw new KeyNotFoundException("Inventory item not found.");
    }

    private static async Task<BaseGameItemInfo> AddItem(PlayerInstance player, CatalogEntry template, JsonElement body)
    {
        var manager = player.InventoryManager;
        var inventory = manager.InventoryData;
        var (genre, detail, particular, level) = ((ItemTypeEnum)template.Genre, template.Detail, template.Particular, template.Level);
        var count = Bounded(body, "count", 1, 999_999) ?? 1;
        var rank = Bounded(body, "level", 1, 100) ?? 1;
        BaseGameItemInfo? item = template.Category switch
        {
            "weapon" => await manager.AddWeaponItem(genre, detail, particular, level, rank, false),
            "skin" when manager.GetSkinItemByTemplateId(template.Id) == null => await manager.AddSkinItem(genre, detail, particular, level, false),
            "support" => await manager.AddSupportCardItem(detail, particular, level, rank, false),
            "supply" => await manager.AddSuppliesItem(GameData.AllSuppliesData.FirstOrDefault(row =>
                GameResourceTemplateId.FromGdpl(row.Genre, row.Detail, row.Particular, row.Level) == template.Id)
                ?? throw new KeyNotFoundException("Supply template not loaded."), count, false),
            "other" => await manager.AddOtherItem(genre, detail, particular, level, count, false),
            "ar" => await manager.AddArItem(genre, detail, particular, level, false),
            "manifestation" => await manager.AddManifestationItem(genre, detail, particular, level, false),
            "dorm_gift" => await manager.AddHouseFurnitureItem(genre, detail, particular, level, false),
            "weapon_skin" => await manager.AddWeaponSkinItem(genre, detail, particular, level, false),
            _ => null
        };
        return item ?? throw new ArgumentException("The item is already owned or cannot be added to inventory.");
    }

    private static BaseGameItemInfo EditItem(BaseGameItemInfo item, JsonElement body)
    {
        var maxCount = item.ItemType switch
        {
            ItemTypeEnum.TYPE_SUPPLIES when (item.TemplateId >> 16 & 0xffff) == 4 => 999_999u,
            ItemTypeEnum.TYPE_SUPPLIES => 99_999u,
            ItemTypeEnum.TYPE_USEABLE => GameData.OtherItemData.GetValueOrDefault(item.TemplateId)?.GMnum is > 0 and var cap ? cap : 99_999u,
            _ => 1u
        };
        item.ItemCount = Bounded(body, "count", 1, maxCount) ?? item.ItemCount;
        if (item is GrowableItemInfo gear)
        {
            gear.Level = Bounded(body, "level", 1, 100) ?? gear.Level;
            gear.Exp = UInt(body, "exp") ?? gear.Exp;
            gear.Break = Bounded(body, "break", 1, 7) ?? gear.Break;
            gear.Evolue = Bounded(body, "evolue", 0, 5) ?? gear.Evolue;
        }
        else if (item is GameSupportCardInfo supportCard)
        {
            if (ItemNameCatalog.Find(item.TemplateId) is { } template)
            {
                var maxLevel = GameData.SupportCardData.FirstOrDefault(row => row.Detail == template.Detail &&
                    row.Particular == template.Particular && row.Level == template.Level)?.MaxLevel ?? 15;
                item.Level = Bounded(body, "level", 1, maxLevel) ?? item.Level;
                item.Exp = UInt(body, "exp") ?? item.Exp;
            }

            for (var slot = 1; slot <= Support.SupportAffixStateService.ActiveThirdAffixSlot; slot++)
            {
                var idField = Field(body, $"affix{slot}_id");
                if (idField.ValueKind == JsonValueKind.Undefined)
                    continue;

                var affixId = UInt(body, $"affix{slot}_id") ?? 0u;
                if (affixId == 0)
                {
                    Support.SupportAffixStateService.ClearAffix(supportCard, slot);
                    continue;
                }

                if (!GameData.SupportAffixData.TryGetValue((int)affixId, out var affixExcel) || affixExcel.TierCount <= 0)
                    continue;

                var tier = Bounded(body, $"affix{slot}_tier", 1, (uint)affixExcel.TierCount) ?? (uint)affixExcel.TierCount;
                Support.SupportAffixStateService.SetAffix(supportCard, slot, affixId, tier);
            }
        }
        if (Field(body, "locked").ValueKind != JsonValueKind.Undefined)
        {
            var locked = Bool(body, "locked");
            item.Flag = locked ? item.Flag | ItemFlagEnum.FLAG_LOCK : item.Flag & ~ItemFlagEnum.FLAG_LOCK;
            if (item is GrowableItemInfo gearItem) gearItem.IsLocked = locked;
        }
        return item;
    }

    private static void DeleteItem(InventoryData inventory, string tab, BaseGameItemInfo item)
    {
        switch (tab)
        {
            case "items": inventory.Items.Remove(item.UniqueId); break;
            case "weapons": inventory.Weapons.Remove(item.UniqueId); break;
            case "supports": inventory.SupportCards.Remove(item.UniqueId); break;
            case "skins":
                inventory.Skins.Remove(item.UniqueId);
                inventory.SkinTypesBySkinId.Remove(item.UniqueId);
                foreach (var key in GameData.CardSkinData.Where(pair => GameResourceTemplateId.FromGdpl(pair.Value.Genre,
                             pair.Value.Detail, pair.Value.Particular, pair.Value.Level) == item.TemplateId).Select(pair => pair.Key))
                    inventory.SkinTypesBySkinId.Remove(key);
                break;
        }
    }

    private static void SetLevel(PlayerInstance player, uint id, JsonElement body)
    {
        var owners = QuestManager.ResolveSeedOwners();
        if (!owners.TryGetValue(id, out var mode)) throw new KeyNotFoundException("Level not found.");
        var state = player.Attributes.GetValue(21, id);
        var action = String(body, "action");
        if (action == "zero")
        {
            player.Attributes.RemoveWhere(attr => LevelGroups.Contains(attr.Gid) && attr.Sid == id);
            player.Data.CompleteAllQuestLevels = false;
        }
        else if (action == "full")
        {
            player.Attributes.Set(21, id, mode == QuestManager.SeedLevelType.Daily ? state | 255u : state | 7u);
            player.Attributes.Set(22, id, Math.Max(1u, player.Attributes.GetValue(22, id)));
        }
        else if (action == null)
        {
            if (Bounded(body, "stars", 0, 7) is { } stars) player.Attributes.Set(21, id, (state & ~7u) | stars);
            if (UInt(body, "passes") is { } passes) player.Attributes.Set(22, id, passes);
            player.Data.CompleteAllQuestLevels = false;
        }
        else throw new ArgumentException("Unknown level action.");
    }

    private static void SetGuide(PlayerInstance player, uint id, JsonElement body)
    {
        var gid = UInt(body, "gid") ?? 4;
        var isVirCapture = gid == 128u && id is 2u or 3u or 8u;
        if (gid != 4 && (gid, id) != (187u, 1u) && !isVirCapture) throw new ArgumentException("Unknown guide group.");
        var max = isVirCapture ? (id == 3u ? 999u : 999_999_999u) : gid == 187 ? 2u : id == 0 ? 5u : 999u;
        var value = Bounded(body, "value", 0, max) ?? throw new ArgumentException("value is required.");
        player.Attributes.Set(gid, id, value);
    }

    private static void SetProfile(PlayerInstance player, JsonElement body)
    {
        var data = player.Data;
        data.Level = Bounded(body, "level", 1, 100) ?? data.Level;
        if (Bounded(body, "exp", 0, int.MaxValue) is { } exp) data.Exp = (int)exp;
        if (UInt(body, "vigor") is { } vigor) SetVigor(player, vigor);
        if (String(body, "name") is { } name) data.Name = PlayerGameData.NormalizeDisplayName(name);
        if (String(body, "signature") is { } signature) data.Signature = signature;
    }

    private static void SetVigor(PlayerInstance player, uint vigor)
    {
        player.Data.Vigor = vigor;
        player.Data.LastVigorTime = (uint)Extensions.GetUnixSec();
    }

    private static uint MoneyId(string? text)
    {
        var id = Id(text, "moneyType");
        if (id == 0 || id >= AttrIds.Shop.GoodsStartSid / 2) throw new ArgumentException("Unknown currency ID.");
        return id;
    }

    private static uint? Bounded(JsonElement body, string name, uint min, uint max)
    {
        var value = UInt(body, name);
        if (value < min || value > max) throw new ArgumentException($"{name} must be between {min} and {max}.");
        return value;
    }

    private static bool SkinFits(CharacterInfo character, GameSkinInfo skin) =>
        (character.TemplateId & 0x0000ffffffff0000UL) == (skin.TemplateId & 0x0000ffffffff0000UL);

    private static async Task RepairReferences(PlayerInstance player)
    {
        var inventory = player.InventoryManager.InventoryData;
        var characters = player.CharacterManager.CharacterData.Characters;
        if (characters.Count == 0) throw new ArgumentException("At least one character is required.");
        var characterIds = characters.Select(row => row.Guid).ToHashSet();
        foreach (var character in characters)
        {
            foreach (var slot in character.SupportSlots.Where(pair => !inventory.SupportCards.ContainsKey(pair.Value)).Select(pair => pair.Key).ToArray())
                character.SupportSlots.Remove(slot);
            if (!inventory.Items.ContainsKey(character.WeaponSkinId)) character.WeaponSkinId = 0;
            character.UnlockedSkin.RemoveAll(id => !inventory.Skins.TryGetValue(id, out var item) || !SkinFits(character, item));
            if (!inventory.Skins.TryGetValue(character.SkinId, out var equipped) || !SkinFits(character, equipped))
            {
                var detail = (uint)(character.TemplateId >> 16 & 0xffff);
                var particular = (uint)(character.TemplateId >> 32 & 0xffff);
                var skin = player.InventoryManager.GetSkinItemGDPL(ItemTypeEnum.TYPE_CARD_SKIN, detail, particular, 1)
                    ?? await player.InventoryManager.AddSkinItem(ItemTypeEnum.TYPE_CARD_SKIN, detail, particular, 1, false);
                character.SkinId = skin?.UniqueId ?? 0;
            }
            if (character.SkinId != 0 && !character.UnlockedSkin.Contains(character.SkinId))
                character.UnlockedSkin.Add(character.SkinId);
        }
        await player.CharacterManager.RepairCharacterWeapons(save: false);
        if (characters.Any(row => !inventory.Weapons.ContainsKey(row.WeaponUniqueId)))
            throw new ArgumentException("A default weapon is unavailable for one of the characters.");

        var lineups = player.LineupManager.LineupData.LineupInfo;
        if (!lineups.ContainsKey(1)) await player.LineupManager.UpdateLineup(1, characters[0].Guid, 0, 0, false);
        foreach (var (id, lineup) in lineups)
        {
            var valid = new[] { lineup.Member1, lineup.Member2, lineup.Member3 }.Where(characterIds.Contains).Distinct().ToArray();
            if (id == 1 && valid.Length == 0) valid = [characters[0].Guid];
            var members = valid.Concat(new uint[3]).Take(3).ToArray();
            lineup.Member1 = members[0];
            lineup.Member2 = members[1];
            lineup.Member3 = members[2];
        }

        var itemIds = inventory.Items.Keys.Concat(inventory.Skins.Keys).Concat(inventory.Weapons.Keys)
            .Concat(inventory.SupportCards.Keys).ToHashSet();
        for (var slot = 0; slot < player.Data.ShowItems.Count; slot++)
        {
            var value = player.Data.ShowItems[slot];
            var valid = slot + 1 is 1 or 2 or 3 or 4 or 7 or 8 ? characterIds.Contains((uint)value) : itemIds.Contains((uint)value);
            if (!valid) player.Data.ShowItems[slot] = 0;
        }
    }
}
