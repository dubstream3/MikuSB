using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using MikuSB.Util;
using Newtonsoft.Json.Linq;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Fishing;

internal sealed record PendingFishingSession(
    uint NodeId,
    uint FishId,
    uint BaitId,
    uint BaitCost,
    DateTime StartedUtc);

internal static class FishingStateHelper
{
    public const uint Gid = AttrIds.Fishing.Gid;

    private static readonly ConcurrentDictionary<int, PendingFishingSession> PendingSessions = new();

    public static CallGSResult Error(string code, NtfSyncPlayer? sync = null)
    {
        var obj = new JsonObject
        {
            ["sError"] = code,
            ["sErr"] = code
        };
        return CallGSResult.Ok(obj.ToJsonString(), sync);
    }

    public static void SetPendingSession(int uid, PendingFishingSession session)
    {
        PendingSessions[uid] = session;
    }

    public static bool TryConsumePendingSession(int uid, out PendingFishingSession session)
    {
        return PendingSessions.TryRemove(uid, out session!);
    }

    public static uint NodeSid(uint nodeId, uint subType) =>
        AttrIds.Fishing.NodeBaseSid + nodeId * 10 + subType;

    public static uint FishSid(uint fishId, uint subType) =>
        AttrIds.Fishing.FishBaseSid + fishId * 10 + subType;

    public static uint GetNodeSuccessTimes(PlayerInstance player, uint nodeId) =>
        player.Attributes.GetValue(Gid, NodeSid(nodeId, AttrIds.Fishing.NodeSuccessTimesSid));

    public static uint GetFishAttr(PlayerInstance player, uint fishId, uint subType) =>
        player.Attributes.GetValue(Gid, FishSid(fishId, subType));

    public static void SetFishAttr(PlayerInstance player, uint fishId, uint subType, uint value, NtfSyncPlayer sync)
    {
        var attr = player.Attributes.GetOrCreate(Gid, FishSid(fishId, subType));
        if (attr.Val != value)
        {
            attr.Val = value;
            player.Attributes.SyncTo(sync, attr);
        }
    }

    /// <summary>
    /// Ensures attribute (gid 32, sid 3) holds the active fishing activity id so
    /// client FishingLogic.CheckActivityConfigOpen() succeeds on login, VirCapture entry,
    /// and FishBook / CollectAward queries.
    /// </summary>
    public static FishingActivityExcel? EnsureActiveActivity(PlayerInstance player, NtfSyncPlayer? sync = null)
    {
        var active = ResolveActiveActivity();
        var actId = active?.Id ?? 0u;
        if (actId == 0)
            return null;

        var attr = player.Attributes.GetOrCreate(Gid, AttrIds.Fishing.ActivitySid);
        if (attr.Val != actId)
        {
            attr.Val = actId;
            if (sync != null)
                player.Attributes.SyncTo(sync, attr);
        }

        return active;
    }

    public static FishingActivityExcel? ResolveActiveActivity()
    {
        if (GameData.FishingActivityData.Count == 0)
            return null;

        var now = ServerClock.Now;
        FishingActivityExcel? bestOpen = null;
        FishingActivityExcel? fallback = null;

        foreach (var act in GameData.FishingActivityData.Values)
        {
            if (fallback == null || act.Id > fallback.Id)
                fallback = act;

            var start = ParseConfigTime(act.StartTime);
            var end = ParseConfigTime(act.EndTime);
            var inWindow = (!start.HasValue || now >= start.Value) && (!end.HasValue || now <= end.Value);
            if (inWindow && (bestOpen == null || act.Id > bestOpen.Id))
                bestOpen = act;
        }

        return bestOpen ?? fallback;
    }

    /// <summary>Mirrors client FishingLogic.GetCurLevel() (Fishing.lua:530-545).</summary>
    public static (uint Level, uint RemainderExp, uint NextLevelExp) GetCurrentLevel(PlayerInstance player)
    {
        var exp = player.Attributes.GetValue(Gid, AttrIds.Fishing.FishingExpSid);
        uint curLevel = 1;
        uint nextLevelExp = 0;

        foreach (var cfg in GameData.FishingLevelData.Values.OrderBy(x => x.Level))
        {
            nextLevelExp = cfg.UpperExp;
            curLevel = cfg.Level;
            if (cfg.UpperExp > 0 && exp >= cfg.UpperExp)
            {
                exp -= cfg.UpperExp;
            }
            else
            {
                break;
            }
        }

        return (curLevel, exp, nextLevelExp);
    }

    public static uint GetMaxLevelExp()
    {
        uint total = 0;
        foreach (var cfg in GameData.FishingLevelData.Values)
            total += cfg.UpperExp;
        return total;
    }

