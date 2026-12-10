using System.Text.Json;
using System.Text.Json.Nodes;
using MikuSB.Configuration;
using MikuSB.Database;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using MikuSB.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Online;

/// <summary>
/// Claims weekly point rewards in Online.WeeklyAwardTask (group 23, sid 2).
/// Client: Online.GetAllWeeklyAward (Launch/Online/Online.lua:2669-2676).
/// </summary>
[CallGSApi("Online_WeeklyAward")]
public class Online_WeeklyAward : CallGSHandler
{
    private const uint OnlineGroupId = 23;
    private const uint WeeklyPointSid = 1;
    private const uint WeeklyAwardSid = 2;

    private static readonly Logger Log = new(nameof(Online_WeeklyAward));
    private static Dictionary<uint, (uint Point, List<uint[]> Rows)>? _rewardCache;

    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var ids = ParseIdList(param);
        var table = GetRewardTable();

        var weeklyPoint = player.Attributes.GetValue(OnlineGroupId, WeeklyPointSid);
        var flagAttr = player.Attributes.GetOrCreate(OnlineGroupId, WeeklyAwardSid);

        var sync = new NtfSyncPlayer();
        var granted = new JsonArray();
        var changed = false;

        foreach (var id in ids)
        {
            if (id is 0 or > 30) continue;
            if (!table.TryGetValue(id, out var entry)) continue;
            if (weeklyPoint < entry.Point) continue;

            var bit = 1u << (int)id;
            if ((flagAttr.Val & bit) != 0) continue;

            if (entry.Rows.Count > 0)
            {
                var items = await player.RewardManager.GrantConfiguredRewardsAsync(entry.Rows, sync);
                foreach (var item in items)
                    granted.Add(item?.DeepClone());
            }

            flagAttr.Val |= bit;
            changed = true;
        }

        if (changed)
        {
            player.Attributes.SyncTo(sync, flagAttr);
            DatabaseHelper.SaveDatabaseType(player.Data);
        }

        Log.Info($"Online_WeeklyAward uid={player.Uid} point={weeklyPoint} req=[{string.Join(",", ids)}] granted={granted.Count}.");
        return CallGSResult.Ok(granted.ToJsonString(), changed ? sync : null);
    }

    internal static List<uint> ParseIdList(string? param)
    {
        var result = new List<uint>();
        if (string.IsNullOrWhiteSpace(param)) return result;

        try
        {
            var node = JsonNode.Parse(param);
            if (node is JsonArray arr)
            {
                foreach (var el in arr)
                {
                    var v = CallGSParam.ReadUint(el);
                    if (v > 0) result.Add(v);
                }
            }
            else if (node is JsonObject obj && obj["tbIdList"] is JsonArray inner)
            {
                foreach (var el in inner)
                {
                    var v = CallGSParam.ReadUint(el);
                    if (v > 0) result.Add(v);
                }
            }
        }
        catch
        {
            // ignore malformed body
        }

        return result;
    }

    private static Dictionary<uint, (uint Point, List<uint[]> Rows)> GetRewardTable()
    {
        if (_rewardCache != null) return _rewardCache;

        var map = new Dictionary<uint, (uint, List<uint[]>)>();
        var path = Path.Combine(ConfigManager.Config.Path.ResourcePath, "online", "reward.json");
        if (!File.Exists(path))
        {
            Log.Warn($"Weekly reward table not found at {path}.");
            _rewardCache = map;
            return map;
        }

        try
        {
            var rows = JsonConvert.DeserializeObject<List<JObject>>(File.ReadAllText(path)) ?? [];
            foreach (var row in rows)
            {
                var id = OnlineTableHelper.ReadUint(row["Id"]);
                if (id == 0) continue;
                var point = OnlineTableHelper.ReadUint(row["Point"]);
                var rewards = OnlineTableHelper.ReadRewardRows(row["Rewards"]);
                map[id] = (point, rewards);
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to parse {path}: {ex.Message}", ex);
        }

        _rewardCache = map;
        return map;
    }
}

/// <summary>
/// Toggles the vigor-consumption switch (group 23, sid 5).
/// Client: Online.VigourSwitch (Launch/Online/Online.lua:2607).
/// </summary>
[CallGSApi("Online_CostVigour")]
public class Online_CostVigour : CallGSHandler
{
    private const uint OnlineGroupId = 23;
    private const uint VigorSwitchSid = 5;

    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var req = CallGSParam.Parse(param);
        var bOpen = CallGSParam.ReadBool(req?["bOpen"]);

        var sync = new NtfSyncPlayer();
        var attr = player.Attributes.Set(OnlineGroupId, VigorSwitchSid, bOpen ? 1u : 0u);
        player.Attributes.SyncTo(sync, attr);
        DatabaseHelper.SaveDatabaseType(player.Data);

        return Task.FromResult(CallGSResult.Ok("{}", sync));
    }
}

