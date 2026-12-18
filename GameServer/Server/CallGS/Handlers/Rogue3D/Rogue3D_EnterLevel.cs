using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;

// Enters the Rogue3D level. Sets EnterFlagSid (124, 8) = 1 and returns a random seed.
// param: {"nDiffId", "nTeamID", "tbTeam", "tbBuffList", "tbLog"}
// Response: {"nSeed": int}
[CallGSApi("Rogue3D_EnterLevel")]
public class Rogue3D_EnterLevel : CallGSHandler
{
    private static readonly Random Random = new();

    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var sync = new NtfSyncPlayer();
        var enterAttr = player.Attributes.Set(AttrIds.Rogue3D.Gid, AttrIds.Rogue3D.EnterFlagSid, 1);
        player.Attributes.SyncTo(sync, enterAttr);
        DatabaseHelper.SaveDatabaseType(player.Data);

        var seed = Random.Next(1, 1_000_000_000);
        return Task.FromResult(CallGSResult.Ok($"{{\"nSeed\":{seed}}}", sync));
    }
}