    public static uint AddFishingExp(PlayerInstance player, FishingFishExcel fish, FishingActivityExcel? act, NtfSyncPlayer sync)
    {
        var baseExp = fish.Exp > 0
            ? fish.Exp
            : fish.Quality switch
            {
                >= 3 => 50u,
                2 => 35u,
                _ => 20u
            };

        var maxTotal = GetMaxLevelExp();
        var curTotal = player.Attributes.GetValue(Gid, AttrIds.Fishing.FishingExpSid);
        if (maxTotal > 0 && curTotal >= maxTotal)
            return 0;

        var grant = baseExp;
        if (maxTotal > 0)
            grant = Math.Min(grant, maxTotal - curTotal);

        if (act != null && act.LimitExp > 0)
        {
            var todayExp = player.Attributes.GetValue(Gid, AttrIds.Fishing.TodayExpSid);
            if (todayExp >= act.LimitExp)
                return 0;
            grant = Math.Min(grant, act.LimitExp - todayExp);
        }

        if (grant == 0)
            return 0;

        var expAttr = player.Attributes.GetOrCreate(Gid, AttrIds.Fishing.FishingExpSid);
        expAttr.Val += grant;
        player.Attributes.SyncTo(sync, expAttr);

        var todayAttr = player.Attributes.GetOrCreate(Gid, AttrIds.Fishing.TodayExpSid);
        todayAttr.Val += grant;
        player.Attributes.SyncTo(sync, todayAttr);

        return grant;
    }

    /// <summary>Mirrors client FishingLogic.GetUnlockNum() (Fishing.lua:385-396).</summary>
    public static uint GetUnlockNum(PlayerInstance player)
    {
        uint sum = 0;
        foreach (var fish in GameData.FishingFishData.Values)
        {
            if (fish.RikiMaxStar == 0)
                continue;

            var caught = GetFishAttr(player, fish.Id, AttrIds.Fishing.FishCaughtNumSid);
            sum += Math.Min(caught, fish.RikiMaxStar);
        }

        return sum;
    }

    /// <summary>Mirrors FishingLogic.GetLevelAwardFlag (Fishing.lua:344-355).</summary>
    public static bool HasLevelAwardClaimed(PlayerInstance player, uint level)
    {
        var sid = AttrIds.Fishing.LevelStartSid + level / 30;
        if (sid > AttrIds.Fishing.LevelEndSid)
            return false;

        var bit = 1u << (int)(level % 30);
        return (player.Attributes.GetValue(Gid, sid) & bit) != 0;
    }

    public static void MarkLevelAwardClaimed(PlayerInstance player, uint level, NtfSyncPlayer sync)
    {
        var sid = AttrIds.Fishing.LevelStartSid + level / 30;
        if (sid > AttrIds.Fishing.LevelEndSid)
            return;

        var bit = 1u << (int)(level % 30);
        var attr = player.Attributes.GetOrCreate(Gid, sid);
        if ((attr.Val & bit) == 0)
        {
            attr.Val |= bit;
            player.Attributes.SyncTo(sync, attr);
        }
    }

    /// <summary>Mirrors FishingLogic.GetRikiAwardFlag (Fishing.lua:358-369).</summary>
    public static bool HasRikiAwardClaimed(PlayerInstance player, uint awardId)
    {
        var sid = AttrIds.Fishing.RikiAwardStartSid + awardId / 30;
        if (sid > AttrIds.Fishing.RikiAwardEndSid)
            return false;

        var bit = 1u << (int)(awardId % 30);
        return (player.Attributes.GetValue(Gid, sid) & bit) != 0;
    }

    public static void MarkRikiAwardClaimed(PlayerInstance player, uint awardId, NtfSyncPlayer sync)
    {
        var sid = AttrIds.Fishing.RikiAwardStartSid + awardId / 30;
        if (sid > AttrIds.Fishing.RikiAwardEndSid)
            return;

        var bit = 1u << (int)(awardId % 30);
        var attr = player.Attributes.GetOrCreate(Gid, sid);
        if ((attr.Val & bit) == 0)
        {
            attr.Val |= bit;
            player.Attributes.SyncTo(sync, attr);
        }
    }

    public static FishingFishExcel? RollFishForNode(FishingNodeExcel node, uint selectBait)
    {
        var preferred = new List<(FishingFishExcel Fish, int Weight)>();
        var fallback = new List<(FishingFishExcel Fish, int Weight)>();

        foreach (var row in node.FishWeight)
        {
            if (row.Count < 2 || row[0] <= 0)
                continue;

            var fishId = (uint)row[0];
            var weight = Math.Max(1, row[1]);
            if (!GameData.FishingFishData.TryGetValue(fishId, out var fish))
                continue;

            fallback.Add((fish, weight));
            if (selectBait == 0 || fish.Baits.Count == 0 || fish.Baits.Any(b => b.BaitId == selectBait))
                preferred.Add((fish, weight));
        }

        var pool = preferred.Count > 0 ? preferred : fallback;
        if (pool.Count == 0)
            return null;

        var totalWeight = pool.Sum(x => x.Weight);
        var roll = Random.Shared.Next(totalWeight);
        var acc = 0;
        foreach (var entry in pool)
        {
            acc += entry.Weight;
            if (roll < acc)
                return entry.Fish;
        }

        return pool[^1].Fish;
    }

