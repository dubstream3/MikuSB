using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using MikuSB.Util;
using Newtonsoft.Json.Linq;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;

/// <summary>
/// Blueprint island mission state. Mission progress lives in the VirCapture task attribute
/// group (gid 163): sid = mission id, bit0 = reward received, bits 1..31 = progress. Random
/// mission slots store a mission id in sid 10 + mapIndex * 10 + (pos - 1); pos 1 is reserved
/// for the cost mission (client VirCaptureTask.RANDOM_POS_COST).
/// </summary>
internal static class VirCaptureTaskState
{
    public const uint GroupId = AttrIds.VirCapture.TaskGroupId;
    public const uint RandomIdStart = 10;
    public const uint RandomIdLen = 10;
    public const uint RandomPosCost = 1;
    public const int MaxSlots = 10;

    private const uint ProgressMask = 0x7FFFFFFFu;

    private static readonly Logger Log = new("VirCapture.Task");

    /// <summary>Client keeps a map index table for the mission slots, the build island is index 0.</summary>
    private static readonly Dictionary<uint, int> MapIndex = new() { [326] = 0 };

    public static bool HostsMissions(uint mapId) => MapIndex.ContainsKey(mapId);

    public static uint GetRaw(PlayerInstance player, uint taskId) =>
        player.Attributes.GetValue(GroupId, taskId);

    public static uint GetProgress(PlayerInstance player, uint taskId) =>
        (GetRaw(player, taskId) >> 1) & ProgressMask;

    public static bool IsReceived(PlayerInstance player, uint taskId) =>
        (GetRaw(player, taskId) & 1u) != 0;

    public static bool IsFinished(PlayerInstance player, VirCaptureTaskExcel cfg) =>
        GetProgress(player, cfg.Id) >= cfg.CheckValue;

    public static void SetProgress(PlayerInstance player, uint taskId, uint progress, NtfSyncPlayer sync)
    {
        var attr = player.Attributes.GetOrCreate(GroupId, taskId);
        var received = attr.Val & 1u;
        attr.Val = received | ((Math.Min(progress, ProgressMask)) << 1);
        player.Attributes.SyncTo(sync, attr);
    }

    public static uint AddProgress(PlayerInstance player, uint taskId, uint delta, uint cap, NtfSyncPlayer sync)
    {
        var current = GetProgress(player, taskId);
        var next = Math.Min(current + Math.Max(1u, delta), cap);
        if (next != current)
            SetProgress(player, taskId, next, sync);

        return next;
    }

    public static void MarkReceived(PlayerInstance player, uint taskId, NtfSyncPlayer sync)
    {
        var attr = player.Attributes.GetOrCreate(GroupId, taskId);
        attr.Val |= 1u;
        player.Attributes.SyncTo(sync, attr);
    }

    public static void Clear(PlayerInstance player, uint taskId, NtfSyncPlayer sync)
    {
        if (player.Attributes.Remove(GroupId, taskId))
            player.Attributes.SyncTo(sync, GroupId, taskId, 0);
    }

    public static uint GetSlotSid(uint mapId, uint pos)
    {
        if (!MapIndex.TryGetValue(mapId, out var index) || pos == 0)
            return 0;

        return RandomIdStart + (uint)index * RandomIdLen + (pos - 1);
    }

    public static uint GetSlotTask(PlayerInstance player, uint mapId, uint pos)
    {
        var sid = GetSlotSid(mapId, pos);
        return sid == 0 ? 0 : player.Attributes.GetValue(GroupId, sid);
    }

    public static void SetSlotTask(PlayerInstance player, uint mapId, uint pos, uint taskId, NtfSyncPlayer sync)
    {
        var sid = GetSlotSid(mapId, pos);
        if (sid == 0)
            return;

        var attr = player.Attributes.GetOrCreate(GroupId, sid);
        attr.Val = taskId;
        player.Attributes.SyncTo(sync, attr);
    }

    /// <summary>Finds the random slot position currently holding <paramref name="taskId"/>.</summary>
    public static uint FindSlotOfTask(PlayerInstance player, uint mapId, uint taskId)
    {
        for (var pos = 1u; pos <= MaxSlots; pos++)
        {
            if (GetSlotTask(player, mapId, pos) == taskId)
                return pos;
        }

        return 0;
    }

