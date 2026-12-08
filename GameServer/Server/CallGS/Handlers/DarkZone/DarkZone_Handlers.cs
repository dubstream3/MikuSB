using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.GameServer.Game.Dlc;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using MikuSB.Util;
using System.Globalization;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.DarkZone;

// DarkZone (DLC 2 追光逐影 / DLC 3 探索) full server handler suite.
// Client offsets after DarkZone.InitDataOffset() (verified live on 3.6, DarkZone.lua:8-32,103-126):
//   GID = 16, intOffset = 1, strOffset = 1
//   ActId = 1 (AttrIds.DarkZone.ActivityIdSid)
//   CurLevel = 2 (low 16 bits = levelId, high 16 bits = periodId = 1)
//   RoundId = 3
//   Ex_CurExp = 6
//   Ex_CurLevel = 7
//   Ex_AwardFlagStart..End = 8..11 (sid = level / 30 + 8, bit = level % 30)
//   Ex_TrackingMission = 12
//   Ex_EntrustMissionTime = 13
//   Ex_EntrustMissionStart..End = 14..23
//   Ex_MaxDailyExp = 24
//   GainClaimBase = 30 (server-side idempotency bitmask per fightDataSid)
//   FightDataStart = 1 -> level idx 1 (11 or 35) = StrAttr(16, 2), idx 2 (12) = StrAttr(16, 3)
//
// ExploreMission (ExploreMission.lua:9,297-310,429-435):
//   GID = 98, sid = missionId, bit 0 = received flag, bits 1..31 = progress
//
// HandbookLogic (Handbook.lua:9-13,97-108):
//   GID = 108, AwardFlagStart..End = 1..10 (sid = index / 30 + 1, bit = index % 30)
//
// DarkZone.RestoreFightData (DarkZone.lua:659-665) indexes tbData by integer keys 1..11, so the
// serialized JSON MUST be an 11-element JSON array whose index 0 ([1] in Lua) is (periodId << 16) | levelId.
internal static class DarkZone_Handlers
{
    public const uint Gid = AttrIds.DarkZone.Gid;
    public const uint ActIdSid = AttrIds.DarkZone.ActivityIdSid;
    public const uint CurLevelSid = 2;
    public const uint RoundSid = 3;
    public const uint ExCurExpSid = 6;
    public const uint ExCurLevelSid = 7;
    public const uint ExAwardFlagStartSid = 8;
    public const uint ExAwardFlagEndSid = 11;
    public const uint ExTrackingMissionSid = 12;
    public const uint ExEntrustMissionTimeSid = 13;
    public const uint ExEntrustMissionStartSid = 14;
    public const uint ExEntrustMissionEndSid = 23;
    public const uint ExMaxDailyExpSid = 24;
    public const uint GainClaimBaseSid = 30;
    public const uint PeriodId = 1;

    public const uint ExploreMissionGid = 98;
    public const uint HandbookGid = 108;
    public const uint HandbookFlagStartSid = 1;
    public const uint HandbookFlagEndSid = 10;

    public static uint FightDataSidFor(uint levelId) => levelId switch
    {
        12u => 3u,
        _ => 2u
    };

    public static string BuildInitialFightDataJson(uint levelId)
    {
        var packed = (PeriodId << 16) | (levelId & 0xFFFFu);
        return $"[{packed},[],[],[],{{}},{{}},[],0,0,0,0]";
    }

    public static void EnsureFightDataSeed(PlayerInstance player, uint levelId, uint fightDataSid, NtfSyncPlayer sync)
    {
        var existing = player.Attributes.GetStringValue(Gid, fightDataSid);
        if (!string.IsNullOrWhiteSpace(existing))
        {
            try
            {
                if (JsonNode.Parse(existing) is JsonArray arr && arr.Count >= 1)
                {
                    var packed = TryReadUInt(arr[0]);
                    if ((packed >> 16) == PeriodId && (packed & 0xFFFFu) == levelId)
                        return;
                }
            }
            catch
            {
                // Corrupt/legacy value -> re-seed below.
            }
        }

        var attr = player.Attributes.SetString(Gid, fightDataSid, BuildInitialFightDataJson(levelId));
        player.Attributes.SyncTo(sync, attr);
    }

    public static JsonArray LoadOrInitFightDataArray(PlayerInstance player, uint levelId, uint fightDataSid)
    {
        var existing = player.Attributes.GetStringValue(Gid, fightDataSid);
        if (!string.IsNullOrWhiteSpace(existing))
        {
            try
            {
                if (JsonNode.Parse(existing) is JsonArray arr && arr.Count >= 11)
                    return arr;
            }
            catch
            {
            }
        }

        return (JsonArray)JsonNode.Parse(BuildInitialFightDataJson(levelId))!;
    }

    public static uint ReadLevelId(string? param, PlayerInstance? player = null)
    {
        if (!string.IsNullOrWhiteSpace(param))
        {
            try
            {
                if (JsonNode.Parse(param) is JsonObject obj)
                    return ReadLevelId(obj, player);
            }
            catch
            {
            }
        }

        return ResolveFallbackLevelId(player);
    }

    public static uint ReadLevelId(JsonObject? obj, PlayerInstance? player = null)
    {
        if (obj != null)
        {
            var lv = TryReadUInt(obj["nLevelID"]);
            if (lv > 0)
                return lv;
        }

        return ResolveFallbackLevelId(player);
    }

    private static uint ResolveFallbackLevelId(PlayerInstance? player)
    {
        if (player != null)
        {
            var cur = player.Attributes.GetValue(Gid, CurLevelSid) & 0xFFFFu;
            if (cur > 0)
                return cur;
        }

        return DlcRuntimeOverrides.EffectiveDlcId == 3u ? 35u : 11u;
    }

    public static uint ResolveActId(PlayerInstance player, uint levelId = 0)
    {
        if (levelId == 35u)
            return 2u;
        if (levelId is 11u or 12u)
            return 1u;
        if (DlcRuntimeOverrides.EffectiveDlcId == 3u)
            return 2u;
        if (DlcRuntimeOverrides.EffectiveDlcId == 2u)
            return 1u;

        var actId = player.Attributes.GetValue(Gid, ActIdSid);
        return actId > 0 ? actId : 1u;
    }

