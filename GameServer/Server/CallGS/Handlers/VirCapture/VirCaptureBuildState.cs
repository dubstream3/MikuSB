using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using MikuSB.Util;

namespace MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;

/// <summary>
/// Attribute layout of the blueprint island build layer (gid 161).
/// Building <c>id</c> owns <c>10000 + id*30 + offset</c>; the island itself uses
/// <c>1000 + mapIndex*100 + offset</c> for the operate counters.
/// </summary>
internal static class VirCaptureBuildState
{
    public const uint GroupId = AttrIds.VirCapture.BuildGroupId;
    public const uint BuildDataStart = 10000;
    public const uint BuildDataCount = 30;
    public const uint MapDataStart = 1000;
    public const uint MapDataCount = 100;

    public const uint OffLevel = 1;
    public const uint OffAttr1 = 6;
    public const uint OffWorker1 = 11;
    public const uint MaxAttr = 3;
    public const uint MaxWorker = 5;

    public const uint OffTotalOperate = 1;
    public const uint OffDailyOperate = 2;
    public const uint OffDailyOperateDate = 4;
    public const uint OffLevelOperate = 3;
    public const uint OffGlobalBuffStart = 11;
    public const uint MaxGlobalBuff = 20;

    public static readonly Dictionary<uint, int> MapIndex = new() { [326] = 0 };

    private static readonly Logger Log = new("VirCapture.Build.State");

    public static bool HostsBuildings(uint mapId) => MapIndex.ContainsKey(mapId);

    public static uint BuildSid(uint buildId, uint offset) => BuildDataStart + buildId * BuildDataCount + offset;

    public static uint MapSid(uint mapId, uint offset) =>
        MapDataStart + (uint)(MapIndex.TryGetValue(mapId, out var index) ? index : 0) * MapDataCount + offset;

    public static uint GetBuildValue(PlayerInstance player, uint buildId, uint offset) =>
        player.Attributes.GetValue(GroupId, BuildSid(buildId, offset));

    public static uint GetMapValue(PlayerInstance player, uint mapId, uint offset) =>
        player.Attributes.GetValue(GroupId, MapSid(mapId, offset));

    public static void SetBuildValue(PlayerInstance player, uint buildId, uint offset, uint value, NtfSyncPlayer sync)
    {
        var attr = player.Attributes.GetOrCreate(GroupId, BuildSid(buildId, offset));
        attr.Val = value;
        player.Attributes.SyncTo(sync, attr);
    }

    public static void SetMapValue(PlayerInstance player, uint mapId, uint offset, uint value, NtfSyncPlayer sync)
    {
        var attr = player.Attributes.GetOrCreate(GroupId, MapSid(mapId, offset));
        attr.Val = value;
        player.Attributes.SyncTo(sync, attr);
    }

    public static uint GetMapLevel(PlayerInstance player, uint mapId) =>
        VirCaptureStateHelper.GetMapOffset(player, mapId, VirCaptureStateHelper.OffMapLevel);

    public static VirCaptureBuildingExcel? GetBuilding(uint buildId) =>
        GameData.VirCaptureBuildingData.TryGetValue(buildId, out var cfg) ? cfg : null;

    public static IEnumerable<VirCaptureBuildingExcel> BuildingsOf(uint mapId) =>
        GameData.VirCaptureBuildingData.Values.Where(cfg => cfg.MapId == mapId);

    public static uint AttributeLevel(PlayerInstance player, uint buildId, uint attributeIndex) =>
        GetBuildValue(player, buildId, OffAttr1 + attributeIndex - 1);

    public static uint Worker(PlayerInstance player, uint buildId, uint slot) =>
        GetBuildValue(player, buildId, OffWorker1 + slot - 1);

    /// <summary>
    /// Base revenue of one building (building attributes + assigned staff attributes vs
    /// <c>OrginNeed[level - 1]</c>, minus building operate cost and assigned staff salaries;
    /// global/staff/building buffs are not applied here). Also outputs <paramref name="operateTier"/>
    /// (0..3 satisfied attributes) for Type 19 mission checks.
    /// </summary>
    public static long BaseRevenue(
        PlayerInstance player,
        VirCaptureBuildingExcel cfg,
        uint level,
        long earningsBonus,
        out long cost,
        out uint operateTier)
    {
        cost = cfg.CostAt(level);
        var staffAttrs = new long[MaxAttr];
        long staffSalary = 0;
        for (var slot = 1u; slot <= MaxWorker; slot++)
        {
            var staffId = Worker(player, cfg.Id, slot);
            if (staffId == 0 || VirCaptureStaffState.WorkBuilding(player, staffId) != cfg.Id)
                continue;

            var staffCfg = VirCaptureStaffState.Config(staffId);
            var staffLevel = VirCaptureStaffState.Level(player, staffId);
            if (staffCfg == null || staffLevel == 0)
                continue;

            staffSalary += staffCfg.SalaryAt(staffLevel);
            for (var i = 0; i < MaxAttr; i++)
                staffAttrs[i] += staffCfg.PropertyValue((uint)(i + 1), staffLevel);
        }

        cost += staffSalary;
        var needRow = cfg.NeedAt(level);
        var satisfied = 0u;
        for (var i = 1u; i <= MaxAttr; i++)
        {
            var need = needRow != null && i <= needRow.Count ? needRow[(int)(i - 1)] : 0;
            var attrLv = Math.Max(1u, AttributeLevel(player, cfg.Id, i));
            var totalAttr = cfg.AttributeValue(i, attrLv) + staffAttrs[i - 1];
            if (need > 0 && totalAttr >= need)
                satisfied++;
        }

        operateTier = satisfied;
        var income = cfg.IncomeAt(level);
        if (satisfied >= MaxAttr)
            income += (long)(income * earningsBonus * 0.0001d);
        income += cfg.AttributeEarningAt(level) * satisfied;
        return income - cost;
    }

