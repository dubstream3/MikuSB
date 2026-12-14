using MikuSB.Data;
using MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;
using MikuSB.Proto;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Fishing;

/// <summary>
/// Claims the fishing level milestone award (Fishing.lua:547-558, 976-988;
/// umg_explore_info.lua:339-342 expects flat <c>tbRewards = [[g,d,p,l,n], ...]</c>).
/// </summary>
[CallGSApi("FishingServer_GetLevelAward")]
public class FishingServer_GetLevelAward : CallGSHandler<FishingLevelAwardParam>
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, FishingLevelAwardParam req)
    {
        var player = context.Connection.Player!;
        if (req == null || req.Level <= 0)
            return FishingStateHelper.Error("error.BadParam");

        var level = (uint)req.Level;
        if (!GameData.FishingLevelData.TryGetValue(level, out var cfg) || cfg.Award.Count == 0)
            return FishingStateHelper.Error("error.BadParam");

        var (curLevel, _, _) = FishingStateHelper.GetCurrentLevel(player);
        if (level > curLevel)
            return FishingStateHelper.Error("tip.star_not_enough");

        if (FishingStateHelper.HasLevelAwardClaimed(player, level))
            return FishingStateHelper.Error("error.BadParam");

        var sync = new NtfSyncPlayer();
        FishingStateHelper.EnsureActiveActivity(player, sync);
        FishingStateHelper.MarkLevelAwardClaimed(player, level, sync);

        var rewards = new JsonArray();
        foreach (var item in cfg.Award)
        {
            if (await VirCaptureRewardHelper.GrantItemRewardAsync(player, sync, item))
                rewards.Add(new JsonArray((int)item[0], (int)item[1], (int)item[2], (int)item[3], (int)item[4]));
        }

        VirCaptureRewardHelper.Save(player);

        var response = new JsonObject
        {
            ["tbRewards"] = rewards
        };

        return CallGSResult.Ok(response.ToJsonString(), sync);
    }
}

public sealed class FishingLevelAwardParam
{
    [JsonPropertyName("nLevel")]
    public int Level { get; set; }
}