    // Shared by direct DarkZone_SaveFightData CallGS AND Reconnect.Send_SettleInfo -> Chapter_DealLevelSettlement.
    public static async ValueTask<(JsonNode Payload, NtfSyncPlayer Sync)> SaveFightDataAsync(
        PlayerInstance player,
        JsonNode? tbParam)
    {
        var sync = new NtfSyncPlayer();
        if (tbParam is not JsonObject obj || obj["tbData"] == null)
            return (new JsonObject(), sync);

        try
        {
            var levelId = ReadLevelId(obj, player);
            var fightDataSid = FightDataSidFor(levelId);

            // Diff newly triggered points / completed tasks against previously stored state so
            // world item drops (e.g. KeyItem [5,24,2,1] from interaction 105, DLC3 slate/items)
            // are actually granted into the player's inventory.
            var oldArr = LoadOrInitFightDataArray(player, levelId, fightDataSid);
            var newDataNode = obj["tbData"]!;
            if (newDataNode is JsonArray newArr && newArr.Count >= 4)
            {
                var oldPoints = DecodeBitmaskIds(oldArr[2]);
                var newPoints = DecodeBitmaskIds(newArr[2]);
                var oldTasks = DecodeIntSet(oldArr[3] as JsonArray);
                var newTasks = DecodeIntSet(newArr[3] as JsonArray);

                var drops = new List<IReadOnlyList<uint>>();
                var cfg = DarkZoneConfigCache.Instance;

                foreach (var pointId in newPoints)
                {
                    if (!oldPoints.Contains(pointId))
                    {
                        foreach (var row in cfg.GetPointDrops(levelId, pointId))
                            drops.Add(row);
                    }
                }

                foreach (var taskId in newTasks)
                {
                    if (!oldTasks.Contains(taskId))
                    {
                        foreach (var row in cfg.GetTaskDrops(levelId, taskId))
                            drops.Add(row);
                    }
                }

                if (drops.Count > 0)
                {
                    await player.RewardManager.GrantConfiguredRewardsAsync(drops, sync);
                    DatabaseHelper.SaveDatabaseType(player.InventoryManager.InventoryData);
                }

                await SyncExploreMissionProgressAsync(player, levelId, newPoints, newTasks, sync);
            }

            var attr = player.Attributes.SetString(Gid, fightDataSid, newDataNode.ToJsonString());
            player.Attributes.SyncTo(sync, attr);
            DatabaseHelper.SaveDatabaseType(player.Data);
        }
        catch (Exception ex)
        {
            Logger.GetByClassName().Warn($"Failed to save DarkZone fight data: {ex.Message}");
        }

        return (new JsonObject(), sync);
    }

    public static async ValueTask SyncExploreMissionProgressAsync(
        PlayerInstance player,
        uint levelId,
        HashSet<uint> activePoints,
        HashSet<uint> activeTasks,
        NtfSyncPlayer sync)
    {
        var actId = ResolveActId(player, levelId);
        var cfg = DarkZoneConfigCache.Instance;
        var grantedMissingDrops = false;
        var updatedMission = false;

        foreach (var m in cfg.Missions.Values)
        {
            if (m.ActId != actId)
                continue;

            var cur = player.Attributes.GetValue(ExploreMissionGid, m.Id);
            var receivedBit = cur & 1u;
            if (receivedBit != 0)
                continue;

            var curProg = cur >> 1;
            if (curProg >= m.CheckValue)
                continue;

            uint newProg = curProg;
            if (m.Type == 9 && m.Params.Count >= 4)
            {
                var templateId = GameResourceTemplateId.FromGdpl(m.Params[0], m.Params[1], m.Params[2], m.Params[3]);
                var ownedCount = (uint)player.InventoryManager.InventoryData.Items.Values
                    .Where(x => x.TemplateId == templateId)
                    .Sum(x => (long)x.ItemCount);

                // Legacy accounts that already interacted with a slate (Owactor) before points_extra.json
                // was loaded have the point bit set in fightData but never received the slate item.
                if (ownedCount < m.CheckValue && m.Owactor > 0 && activePoints.Contains(m.Owactor))
                {
                    var extraDrops = cfg.GetPointDrops(levelId, m.Owactor).ToList();
                    if (extraDrops.Count > 0)
                    {
                        await player.RewardManager.GrantConfiguredRewardsAsync(extraDrops, sync);
                        grantedMissingDrops = true;
                        ownedCount = (uint)player.InventoryManager.InventoryData.Items.Values
                            .Where(x => x.TemplateId == templateId)
                            .Sum(x => (long)x.ItemCount);
                    }
                    else
                    {
                        ownedCount = m.CheckValue;
                    }
                }

                if (ownedCount > newProg)
                    newProg = Math.Min(ownedCount, m.CheckValue);
            }
            else if (m.Type == 5 && m.Params.Count > 0)
            {
                if (m.Params.Any(p => activePoints.Contains(p) || activeTasks.Contains(p)))
                    newProg = m.CheckValue;
            }

            if (newProg > curProg)
            {
                var packed = receivedBit | (newProg << 1);
                var attr = player.Attributes.Set(ExploreMissionGid, m.Id, packed);
                player.Attributes.SyncTo(sync, attr);
                updatedMission = true;
            }
        }

        if (grantedMissingDrops)
            DatabaseHelper.SaveDatabaseType(player.InventoryManager.InventoryData);
        if (updatedMission)
            DatabaseHelper.SaveDatabaseType(player.Data);
    }

    public static HashSet<uint> DecodeBitmaskIds(JsonNode? bitNode)
    {
        var result = new HashSet<uint>();
        if (bitNode is JsonArray bitArray)
        {
            for (var i = 0; i < bitArray.Count; i++)
            {
                var mask = TryReadUInt(bitArray[i]);
                if (mask == 0)
                    continue;

                for (var bit = 0; bit < 32; bit++)
                {
                    if (((mask >> bit) & 1u) != 0)
                        result.Add((uint)(i * 32 + bit + 1));
                }
            }
        }
        else if (bitNode is JsonObject bitObj)
        {
            foreach (var kv in bitObj)
            {
                if (!int.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var luaIdx) || luaIdx <= 0)
                    continue;
                var mask = TryReadUInt(kv.Value);
                if (mask == 0)
                    continue;

                var zeroIdx = luaIdx - 1;
                for (var bit = 0; bit < 32; bit++)
                {
                    if (((mask >> bit) & 1u) != 0)
                        result.Add((uint)(zeroIdx * 32 + bit + 1));
                }
            }
        }

