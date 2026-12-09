using MikuSB.Database;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.Packet.Recv.Login;

[Opcode(CmdIds.NtfSetStrAttr)]
public class HandlerNtfSetStrAttr : Handler
{
    public override async Task OnHandle(Connection connection, byte[] data, ushort seqNo)
    {
        var req = NtfSetStrAttr.Parser.ParseFrom(data);
        var player = connection.Player;
        if (player == null)
            return;

        var attr = player.Attributes.SetString(req.Gid, req.Sid, req.Val);
        DatabaseHelper.SaveDatabaseType(player.Data);
        var sync = new NtfSyncPlayer();
        player.Attributes.SyncTo(sync, attr);
        await player.SendPacket(CmdIds.NtfSyncAttr, sync);

        await player.OnHeartBeat();
    }
}
