using MikuSB.Enums.Player;
using MikuSB.GameServer.Game.BossPvp;
using MikuSB.Proto;

namespace MikuSB.GameServer.Command.Commands;

[CommandInfo("bosspvp", "Game.Command.BossPvp.Desc", "Game.Command.BossPvp.Usage", ["boss"], [PermEnum.Admin, PermEnum.Support])]
public class CommandBossPvp : ICommands
{
    [CommandMethod("reset")]
    public async ValueTask Reset(CommandArg arg)
    {
        if (!await arg.CheckOnlineTarget()) return;

        var player = arg.Target!.Player!;
        var sync = BossPvpService.Reset(player);
        await player.SendPacket(CmdIds.NtfSyncAttr, sync);
        await arg.SendMsg($"BossPvp reset for uid={player.Data.Uid}.");
    }
}