        return result;
    }

    public static HashSet<uint> DecodeIntSet(JsonArray? arr)
    {
        var result = new HashSet<uint>();
        if (arr == null)
            return result;

        foreach (var item in arr)
        {
            var id = TryReadUInt(item);
            if (id > 0)
                result.Add(id);
        }

        return result;
    }

    public static void AddExploreExp(PlayerInstance player, uint actId, uint addExp, NtfSyncPlayer sync)
    {
        if (addExp == 0)
            return;

        var curLevel = Math.Max(1u, player.Attributes.GetValue(Gid, ExCurLevelSid));
        var curExp = player.Attributes.GetValue(Gid, ExCurExpSid) + addExp;
        var levels = DarkZoneConfigCache.Instance.GetLevelListForAct(actId);
        var maxLevel = levels.Count > 0 ? levels.Keys.Max() : curLevel;

        while (curLevel < maxLevel &&
               levels.TryGetValue(curLevel, out var lvRow) &&
               lvRow.NeedExp > 0 &&
               curExp >= lvRow.NeedExp)
        {
            curExp -= lvRow.NeedExp;
            curLevel++;
        }

        var lvAttr = player.Attributes.Set(Gid, ExCurLevelSid, curLevel);
        player.Attributes.SyncTo(sync, lvAttr);
        var expAttr = player.Attributes.Set(Gid, ExCurExpSid, curExp);
        player.Attributes.SyncTo(sync, expAttr);
    }

    public static uint TryReadUInt(JsonNode? node)
    {
        if (node == null)
            return 0;
        if (node is JsonValue val)
        {
            if (val.TryGetValue<uint>(out var u)) return u;
            if (val.TryGetValue<int>(out var i) && i > 0) return (uint)i;
            if (val.TryGetValue<long>(out var l) && l > 0) return (uint)Math.Min(l, uint.MaxValue);
            if (val.TryGetValue<double>(out var d) && d > 0) return (uint)Math.Min(Math.Floor(d), uint.MaxValue);
            if (val.TryGetValue<string>(out var s) && uint.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                return parsed;
        }
        return uint.TryParse(node.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var fallback) ? fallback : 0;
    }

    public static double TryReadDouble(JsonNode? node)
    {
        if (node == null)
            return 0;
        if (node is JsonValue val)
        {
            if (val.TryGetValue<double>(out var d)) return d;
            if (val.TryGetValue<int>(out var i)) return i;
            if (val.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                return parsed;
        }
        return double.TryParse(node.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var fallback) ? fallback : 0;
    }

    public static bool TryReadBool(JsonNode? node)
    {
        if (node == null)
            return false;
        if (node is JsonValue val)
        {
            if (val.TryGetValue<bool>(out var b)) return b;
            if (val.TryGetValue<int>(out var i)) return i != 0;
            if (val.TryGetValue<string>(out var s)) return s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1";
        }
        return false;
    }
}

// Lazy, fault-tolerant loader for Resources/dlc/darkzone/**/*.json.
internal sealed class DarkZoneConfigCache
{
    private static readonly Lazy<DarkZoneConfigCache> LazyInstance = new(() => new DarkZoneConfigCache());
    public static DarkZoneConfigCache Instance => LazyInstance.Value;

    public sealed record LevelCommonRow(
        uint LevelId,
        string LevelName,
        uint[]? KeyItem,
        uint[]? PointItem,
        uint PointMax,
        double[] ExchangeRate,
        uint SimpleRate,
        uint MaxDailyExp);

    public sealed record GainRow(uint LevelId, uint Id, uint Point, List<uint[]> Rewards);
    public sealed record LevelListRow(uint ActId, uint Level, uint NeedExp, List<uint[]> AwardList);
    public sealed record HandbookRow(uint ActId, uint Index, List<uint[]> NeedItems, List<uint[]> AwardItems);
    public sealed record MissionRow(uint ActId, uint Id, uint Group, uint GroupType, uint Type, uint CheckValue, List<uint> Params, List<uint[]> Rewards, uint Owactor);
    public sealed record MissionPoolRow(uint ActId, uint Count, List<uint> MissionIds);

    public Dictionary<uint, LevelCommonRow> LevelCommon { get; } = new();
    public Dictionary<(uint LevelId, uint GainId), GainRow> Gains { get; } = new();
    public Dictionary<uint, Dictionary<uint, LevelListRow>> LevelLists { get; } = new();
    public Dictionary<(uint ActId, uint Index), HandbookRow> Handbooks { get; } = new();
    public Dictionary<uint, MissionRow> Missions { get; } = new();
    public Dictionary<uint, MissionPoolRow> MissionPools { get; } = new();
    private readonly Dictionary<uint, List<uint[]>> _interactionDrops = new();
    private readonly Dictionary<(uint LevelId, uint PointId), uint> _pointToInteraction = new();
    private readonly Dictionary<(uint LevelId, uint PointId), List<uint[]>> _pointExtraDrops = new();
    private readonly Dictionary<(uint LevelId, uint TaskId), List<uint[]>> _taskDrops = new();

    private DarkZoneConfigCache()
    {
        var baseDir = Path.Combine(ConfigManager.Config.Path.ResourcePath, "dlc", "darkzone");
        LoadLevelCommon(Path.Combine(baseDir, "activity", "level_common.json"));
        LoadGains(Path.Combine(baseDir, "activity", "gain.json"));
        LoadLevelLists(Path.Combine(baseDir, "activity", "level_list.json"));
        LoadHandbooks(Path.Combine(baseDir, "activity", "handbook.json"));
        LoadMissions(Path.Combine(baseDir, "activity", "mission.json"));
        LoadMissionPools(Path.Combine(baseDir, "activity", "mission_list.json"));
        LoadInteractionDrops(Path.Combine(baseDir, "interaction_define.json"));

        foreach (var lv in LevelCommon.Values)
        {
            if (string.IsNullOrWhiteSpace(lv.LevelName))
                continue;
            LoadPoints(lv.LevelId, Path.Combine(baseDir, lv.LevelName, "points.json"));
            LoadPointsExtra(lv.LevelId, Path.Combine(baseDir, lv.LevelName, "points_extra.json"));
            LoadTasks(lv.LevelId, Path.Combine(baseDir, lv.LevelName, "tasks.json"));
        }
    }

    public Dictionary<uint, LevelListRow> GetLevelListForAct(uint actId) =>
        LevelLists.TryGetValue(actId, out var dict) ? dict : new Dictionary<uint, LevelListRow>();

    public IEnumerable<uint[]> GetPointDrops(uint levelId, uint pointId)
    {
        if (_pointToInteraction.TryGetValue((levelId, pointId), out var interId) &&
            _interactionDrops.TryGetValue(interId, out var interItems))
        {
            foreach (var row in interItems)
                yield return row;
        }

        if (_pointExtraDrops.TryGetValue((levelId, pointId), out var extraItems))
        {
            foreach (var row in extraItems)
                yield return row;
        }
    }

    public IEnumerable<uint[]> GetTaskDrops(uint levelId, uint taskId) =>
        _taskDrops.TryGetValue((levelId, taskId), out var list) ? list : Enumerable.Empty<uint[]>();

    private static JsonArray? TryLoadArray(string path)
    {
        if (!File.Exists(path))
            return null;
        try
        {
            return JsonNode.Parse(File.ReadAllText(path)) as JsonArray;
        }
        catch (Exception ex)
        {
            Logger.GetByClassName().Warn($"DarkZone config parse failed for {path}: {ex.Message}");
            return null;
        }
    }

    private static uint[]? ReadGdpl4(JsonNode? node)
    {
        if (node is not JsonArray arr || arr.Count < 4)
            return null;
        var g = DarkZone_Handlers.TryReadUInt(arr[0]);
        var d = DarkZone_Handlers.TryReadUInt(arr[1]);
        var p = DarkZone_Handlers.TryReadUInt(arr[2]);
        var l = DarkZone_Handlers.TryReadUInt(arr[3]);
        return g > 0 ? new[] { g, d, p, l } : null;
    }

    private static List<uint[]> ReadRewardRows(JsonNode? node)
    {
        var rows = new List<uint[]>();
        if (node is not JsonArray arr)
            return rows;

        foreach (var entry in arr)
        {
            if (entry is not JsonArray r || r.Count < 4)
                continue;
            var g = DarkZone_Handlers.TryReadUInt(r[0]);
            var d = DarkZone_Handlers.TryReadUInt(r[1]);
            var p = DarkZone_Handlers.TryReadUInt(r[2]);
            var l = DarkZone_Handlers.TryReadUInt(r[3]);
            var count = r.Count >= 5 ? DarkZone_Handlers.TryReadUInt(r[4]) : 1u;
            if (g > 0 && count > 0)
                rows.Add(new[] { g, d, p, l, count });
        }

        return rows;
    }

    private void LoadLevelCommon(string path)
    {
        var arr = TryLoadArray(path);
        if (arr == null) return;

        foreach (var node in arr)
        {
            if (node is not JsonObject obj) continue;
            var levelId = DarkZone_Handlers.TryReadUInt(obj["LevelID"]);
            if (levelId == 0) continue;

            var rates = new List<double>();
            if (obj["ExchangeRate"] is JsonArray rateArr)
            {
                foreach (var r in rateArr)
                    rates.Add(DarkZone_Handlers.TryReadDouble(r));
            }

            LevelCommon[levelId] = new LevelCommonRow(
                levelId,
                obj["LevelName"]?.ToString() ?? string.Empty,
                ReadGdpl4(obj["KeyItem"]),
                ReadGdpl4(obj["PointItem"]),
                DarkZone_Handlers.TryReadUInt(obj["PointMax"]),
                rates.ToArray(),
                DarkZone_Handlers.TryReadUInt(obj["SimpleRate"]),
                DarkZone_Handlers.TryReadUInt(obj["MaxDailyExp"]));
        }
    }

    private void LoadGains(string path)
    {
        var arr = TryLoadArray(path);
        if (arr == null) return;

        foreach (var node in arr)
        {
            if (node is not JsonObject obj) continue;
            var levelId = DarkZone_Handlers.TryReadUInt(obj["LevelID"]);
            var id = DarkZone_Handlers.TryReadUInt(obj["ID"]);
            if (levelId == 0 || id == 0) continue;

            Gains[(levelId, id)] = new GainRow(
                levelId,
                id,
                DarkZone_Handlers.TryReadUInt(obj["Point"]),
                ReadRewardRows(obj["Reward"]));
        }
    }

    private void LoadLevelLists(string path)
    {
        var arr = TryLoadArray(path);
        if (arr == null) return;

        foreach (var node in arr)
        {
            if (node is not JsonObject obj) continue;
            var actId = DarkZone_Handlers.TryReadUInt(obj["ID"]);
            var level = DarkZone_Handlers.TryReadUInt(obj["Level"]);
            if (actId == 0 || level == 0) continue;

            if (!LevelLists.TryGetValue(actId, out var dict))
            {
                dict = new Dictionary<uint, LevelListRow>();
                LevelLists[actId] = dict;
            }

            dict[level] = new LevelListRow(
                actId,
                level,
                DarkZone_Handlers.TryReadUInt(obj["NeedExp"]),
                ReadRewardRows(obj["AwardList"]));
        }
    }

    private void LoadHandbooks(string path)
    {
        var arr = TryLoadArray(path);
        if (arr == null) return;

        foreach (var node in arr)
        {
            if (node is not JsonObject obj) continue;
            var actId = DarkZone_Handlers.TryReadUInt(obj["ID"]);
            var index = DarkZone_Handlers.TryReadUInt(obj["Index"]);
            if (actId == 0 || index == 0) continue;

            Handbooks[(actId, index)] = new HandbookRow(
                actId,
                index,
                ReadRewardRows(obj["NeedItems"]),
                ReadRewardRows(obj["AwardItems"]));
        }
    }

    private void LoadMissions(string path)
    {
        var arr = TryLoadArray(path);
        if (arr == null) return;

        foreach (var node in arr)
        {
            if (node is not JsonObject obj) continue;
            var id = DarkZone_Handlers.TryReadUInt(obj["ID"]);
            var actId = DarkZone_Handlers.TryReadUInt(obj["ActId"]);
            if (id == 0 || actId == 0) continue;

            var paramList = new List<uint>();
            if (obj["Param"] is JsonArray pArr)
            {
                foreach (var p in pArr)
                {
                    var pv = DarkZone_Handlers.TryReadUInt(p);
                    if (pv > 0) paramList.Add(pv);
                }
            }

            Missions[id] = new MissionRow(
                actId,
                id,
                DarkZone_Handlers.TryReadUInt(obj["Group"]),
                DarkZone_Handlers.TryReadUInt(obj["GroupType"]),
                DarkZone_Handlers.TryReadUInt(obj["Type"]),
                Math.Max(1u, DarkZone_Handlers.TryReadUInt(obj["CheckValue"])),
                paramList,
                ReadRewardRows(obj["Rewards"]),
                DarkZone_Handlers.TryReadUInt(obj["Owactor"]));
        }
    }

    private void LoadMissionPools(string path)
    {
        var arr = TryLoadArray(path);
        if (arr == null) return;

        foreach (var node in arr)
        {
            if (node is not JsonObject obj) continue;
            var actId = DarkZone_Handlers.TryReadUInt(obj["ActId"]);
            if (actId == 0) continue;

            var count = Math.Max(1u, DarkZone_Handlers.TryReadUInt(obj["Count"]));
            if (!MissionPools.TryGetValue(actId, out var pool))
            {
                pool = new MissionPoolRow(actId, count, new List<uint>());
                MissionPools[actId] = pool;
            }

            if (obj["List"] is JsonArray listArr)
            {
                foreach (var item in listArr)
                {
                    var mid = DarkZone_Handlers.TryReadUInt(item);
                    if (mid > 0 && !pool.MissionIds.Contains(mid))
                        pool.MissionIds.Add(mid);
                }
            }
        }
    }

    private void LoadInteractionDrops(string path)
    {
        var arr = TryLoadArray(path);
        if (arr == null) return;

        foreach (var node in arr)
        {
            if (node is not JsonObject obj) continue;
            var id = DarkZone_Handlers.TryReadUInt(obj["Id"]);
            if (id == 0) continue;

            var items = ReadRewardRows(obj["Item"]);
            if (items.Count > 0)
                _interactionDrops[id] = items;
        }
    }

    private void LoadPoints(uint levelId, string path)
    {
        var arr = TryLoadArray(path);
        if (arr == null) return;

        foreach (var node in arr)
        {
            if (node is not JsonObject obj) continue;
            var pointId = DarkZone_Handlers.TryReadUInt(obj["Id"]);
            var interIdx = DarkZone_Handlers.TryReadUInt(obj["Index"]);
            if (pointId == 0) continue;

            if (interIdx > 0)
                _pointToInteraction[(levelId, pointId)] = interIdx;

            var drops = ReadRewardRows(obj["Drop"]);
            if (drops.Count > 0)
                AppendPointExtraDrops(levelId, pointId, drops);
        }
    }

    private void LoadPointsExtra(uint levelId, string path)
    {
        var arr = TryLoadArray(path);
        if (arr == null) return;

        foreach (var node in arr)
        {
            if (node is not JsonObject obj) continue;
            var pointId = DarkZone_Handlers.TryReadUInt(obj["Id"]);
            if (pointId == 0) continue;

            var drops = ReadRewardRows(obj["Drop"]);
            if (drops.Count > 0)
                AppendPointExtraDrops(levelId, pointId, drops);
        }
    }

    private void AppendPointExtraDrops(uint levelId, uint pointId, List<uint[]> drops)
    {
        if (!_pointExtraDrops.TryGetValue((levelId, pointId), out var existing))
        {
            _pointExtraDrops[(levelId, pointId)] = new List<uint[]>(drops);
            return;
        }

        existing.AddRange(drops);
    }

    private void LoadTasks(uint levelId, string path)
    {
        var arr = TryLoadArray(path);
        if (arr == null) return;

        foreach (var node in arr)
        {
            if (node is not JsonObject obj) continue;
            var taskId = DarkZone_Handlers.TryReadUInt(obj["Id"]);
            if (taskId == 0) continue;

            var items = ReadRewardRows(obj["tbItem"]);
            if (items.Count > 0)
                _taskDrops[(levelId, taskId)] = items;
        }
    }
}

// Client: DarkZone.Req_EnterLevel (Challenge/DarkZone/DarkZone.lua:1992-2015)
// Request:  { nLevelID, tbLog }
// Response: { nSeed }
[CallGSApi("DarkZone_EnterLevel")]
public class DarkZone_EnterLevel : CallGSHandler
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player;
        var levelId = DarkZone_Handlers.ReadLevelId(param, player);
        var seed = (uint)Random.Shared.NextInt64(1, uint.MaxValue);
        var sync = new NtfSyncPlayer();

        if (player != null)
        {
            var actId = DarkZone_Handlers.ResolveActId(player, levelId);
            if (player.Attributes.GetValue(DarkZone_Handlers.Gid, DarkZone_Handlers.ActIdSid) != actId)
            {
                var actAttr = player.Attributes.Set(DarkZone_Handlers.Gid, DarkZone_Handlers.ActIdSid, actId);
                player.Attributes.SyncTo(sync, actAttr);
            }

            var packed = (DarkZone_Handlers.PeriodId << 16) | (levelId & 0xFFFFu);
            var curLvAttr = player.Attributes.Set(DarkZone_Handlers.Gid, DarkZone_Handlers.CurLevelSid, packed);
            player.Attributes.SyncTo(sync, curLvAttr);

            var nextRound = player.Attributes.GetValue(DarkZone_Handlers.Gid, DarkZone_Handlers.RoundSid) + 1u;
            var roundAttr = player.Attributes.Set(DarkZone_Handlers.Gid, DarkZone_Handlers.RoundSid, nextRound);
            player.Attributes.SyncTo(sync, roundAttr);

            var fightDataSid = DarkZone_Handlers.FightDataSidFor(levelId);
            DarkZone_Handlers.EnsureFightDataSeed(player, levelId, fightDataSid, sync);
            var fightData = DarkZone_Handlers.LoadOrInitFightDataArray(player, levelId, fightDataSid);
            if (fightData.Count >= 4)
            {
                var activePoints = DarkZone_Handlers.DecodeBitmaskIds(fightData[2]);
                var activeTasks = DarkZone_Handlers.DecodeIntSet(fightData[3] as JsonArray);
                await DarkZone_Handlers.SyncExploreMissionProgressAsync(player, levelId, activePoints, activeTasks, sync);
            }
        }

        Logger.GetByClassName().Info(
            $"Entering DarkZone level {levelId} with seed {seed} for uid={player?.Uid}.");

        var response = new JsonObject { ["nSeed"] = seed };
        return CallGSResult.Ok(response.ToJsonString(), sync);
    }
}