    public static long MapRevenue(
        PlayerInstance player,
        uint mapId,
        out long cost,
        out Dictionary<uint, uint> buildingTiers)
    {
        cost = 0;
        buildingTiers = [];
        if (!GameData.VirCaptureOperatingData.TryGetValue(mapId, out var operate))
            return 0;

        long revenue = 0;
        foreach (var cfg in BuildingsOf(mapId))
        {
            var level = GetBuildValue(player, cfg.Id, OffLevel);
            if (level == 0)
                continue;
            revenue += BaseRevenue(player, cfg, level, operate.EarningsBonus, out var buildingCost, out var tier);
            cost += buildingCost;
            buildingTiers[cfg.Id] = tier;
        }

        return revenue;
    }

    /// <summary>Clears the daily operate counter when the stored date stamp is not today.</summary>
    public static void EnsureDailyCounter(PlayerInstance player, uint mapId, NtfSyncPlayer sync)
    {
        var now = ServerClock.Now;
        var today = (uint)(now.Year * 10000 + now.Month * 100 + now.Day);
        var stamp = GetMapValue(player, mapId, OffDailyOperateDate);
        if (stamp == today)
            return;
        SetMapValue(player, mapId, OffDailyOperateDate, today, sync);
        SetMapValue(player, mapId, OffDailyOperate, 0, sync);
    }

    public static bool TryPay(PlayerInstance player, uint cashId, long amount, NtfSyncPlayer sync, out string error)
    {
        error = string.Empty;
        if (amount <= 0)
            return true;

        var sid = AttrIds.Currency.GetSid(cashId);
        var attr = player.Attributes.GetOrCreate(AttrIds.Currency.GroupId, sid);
        if (attr.Val < (ulong)amount)
        {
            error = "error.cost_not_enough";
            return false;
        }

        attr.Val = (uint)(attr.Val - (ulong)amount);
        player.Attributes.SyncTo(sync, attr);
        VirCaptureTaskState.OnCashSpent(player, cashId, (ulong)amount, sync);
        return true;
    }

    public static void AddCash(PlayerInstance player, uint cashId, long amount, NtfSyncPlayer sync)
    {
        if (cashId == 0 || amount <= 0)
            return;

        var sid = AttrIds.Currency.GetSid(cashId);
        var attr = player.Attributes.GetOrCreate(AttrIds.Currency.GroupId, sid);
        attr.Val = (uint)Math.Min(uint.MaxValue, attr.Val + (ulong)amount);
        player.Attributes.SyncTo(sync, attr);
    }

    /// <summary>
    /// Stores a blueprint island global buff in gid 161 offsets 11..30 (bit0..15 = buffId,
    /// bit16..31 = usedCount, client VirCaptureBuild.lua:110-118). Re-granting an existing
    /// buff resets its used counter to 0 rather than consuming a second slot.
    /// </summary>
    public static bool GrantGlobalBuff(PlayerInstance player, uint mapId, uint buffId, NtfSyncPlayer sync)
    {
        if (!HostsBuildings(mapId) || buffId == 0 || buffId > 0xFFFFu)
            return false;

        uint? emptyOffset = null;
        for (var i = 0u; i < MaxGlobalBuff; i++)
        {
            var offset = OffGlobalBuffStart + i;
            var currentId = GetMapValue(player, mapId, offset) & 0xFFFFu;
            if (currentId == buffId)
            {
                SetMapValue(player, mapId, offset, buffId, sync);
                return true;
            }

            if (emptyOffset == null && currentId == 0)
                emptyOffset = offset;
        }

        if (emptyOffset == null)
            return false;

        SetMapValue(player, mapId, emptyOffset.Value, buffId, sync);
        return true;
    }

    public static void LogDenied(string scope, string reason) => Log.Info($"{scope} denied: {reason}");
}
