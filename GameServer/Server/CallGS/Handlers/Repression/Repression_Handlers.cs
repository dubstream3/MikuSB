using System.Text.Json.Nodes;
using MikuSB.Util;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Repression;

// Repression (冰原哨所 / Repression2..4) CallGS handler suite.
// Client: Launch/Repression/Repression_Chapter.lua:871-1178.

[CallGSApi("Repression_Chapter_EnterLevel")]
public class Repression_Chapter_EnterLevel : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var seed = (uint)Random.Shared.NextInt64(1, int.MaxValue);
        Logger.GetByClassName().Info($"Repression enter level with seed {seed} for uid={context.Connection.Player?.Uid}.");
        var rsp = new JsonObject { ["nSeed"] = seed };
        return Task.FromResult(CallGSResult.Ok(rsp.ToJsonString()));
    }
}

[CallGSApi("Repression_Chapter_LevelFail")]
public class Repression_Chapter_LevelFail : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        // Client does not register s2c callback for Repression_Chapter_LevelFail.
        return Task.FromResult(CallGSResult.NoResponse());
    }
}

[CallGSApi("Repression_Chapter_FirstEnter")]
public class Repression_Chapter_FirstEnter : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        return Task.FromResult(CallGSResult.NoResponse());
    }
}

[CallGSApi("Repression_Chapter_Difficult_Select")]
public class Repression_Chapter_Difficult_Select : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        return Task.FromResult(CallGSResult.Ok("{}"));
    }
}

[CallGSApi("Repression_Chapter_LevelScoreSelect")]
public class Repression_Chapter_LevelScoreSelect : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        return Task.FromResult(CallGSResult.Ok("{}"));
    }
}

[CallGSApi("Repression_Chapter_ResetLevel")]
public class Repression_Chapter_ResetLevel : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        return Task.FromResult(CallGSResult.Ok("{}"));
    }
}

[CallGSApi("Repression_Chapter_STAR_AWARD")]
public class Repression_Chapter_STAR_AWARD : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var rsp = new JsonObject { ["tbAwardList"] = new JsonArray() };
        return Task.FromResult(CallGSResult.Ok(rsp.ToJsonString()));
    }
}

[CallGSApi("Repression_ChangeFormation")]
public class Repression_ChangeFormation : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        return Task.FromResult(CallGSResult.Ok("{}"));
    }
}