// Client: DarkZone.SaveFightData (DarkZone.lua:2057-2085)
// Request:  { nLevelID, tbData, nSaveType, bRS }
// Response: {}
[CallGSApi("DarkZone_SaveFightData")]
public class DarkZone_SaveFightData : CallGSHandler
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player;
        if (player == null || string.IsNullOrWhiteSpace(param))
            return CallGSResult.Ok("{}");

        JsonNode? parsed = null;
        try { parsed = JsonNode.Parse(param); } catch { }

        var (payload, sync) = await DarkZone_Handlers.SaveFightDataAsync(player, parsed);
        return CallGSResult.Ok(payload.ToJsonString(), sync);
    }
}

// Client: DarkZone.Req_LeaveLevel (DarkZone.lua:2018-2031)
// Note: client does NOT register s2c callback for DarkZone_LeaveLevel, so NoResponse avoids S2C.lua:32 error.
[CallGSApi("DarkZone_LeaveLevel")]
public class DarkZone_LeaveLevel : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        Logger.GetByClassName().Info($"DarkZone leave level for uid={context.Connection.Player?.Uid}.");
        return Task.FromResult(CallGSResult.NoResponse());
    }
}

// Client: DarkZone.Req_LeaveLevel -> ExtendFightDynamicLog (DarkZone.lua:2030)
// Note: client does NOT register s2c callback for ExtendFightDynamicLog.
[CallGSApi("ExtendFightDynamicLog")]
public class ExtendFightDynamicLog : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        return Task.FromResult(CallGSResult.NoResponse());
    }
}

