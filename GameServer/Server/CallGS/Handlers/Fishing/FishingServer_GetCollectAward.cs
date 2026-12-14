using MikuSB.Data;
using MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;
using MikuSB.Proto;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Fishing;

/// <summary>
/// Claims fish-book collection milestone rewards (Fishing.lua:560-579, 1023-1035;
/// uw_fish_booknew.lua:116-125 passes <c>tbRewards</c> to <c>VirCapture:MergeItems</c>, which
/// expects a 2-level list of reward batches <c>[[[g,d,p,l,n], ...], ...]</c>).
/// Note: client Fishing.lua:574 has a case typo (<c>tbConfig.nId</c> vs <c>nID</c>), so <c>nId</c>
/// arrives omitted/0 in real client traffic and must remain optional here.
/// </summary>
[CallGSApi("FishingServer_GetCollectAward")]
public class FishingServer_GetCollectAward : CallGSHandler<FishingCollectAwardParam>
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, FishingCollectAwardParam req)
    {
        var player = context.Connection.Player!;
        if (req?.IdList == null || req.IdList.Count == 0)
            return FishingStateHelper.Error("error.BadParam");

        var sync = new NtfSyncPlayer();
        var act = FishingStateHelper.EnsureActiveActivity(player, sync);
        if (act == null)
            return FishingStateHelper.Error("ui.TxtNotOpen");

        var unlockNum = FishingStateHelper.GetUnlockNum(player);
        var batches = new JsonArray();
        var seen = new HashSet<uint>();
        var hadInsufficient = false;

        foreach (var rawId in req.IdList)
        {
            if (rawId <= 0)
                continue;

            var awardId = (uint)rawId;
            if (!seen.Add(awardId))
                continue;

            if (!GameData.FishingRikiAwardData.TryGetValue(awardId, out var cfg) || cfg.Rewards.Count == 0)
                continue;

            if (FishingStateHelper.HasRikiAwardClaimed(player, awardId))
                continue;

            if (unlockNum < cfg.Point)
            {
                hadInsufficient = true;
                continue;
            }

            FishingStateHelper.MarkRikiAwardClaimed(player, awardId, sync);

            var batch = new JsonArray();
            foreach (var item in cfg.Rewards)
            {
                if (await VirCaptureRewardHelper.GrantItemRewardAsync(player, sync, item))
                    batch.Add(new JsonArray((int)item[0], (int)item[1], (int)item[2], (int)item[3], (int)item[4]));
            }

            if (batch.Count > 0)
                batches.Add(batch);
        }

        if (batches.Count == 0)
            return FishingStateHelper.Error(hadInsufficient ? "tip.star_not_enough" : "error.BadParam");

        VirCaptureRewardHelper.Save(player);

        var response = new JsonObject
        {
            ["tbRewards"] = batches
        };

        return CallGSResult.Ok(response.ToJsonString(), sync);
    }
}

public sealed class FishingCollectAwardParam
{
    [JsonPropertyName("nId")]
    public int Id { get; set; }

    [JsonPropertyName("tbIdList")]
    public List<int>? IdList { get; set; }
}