    /// <summary>First empty random slot at or after <paramref name="fromPos"/>, 0 when full.</summary>
    public static uint FindFreeSlot(PlayerInstance player, uint mapId, uint fromPos, uint maxPos)
    {
        var last = Math.Min(maxPos, (uint)MaxSlots);
        for (var pos = Math.Max(1u, fromPos); pos <= last; pos++)
        {
            if (GetSlotTask(player, mapId, pos) == 0)
                return pos;
        }

        return 0;
    }

    public static VirCaptureTaskExcel? GetTask(uint taskId) =>
        GameData.VirCaptureTaskData.TryGetValue(taskId, out var cfg) ? cfg : null;

    /// <summary>Every prerequisite mission must have been received.</summary>
    public static bool PreReceived(PlayerInstance player, VirCaptureTaskExcel cfg)
    {
        if (cfg.PreId is not JArray preIds)
            return true;

        foreach (var token in preIds)
        {
            var preId = VirCaptureRewardHelper.ToUInt(token);
            if (preId == 0)
                continue;

            if (!IsReceived(player, preId))
            {
                Log.Info($"task {cfg.Id} blocked: prerequisite {preId} not received");
                return false;
            }
        }

        return true;
    }

    public static List<VirCaptureTaskExcel> GetTasksByType(uint type) =>
        GameData.VirCaptureTaskData.Values.Where(t => t.Type == type).OrderBy(t => t.Id).ToList();

    /// <summary>
    /// Client <c>VirCaptureTask.lua</c> callbacks check <c>tbParam.sError</c> rather than
    /// <c>sErr</c>; emit both keys so both client and smoke tooling recognize the failure.
    /// </summary>
    public static CallGSResult Error(string code, NtfSyncPlayer? sync = null)
    {
        var obj = new JsonObject
        {
            ["sError"] = code,
            ["sErr"] = code
        };
        return CallGSResult.Ok(obj.ToJsonString(), sync);
    }

    /// <summary>
    /// Advances server-triggered point-completion missions (Type 18, Param = [mapId, regionId])
    /// when a point on the map is completed via SaveFightData or SaveCapture.
    /// </summary>
    public static int AdvanceType18ForPoint(PlayerInstance player, uint mapId, uint regionId, NtfSyncPlayer sync)
    {
        var advanced = 0;
        foreach (var cfg in GetTasksByType(18))
        {
            if (IsReceived(player, cfg.Id) || IsFinished(player, cfg))
                continue;

            if (cfg.Param is not JArray param || param.Count < 2)
                continue;

            var pMap = VirCaptureRewardHelper.ToUInt(param[0]);
            var pRegion = VirCaptureRewardHelper.ToUInt(param[1]);
            if (pMap != mapId || pRegion != regionId)
                continue;

            if (!PreReceived(player, cfg))
                continue;

            SetProgress(player, cfg.Id, cfg.CheckValue, sync);
            advanced++;
        }

        if (advanced > 0)
            AdvanceType15(player, sync);

        return advanced;
    }

    /// <summary>
    /// Retroactively advances any Type 18 mission whose (mapId, regionId) point was already
    /// recorded in gid 128 map data, and reconciles state-based blueprint island tasks
    /// (building level, island level, staff counts, composite tasks).
    /// </summary>
    public static int ReconcileType18Points(PlayerInstance player, uint mapId, NtfSyncPlayer sync)
    {
        var advanced = 0;
        foreach (var cfg in GetTasksByType(18))
        {
            if (IsReceived(player, cfg.Id) || IsFinished(player, cfg))
                continue;

            if (cfg.Param is not JArray param || param.Count < 2)
                continue;

            var pMap = VirCaptureRewardHelper.ToUInt(param[0]);
            var pRegion = VirCaptureRewardHelper.ToUInt(param[1]);
            if (pMap != mapId || pRegion == 0)
                continue;

            if (VirCaptureStateHelper.GetPointState(player, mapId, pRegion) == 0)
                continue;

            if (!PreReceived(player, cfg))
                continue;

            SetProgress(player, cfg.Id, cfg.CheckValue, sync);
            advanced++;
        }

        advanced += ReconcileStateTasks(player, mapId, sync);
        return advanced;
    }