// Client: DarkZone.EndExplore (DarkZone.lua:2034-2054)
// Request:  { nLevelID }
// Response: { nLevelID }
[CallGSApi("DarkZone_EndExplore")]
public class DarkZone_EndExplore : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player;
        var levelId = DarkZone_Handlers.ReadLevelId(param, player);
        var sync = new NtfSyncPlayer();

        if (player != null)
        {
            var curLvAttr = player.Attributes.Set(DarkZone_Handlers.Gid, DarkZone_Handlers.CurLevelSid, 0u);
            player.Attributes.SyncTo(sync, curLvAttr);

            var fightDataSid = DarkZone_Handlers.FightDataSidFor(levelId);
            var resetAttr = player.Attributes.SetString(
                DarkZone_Handlers.Gid,
                fightDataSid,
                DarkZone_Handlers.BuildInitialFightDataJson(levelId));
            player.Attributes.SyncTo(sync, resetAttr);
        }

        var response = new JsonObject { ["nLevelID"] = levelId };
        return Task.FromResult(CallGSResult.Ok(response.ToJsonString(), sync));
    }
}

// Client: DarkZone.Exchange (DarkZone.lua:2118-2139)
// Request:  { nLevelID }
// Response: { tbReward: [[g, d, p, l, n], ...] }
[CallGSApi("DarkZone_ExchangeData")]
public class DarkZone_ExchangeData : CallGSHandler
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player;
        var sync = new NtfSyncPlayer();
        var rewards = new JsonArray();

        if (player != null)
        {
            var levelId = DarkZone_Handlers.ReadLevelId(param, player);
            var fightDataSid = DarkZone_Handlers.FightDataSidFor(levelId);
            var arr = DarkZone_Handlers.LoadOrInitFightDataArray(player, levelId, fightDataSid);

            var totalPoint = DarkZone_Handlers.TryReadUInt(arr[7]);
            var curTotalPoint = DarkZone_Handlers.TryReadUInt(arr[8]);
            var dataSimple = DarkZone_Handlers.TryReadUInt(arr[9]);

            var cfg = DarkZoneConfigCache.Instance;
            if (dataSimple > 0 && cfg.LevelCommon.TryGetValue(levelId, out var lvCfg))
            {
                var rate1 = lvCfg.ExchangeRate.Length > 0 ? lvCfg.ExchangeRate[0] : 0.025;
                var rate2 = lvCfg.ExchangeRate.Length > 1 ? lvCfg.ExchangeRate[1] : 0.0;
                uint rawPoints;
                if (lvCfg.SimpleRate > 0 && rate2 > 0)
                {
                    var s1 = dataSimple % lvCfg.SimpleRate;
                    var s2 = dataSimple / lvCfg.SimpleRate;
                    rawPoints = (uint)Math.Floor(s1 * rate1 + s2 * rate2);
                }
                else
                {
                    rawPoints = (uint)Math.Floor(dataSimple * rate1);
                }

                var remainingCap = lvCfg.PointMax > 0
                    ? (curTotalPoint < lvCfg.PointMax ? lvCfg.PointMax - curTotalPoint : 0u)
                    : rawPoints;
                var addPoints = Math.Min(rawPoints, remainingCap);

                if (addPoints > 0)
                {
                    arr[7] = totalPoint + addPoints;
                    arr[8] = curTotalPoint + addPoints;
                    arr[9] = 0u;

                    var attr = player.Attributes.SetString(DarkZone_Handlers.Gid, fightDataSid, arr.ToJsonString());
                    player.Attributes.SyncTo(sync, attr);

                    if (lvCfg.PointItem != null)
                    {
                        var grantRows = new List<IReadOnlyList<uint>>
                        {
                            new[] { lvCfg.PointItem[0], lvCfg.PointItem[1], lvCfg.PointItem[2], lvCfg.PointItem[3], addPoints }
                        };
                        rewards = await player.RewardManager.GrantConfiguredRewardsAsync(grantRows, sync);
                        DatabaseHelper.SaveDatabaseType(player.InventoryManager.InventoryData);
                    }
                }
            }
        }

        return CallGSResult.Ok(new JsonObject { ["tbReward"] = rewards }.ToJsonString(), sync);
    }
}

