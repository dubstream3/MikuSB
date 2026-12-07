using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;

// Resets the in-progress Rogue3D season (迭战模式) run and lineup state.
// Client: DLC/Rogue3D/Rogue3DLogic.lua:1679 Req_SeasonLevelReset -> UI.Call2('RogueEvent', 'OnRspReset', ret)
[CallGSApi("Rogue3D_SeasonLevelReset")]
public class Rogue3D_SeasonLevelReset : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var sync = context.Player.Rogue3DManager.ResetSeasonLevel();
        var rsp = new JsonObject
        {
            ["tbLevelAward"] = new JsonArray(),
            ["tbMonsterDropRiki"] = new JsonArray()
        };
        return Task.FromResult(CallGSResult.Ok(rsp.ToJsonString(), sync));
    }
}
