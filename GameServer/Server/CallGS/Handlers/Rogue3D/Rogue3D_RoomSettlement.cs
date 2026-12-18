using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.GameServer.Game.Riki;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;

// Called when a room is cleared. Client s2c handler is empty — acknowledge and sync monster riki.
// param: {"nNodeId": int, "tbKill": [...], "tbMonster": [...]}
[CallGSApi("Rogue3D_RoomSettlement")]
public class Rogue3D_RoomSettlement : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var sync = new NtfSyncPlayer();
        JsonNode? root = null;
        try { root = string.IsNullOrWhiteSpace(param) ? null : JsonNode.Parse(param); } catch { }

        if (root != null)
        {
            RikiUnlockService.UnlockMonsters(player, root, sync);
        }

        return Task.FromResult(CallGSResult.Ok("{}", sync.Custom.Count > 0 ? sync : null));
    }
}