    /// <summary>
    /// Advances building-driven missions after a building is constructed or upgraded:
    /// Type 2 (construct building), Type 16 (building reaches level N), Type 26 (N buildings in
    /// area reach level M), Type 29 (all buildings in area reach max level), plus Type 15 cascade.
    /// </summary>
    public static void OnBuildingUpgraded(
        PlayerInstance player, VirCaptureBuildingExcel building, uint newLevel, NtfSyncPlayer sync)
    {
        var changed = false;

        foreach (var cfg in GetTasksByType(2))
        {
            if (IsReceived(player, cfg.Id) || IsFinished(player, cfg) || !PreReceived(player, cfg))
                continue;
            if (ReadParamInt(cfg.Param, 0) == building.Id && newLevel >= 1)
            {
                SetProgress(player, cfg.Id, cfg.CheckValue, sync);
                changed = true;
            }
        }

        foreach (var cfg in GetTasksByType(16))
        {
            if (IsReceived(player, cfg.Id) || IsFinished(player, cfg) || !PreReceived(player, cfg))
                continue;
            if (ReadParamInt(cfg.Param, 0) == building.Id)
            {
                var target = Math.Min(newLevel, cfg.CheckValue);
                if (target > GetProgress(player, cfg.Id))
                {
                    SetProgress(player, cfg.Id, target, sync);
                    changed = true;
                }
            }
        }

        if (ReconcileAreaBuildingTasks(player, building.MapId, sync))
            changed = true;

        if (changed)
            AdvanceType15(player, sync);
    }

    /// <summary>
    /// Advances operate-driven missions after one island operate round:
    /// Type 12 (operate count on mapId) and Type 19 (operate with building >= minLevel and >= minTier).
    /// </summary>
    public static void OnOperateCompleted(
        PlayerInstance player, uint mapId, IReadOnlyDictionary<uint, uint> buildingTiers, NtfSyncPlayer sync)
    {
        var changed = false;

        foreach (var cfg in GetTasksByType(12))
        {
            if (IsReceived(player, cfg.Id) || IsFinished(player, cfg) || !PreReceived(player, cfg))
                continue;
            var pMap = ReadParamInt(cfg.Param, 0);
            if (pMap == -1 || pMap == mapId)
            {
                AddProgress(player, cfg.Id, 1, cfg.CheckValue, sync);
                changed = true;
            }
        }

        foreach (var cfg in GetTasksByType(19))
        {
            if (IsReceived(player, cfg.Id) || IsFinished(player, cfg) || !PreReceived(player, cfg))
                continue;
            if (cfg.Param is not JArray param || param.Count == 0)
            {
                AddProgress(player, cfg.Id, 1, cfg.CheckValue, sync);
                changed = true;
                continue;
            }

            var pBuildId = ReadParamInt(param, 0);
            var pMinLevel = ReadParamInt(param, 1);
            var pMinTier = ReadParamInt(param, 2);

            var matched = false;
            if (pBuildId > 0)
            {
                var bId = (uint)pBuildId;
                var bLv = VirCaptureBuildState.GetBuildValue(player, bId, VirCaptureBuildState.OffLevel);
                var tier = buildingTiers.GetValueOrDefault(bId, 0u);
                if (bLv >= 1
                    && (pMinLevel == -1 || bLv >= pMinLevel)
                    && (pMinTier <= 0 || tier >= pMinTier))
                {
                    matched = true;
                }
            }
            else if (buildingTiers.Count > 0)
            {
                matched = true;
            }

            if (matched)
            {
                AddProgress(player, cfg.Id, 1, cfg.CheckValue, sync);
                changed = true;
            }
        }

        if (changed)
            AdvanceType15(player, sync);
    }