// Client: DarkZone.GetGainReward (DarkZone.lua:2142-2162)
// Request:  { dataId, nLevelID, nGainId }
// Response: { tbReward: [[g, d, p, l, n], ...] }
[CallGSApi("DarkZone_GetGainReward")]
public class DarkZone_GetGainReward : CallGSHandler
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player;
        var sync = new NtfSyncPlayer();
        var rewards = new JsonArray();

        if (player != null && !string.IsNullOrWhiteSpace(param))
        {
            try
            {
                if (JsonNode.Parse(param) is JsonObject obj)
                {
                    var levelId = DarkZone_Handlers.ReadLevelId(obj, player);
                    var gainId = DarkZone_Handlers.TryReadUInt(obj["nGainId"]);
                    var fightDataSid = DarkZone_Handlers.FightDataSidFor(levelId);

                    if (gainId > 0 && DarkZoneConfigCache.Instance.Gains.TryGetValue((levelId, gainId), out var gain))
                    {
                        var flagSid = DarkZone_Handlers.GainClaimBaseSid + fightDataSid;
                        var bit = (int)(gainId % 30);
                        var mask = player.Attributes.GetValue(DarkZone_Handlers.Gid, flagSid);
                        if (((mask >> bit) & 1u) == 0)
                        {
                            var attr = player.Attributes.Set(DarkZone_Handlers.Gid, flagSid, mask | (1u << bit));
                            player.Attributes.SyncTo(sync, attr);

                            if (gain.Rewards.Count > 0)
                            {
                                var rows = gain.Rewards.Select(r => (IReadOnlyList<uint>)r).ToList();
                                rewards = await player.RewardManager.GrantConfiguredRewardsAsync(rows, sync);
                                DatabaseHelper.SaveDatabaseType(player.InventoryManager.InventoryData);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.GetByClassName().Warn($"DarkZone_GetGainReward failed: {ex.Message}");
            }
        }

        return CallGSResult.Ok(new JsonObject { ["tbReward"] = rewards }.ToJsonString(), sync);
    }
}

// Client: DarkZone.ExchangeKey (DarkZone.lua:2165-2175)
// Request:  { nLevelID, nNum }
// Response: { nNum }
[CallGSApi("DarkZone_ExchangeKey")]
public class DarkZone_ExchangeKey : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player;
        var sync = new NtfSyncPlayer();
        uint num = 0;

        if (player != null && !string.IsNullOrWhiteSpace(param))
        {
            try
            {
                if (JsonNode.Parse(param) is JsonObject obj)
                {
                    var levelId = DarkZone_Handlers.ReadLevelId(obj, player);
                    num = DarkZone_Handlers.TryReadUInt(obj["nNum"]);

                    if (num > 0 &&
                        DarkZoneConfigCache.Instance.LevelCommon.TryGetValue(levelId, out var lvCfg) &&
                        lvCfg.KeyItem != null)
                    {
                        var templateId = GameResourceTemplateId.FromGdpl(
                            lvCfg.KeyItem[0], lvCfg.KeyItem[1], lvCfg.KeyItem[2], lvCfg.KeyItem[3]);
                        var inventory = player.InventoryManager.InventoryData;
                        var item = inventory.Items.Values.FirstOrDefault(x => x.TemplateId == templateId);
                        if (item != null && item.ItemCount > 0)
                        {
                            var consume = Math.Min(num, item.ItemCount);
                            item.ItemCount -= consume;
                            if (item.ItemCount == 0)
                            {
                                inventory.Items.Remove(item.UniqueId);
                                var proto = item.ToProto();
                                proto.Count = 0;
                                sync.Items.Add(proto);
                            }
                            else
                            {
                                sync.Items.Add(item.ToProto());
                            }
                            DatabaseHelper.SaveDatabaseType(inventory);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.GetByClassName().Warn($"DarkZone_ExchangeKey failed: {ex.Message}");
            }
        }

        return Task.FromResult(CallGSResult.Ok(new JsonObject { ["nNum"] = num }.ToJsonString(), sync));
    }
}

// Client: DarkZone.DoGetAward (DarkZone.lua:2442-2466) + umg_exploremain.lua:259-272
// Note: umg_exploremain.lua:261-262 iterates nested arrays: for i,v in ipairs(tbAwardList) do for j,info in ipairs(v)
// Request:  { tbIdList: [level, ...] }
// Response: { tbAwardList: [ [[g, d, p, l, n], ...], ... ] }
[CallGSApi("DarkZone_GetLevelAward")]
public class DarkZone_GetLevelAward : CallGSHandler
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player;
        var sync = new NtfSyncPlayer();
        var nestedAwards = new JsonArray();

        if (player != null && !string.IsNullOrWhiteSpace(param))
        {
            try
            {
                if (JsonNode.Parse(param) is JsonObject obj && obj["tbIdList"] is JsonArray idList)
                {
                    var actId = DarkZone_Handlers.ResolveActId(player);
                    var levelMap = DarkZoneConfigCache.Instance.GetLevelListForAct(actId);
                    var anyGranted = false;

                    foreach (var entry in idList)
                    {
                        var level = DarkZone_Handlers.TryReadUInt(entry);
                        if (level == 0 || !levelMap.TryGetValue(level, out var lvRow) || lvRow.AwardList.Count == 0)
                            continue;

                        var sid = DarkZone_Handlers.ExAwardFlagStartSid + (level / 30u);
                        if (sid > DarkZone_Handlers.ExAwardFlagEndSid)
                            continue;

                        var bit = (int)(level % 30u);
                        var mask = player.Attributes.GetValue(DarkZone_Handlers.Gid, sid);
                        if (((mask >> bit) & 1u) != 0)
                            continue;

                        var flagAttr = player.Attributes.Set(DarkZone_Handlers.Gid, sid, mask | (1u << bit));
                        player.Attributes.SyncTo(sync, flagAttr);

                        var rows = lvRow.AwardList.Select(r => (IReadOnlyList<uint>)r).ToList();
                        var granted = await player.RewardManager.GrantConfiguredRewardsAsync(rows, sync);
                        if (granted.Count > 0)
                        {
                            nestedAwards.Add(granted);
                            anyGranted = true;
                        }
                    }

                    if (anyGranted)
                        DatabaseHelper.SaveDatabaseType(player.InventoryManager.InventoryData);
                }
            }
            catch (Exception ex)
            {
                Logger.GetByClassName().Warn($"DarkZone_GetLevelAward failed: {ex.Message}");
            }
        }

        return CallGSResult.Ok(new JsonObject { ["tbAwardList"] = nestedAwards }.ToJsonString(), sync);
    }
}

// Client: DarkZone.Req_EnterMiniLevel (DarkZone.lua:2471-2481)
// Request:  { nLevelID }
// Response: { nSeed }
[CallGSApi("DarkZone_EnterMiniLevel")]
public class DarkZone_EnterMiniLevel : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var seed = (uint)Random.Shared.NextInt64(1, uint.MaxValue);
        Logger.GetByClassName().Info(
            $"Entering DarkZone mini-level for uid={context.Connection.Player?.Uid}, seed={seed}.");
        return Task.FromResult(CallGSResult.Ok(new JsonObject { ["nSeed"] = seed }.ToJsonString()));
    }
}

