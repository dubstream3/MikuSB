using MikuSB.GameServer.Game.BossPvp;

namespace MikuSB.GameServer.Server.CallGS.Handlers.BossPvp;

[CallGSApi("BossPvpLogic_GetReward")]
public class BossPvpLogic_GetReward : CallGSHandler
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var (response, sync) = await BossPvpService.HandleGetRewardAsync(context.Connection.Player!, param);
        return CallGSResult.Ok(response.ToJsonString(), sync);
    }
}
