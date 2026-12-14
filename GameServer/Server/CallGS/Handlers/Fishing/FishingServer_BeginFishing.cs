using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Proto;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Fishing;

/// <summary>
/// Starts a fishing attempt at a node (Fishing.lua:790-795, 991-1003).
/// Client expects lowercase <c>nfishid</c> in the response to enter the bite/QTE flow.
/// </summary>
[CallGSApi("FishingServer_BeginFishing")]
public class FishingServer_BeginFishing : CallGSHandler<FishingBeginParam>
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, FishingBeginParam req)
    {
        var player = context.Connection.Player!;
        if (req == null || req.NodeId <= 0)
            return Task.FromResult(FishingStateHelper.Error("error.BadParam"));

        var nodeId = (uint)req.NodeId;
        if (!GameData.FishingNodeData.TryGetValue(nodeId, out var node))
            return Task.FromResult(FishingStateHelper.Error("error.BadParam"));

        var sync = new NtfSyncPlayer();
        FishingStateHelper.EnsureActiveActivity(player, sync);

        if (node.Times >= 0)
        {
            var usedTimes = FishingStateHelper.GetNodeSuccessTimes(player, nodeId);
            if (usedTimes >= (uint)node.Times)
                return Task.FromResult(FishingStateHelper.Error("error.BadParam", sync));
        }

        var (curLevel, _, _) = FishingStateHelper.GetCurrentLevel(player);
        if (node.FishingLevel > 0 && curLevel < node.FishingLevel)
            return Task.FromResult(FishingStateHelper.Error("tip.star_not_enough", sync));

        var baitId = req.SelectBait > 0 ? (uint)req.SelectBait : 0u;
        var baitCost = node.BaitCost;
        if (baitCost > 0)
        {
            if (baitId == 0)
                return Task.FromResult(FishingStateHelper.Error("ui.TxtVircaptureBaitInsufficient", sync));

            var baitSid = AttrIds.Currency.GetSid(baitId);
            if (player.Attributes.GetValue(AttrIds.CurrencyGid, baitSid) < baitCost)
                return Task.FromResult(FishingStateHelper.Error("ui.TxtVircaptureBaitInsufficient", sync));
        }

        var fish = FishingStateHelper.RollFishForNode(node, baitId);
        if (fish == null)
            return Task.FromResult(FishingStateHelper.Error("error.BadParam", sync));

        FishingStateHelper.SetPendingSession(
            player.Uid,
            new PendingFishingSession(nodeId, fish.Id, baitId, baitCost, DateTime.UtcNow));

        if (sync.Custom.Count > 0)
            DatabaseHelper.SaveDatabaseType(player.Data);

        var response = new JsonObject
        {
            ["nfishid"] = fish.Id
        };

        return Task.FromResult(CallGSResult.Ok(response.ToJsonString(), sync.Custom.Count > 0 ? sync : null));
    }
}

public sealed class FishingBeginParam
{
    [JsonPropertyName("nNodeID")]
    public int NodeId { get; set; }

    [JsonPropertyName("nSelectBait")]
    public int SelectBait { get; set; }
}