// Client: DarkZone.TrySpawnHunter (DarkZone.lua:2186-2215)
// Request:  { nLevelID, nGZ }
// Response: {}
[CallGSApi("DarkZone_TrySpawnHunter")]
public class DarkZone_TrySpawnHunter : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        return Task.FromResult(CallGSResult.Ok("{}"));
    }
}

// Client: ExploreMission:ReqTrackingMission (ExploreMission.lua:1117-1141)
// Request:  { nId, bClose }
// Response: {}
[CallGSApi("DarkZone_TrackingMission")]
public class DarkZone_TrackingMission : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player;
        var sync = new NtfSyncPlayer();

        if (player != null && !string.IsNullOrWhiteSpace(param))
        {
            try
            {
                if (JsonNode.Parse(param) is JsonObject obj)
                {
                    var id = DarkZone_Handlers.TryReadUInt(obj["nId"]);
                    var close = DarkZone_Handlers.TryReadBool(obj["bClose"]);
                    var attr = player.Attributes.Set(
                        DarkZone_Handlers.Gid,
                        DarkZone_Handlers.ExTrackingMissionSid,
                        close ? 0u : id);
                    player.Attributes.SyncTo(sync, attr);
                }
            }
            catch (Exception ex)
            {
                Logger.GetByClassName().Warn($"DarkZone_TrackingMission failed: {ex.Message}");
            }
        }

        return Task.FromResult(CallGSResult.Ok("{}", sync));
    }
}

// Client: ExploreMission:ReqRefreshMission (ExploreMission.lua:1098-1114)
// Request:  {}
// Response: {}
[CallGSApi("DarkZone_RefreshMission")]
public class DarkZone_RefreshMission : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player;
        var sync = new NtfSyncPlayer();

        if (player != null)
        {
            var now = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var timeAttr = player.Attributes.Set(DarkZone_Handlers.Gid, DarkZone_Handlers.ExEntrustMissionTimeSid, now);
            player.Attributes.SyncTo(sync, timeAttr);

            var actId = DarkZone_Handlers.ResolveActId(player);
            if (DarkZoneConfigCache.Instance.MissionPools.TryGetValue(actId, out var pool) && pool.MissionIds.Count > 0)
            {
                var hasAnyActive = false;
                for (var sid = DarkZone_Handlers.ExEntrustMissionStartSid; sid <= DarkZone_Handlers.ExEntrustMissionEndSid; sid++)
                {
                    var mid = player.Attributes.GetValue(DarkZone_Handlers.Gid, sid);
                    if (mid > 0)
                    {
                        var state = player.Attributes.GetValue(DarkZone_Handlers.ExploreMissionGid, mid);
                        if ((state & 1u) == 0)
                        {
                            hasAnyActive = true;
                            break;
                        }
                    }
                }

                if (!hasAnyActive)
                {
                    var picked = new List<uint>();
                    foreach (var mid in pool.MissionIds)
                    {
                        var state = player.Attributes.GetValue(DarkZone_Handlers.ExploreMissionGid, mid);
                        if ((state & 1u) == 0)
                        {
                            picked.Add(mid);
                            if (picked.Count >= pool.Count)
                                break;
                        }
                    }

                    for (var i = 0; i < picked.Count && DarkZone_Handlers.ExEntrustMissionStartSid + (uint)i <= DarkZone_Handlers.ExEntrustMissionEndSid; i++)
                    {
                        var slotAttr = player.Attributes.Set(
                            DarkZone_Handlers.Gid,
                            DarkZone_Handlers.ExEntrustMissionStartSid + (uint)i,
                            picked[i]);
                        player.Attributes.SyncTo(sync, slotAttr);
                    }
                }
            }
        }

        return Task.FromResult(CallGSResult.Ok("{}", sync));
    }
}

