using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.GameServer.Game.Achievement;
using MikuSB.Proto;
using MikuSB.Util;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;

// Rogue3D quest and adventure-level reward claims.
// Client: DLC/Rogue3D/Rogue3DLogic.lua:1926, 1942, 1989.

[CallGSApi("Rogue3D_GetQuestAward")]
public class Rogue3D_GetQuestAward : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
        => Rogue3DQuestClaimHelper.ClaimAsync(context, param, "Rogue3D_GetQuestAward");
}

[CallGSApi("Rogue3D_GetSeasonQuestAward")]
public class Rogue3D_GetSeasonQuestAward : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
        => Rogue3DQuestClaimHelper.ClaimAsync(context, param, "Rogue3D_GetSeasonQuestAward");
}

[CallGSApi("Rogue3D_GetLevelAward")]
public class Rogue3D_GetLevelAward : CallGSHandler
{
    private const uint AwardFlagStartSid = 40;
    private const uint AwardFlagEndSid = 50;

    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var req = JsonNode.Parse(string.IsNullOrWhiteSpace(param) ? "{}" : param) as JsonObject
                  ?? new JsonObject();
        var levels = Rogue3DQuestClaimHelper.ReadIdList(req["tbIdList"]);

        var actId = player.Attributes.GetValue(AttrIds.Rogue3D.Gid, AttrIds.Rogue3D.ActivitySid);
        if (actId == 0)
            actId = 1;

        var curLevel = player.Attributes.GetValue(AttrIds.Rogue3D.Gid, AttrIds.Rogue3D.CurrentLevelSid);
        GameData.Rogue3DLevelAwardsByAct.TryGetValue(actId, out var awardMap);

        var sync = new NtfSyncPlayer();
        var granted = new JsonArray();
        var changed = false;

        foreach (var lv in levels)
        {
            if (lv == 0 || lv > curLevel || awardMap == null || !awardMap.TryGetValue(lv, out var cfg))
                continue;

            var flagSid = AwardFlagStartSid + (lv / 30);
            if (flagSid > AwardFlagEndSid)
                continue;

            var bitPos = (int)(lv % 30);
            var bit = 1u << bitPos;
            var flagAttr = player.Attributes.GetOrCreate(AttrIds.Rogue3D.Gid, flagSid);
            if ((flagAttr.Val & bit) != 0)
                continue;

            var rows = cfg.GetRewardRows();
            if (rows.Count > 0)
            {
                var items = await player.RewardManager.GrantConfiguredRewardsAsync(rows, sync);
                foreach (var item in items)
                    granted.Add(item?.DeepClone());
            }

            flagAttr.Val |= bit;
            player.Attributes.SyncTo(sync, flagAttr);
            changed = true;
        }

        if (changed)
            DatabaseHelper.SaveDatabaseType(player.Data);

        Logger.GetByClassName().Info(
            $"Rogue3D_GetLevelAward act={actId} curLv={curLevel} req=[{string.Join(",", levels)}] " +
            $"granted={granted.Count} for uid={player.Uid}.");

        return CallGSResult.Ok(new JsonObject { ["tbAwardList"] = granted }.ToJsonString(),
            changed || sync.Custom.Count > 0 ? sync : null);
    }
}

internal static class Rogue3DQuestClaimHelper
{
    public static async Task<CallGSResult> ClaimAsync(CallGSContext context, string param, string apiName)
    {
        var player = context.Connection.Player!;
        var req = JsonNode.Parse(string.IsNullOrWhiteSpace(param) ? "{}" : param) as JsonObject
                  ?? new JsonObject();
        var ids = ReadIdList(req["tbIdList"]);

        var sync = new NtfSyncPlayer();
        var granted = new JsonArray();
        var claimed = 0;

        foreach (var id in ids)
        {
            if (!GameData.ActivityQuestData.TryGetValue(id, out var quest))
                continue;

            var rows = AchievementClaimService.ReadRewardRows(quest.Rewards);
            var items = await AchievementClaimService.TryClaimAsync(
                player, AttrIds.Achievement.QuestGroupId, id, quest.CheckValue, rows, sync);
            if (items == null)
                continue;

            claimed++;
            foreach (var item in items)
                granted.Add(item?.DeepClone());
        }

        Logger.GetByClassName().Info(
            $"{apiName} req=[{string.Join(",", ids)}] claimed={claimed} rows={granted.Count} for uid={player.Uid}.");

        return CallGSResult.Ok(new JsonObject { ["tbAwardList"] = granted }.ToJsonString(),
            sync.Custom.Count > 0 ? sync : null);
    }

    public static List<uint> ReadIdList(JsonNode? node)
    {
        var ids = new List<uint>();
        if (node is not JsonArray arr)
            return ids;

        foreach (var entry in arr)
        {
            if (entry != null && uint.TryParse(entry.ToString(), out var id) && id > 0)
                ids.Add(id);
        }
        return ids;
    }
}
