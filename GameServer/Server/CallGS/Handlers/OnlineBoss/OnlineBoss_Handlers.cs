using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using MikuSB.Util;

namespace MikuSB.GameServer.Server.CallGS.Handlers.OnlineBoss;

// OnlineBoss (凛铁交锋 / 联机首领) level entry and reward handlers.
// Client: Launch/OnlineBoss/OnlineBoss.lua:550-667.

[CallGSApi("OnlineBoss_EnterLevel")]
public class OnlineBoss_EnterLevel : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var seed = (uint)Random.Shared.NextInt64(1, int.MaxValue);
        Logger.GetByClassName().Info($"OnlineBoss enter level with seed {seed} for uid={context.Connection.Player?.Uid}.");
        var rsp = new JsonObject { ["nSeed"] = seed };
        return Task.FromResult(CallGSResult.Ok(rsp.ToJsonString()));
    }
}

[CallGSApi("OnlineBoss_LevelFail")]
public class OnlineBoss_LevelFail : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        // Client does not register s2c callback for OnlineBoss_LevelFail.
        return Task.FromResult(CallGSResult.NoResponse());
    }
}

[CallGSApi("OnlineBoss_DamageAward")]
public class OnlineBoss_DamageAward : CallGSHandler
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var request = JsonNode.Parse(string.IsNullOrWhiteSpace(param) ? "{}" : param) as JsonObject
                      ?? new JsonObject();

        var ids = ReadAwardIds(request["tbIdList"]);
        var actId = player.Attributes.GetValue(AttrIds.OnlineBoss.Gid, AttrIds.OnlineBoss.ActivitySid);
        if (actId == 0)
            actId = ResolveFallbackActId();

        var totalDamage = ComputeTotalActDamage(player, actId);
        var sync = new NtfSyncPlayer();
        var granted = new JsonArray();
        var flagAttr = player.Attributes.GetOrCreate(AttrIds.OnlineBoss.Gid, AttrIds.OnlineBoss.AwardSid);
        var claimedMask = flagAttr.Val;
        var changed = false;

        foreach (var id in ids)
        {
            if (id is 0 or >= 32)
                continue;

            var bit = 1u << (int)id;
            if ((claimedMask & bit) != 0)
                continue;

            var key = (actId * 1000) + id;
            if (!GameData.OnlineBossRewardData.TryGetValue(key, out var rewardCfg))
                continue;

            if (totalDamage < rewardCfg.Damage)
                continue;

            var rows = rewardCfg.GetRewardRows();
            if (rows.Count > 0)
            {
                var items = await player.RewardManager.GrantConfiguredRewardsAsync(rows, sync);
                foreach (var item in items)
                    granted.Add(item?.DeepClone());
            }

            claimedMask |= bit;
            changed = true;
        }

        if (changed)
        {
            flagAttr.Val = claimedMask;
            player.Attributes.SyncTo(sync, flagAttr);
            DatabaseHelper.SaveDatabaseType(player.Data);
        }

        Logger.GetByClassName().Info(
            $"OnlineBoss_DamageAward act={actId} totalDmg={totalDamage} req=[{string.Join(",", ids)}] " +
            $"grantedRows={granted.Count} mask=0x{claimedMask:X} for uid={player.Uid}.");

        var rsp = new JsonObject { ["tbAwardList"] = granted };
        return CallGSResult.Ok(rsp.ToJsonString(), changed || sync.Custom.Count > 0 ? sync : null);
    }

    private static List<uint> ReadAwardIds(JsonNode? node)
    {
        var ids = new List<uint>();
        if (node is not JsonArray arr)
            return ids;

        foreach (var item in arr)
        {
            if (item != null && uint.TryParse(item.ToString(), out var id) && id > 0)
                ids.Add(id);
        }
        return ids;
    }

    private static uint ResolveFallbackActId()
    {
        var era = Game.Dlc.DlcRuntimeOverrides.EffectiveDlcId;
        if (era >= 3 && era <= 11)
            return era - 2;
        if (era == 23)
            return 10;
        return 1;
    }

    private static ulong ComputeTotalActDamage(PlayerInstance player, uint actId)
    {
        if (!GameData.OnlineBossTimeData.TryGetValue(actId, out var timeCfg))
            return 0;

        ulong total = 0;
        foreach (var levelId in timeCfg.LevelIds)
            total += player.Attributes.GetValue(AttrIds.OnlineBoss.DamageGid, levelId);
        return total;
    }
}
