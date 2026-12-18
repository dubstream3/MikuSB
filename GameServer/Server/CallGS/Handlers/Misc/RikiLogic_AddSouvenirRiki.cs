using MikuSB.Database;
using MikuSB.GameServer.Game.Riki;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

/// <summary>
/// Unlocks a souvenir riki entry when the client inspects/claims a <c>riki_souvenir_box</c> mail
/// attachment (Script/Mail/Mail.lua:423-434 sends bare integer <c>nRikiID</c>).
/// </summary>
[CallGSApi("RikiLogic_AddSouvenirRiki")]
public class RikiLogic_AddSouvenirRiki : CallGSHandler
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player;
        if (player == null || !uint.TryParse(param?.Trim().Trim('"'), out var rikiId) || rikiId == 0)
            return CallGSResult.NoResponse();

        var sync = new NtfSyncPlayer();
        if (RikiUnlockService.UnlockRikiId(player, rikiId, sync, setNewDot: true))
        {
            DatabaseHelper.SaveDatabaseType(player.Data);
            await context.Connection.SendPacket(CmdIds.NtfSyncAttr, sync);
        }

        return CallGSResult.NoResponse();
    }
}