    /// <summary>Advances Type 20 (cumulative island coin spent) whenever TryPay deducts currency.</summary>
    public static void OnCashSpent(PlayerInstance player, uint cashId, ulong amount, NtfSyncPlayer sync)
    {
        if (cashId == 0 || amount == 0)
            return;

        var delta = (uint)Math.Min(amount, ProgressMask);
        var changed = false;
        foreach (var cfg in GetTasksByType(20))
        {
            if (IsReceived(player, cfg.Id) || IsFinished(player, cfg) || !PreReceived(player, cfg))
                continue;
            var pCashId = ReadParamInt(cfg.Param, 0);
            if (pCashId == -1 || pCashId == cashId)
            {
                AddProgress(player, cfg.Id, delta, cfg.CheckValue, sync);
                changed = true;
            }
        }

        if (changed)
            AdvanceType15(player, sync);
    }

    /// <summary>
    /// Advances Type 21 fishing missions (e.g. Blueprint Island side quest 2121, Param=[1,1,1])
    /// when FishingServer_EndFishing records a successful catch.
    /// </summary>
    public static void OnFishCaught(
        PlayerInstance player, FishingFishExcel fish, uint rawLength, uint rawWeight, NtfSyncPlayer sync)
    {
        var changed = false;
        foreach (var cfg in GetTasksByType(21))
        {
            if (IsReceived(player, cfg.Id) || IsFinished(player, cfg) || !PreReceived(player, cfg))
                continue;

            var p1 = ReadParamInt(cfg.Param, 0);
            var p2 = ReadParamInt(cfg.Param, 1);
            var p3 = ReadParamInt(cfg.Param, 2);

            if ((p1 > 0 && fish.Quality < (uint)p1)
                || (p2 > 0 && rawLength < (uint)p2)
                || (p3 > 0 && rawWeight < (uint)p3))
            {
                continue;
            }

            AddProgress(player, cfg.Id, 1, cfg.CheckValue, sync);
            changed = true;
        }

        if (changed)
            AdvanceType15(player, sync);
    }

    /// <summary>Advances Type 5 (island reaches level N, e.g. 5000/5001/5002 air-barrier unlocks).</summary>
    public static void OnMapLevelChanged(PlayerInstance player, uint mapId, uint mapLevel, NtfSyncPlayer sync)
    {
        var changed = false;
        foreach (var cfg in GetTasksByType(5))
        {
            if (IsReceived(player, cfg.Id) || IsFinished(player, cfg) || !PreReceived(player, cfg))
                continue;
            var pMap = ReadParamInt(cfg.Param, 0);
            if (pMap == -1 || pMap == mapId)
            {
                var target = Math.Min(mapLevel, cfg.CheckValue);
                if (target > GetProgress(player, cfg.Id))
                {
                    SetProgress(player, cfg.Id, target, sync);
                    changed = true;
                }
            }
        }

        if (changed)
            AdvanceType15(player, sync);
    }

    /// <summary>Advances Type 6 (total hired staff count) when a staff member is recruited or gifted.</summary>
    public static void OnStaffCountChanged(PlayerInstance player, NtfSyncPlayer sync)
    {
        var owned = CountOwnedStaff(player, minLevel: 1);
        var changed = false;
        foreach (var cfg in GetTasksByType(6))
        {
            if (IsReceived(player, cfg.Id) || IsFinished(player, cfg) || !PreReceived(player, cfg))
                continue;
            var target = Math.Min(owned, cfg.CheckValue);
            if (target > GetProgress(player, cfg.Id))
            {
                SetProgress(player, cfg.Id, target, sync);
                changed = true;
            }
        }

        if (changed)
            AdvanceType15(player, sync);
    }

    /// <summary>Advances Type 30 (count of staff reaching level >= Param[0], e.g. task 409).</summary>
    public static void OnStaffUpgraded(PlayerInstance player, NtfSyncPlayer sync)
    {
        var changed = false;
        foreach (var cfg in GetTasksByType(30))
        {
            if (IsReceived(player, cfg.Id) || IsFinished(player, cfg) || !PreReceived(player, cfg))
                continue;
            var minLevel = (uint)Math.Max(1, ReadParamInt(cfg.Param, 0));
            var count = CountOwnedStaff(player, minLevel);
            var target = Math.Min(count, cfg.CheckValue);
            if (target > GetProgress(player, cfg.Id))
            {
                SetProgress(player, cfg.Id, target, sync);
                changed = true;
            }
        }

        if (changed)
            AdvanceType15(player, sync);
    }

