using MikuSB.Data;
using MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;
using MikuSB.Proto;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Fishing;

/// <summary>
/// Completes or cancels an in-progress fishing attempt (Fishing.lua:797-799, 1007-1021;
/// uw_fight_fish_main.lua:146, 633; uw_fight_fish_finish.lua:22-144).
/// </summary>
[CallGSApi("FishingServer_EndFishing")]
public class FishingServer_EndFishing : CallGSHandler<FishingEndParam>
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, FishingEndParam req)
    {
        var player = context.Connection.Player!;
        var state = req?.State ?? 0;

        var hasSession = FishingStateHelper.TryConsumePendingSession(player.Uid, out var session);

        // Player cancelled during wait stage (uw_fight_fish_main.lua:146 sends nState = 0).
        // Returning an empty object makes ui:NotifyResult(nil) cleanly reset the fishing UI.
        if (state != 1)
            return CallGSResult.Ok("{}");

        if (!hasSession)
            return FishingStateHelper.Error("error.BadParam");

        if (!GameData.FishingNodeData.TryGetValue(session.NodeId, out var node)
            || !GameData.FishingFishData.TryGetValue(session.FishId, out var fish))
        {
            return FishingStateHelper.Error("error.BadParam");
        }

        var sync = new NtfSyncPlayer();
        var act = FishingStateHelper.EnsureActiveActivity(player, sync);

        // Consume bait currency on successful catch.
        if (session.BaitId > 0 && session.BaitCost > 0)
        {
            var baitSid = AttrIds.Currency.GetSid(session.BaitId);
            var baitAttr = player.Attributes.GetOrCreate(AttrIds.CurrencyGid, baitSid);
            baitAttr.Val = baitAttr.Val >= session.BaitCost ? baitAttr.Val - session.BaitCost : 0;
            player.Attributes.SyncTo(sync, baitAttr);
        }

        // Increment node caught counter.
        var nodeTimesAttr = player.Attributes.GetOrCreate(
            FishingStateHelper.Gid,
            FishingStateHelper.NodeSid(node.Id, AttrIds.Fishing.NodeSuccessTimesSid));
        nodeTimesAttr.Val++;
        player.Attributes.SyncTo(sync, nodeTimesAttr);

        // Roll length/weight scaled by ExactValue so uw_fight_fish_finish.lua ShowNumberFormat displays correctly.
        var (curLevel, _, _) = FishingStateHelper.GetCurrentLevel(player);
        var (rawLength, rawWeight) = FishingStateHelper.RollLengthAndWeight(fish, curLevel, session.BaitId);

        var prevCaught = FishingStateHelper.GetFishAttr(player, fish.Id, AttrIds.Fishing.FishCaughtNumSid);
        var newCaught = prevCaught + 1;
        FishingStateHelper.SetFishAttr(player, fish.Id, AttrIds.Fishing.FishCaughtNumSid, newCaught, sync);

        var prevMaxLen = FishingStateHelper.GetFishAttr(player, fish.Id, AttrIds.Fishing.FishMaxLengthSid);
        if (rawLength > prevMaxLen)
        {
            FishingStateHelper.SetFishAttr(player, fish.Id, AttrIds.Fishing.FishMaxLengthSid, rawLength, sync);
            FishingStateHelper.SetFishAttr(player, fish.Id, AttrIds.Fishing.FishNewLengthRecordSid, 1, sync);
        }

        var prevMaxWeight = FishingStateHelper.GetFishAttr(player, fish.Id, AttrIds.Fishing.FishMaxWeightSid);
        if (rawWeight > prevMaxWeight)
        {
            FishingStateHelper.SetFishAttr(player, fish.Id, AttrIds.Fishing.FishMaxWeightSid, rawWeight, sync);
            FishingStateHelper.SetFishAttr(player, fish.Id, AttrIds.Fishing.FishNewWeightRecordSid, 1, sync);
        }

        var score = rawLength + rawWeight;
        var prevMaxScore = FishingStateHelper.GetFishAttr(player, fish.Id, AttrIds.Fishing.FishMaxScoreSid);
        if (score > prevMaxScore)
            FishingStateHelper.SetFishAttr(player, fish.Id, AttrIds.Fishing.FishMaxScoreSid, score, sync);

        // Grant fishing EXP (capped by daily limit / max level EXP).
        FishingStateHelper.AddFishingExp(player, fish, act, sync);

        // Grant fish meat (required by uw_fight_fish_finish.lua:141 -> tbParam.tbMeatInfo[2][1]).
        var meatItems = new JsonArray();
        var meatTier = 1u;
        List<List<uint>>? meatList = null;
        if (fish.ConvertFishMeat.TryGetValue(1u, out var defaultMeat))
        {
            meatList = defaultMeat;
        }
        else if (fish.ConvertFishMeat.Count > 0)
        {
            var first = fish.ConvertFishMeat.OrderBy(kv => kv.Key).First();
            meatTier = first.Key;
            meatList = first.Value;
        }

        if (meatList == null || meatList.Count == 0)
        {
            var fallbackQuality = Math.Clamp(fish.Quality, 1u, 3u);
            meatList = [[5u, 25u, 1u, fallbackQuality, 1u]];
        }

        foreach (var meat in meatList)
        {
            await VirCaptureRewardHelper.GrantItemRewardAsync(player, sync, meat);
            meatItems.Add(new JsonArray((int)meat[0], (int)meat[1], (int)meat[2], (int)meat[3], (int)meat[4]));
        }

        var meatInfo = new JsonArray
        {
            (int)meatTier,
            meatItems
        };

        // Grant optional bonus drops from node.Bait[1] (drop 7111/7112/7113).
        var dropsJson = new JsonArray();
        foreach (var drop in FishingStateHelper.RollNodeDrops(node.DropId))
        {
            if (await VirCaptureRewardHelper.GrantItemRewardAsync(player, sync, drop))
                dropsJson.Add(new JsonArray((int)drop[0], (int)drop[1], (int)drop[2], (int)drop[3], (int)drop[4]));
        }

        // Advance Blueprint Island fishing side missions (vircapture_task.json Type 21, e.g. task 2121).
        VirCaptureTaskState.OnFishCaught(player, fish, rawLength, rawWeight, sync);

        VirCaptureRewardHelper.Save(player);

        var fishInfo = new JsonObject
        {
            ["nID"] = fish.Id,
            ["nLength"] = rawLength,
            ["nWeight"] = rawWeight,
            ["nCaughtNum"] = newCaught,
            ["tbMeatInfo"] = meatInfo
        };
        if (dropsJson.Count > 0)
            fishInfo["tbDrops"] = dropsJson;

        var response = new JsonObject
        {
            ["tbFishInfo"] = fishInfo
        };

        return CallGSResult.Ok(response.ToJsonString(), sync);
    }
}

public sealed class FishingEndParam
{
    [JsonPropertyName("nState")]
    public int State { get; set; }
}
