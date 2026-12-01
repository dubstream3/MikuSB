using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.Database;
using MikuSB.GameServer.Game.Dlc;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Reward;
using MikuSB.Proto;
using MikuSB.Util;
using Newtonsoft.Json.Linq;

namespace MikuSB.GameServer.Game.Activity;

/// <summary>
/// 先行试用 / 角色试玩 (gacha try) state. The client module is Activity/GachaTry.lua and the act rows
/// are the activities.txt rows with Class "gacha_try" that the DLC page points at through
/// dlc_activities.txt TryID (DLC 35 -> groups 561/576, 38 rows, all of them the era's own roster).
///
/// Unlike the return activity there is no player-level act slot: the client always names the act it
/// is looking at (nActId in every request), so the server validates the id and falls back to the era's
/// own act when it is missing.
///
/// Progress lives in one attribute word per act, in the group the client reaches through
/// Activity.GetDiyTaskId(nActId, nPos) = nActId * 10 + nPos + 2 with nPos = GachaTry.RewardGet_Task
/// (= 1), i.e. (50, actId * 10 + 3). Bit nGirlIdx is the "cleared, reward taken" flag the client
/// reads back through GachaTry.IsLevelPassed (GetBits(data, girlIdx, girlIdx) == 1), and it is also
/// what paints the reward row of the try UI.
/// </summary>
public static class GachaTryService
{
    private const string TryClass = "gacha_try";

    /// <summary>GachaTry.RewardGet_Task (Activity/GachaTry.lua:8).</summary>
    private const uint RewardGetTask = 1;

    /// <summary>Highest girl index that still fits the 32 bit progress word.</summary>
    private const uint MaxGirlIdx = 31;

    private static readonly Logger Log = new(nameof(GachaTryService));

    /// <summary>Activity.GetDiyTaskId(nActId, RewardGetTask) = nActId * 10 + nPos + 2.</summary>
    public static uint RewardSid(uint actId) => (actId * 10) + RewardGetTask + 2;

    /// <summary>
    /// Group ids of the pinned DLC's own 先行试用 roster, read from dlc_activities.TryID
    /// ([561, 576] for DLC 35; DLC_Logic.lua:72 reads the same field into tbDlcFuncConfId.Try). Empty
    /// when pinning is off or the row carries no TryID. The field ships as a JSON array, so the array
    /// shape is handled first and a whitespace/comma separated string is accepted as a fallback.
    /// </summary>
    public static List<uint> SelectTryGroupIds()
    {
        var result = new List<uint>();
        var token = DlcRuntimeOverrides.GetPinnedActivity()?.TryID;
        if (token == null || token.Type == JTokenType.Null)
            return result;

        if (token is JArray array)
        {
            foreach (var item in array)
            {
                var id = DlcRuntimeOverrides.ReadUint(item);
                if (id != 0 && !result.Contains(id))
                    result.Add(id);
            }
        }
        else
        {
            foreach (Match match in Regex.Matches(token.ToString(), @"\d+"))
            {
                if (uint.TryParse(match.Value, out var id) && id != 0 && !result.Contains(id))
                    result.Add(id);
            }
        }

        result.Sort();
        return result;
    }

