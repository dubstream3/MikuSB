using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Proto;
using MikuSB.Util;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Guide;

// Guide/Guide.lua sends 1 for a beginner and 2 for a returning player. Its callback closes GuideClassify.
[CallGSApi("GuideLogic_SetBeginner")]
public sealed class GuideLogic_SetBeginner : CallGSHandler
{
    private static readonly Logger Logger = new("Guide");

    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var body = string.IsNullOrWhiteSpace(param) ? null : JsonNode.Parse(param) as JsonObject;
        var type = body?["nType"] is JsonValue value && value.TryGetValue<uint>(out var requested) && requested == 2
            ? 2u : 1u;
        var player = context.Player;
        var attr = player.Attributes.Set(AttrIds.Guide.BeginnerGroupId, 1, type);
        DatabaseHelper.UpdateInstance(player.Data);
        Logger.Info($"Set beginner classification to {type} for uid={player.Uid}.");

        var sync = new NtfSyncPlayer();
        player.Attributes.SyncTo(sync, attr);
        return Task.FromResult(CallGSResult.Ok(new JsonObject(), sync));
    }
}
