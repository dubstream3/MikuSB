using System.Text.Json.Nodes;
using MikuSB.GameServer.Game.Rogue3D;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;

// Resets the in-progress Rogue3D season (迭战模式) run and lineup state.
// Client: DLC/Rogue3D/Rogue3DLogic.lua:1679 Req_SeasonLevelReset -> UI.Call2('RogueEvent', 'OnRspReset', ret)
[CallGSApi("Rogue3D_SeasonLevelReset")]
public class Rogue3D_SeasonLevelReset : CallGSHandler
{
    private const uint SeasonDiffId = 100;

    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        await Rogue3DLineupHelper.EnsureModeLineupsAsync(player, sendPacket: true);
        var sync = player.Rogue3DManager.ResetSeasonLevel();
        var rsp = new JsonObject
        {
            ["tbLevelAward"] = new JsonArray(),
            ["tbMonsterDropRiki"] = new JsonArray(),
            ["nDiffId"] = SeasonDiffId
        };
        return CallGSResult.Ok(rsp.ToJsonString(), sync);
    }
}