    /// <summary>
    /// Every try act of the activated era: the activities.txt rows of class "gacha_try" that sit in one
    /// of the pinned DLC's TryID groups and whose window belongs to that era (start at or after the
    /// activation floor, window not historical).
    ///
    /// MEASURED 2026-11-30 - this list is NOT the try page's roster and must not be used as one. The
    /// shipped server table (Resources/activity/activities.json, Android 3.6.0.199 vintage) dates the
    /// 561..575 / 576..598 rows to 2026-04-02..04-09, a rerun after DLC 35's era end, so only act 580
    /// (20260129..20260311) survives the era gate here - which is why the page showed a single entry.
    /// The PC client's own activities.txt still carries the era windows (20260129..20260312) for those
    /// rows. The visible roster is therefore resolved on the client from its GroupId column:
    /// DlcClientPatches.GachaTryWindows stamps every gacha_try row whose nGroupId is one of
    /// SelectTryGroupIds() (DLC 35: 37 extra rows; rows 605..612 sit in groups 605/609 and stay shut).
    /// What this list still feeds is the (50, actId * 10) pre-stamp and the SelectActId fallback.
    /// </summary>
    public static List<uint> SelectEraActIds()
    {
        var result = new List<uint>();
        var floor = DlcRuntimeOverrides.ActivationFloor();
        var stop = DlcRuntimeOverrides.ActivationEraEnd();
        var groups = SelectTryGroupIds();

        foreach (var act in GameData.GachaTryData.Values)
        {
            if (!GameData.ActivityData.TryGetValue(act.ActId, out var conf))
                continue;

            if (!string.Equals(conf.Class, TryClass, StringComparison.OrdinalIgnoreCase))
                continue;

            // dlc_activities.TryID mixes two shapes: DLC 35 lists the try group ids (561/576)
            // while DLC 1 lists the activity ids themselves ([18, 25], whose GroupId is 12), so a
            // row is in the roster when either its group or its own act id was listed.
            var groupId = DlcRuntimeOverrides.ReadUint(conf.GroupId);
            if (groups.Count > 0 && !groups.Contains(groupId) && !groups.Contains(act.ActId))
                continue;

            // Half-open membership: a row that starts at/after the era stop, or that closed at/before
            // the era floor, belongs to another version. The old check only had the floor, so every
            // later era's try act (start after CloseEndTime) still opened here.
            var start = DlcRuntimeOverrides.ToUnixSeconds(DlcRuntimeOverrides.ParseConfigTime(conf.StartTime));
            var end = DlcRuntimeOverrides.ToUnixSeconds(DlcRuntimeOverrides.ParseConfigTime(conf.EndTime));
            if (!DlcEraWindow.Intersects(floor, stop, start, end))
                continue;

            result.Add(act.ActId);
        }

        result.Sort();
        return result;
    }

    /// <summary>
    /// The primary try act of the activated era: the roster row with the earliest window start (580 for
    /// the pinned DLC 35, the only row of its groups that starts inside the era itself). Used as the
    /// fallback when a request names an act the tables do not know.
    /// </summary>
    public static uint SelectActId()
    {
        var best = 0u;
        var bestStart = long.MaxValue;

        foreach (var actId in SelectEraActIds())
        {
            if (!GameData.ActivityData.TryGetValue(actId, out var conf))
                continue;

            var start = DlcRuntimeOverrides.ToUnixSeconds(DlcRuntimeOverrides.ParseConfigTime(conf.StartTime));
            if (start >= bestStart)
                continue;

            bestStart = start;
            best = actId;
        }

        return best;
    }

    /// <summary>
    /// Accepts the act id the client sent when it is a live try act of this era, otherwise falls back
    /// to <see cref="SelectActId"/>. The client reads nActId out of its own DLC configuration, so the
    /// fallback only matters for hand-made requests (GM commands, replays).
    /// </summary>
    public static uint ResolveActId(uint requested)
    {
        // Only an act of the served era is accepted: GameData.GachaTryData carries every shipped era,
        // so "the id exists" used to let a client settle a later era's trial and take its reward.
        if (requested != 0 && SelectEraActIds().Contains(requested))
            return requested;

        if (requested != 0)
            Log.Warn($"Gacha try act {requested} is not part of the served era; falling back to the era act.");

        return SelectActId();
    }

    /// <summary>Mirrors GachaTry.IsLevelPassed: bit nGirlIdx of the act's progress word.</summary>
    public static bool IsGirlPassed(PlayerInstance player, uint actId, uint girlIdx)
    {
        if (actId == 0 || girlIdx == 0 || girlIdx > MaxGirlIdx)
            return false;

        var raw = player.Attributes.GetValue(AttrIds.Activity.GroupId, RewardSid(actId));
        return ((raw >> (int)girlIdx) & 1u) == 1u;
    }

