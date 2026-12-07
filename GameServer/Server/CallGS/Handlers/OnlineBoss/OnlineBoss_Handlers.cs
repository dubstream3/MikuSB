using System.Text.Json.Nodes;
using MikuSB.Util;

namespace MikuSB.GameServer.Server.CallGS.Handlers.OnlineBoss;

// OnlineBoss (凛铁交锋 / 联机首领) level entry and reward handlers.
// Client: Launch/OnlineBoss/OnlineBoss.lua:550-667.

[CallGSApi("OnlineBoss_EnterLevel")]
public class OnlineBoss_EnterLevel : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var seed = (uint)Random.Shared.NextInt64(1, int.MaxValue);
        Logger.GetByClassName().Info($"OnlineBoss enter level with seed {seed} for uid={context.Connection.Player?.Uid}.");
        var rsp = new JsonObject { ["nSeed"] = seed };
        return Task.FromResult(CallGSResult.Ok(rsp.ToJsonString()));
    }
}

[CallGSApi("OnlineBoss_LevelFail")]
public class OnlineBoss_LevelFail : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        // Client does not register s2c callback for OnlineBoss_LevelFail.
        return Task.FromResult(CallGSResult.NoResponse());
    }
}

[CallGSApi("OnlineBoss_DamageAward")]
public class OnlineBoss_DamageAward : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var rsp = new JsonObject { ["tbAwardList"] = new JsonArray() };
        return Task.FromResult(CallGSResult.Ok(rsp.ToJsonString()));
    }
}