    /// <summary>
    /// Called after <paramref name="claimed"/> is marked received:
    /// - Type 7 (finish specific task id, e.g. 119 -> 122, 227 -> 230, 325 -> 328)
    /// - Type 27 (complete N extra/rating missions, Param = [BigType])
    /// - Reconciles newly unlocked state-based tasks (e.g. a building already upgraded earlier)
    /// - Cascades Type 15 composite tasks.
    /// </summary>
    public static void OnTaskReceived(PlayerInstance player, VirCaptureTaskExcel claimed, NtfSyncPlayer sync)
    {
        foreach (var cfg in GetTasksByType(7))
        {
            if (IsReceived(player, cfg.Id) || IsFinished(player, cfg) || !PreReceived(player, cfg))
                continue;
            if (ReadParamInt(cfg.Param, 0) == claimed.Id)
                SetProgress(player, cfg.Id, cfg.CheckValue, sync);
        }

        if (claimed.BigType > 0)
        {
            foreach (var cfg in GetTasksByType(27))
            {
                if (IsReceived(player, cfg.Id) || IsFinished(player, cfg) || !PreReceived(player, cfg))
                    continue;
                if (ReadParamInt(cfg.Param, 0) == claimed.BigType)
                    AddProgress(player, cfg.Id, 1, cfg.CheckValue, sync);
            }
        }

        // Reconcile state-based tasks whose PreID just opened (map 326 is the build island).
        ReconcileStateTasks(player, 326, sync);
    }

    /// <summary>Recomputes Type 15 composite missions from the completion state of their child tasks.</summary>
    public static bool AdvanceType15(PlayerInstance player, NtfSyncPlayer sync)
    {
        var anyChanged = false;
        foreach (var cfg in GetTasksByType(15))
        {
            if (IsReceived(player, cfg.Id) || IsFinished(player, cfg) || !PreReceived(player, cfg))
                continue;
            if (cfg.Param is not JArray childIds || childIds.Count == 0)
                continue;

            var done = 0u;
            foreach (var token in childIds)
            {
                var childId = VirCaptureRewardHelper.ToUInt(token);
                if (childId == 0)
                    continue;

                var childCfg = GetTask(childId);
                if (IsReceived(player, childId) || (childCfg != null && IsFinished(player, childCfg)))
                    done++;
            }

            var target = Math.Min(done, cfg.CheckValue);
            if (target > GetProgress(player, cfg.Id))
            {
                SetProgress(player, cfg.Id, target, sync);
                anyChanged = true;
            }
        }

        return anyChanged;
    }

    /// <summary>
    /// Syncs all state-driven tasks (Types 2, 5, 6, 16, 26, 29, 30, and composite Type 15)
    /// against current player attributes so tasks whose preconditions unlock after the player
    /// already met the target level/count complete immediately.
    /// </summary>
    public static int ReconcileStateTasks(PlayerInstance player, uint mapId, NtfSyncPlayer sync)
    {
        var advanced = 0;

        foreach (var cfg in GetTasksByType(2))
        {
            if (IsReceived(player, cfg.Id) || IsFinished(player, cfg) || !PreReceived(player, cfg))
                continue;
            var buildId = ReadParamInt(cfg.Param, 0);
            if (buildId > 0 && VirCaptureBuildState.GetBuildValue(player, (uint)buildId, VirCaptureBuildState.OffLevel) >= 1)
            {
                SetProgress(player, cfg.Id, cfg.CheckValue, sync);
                advanced++;
            }
        }

        foreach (var cfg in GetTasksByType(16))
        {
            if (IsReceived(player, cfg.Id) || IsFinished(player, cfg) || !PreReceived(player, cfg))
                continue;
            var buildId = ReadParamInt(cfg.Param, 0);
            if (buildId <= 0)
                continue;
            var lv = VirCaptureBuildState.GetBuildValue(player, (uint)buildId, VirCaptureBuildState.OffLevel);
            var target = Math.Min(lv, cfg.CheckValue);
            if (target > GetProgress(player, cfg.Id))
            {
                SetProgress(player, cfg.Id, target, sync);
                advanced++;
            }
        }

        var mapLevel = GetMapLevel(player, mapId);
        if (mapLevel > 0)
            OnMapLevelChanged(player, mapId, mapLevel, sync);

        if (ReconcileAreaBuildingTasks(player, mapId, sync))
            advanced++;

        OnStaffCountChanged(player, sync);
        OnStaffUpgraded(player, sync);
        if (AdvanceType15(player, sync))
            advanced++;

        return advanced;
    }