    /// <summary>
    /// Settles one try girl: the first clear pays try_girl.Reward and sets the progress bit, later
    /// clears only re-assert the bit. Returns the granted rows as one reward "group", which is the
    /// shape both the settlement channel (Launch.tbAward is a list of groups, each group a list of
    /// [G,D,P,L,Count] rows - UMG/Success/umg_success.lua:158-175) and the already-passed list use.
    /// </summary>
    public static async Task<JsonArray> GrantGirlAsync(
        PlayerInstance player,
        uint actId,
        uint girlIdx,
        NtfSyncPlayer sync)
    {
        var group = new JsonArray();

        if (actId == 0 || girlIdx == 0 || girlIdx > MaxGirlIdx)
        {
            Log.Warn($"Gacha try settlement with bad id (act={actId}, girl={girlIdx}) for uid={player.Uid}.");
            return group;
        }

        if (!GameData.GachaTryData.TryGetValue(actId, out var act))
        {
            Log.Warn($"Gacha try settlement for unknown act {actId} (uid={player.Uid}).");
            return group;
        }

        // Settlement is a reward entry: it must prove era membership itself, not trust that the client
        // only names acts it saw. Otherwise a replayed/old packet pays a later era's trial.
        if (!SelectEraActIds().Contains(actId))
        {
            Log.Warn($"Gacha try settlement for act {actId} outside the served era (uid={player.Uid}); refusing.");
            return group;
        }

        var tryGirlId = act.TryGirlAt(girlIdx);
        var first = !IsGirlPassed(player, actId, girlIdx);

        if (first)
        {
            if (!GameData.TryGirlData.TryGetValue(tryGirlId, out var girl))
            {
                // No reward row means "cannot prove what this clear pays" - do not mark it as passed,
                // otherwise the bit permanently eats the reward.
                Log.Warn($"Gacha try act {actId} girl {girlIdx} has no try_girl {tryGirlId} row (uid={player.Uid}); not marking it passed.");
                return group;
            }

            var rows = DlcRuntimeOverrides.ReadRewardRows(girl.Reward)
                .Where(RewardManager.IsGrantableRow)
                .ToList();
            var granted = await player.RewardManager.GrantConfiguredRewardsAsync(rows, sync);
            if (granted.Count < rows.Count)
            {
                Log.Warn($"Gacha try act {actId} girl {girlIdx} granted {granted.Count}/{rows.Count} row(s) " +
                         $"for uid={player.Uid}; not marking it passed.");
                foreach (var row in granted)
                    group.Add(row?.DeepClone());
                return group;
            }

            foreach (var row in granted)
                group.Add(row?.DeepClone());
        }

        var packed = player.Attributes.GetValue(AttrIds.Activity.GroupId, RewardSid(actId)) | (1u << (int)girlIdx);
        SetAttr(player, AttrIds.Activity.GroupId, RewardSid(actId), packed, sync);
        Save(player);

        Log.Info($"Gacha try act {actId} girl {girlIdx} (try_girl {tryGirlId}) settled by uid={player.Uid}: " +
                 $"firstClear={first}, {group.Count} row(s) granted.");

        return group;
    }

    private static void SetAttr(PlayerInstance player, uint gid, uint sid, uint value, NtfSyncPlayer? sync)
    {
        var attr = player.Attributes.GetOrCreate(gid, sid);
        if (attr.Val == value)
            return;

        attr.Val = value;
        if (sync != null)
            player.Attributes.SyncTo(sync, attr);
    }

    private static void Save(PlayerInstance player)
    {
        DatabaseHelper.SaveDatabaseType(player.Data);
        DatabaseHelper.SaveDatabaseType(player.InventoryManager.InventoryData);
        DatabaseHelper.SaveDatabaseType(player.CharacterManager.CharacterData);
    }
}
