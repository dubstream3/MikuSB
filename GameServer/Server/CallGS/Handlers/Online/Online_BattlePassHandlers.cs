using System.Text.Json.Nodes;
using MikuSB.Configuration;
using MikuSB.Database;
using MikuSB.Proto;
using MikuSB.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Online;

[CallGSApi("OnlineCombineBattlePass_ClientRefresh")]
public class OnlineCombineBattlePass_ClientRefresh : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
        => Task.FromResult(CallGSResult.Ok("[]"));
}

[CallGSApi("OnlineCombineBattlePass_QuestAward")]
public class OnlineCombineBattlePass_QuestAward : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var req = CallGSParam.Parse(param);
        var nId = CallGSParam.ReadUint(req?["nId"]);
        var payload = System.Text.Json.JsonSerializer.Serialize(new { nId, tbAwardList = Array.Empty<object>() });
        return Task.FromResult(CallGSResult.Ok(payload));
    }
}

[CallGSApi("OnlineCombineBattlePass_LevelAward")]
public class OnlineCombineBattlePass_LevelAward : CallGSHandler
{
    private const uint GroupId = 138;
    private const uint AwardFlagStart = 10;
    private const uint AwardFlagEnd = 20;

    private static readonly Logger Log = new(nameof(OnlineCombineBattlePass_LevelAward));
    private static Dictionary<uint, uint>? _bpTypeCache;
    private static Dictionary<(uint Id, uint Level), List<uint[]>>? _awardCache;

    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var req = CallGSParam.Parse(param);
        var nId = CallGSParam.ReadUint(req?["nId"]);
        var levels = Online_WeeklyAward.ParseIdList(param);

        var types = GetTypeTable();
        var awards = GetAwardTable();
        var typeOffset = types.TryGetValue(nId, out var modeType) ? GetTypeOffset(modeType) : 0u;

        var sync = new NtfSyncPlayer();
        var granted = new JsonArray();
        var changed = false;

        foreach (var lv in levels)
        {
            if (lv == 0) continue;
            var off = AwardFlagStart + (lv / 30);
            if (off > AwardFlagEnd) continue;

            var sid = off + typeOffset;
            var bit = 1u << (int)(lv % 30);
            var flagAttr = player.Attributes.GetOrCreate(GroupId, sid);
            if ((flagAttr.Val & bit) != 0) continue;

            if (awards.TryGetValue((nId, lv), out var rows) && rows.Count > 0)
            {
                var items = await player.RewardManager.GrantConfiguredRewardsAsync(rows, sync);
                foreach (var item in items)
                    granted.Add(item?.DeepClone());
            }

            flagAttr.Val |= bit;
            player.Attributes.SyncTo(sync, flagAttr);
            changed = true;
        }

        if (changed) DatabaseHelper.SaveDatabaseType(player.Data);

        var resp = new JsonObject { ["nId"] = nId, ["tbAwardList"] = granted };
        return CallGSResult.Ok(resp.ToJsonString(), changed ? sync : null);
    }

    private static uint GetTypeOffset(uint nType) => nType switch
    {
        6 => 0,   // NightMare_Type
        2 => 20,  // TowerDefend_Type
        8 => 40,  // Forbidzone_Type
        7 => 60,  // Party_Type
        9 => 80,  // TowerRush_Type
        10 => 100,// Sea_Type
        _ => 0
    };

    private static Dictionary<uint, uint> GetTypeTable()
    {
        if (_bpTypeCache != null) return _bpTypeCache;
        var map = new Dictionary<uint, uint>();
        var path = Path.Combine(ConfigManager.Config.Path.ResourcePath, "online", "online_combine_battlepass.json");
        if (File.Exists(path))
        {
            try
            {
                var rows = JsonConvert.DeserializeObject<List<JObject>>(File.ReadAllText(path)) ?? [];
                foreach (var row in rows)
                {
                    var id = OnlineTableHelper.ReadUint(row["Id"]);
                    var type = OnlineTableHelper.ReadUint(row["Type"]);
                    if (id > 0) map[id] = type;
                }
            }
            catch (Exception ex) { Log.Warn($"Failed to parse {path}: {ex.Message}"); }
        }
        _bpTypeCache = map;
        return map;
    }

    private static Dictionary<(uint, uint), List<uint[]>> GetAwardTable()
    {
        if (_awardCache != null) return _awardCache;
        var path = Path.Combine(ConfigManager.Config.Path.ResourcePath, "online", "online_combine_battlepass_award.json");
        _awardCache = LoadBattlePassAwards(path, Log);
        return _awardCache;
    }

    internal static Dictionary<(uint, uint), List<uint[]>> LoadBattlePassAwards(string path, Logger log)
    {
        var map = new Dictionary<(uint, uint), List<uint[]>>();
        if (!File.Exists(path)) return map;

        try
        {
            var rows = JsonConvert.DeserializeObject<List<JObject>>(File.ReadAllText(path)) ?? [];
            foreach (var row in rows)
            {
                var id = OnlineTableHelper.ReadUint(row["Id"]);
                var lv = OnlineTableHelper.ReadUint(row["Level"]);
                if (id == 0 || lv == 0) continue;
                map[(id, lv)] = OnlineTableHelper.ReadRewardRows(row["AwardList"]);
            }
        }
        catch (Exception ex) { log.Warn($"Failed to parse {path}: {ex.Message}"); }
        return map;
    }
}