    private static bool ReconcileAreaBuildingTasks(PlayerInstance player, uint mapId, NtfSyncPlayer sync)
    {
        var changed = false;

        foreach (var cfg in GetTasksByType(26))
        {
            if (IsReceived(player, cfg.Id) || IsFinished(player, cfg) || !PreReceived(player, cfg))
                continue;
            if (cfg.Param is not JArray param || param.Count < 3)
                continue;

            var pMap = (uint)Math.Max(0, ReadParamInt(param, 0));
            var pArea = (uint)Math.Max(0, ReadParamInt(param, 1));
            var pMinLv = (uint)Math.Max(1, ReadParamInt(param, 2));
            if (pMap != mapId)
                continue;

            var count = 0u;
            foreach (var b in VirCaptureBuildState.BuildingsOf(mapId))
            {
                if (b.Area == pArea && VirCaptureBuildState.GetBuildValue(player, b.Id, VirCaptureBuildState.OffLevel) >= pMinLv)
                    count++;
            }

            var target = Math.Min(count, cfg.CheckValue);
            if (target > GetProgress(player, cfg.Id))
            {
                SetProgress(player, cfg.Id, target, sync);
                changed = true;
            }
        }

        foreach (var cfg in GetTasksByType(29))
        {
            if (IsReceived(player, cfg.Id) || IsFinished(player, cfg) || !PreReceived(player, cfg))
                continue;
            if (cfg.Param is not JArray param || param.Count < 2)
                continue;

            var pMap = (uint)Math.Max(0, ReadParamInt(param, 0));
            var pArea = (uint)Math.Max(0, ReadParamInt(param, 1));
            if (pMap != mapId)
                continue;

            var maxed = 0u;
            foreach (var b in VirCaptureBuildState.BuildingsOf(mapId))
            {
                if (b.Area == pArea && b.MaxLevel > 0
                    && VirCaptureBuildState.GetBuildValue(player, b.Id, VirCaptureBuildState.OffLevel) >= b.MaxLevel)
                {
                    maxed++;
                }
            }

            var target = Math.Min(maxed, cfg.CheckValue);
            if (target > GetProgress(player, cfg.Id))
            {
                SetProgress(player, cfg.Id, target, sync);
                changed = true;
            }
        }

        return changed;
    }

    private static uint CountOwnedStaff(PlayerInstance player, uint minLevel)
    {
        var count = 0u;
        foreach (var staffId in GameData.VirCaptureStaffData.Keys)
        {
            if (VirCaptureStaffState.Level(player, staffId) >= minLevel)
                count++;
        }

        return count;
    }

    private static int ReadParamInt(JToken? token, int index)
    {
        if (token is not JArray array || index < 0 || index >= array.Count)
            return -1;

        var cell = array[index];
        return cell.Type switch
        {
            JTokenType.Integer => cell.Value<int>(),
            JTokenType.Float => (int)cell.Value<double>(),
            JTokenType.String when int.TryParse(cell.Value<string>(), out var parsed) => parsed,
            _ => -1
        };
    }

    /// <summary>Weighted random candidate list for the map / pool at the given island level.</summary>
    public static List<VirCaptureQuestPoolExcel> GetPoolCandidates(uint poolId, uint mapId, uint mapLevel) =>
        GameData.VirCaptureQuestPoolData
            .Where(p => p.PoolId == poolId && p.MapId == mapId && p.GetWeight(mapLevel) > 0)
            .ToList();

    public static uint GetMapLevel(PlayerInstance player, uint mapId) =>
        VirCaptureStateHelper.GetMapOffset(player, mapId, VirCaptureStateHelper.OffMapLevel);
}
