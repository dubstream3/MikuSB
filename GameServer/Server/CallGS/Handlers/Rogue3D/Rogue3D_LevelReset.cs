using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;

// Resets the in-progress Rogue3D normal run and lineup state.
// Client: DLC/Rogue3D/Rogue3DLogic.lua:1897 Req_LevelReset -> UI.Call2('RogueEvent', 'OnRspReset', ret)
[CallGSApi("Rogue3D_LevelReset")]
public class Rogue3D_LevelReset : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var sync = context.Player.Rogue3DManager.ResetLevel();
        var rsp = new JsonObject
        {
            ["tbLevelAward"] = new JsonArray(),
            ["tbMonsterDropRiki"] = new JsonArray()
        };
        return Task.FromResult(CallGSResult.Ok(rsp.ToJsonString(), sync));
    }
}
