using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.GameServer.Game.Rogue3D;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;

// Resets the in-progress Rogue3D normal run and lineup state.
// Client: DLC/Rogue3D/Rogue3DLogic.lua:1897 Req_LevelReset -> UI.Call2('RogueEvent', 'OnRspReset', ret)
[CallGSApi("Rogue3D_LevelReset")]
public class Rogue3D_LevelReset : CallGSHandler
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        await Rogue3DLineupHelper.EnsureModeLineupsAsync(player, sendPacket: true);
        var curDiff = player.Attributes.GetValue(AttrIds.Rogue3D.Gid, AttrIds.Rogue3D.CurDiffSid);
        if (curDiff == 0)
            curDiff = 1;

        var sync = player.Rogue3DManager.ResetLevel();
        var rsp = new JsonObject
        {
            ["tbLevelAward"] = new JsonArray(),
            ["tbMonsterDropRiki"] = new JsonArray(),
            ["nDiffId"] = curDiff
        };
        return CallGSResult.Ok(rsp.ToJsonString(), sync);
    }
}