    public static (uint RawLength, uint RawWeight) RollLengthAndWeight(
        FishingFishExcel fish, uint fishingLevel, uint baitId)
    {
        var (lenScale, weightScale) = fish.ExactScale;
        var baitEntry = fish.Baits.FirstOrDefault(b => b.BaitId == baitId);
        var lenMul = baitEntry.BaitId != 0 ? baitEntry.LengthMultiplier : 1.0;
        var weightMul = baitEntry.BaitId != 0 ? baitEntry.WeightMultiplier : 1.0;

        var rawLen = RollTierValue(fish.LengthTiers, fishingLevel, lenMul, lenScale);
        var rawWeight = RollTierValue(fish.WeightTiers, fishingLevel, weightMul, weightScale);
        return (rawLen, rawWeight);
    }

    private static uint RollTierValue(List<List<int>> tiers, uint fishingLevel, double multiplier, uint scale)
    {
        if (tiers.Count == 0)
            return Math.Max(1u, scale);

        List<int>? chosen = null;
        foreach (var tier in tiers)
        {
            if (tier.Count < 3)
                continue;

            if (chosen == null || (tier[0] <= fishingLevel && tier[0] >= chosen[0]))
                chosen = tier;
        }

        if (chosen == null)
            return Math.Max(1u, scale);

        var min = Math.Min(chosen[1], chosen[2]);
        var max = Math.Max(chosen[1], chosen[2]);
        var sampled = min + Random.Shared.NextDouble() * (max - min);
        var scaled = Math.Round(sampled * multiplier * scale);
        return (uint)Math.Max(1.0, scaled);
    }

    /// <summary>Rolls bonus node drops (e.g. drop 7111/7112/7113 in drop.json / drop_grop.json).</summary>
    public static List<List<uint>> RollNodeDrops(uint dropId)
    {
        var results = new List<List<uint>>();
        if (dropId == 0 || !GameData.DropData.TryGetValue(dropId, out var drop))
            return results;

        foreach (var entry in drop.Drop)
        {
            if (entry.Count < 1)
                continue;

            var groupId = entry[0];
            var rollCount = entry.Count >= 2 ? Math.Max(1u, entry[1]) : 1u;
            if (!GameData.DropGroupData.TryGetValue(groupId, out var group) || group.GroupRaw is not JArray rows)
                continue;

            var candidates = new List<(List<uint> Gdpl, int Weight, uint Count)>();
            foreach (var row in rows.OfType<JArray>())
            {
                if (row.Count < 3 || row[0] is not JArray gdplArr || gdplArr.Count < 4)
                    continue;

                var gdpl = new List<uint>(4)
                {
                    ToUInt(gdplArr[0]),
                    ToUInt(gdplArr[1]),
                    ToUInt(gdplArr[2]),
                    ToUInt(gdplArr[3])
                };
                var weight = Math.Max(1, (int)ToUInt(row[1]));
                var count = Math.Max(1u, ToUInt(row[2]));
                candidates.Add((gdpl, weight, count));
            }

            if (candidates.Count == 0)
                continue;

            var totalWeight = candidates.Sum(c => c.Weight);
            for (var i = 0u; i < rollCount; i++)
            {
                var roll = Random.Shared.Next(totalWeight);
                var acc = 0;
                foreach (var c in candidates)
                {
                    acc += c.Weight;
                    if (roll < acc)
                    {
                        results.Add([c.Gdpl[0], c.Gdpl[1], c.Gdpl[2], c.Gdpl[3], c.Count]);
                        break;
                    }
                }
            }
        }

        return results;
    }

    private static DateTime? ParseConfigTime(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var normalized = raw.Trim().Trim('[', ']');
        if (normalized.Length != 12)
            return null;

        return DateTime.TryParseExact(
            normalized,
            "yyyyMMddHHmm",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var value)
            ? value
            : null;
    }

    private static uint ToUInt(JToken? token)
    {
        if (token == null)
            return 0;

        return token.Type switch
        {
            JTokenType.Integer => (uint)Math.Max(0, token.Value<long>()),
            JTokenType.Float => (uint)Math.Max(0, token.Value<double>()),
            JTokenType.String when uint.TryParse(token.Value<string>(), out var parsed) => parsed,
            _ => 0
        };
    }
}
