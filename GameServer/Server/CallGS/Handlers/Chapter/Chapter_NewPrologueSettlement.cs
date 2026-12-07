using System.Text.Json.Nodes;
using MikuSB.GameServer.Server.CallGS;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Chapter;

/// <summary>
/// Handles direct <c>CallGS("Chapter_NewPrologueSettlement", ...)</c> calls sent when
/// <c>bWaitServer == false</c> during seamless prologue transitions
/// (<c>Launch/Chapter/Chapter.lua:1136-1170</c>). When <c>bWaitServer == true</c>, the client
/// routes through <c>Reconnect.Send_SettleInfo</c> → <see cref="Chapter_DealLevelSettlement"/>,
/// which shares the exact same settlement payload builder.
/// </summary>
[CallGSApi("Chapter_NewPrologueSettlement")]
public sealed class Chapter_NewPrologueSettlement : CallGSHandler<JsonNode>
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, JsonNode request)
    {
        var (payload, sync) = await Chapter_DealLevelSettlement.HandleNewPrologueSettlementAsync(context.Player, request);
        return CallGSResult.Ok(payload, sync);
    }
}
