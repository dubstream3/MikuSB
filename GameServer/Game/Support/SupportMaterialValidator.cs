using MikuSB.Data;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.GameServer.Game.Player;
using Newtonsoft.Json.Linq;

namespace MikuSB.GameServer.Game.Support;

/// <summary>
/// Shared material eligibility, exp inheritance, and silver cost calculator for both
/// SupporterCard_Upgrade (feeding) and Item_Recycle (dismantling).
/// </summary>
public static class SupportMaterialValidator
{
    public static HashSet<uint> CollectOccupiedSupportCardUids(PlayerInstance player)
    {
        var occupied = new HashSet<uint>();
        foreach (var ch in player.CharacterManager.CharacterData.Characters)
        {
            foreach (var uid in ch.SupportSlots.Values)
            {
                if (uid != 0)
                    occupied.Add(uid);
            }
        }
        return occupied;
    }

    public static HashSet<uint> CollectOccupiedWeaponUids(PlayerInstance player)
    {
        var occupied = new HashSet<uint>();
        foreach (var ch in player.CharacterManager.CharacterData.Characters)
        {
            if (ch.WeaponUniqueId != 0)
                occupied.Add(ch.WeaponUniqueId);
        }
        return occupied;
    }

    public static bool IsLocked(BaseGameItemInfo item)
    {
        if (item.Flag.HasFlag(ItemFlagEnum.FLAG_LOCK))
            return true;
        return item is GrowableItemInfo growable && growable.IsLocked;
    }

    public static bool IsTimeLimited(BaseGameItemInfo item) => item.Expiration > 0;

    public static bool IsCultivated(GameSupportCardInfo card) => card.Level > 1 || card.Exp > 0;

    /// <summary>
    /// Validates whether a support card can be consumed as upgrade fodder or recycled.
    /// Locked, equipped/backup-preset occupied, or time-limited cards are forbidden for both.
    /// Cultivated cards (Level &gt; 1 or Exp &gt; 0) are allowed for upgrade fodder but forbidden for direct recycle.
    /// </summary>
    public static bool CanConsumeSupportCard(
        GameSupportCardInfo card,
        HashSet<uint> occupiedSupportUids,
        bool isRecycle,
        uint targetCardUid = 0)
    {
        if (targetCardUid != 0 && card.UniqueId == targetCardUid)
            return false;
        if (IsLocked(card) || IsTimeLimited(card))
            return false;
        if (occupiedSupportUids.Contains(card.UniqueId))
            return false;
        if (isRecycle && IsCultivated(card))
            return false;
        return true;
    }

    public static uint GetUpgradeExpNeeded(uint level, uint color)
    {
        if (!GameData.UpgradeExpData.TryGetValue((int)level, out var row))
            return 0;
        return color >= 5 ? row.SSRSusNeedExp : row.SusNeedExp;
    }

    public static ulong GetAccumulatedSupportExp(uint level, uint color)
    {
        ulong total = 0;
        for (uint lv = 1; lv < level; lv++)
            total += GetUpgradeExpNeeded(lv, color);
        return total;
    }

    /// <summary>
    /// Computes the exp granted and silver cost for consuming one support card as upgrade material,
    /// mirroring Item.lua:352-373 (inherited exp for cultivated cards using RecycleRatio, base ProvideExp otherwise).
    /// </summary>
    public static (uint Exp, uint SilverCost) CalcSupportCardFodderValue(GameSupportCardInfo card)
    {
        var excel = GameData.SupportCardData.FirstOrDefault(x => x.TemplateId == card.TemplateId);
        if (excel == null)
            return (0, 0);

        if (!IsCultivated(card))
            return (excel.ProvideExp, excel.ConsumeGold);

        var accum = GetAccumulatedSupportExp(card.Level, excel.Color) + card.Exp;
        var ratio = 0.7m;
        uint recycleBase = excel.ProvideExp;

        if (excel.RecycleID > 0 && GameData.RecycleData.TryGetValue(excel.RecycleID, out var recycleRow))
        {
            var r = ReadDecimal(recycleRow.RecycleRatio);
            if (r > 0m) ratio = r;
            var b = ReadUInt(recycleRow.RecycleBase);
            if (b > 0) recycleBase = b;
        }

        var inherited = (ulong)Math.Floor((recycleBase + accum) * (double)ratio);
        var exp = (uint)Math.Min(inherited, uint.MaxValue);
        // Silver cost scales with exp consumed (base ConsumeGold for level 1, or half of inherited exp when cultivated).
        var silver = excel.ConsumeGold > 0 ? excel.ConsumeGold : (uint)Math.Min(inherited / 2, uint.MaxValue);
        return (exp, silver);
    }

    private static uint ReadUInt(JToken? token) => token?.Type switch
    {
        JTokenType.Integer => (uint)Math.Max(0, token.Value<long>()),
        JTokenType.Float => (uint)Math.Max(0, token.Value<decimal>()),
        JTokenType.String when uint.TryParse(token.Value<string>(), out var v) => v,
        _ => 0
    };

    private static decimal ReadDecimal(JToken? token) => token?.Type switch
    {
        JTokenType.Integer => token.Value<decimal>(),
        JTokenType.Float => token.Value<decimal>(),
        JTokenType.String when decimal.TryParse(token.Value<string>(), out var v) => v,
        _ => 0m
    };
}