/// <summary>
/// Party spectate telemetry (fire-and-forget).
/// Client: Online.SendPartySpectateLog (Launch/Online/Online.lua:3475).
/// </summary>
[CallGSApi("Online_RecordPartySpectateLog")]
public class Online_RecordPartySpectateLog : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
        => Task.FromResult(CallGSResult.NoResponse());
}

/// <summary>
/// Claims online activity quest awards and closes UI.ShowConnection().
/// Client: OnlineActivity.GetAllQuestAward (Launch/Online/OnlineActivity.lua:234).
/// </summary>
[CallGSApi("OnlineActivity_QuestAward")]
public class OnlineActivity_QuestAward : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var req = CallGSParam.Parse(param);
        var nId = CallGSParam.ReadUint(req?["nId"]);
        var payload = System.Text.Json.JsonSerializer.Serialize(new { nId, tbAwardList = Array.Empty<object>() });
        return Task.FromResult(CallGSResult.Ok(payload));
    }
}

/// <summary>
/// Sets the selected trial character id for online activities.
/// Client: Online.SyncOnlineTrial (Launch/Online/Online.lua:4672).
/// </summary>
[CallGSApi("OnlineActivity_SetOnlineTrial")]
public class OnlineActivity_SetOnlineTrial : CallGSHandler
{
    private const uint OnlineGroupId = 23;
    private const uint TrialIdSid = 15;
    private const uint ActivityStartTask = 10000;
    private const uint ActivityStepPos = 100;
    private const uint ActivityTrialPos = 2;

    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var req = CallGSParam.Parse(param);
        var nId = CallGSParam.ReadUint(req?["nId"]);
        var nTrialId = CallGSParam.ReadUint(req?["nTrialId"]);

        var sync = new NtfSyncPlayer();
        var attr = player.Attributes.Set(OnlineGroupId, TrialIdSid, nTrialId);
        player.Attributes.SyncTo(sync, attr);

        if (nId > 0)
        {
            var actSid = ActivityStartTask + (nId - 1) * ActivityStepPos + ActivityTrialPos;
            var actAttr = player.Attributes.Set(OnlineGroupId, actSid, nTrialId);
            player.Attributes.SyncTo(sync, actAttr);
        }

        DatabaseHelper.SaveDatabaseType(player.Data);
        var payload = System.Text.Json.JsonSerializer.Serialize(new { nId, nTrialId });
        return Task.FromResult(CallGSResult.Ok(payload, sync));
    }
}

/// <summary>
/// Sets the selected profession for an online activity (group 23, OnlineActivity.Prof_Task = 4).
/// Client: Online.SyncOnlineSetProf (Launch/Online/Online.lua:4683).
/// </summary>
[CallGSApi("OnlineActivity_SetProfession")]
public class OnlineActivity_SetProfession : CallGSHandler
{
    private const uint OnlineGroupId = 23;
    private const uint ActivityStartTask = 10000;
    private const uint ActivityStepPos = 100;
    private const uint ActivityProfPos = 4;

    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var req = CallGSParam.Parse(param);
        var nId = CallGSParam.ReadUint(req?["nId"]);
        var nProf = CallGSParam.ReadUint(req?["nProf"]);

        NtfSyncPlayer? sync = null;
        if (nId > 0)
        {
            sync = new NtfSyncPlayer();
            var actSid = ActivityStartTask + (nId - 1) * ActivityStepPos + ActivityProfPos;
            var attr = player.Attributes.Set(OnlineGroupId, actSid, nProf);
            player.Attributes.SyncTo(sync, attr);
            DatabaseHelper.SaveDatabaseType(player.Data);
        }

        return Task.FromResult(CallGSResult.Ok("{}", sync));
    }
}

internal static class OnlineTableHelper
{
    public static uint ReadUint(JToken? token)
    {
        if (token == null || token.Type == JTokenType.Null) return 0;
        try
        {
            return token.Type switch
            {
                JTokenType.Integer => token.Value<uint>(),
                JTokenType.Float => (uint)token.Value<double>(),
                _ => uint.TryParse(token.ToString().Trim().Trim('[', ']', '"'), out var parsed) ? parsed : 0
            };
        }
        catch
        {
            return 0;
        }
    }

    public static List<uint[]> ReadRewardRows(JToken? token)
    {
        var list = new List<uint[]>();
        if (token is not JArray arr) return list;

        // Supports both flat [G, D, P, L, Count] and nested [[G, D, P, L, Count], ...]
        if (arr.Count >= 5 && arr[0] is JValue)
        {
            var row = ReadUintRow(arr);
            if (row != null) list.Add(row);
            return list;
        }

        foreach (var item in arr)
        {
            if (item is JArray sub)
            {
                var row = ReadUintRow(sub);
                if (row != null) list.Add(row);
            }
        }

        return list;
    }

    private static uint[]? ReadUintRow(JArray arr)
    {
        if (arr.Count < 5) return null;
        var row = new uint[5];
        for (var i = 0; i < 5; i++)
            row[i] = ReadUint(arr[i]);
        return row[4] > 0 ? row : null;
    }
}
