using MikuSB.GameServer.Game.Dlc;
using MikuSB.Util;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Element;

// 元素异动 / DungeonsElement entry point. Client: DLC/Element/ElementLogic.lua:852 CheckOpenAct ->
// CallGS("ElementLogic_CheckOpenAct"); s2c (:857) writes nStartTime/nEndTime into
// ElementLogic.tbActivitieCfg[tbParam.nID] - note the capital D - and opens "DungeonsElement".
// Only DLC 3 ships this mode (umg_dlc3_main.lua:66 Roguelike), and the client table has a single row
// (nID 1), so the reply pins that row. The element roguelike itself has no server data layer yet;
// only the entry handshake is served.
// Request: {} (no parameters)
// Response: { bOpen: true, nID, nStartTime, nEndTime } with unix seconds
[CallGSApi("ElementLogic_CheckOpenAct")]
public class ElementLogic_CheckOpenAct : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var pinnedId = DlcRuntimeOverrides.EffectiveDlcId;

        if (pinnedId != 3)
        {
            Logger.GetByClassName().Warn($"DLC {pinnedId} has no element roguelike table row.");
            return Task.FromResult(CallGSResult.Ok("{\"bOpen\":false}"));
        }

        var (start, end) = DlcRuntimeOverrides.Window();

        Logger.GetByClassName().Info(
            $"Opening element act 1 of DLC {pinnedId} for uid={context.Connection.Player?.Uid}.");

        var response = new JsonObject
        {
            ["bOpen"] = true,
            ["nID"] = 1u,
            ["nStartTime"] = start,
            ["nEndTime"] = end
        };

        return Task.FromResult(CallGSResult.Ok(response.ToJsonString()));
    }
}
