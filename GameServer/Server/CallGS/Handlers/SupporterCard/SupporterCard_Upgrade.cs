using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Support;
using MikuSB.Proto;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.SupporterCard;

[CallGSApi("SupporterCard_Upgrade")]
public class SupporterCard_Upgrade : CallGSHandler<SupporterCardUpgradeParam>
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, SupporterCardUpgradeParam req)
    {
        var player = context.Connection.Player!;

        if (req == null || req.SupportCardUid == 0 || req.Materials == null || req.Materials.Count == 0)
            return Task.FromResult(CallGSResult.Error("error.BadParam"));

        var supportCard = player.InventoryManager.GetSupportCardItem((uint)req.SupportCardUid);
        if (supportCard == null)
            return Task.FromResult(CallGSResult.Error("error.BadParam"));

        var supportCardExcel = GameData.SupportCardData.FirstOrDefault(x => x.TemplateId == supportCard.TemplateId);
        var maxLevel = supportCardExcel?.MaxLevel ?? 10;
        var cardColor = supportCardExcel?.Color ?? 4;

        if (supportCard.Level == 0)
            supportCard.Level = 1;

        if (supportCard.Level >= maxLevel)
            return Task.FromResult(CallGSResult.Error("error.BadParam"));

        var inv = player.InventoryManager.InventoryData;
        var occupiedSupports = SupportMaterialValidator.CollectOccupiedSupportCardUids(player);

        // Merge duplicate material IDs and validate the entire batch before mutating state.
        var mergedSupplies = new Dictionary<uint, uint>();
        var fodderCards = new List<GameSupportCardInfo>();
        var seenCardUids = new HashSet<uint>();

        foreach (var mat in req.Materials)
        {
            if (mat == null || mat.Id <= 0 || mat.Num == 0)
                return Task.FromResult(CallGSResult.Error("error.BadParam"));

            var uid = (uint)mat.Id;
            if (inv.SupportCards.TryGetValue(uid, out var fodderCard))
            {
                if (mat.Num != 1 || !seenCardUids.Add(uid))
                    return Task.FromResult(CallGSResult.Error("error.BadParam"));

                if (!SupportMaterialValidator.CanConsumeSupportCard(
                        fodderCard, occupiedSupports, isRecycle: false, targetCardUid: supportCard.UniqueId))
                {
                    return Task.FromResult(CallGSResult.Error("error.BadParam"));
                }

                fodderCards.Add(fodderCard);
            }
            else if (inv.Items.ContainsKey(uid))
            {
                mergedSupplies[uid] = mergedSupplies.GetValueOrDefault(uid) + mat.Num;
            }
            else
            {
                return Task.FromResult(CallGSResult.Error("tip.NotEnoughItem"));
            }
        }

        ulong totalExp = 0;
        ulong totalSilverCost = 0;

        foreach (var (uid, num) in mergedSupplies)
        {
            var supplyItem = inv.Items[uid];
            if (supplyItem.ItemCount < num)
                return Task.FromResult(CallGSResult.Error("tip.NotEnoughItem"));

            if (!GameData.SuppliesData.TryGetValue(supplyItem.TemplateId, out var supExcel) || supExcel.ProvideExp == 0)
                return Task.FromResult(CallGSResult.Error("error.BadParam"));

            totalExp += (ulong)supExcel.ProvideExp * num;
            totalSilverCost += (ulong)supExcel.ConsumeGold * num;
        }

        foreach (var fodder in fodderCards)
        {
            var (fodderExp, fodderSilver) = SupportMaterialValidator.CalcSupportCardFodderValue(fodder);
            totalExp += fodderExp;
            totalSilverCost += fodderSilver;
        }

        if (totalExp == 0)
            return Task.FromResult(CallGSResult.Error("error.BadParam"));

        var sync = new NtfSyncPlayer();
        var silverCost = (uint)Math.Min(totalSilverCost, uint.MaxValue);
        if (silverCost > 0 &&
            !CurrencyService.TrySpend(player, AttrIds.Currency.Silver, silverCost, sync, out var spendError))
        {
            return Task.FromResult(CallGSResult.Error(spendError));
        }

        // Consume supplies
        foreach (var (uid, num) in mergedSupplies)
        {
            var supplyItem = inv.Items[uid];
            supplyItem.ItemCount -= num;
            var proto = supplyItem.ToProto();
            if (supplyItem.ItemCount == 0)
            {
                inv.Items.Remove(uid);
                proto.Count = 0;
            }
            sync.Items.Add(proto);
        }

        // Consume fodder support cards
        foreach (var fodder in fodderCards)
        {
            var proto = fodder.ToProto();
            proto.Count = 0;
            inv.SupportCards.Remove(fodder.UniqueId);
            sync.Items.Add(proto);
        }

        // Apply exp and level up using quality-aware exp table (SSR vs normal)
        ulong remainingExp = supportCard.Exp + totalExp;
        while (supportCard.Level < maxLevel)
        {
            var expNeeded = SupportMaterialValidator.GetUpgradeExpNeeded(supportCard.Level, cardColor);
            if (expNeeded == 0 || remainingExp < expNeeded)
                break;
            remainingExp -= expNeeded;
            supportCard.Level++;
        }

        if (supportCard.Level >= maxLevel)
        {
            supportCard.Level = maxLevel;
            supportCard.Exp = 0;

            // Unlock all remaining affix slots up to TotalAffixCount when reaching max level
            if (supportCardExcel != null)
            {
                var currentSlots = Enumerable.Range(1, SupportAffixStateService.ActiveThirdAffixSlot)
                    .Count(slot => SupportAffixStateService.HasAffix(supportCard, slot));
                var totalSlots = supportCardExcel.TotalAffixCount;
                while (currentSlots < totalSlots && currentSlots < supportCardExcel.AffixPool.Count)
                {
                    var poolId = supportCardExcel.AffixPool[currentSlots];
                    var (affixId, tier) = SupportAffixService.GenerateRandomAffix(poolId);
                    if (affixId == 0)
                        break;
                    SupportAffixStateService.SetAffix(supportCard, currentSlots + 1, affixId, tier);
                    currentSlots++;
                }
            }
        }
        else
        {
            supportCard.Exp = (uint)Math.Min(remainingExp, uint.MaxValue);
        }

        sync.Items.Add(supportCard.ToProto());

        DatabaseHelper.SaveDatabaseType(player.Data);
        DatabaseHelper.SaveDatabaseType(inv);

        return Task.FromResult(CallGSResult.Ok("{}", sync, "Logistics_Upgrade"));
    }
}

public sealed class SupporterCardUpgradeParam
{
    [JsonPropertyName("Id")]
    public int SupportCardUid { get; set; }

    [JsonPropertyName("tbMaterials")]
    public List<UpgradeMaterial> Materials { get; set; } = [];
}

public sealed class UpgradeMaterial
{
    [JsonPropertyName("Id")]
    public int Id { get; set; }

    [JsonPropertyName("Num")]
    public uint Num { get; set; }
}