// Client: ExploreMission:ReqCompleteMission (ExploreMission.lua:1144-1162)
// Request:  { nId, nNpcId, nChallengeId, nMiniLevelId }
// Response: {}
[CallGSApi("DarkZone_CompleteMission")]
public class DarkZone_CompleteMission : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player;
        var sync = new NtfSyncPlayer();

        if (player != null && !string.IsNullOrWhiteSpace(param))
        {
            try
            {
                if (JsonNode.Parse(param) is JsonObject obj)
                {
                    var reqId = DarkZone_Handlers.TryReadUInt(obj["nId"]);
                    var npcId = DarkZone_Handlers.TryReadUInt(obj["nNpcId"]);
                    var challengeId = DarkZone_Handlers.TryReadUInt(obj["nChallengeId"]);
                    var miniLevelId = DarkZone_Handlers.TryReadUInt(obj["nMiniLevelId"]);
                    var actId = DarkZone_Handlers.ResolveActId(player);

                    var matched = new List<DarkZoneConfigCache.MissionRow>();
                    var missions = DarkZoneConfigCache.Instance.Missions;
                    if (reqId > 0 && missions.TryGetValue(reqId, out var direct))
                    {
                        matched.Add(direct);
                    }
                    else
                    {
                        var targetParam = npcId > 0 ? npcId : (challengeId > 0 ? challengeId : miniLevelId);
                        if (targetParam > 0)
                        {
                            foreach (var m in missions.Values)
                            {
                                if (m.ActId == actId && m.Params.Contains(targetParam))
                                    matched.Add(m);
                            }
                        }
                    }

                    foreach (var m in matched)
                    {
                        var cur = player.Attributes.GetValue(DarkZone_Handlers.ExploreMissionGid, m.Id);
                        var receivedBit = cur & 1u;
                        var curProg = cur >> 1;
                        var newProg = Math.Max(curProg, m.CheckValue);
                        var packed = receivedBit | (newProg << 1);
                        var attr = player.Attributes.Set(DarkZone_Handlers.ExploreMissionGid, m.Id, packed);
                        player.Attributes.SyncTo(sync, attr);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.GetByClassName().Warn($"DarkZone_CompleteMission failed: {ex.Message}");
            }
        }

        return Task.FromResult(CallGSResult.Ok("{}", sync));
    }
}

// Client: ExploreMission:ReqMissionAward (ExploreMission.lua:1165-1220)
// Request:  { nId }
// Response: { tbAwardList: [[g, d, p, l, n], ...] } (flat array)
[CallGSApi("DarkZone_GetMissionAward")]
public class DarkZone_GetMissionAward : CallGSHandler
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player;
        var sync = new NtfSyncPlayer();
        var awards = new JsonArray();

        if (player != null && !string.IsNullOrWhiteSpace(param))
        {
            try
            {
                if (JsonNode.Parse(param) is JsonObject obj)
                {
                    var missionId = DarkZone_Handlers.TryReadUInt(obj["nId"]);
                    if (missionId > 0 && DarkZoneConfigCache.Instance.Missions.TryGetValue(missionId, out var m))
                    {
                        var cur = player.Attributes.GetValue(DarkZone_Handlers.ExploreMissionGid, missionId);
                        if ((cur & 1u) == 0)
                        {
                            var prog = Math.Max(cur >> 1, m.CheckValue);
                            var attr = player.Attributes.Set(DarkZone_Handlers.ExploreMissionGid, missionId, 1u | (prog << 1));
                            player.Attributes.SyncTo(sync, attr);

                            uint addExp = 0;
                            var grantRows = new List<IReadOnlyList<uint>>();
                            foreach (var row in m.Rewards)
                            {
                                grantRows.Add(row);
                                // DarkZone.tbExpItem = {4, 1, 9, 2} (and {4, 1, 9, 1} for DLC3 explore exp)
                                if (row[0] == 4 && row[1] == 1 && row[2] == 9 && (row[3] == 1 || row[3] == 2))
                                    addExp += row[4];
                            }

                            if (addExp > 0)
                                DarkZone_Handlers.AddExploreExp(player, m.ActId, addExp, sync);

                            if (grantRows.Count > 0)
                            {
                                awards = await player.RewardManager.GrantConfiguredRewardsAsync(grantRows, sync);
                                DatabaseHelper.SaveDatabaseType(player.InventoryManager.InventoryData);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.GetByClassName().Warn($"DarkZone_GetMissionAward failed: {ex.Message}");
            }
        }

        return CallGSResult.Ok(new JsonObject { ["tbAwardList"] = awards }.ToJsonString(), sync);
    }
}

// Client: HandbookLogic:DoAward (Handbook.lua:195-210) + umg_explore_info.lua:339-347
// Note: umg_explore_info.lua:340 reads tbParam.tbRewards.
// Request:  { nIndex }
// Response: { tbRewards: [[g, d, p, l, n], ...] }
[CallGSApi("Handbook_GetAward")]
public class Handbook_GetAward : CallGSHandler
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player;
        var sync = new NtfSyncPlayer();
        var rewards = new JsonArray();

        if (player != null && !string.IsNullOrWhiteSpace(param))
        {
            try
            {
                if (JsonNode.Parse(param) is JsonObject obj)
                {
                    var index = DarkZone_Handlers.TryReadUInt(obj["nIndex"]);
                    var actId = DarkZone_Handlers.ResolveActId(player);
                    if (index > 0 && DarkZoneConfigCache.Instance.Handbooks.TryGetValue((actId, index), out var hb))
                    {
                        var sid = DarkZone_Handlers.HandbookFlagStartSid + (index / 30u);
                        if (sid <= DarkZone_Handlers.HandbookFlagEndSid)
                        {
                            var bit = (int)(index % 30u);
                            var mask = player.Attributes.GetValue(DarkZone_Handlers.HandbookGid, sid);
                            if (((mask >> bit) & 1u) == 0)
                            {
                                var flagAttr = player.Attributes.Set(DarkZone_Handlers.HandbookGid, sid, mask | (1u << bit));
                                player.Attributes.SyncTo(sync, flagAttr);

                                if (hb.AwardItems.Count > 0)
                                {
                                    var rows = hb.AwardItems.Select(r => (IReadOnlyList<uint>)r).ToList();
                                    rewards = await player.RewardManager.GrantConfiguredRewardsAsync(rows, sync);
                                    DatabaseHelper.SaveDatabaseType(player.InventoryManager.InventoryData);
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.GetByClassName().Warn($"Handbook_GetAward failed: {ex.Message}");
            }
        }

        return CallGSResult.Ok(new JsonObject { ["tbRewards"] = rewards }.ToJsonString(), sync);
    }
}