[CallGSApi("OnlineBattlePass_ClientRefresh")]
public class OnlineBattlePass_ClientRefresh : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
        => Task.FromResult(CallGSResult.Ok("{}"));
}

[CallGSApi("OnlineBattlePass_QuestAward")]
public class OnlineBattlePass_QuestAward : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var req = CallGSParam.Parse(param);
        var nId = CallGSParam.ReadUint(req?["nId"]);
        var payload = System.Text.Json.JsonSerializer.Serialize(new { nId, tbAwardList = Array.Empty<object>() });
        return Task.FromResult(CallGSResult.Ok(payload));
    }
}

[CallGSApi("OnlineBattlePass_LevelAward")]
public class OnlineBattlePass_LevelAward : CallGSHandler
{
    private const uint GroupId = 125;
    private const uint AwardFlagStart = 10;
    private const uint AwardFlagEnd = 20;

    private static readonly Logger Log = new(nameof(OnlineBattlePass_LevelAward));
    private static Dictionary<(uint Id, uint Level), List<uint[]>>? _awardCache;

    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var req = CallGSParam.Parse(param);
        var nId = CallGSParam.ReadUint(req?["nId"]);
        var levels = Online_WeeklyAward.ParseIdList(param);

        if (_awardCache == null)
        {
            var path = Path.Combine(ConfigManager.Config.Path.ResourcePath, "online", "online_battlepass_award.json");
            _awardCache = OnlineCombineBattlePass_LevelAward.LoadBattlePassAwards(path, Log);
        }

        var sync = new NtfSyncPlayer();
        var granted = new JsonArray();
        var changed = false;

        foreach (var lv in levels)
        {
            if (lv == 0) continue;
            var sid = AwardFlagStart + (lv / 30);
            if (sid > AwardFlagEnd) continue;

            var bit = 1u << (int)(lv % 30);
            var flagAttr = player.Attributes.GetOrCreate(GroupId, sid);
            if ((flagAttr.Val & bit) != 0) continue;

            if (_awardCache.TryGetValue((nId, lv), out var rows) && rows.Count > 0)
            {
                var items = await player.RewardManager.GrantConfiguredRewardsAsync(rows, sync);
                foreach (var item in items)
                    granted.Add(item?.DeepClone());
            }

            flagAttr.Val |= bit;
            player.Attributes.SyncTo(sync, flagAttr);
            changed = true;
        }

        if (changed) DatabaseHelper.SaveDatabaseType(player.Data);

        var resp = new JsonObject { ["nId"] = nId, ["tbAwardList"] = granted };
        return CallGSResult.Ok(resp.ToJsonString(), changed ? sync : null);
    }
}

[CallGSApi("OnlineAssaultOpsBattlePass_LevelAward")]
public class OnlineAssaultOpsBattlePass_LevelAward : CallGSHandler
{
    private const uint GroupId = 184;
    private const uint DataOffPos = 10;
    private const uint AwardFlagSub = 2;
    private const uint UseMax = 2;

    private static readonly Logger Log = new(nameof(OnlineAssaultOpsBattlePass_LevelAward));
    private static Dictionary<(uint Id, uint Level), List<uint[]>>? _awardCache;

    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var req = CallGSParam.Parse(param);
        var nId = CallGSParam.ReadUint(req?["nId"]);
        if (nId == 0) nId = 1;
        var levels = Online_WeeklyAward.ParseIdList(param);

        if (_awardCache == null)
        {
            var path = Path.Combine(ConfigManager.Config.Path.ResourcePath, "online", "AssaultOps", "assaultops_battlepass_award.json");
            _awardCache = OnlineCombineBattlePass_LevelAward.LoadBattlePassAwards(path, Log);
        }

        var sid = DataOffPos + AwardFlagSub + (nId - 1) * UseMax;
        var flagAttr = player.Attributes.GetOrCreate(GroupId, sid);
        var sync = new NtfSyncPlayer();
        var granted = new JsonArray();
        var changed = false;

        foreach (var lv in levels)
        {
            if (lv is 0 or > 30) continue;
            var bit = 1u << (int)lv;
            if ((flagAttr.Val & bit) != 0) continue;

            if (_awardCache.TryGetValue((nId, lv), out var rows) && rows.Count > 0)
            {
                var items = await player.RewardManager.GrantConfiguredRewardsAsync(rows, sync);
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

        var resp = new JsonObject { ["nId"] = nId, ["tbAwardList"] = granted };
        return CallGSResult.Ok(resp.ToJsonString(), changed ? sync : null);
    }
}

[CallGSApi("OnlineAssaultOpsBattlePass_ChangeBP")]
public class OnlineAssaultOpsBattlePass_ChangeBP : CallGSHandler
{
    private const uint GroupId = 184;
    private const uint ActivityIdSid = 1;

    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var req = CallGSParam.Parse(param);
        var nId = CallGSParam.ReadUint(req?["nId"]);
        if (nId == 0)
            return Task.FromResult(CallGSParam.Failure("error.BadParam"));

        var sync = new NtfSyncPlayer();
        var attr = player.Attributes.Set(GroupId, ActivityIdSid, nId);
        player.Attributes.SyncTo(sync, attr);
        DatabaseHelper.SaveDatabaseType(player.Data);

        var payload = System.Text.Json.JsonSerializer.Serialize(new { nId });
        return Task.FromResult(CallGSResult.Ok(payload, sync));
    }
}
