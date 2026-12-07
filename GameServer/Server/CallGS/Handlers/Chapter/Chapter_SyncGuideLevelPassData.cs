using System.Text.Json.Nodes;
using MikuSB.Proto;
using MikuSB.GameServer.Server.CallGS;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Chapter;

[CallGSApi("Chapter_SyncGuideLevelPassData")]
public class Chapter_SyncGuideLevelPassData : CallGSHandler<JsonNode>
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, JsonNode request)
    {
        if (context.Player.QuestManager.SyncGuideLevelPassData(request, out var sync) && sync != null)
            await context.Connection.SendPacket(CmdIds.NtfSyncAttr, sync);

        return CallGSResult.NoResponse();
    }
}
