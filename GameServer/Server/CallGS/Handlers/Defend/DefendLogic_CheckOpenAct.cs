using MikuSB.Data;
using MikuSB.GameServer.Game.Dlc;
using MikuSB.Proto;
using MikuSB.Util;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Defend;

// 荣誉冲突 entry point. The client asks for the current act right before opening the UI
// (Challenge/Defend/Defend.lua:610 DefendLogic.CheckOpenAct -> me:CallGS("DefendLogic_CheckOpenAct"))
// and its s2c callback (:634) copies nBeginTime/nEndTime over DefendLogic.tbActConf[nId], then feeds
// tbParam.bOpen into the stored callback. Every shipped window has expired, so the pinned DLC's act
// (challenge/defend/defend_act.json DlcId == the served activity id; DLC35 -> ids 49 and 50) is answered
// with a fresh one.
// Request: {} (no parameters)
// Response: { bOpen: true, nId, nBeginTime, nEndTime } with unix seconds
[CallGSApi("DefendLogic_CheckOpenAct")]
public class DefendLogic_CheckOpenAct : CallGSHandler
{
    private const uint CurDiffSid = 8;

    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var pinnedId = DlcRuntimeOverrides.EffectiveDlcId;
        var acts = DlcRuntimeOverrides.SelectDefendActs(pinnedId);

        if (acts.Count == 0)
        {
            Logger.GetByClassName().Warn($"No challenge/defend/defend_act row for DLC {pinnedId}.");
            return Task.FromResult(CallGSResult.Ok("{\"bOpen\":false}"));
        }

        var act = acts[0];
        var (start, end) = DlcRuntimeOverrides.Window();

        Logger.GetByClassName().Info(
            $"Opening defend act {act.Id} of DLC {pinnedId} for uid={context.Connection.Player?.Uid}.");

        // Keep (10, 0) aligned with the opened act on every entry so DefendLogic.GetLevelConf()
        // never mismatches tbAct.nId ~= nActID. For legacy single-stage eras (DLC 2..7, where no
        // multi-difficulty selector exists), ensure CurDiff (10, 8) is non-zero so CheckOpenAct
        // enters DungeonsDefend directly instead of an empty DefenseDifficulty panel.
        var player = context.Connection.Player;
        var sync = new NtfSyncPlayer();
        if (player != null)
        {
            if (player.Attributes.GetValue(AttrIds.Defend.Gid, AttrIds.Defend.ActivitySid) != act.Id)
            {
                var actAttr = player.Attributes.Set(AttrIds.Defend.Gid, AttrIds.Defend.ActivitySid, act.Id);
                player.Attributes.SyncTo(sync, actAttr);
            }

            if (pinnedId >= 2 && pinnedId <= 7 &&
                player.Attributes.GetValue(AttrIds.Defend.Gid, CurDiffSid) == 0)
            {
                var diffAttr = player.Attributes.Set(AttrIds.Defend.Gid, CurDiffSid, 1);
                player.Attributes.SyncTo(sync, diffAttr);
            }
        }

        var response = new JsonObject
        {
            ["bOpen"] = true,
            ["nId"] = act.Id,
            ["nBeginTime"] = start,
            ["nEndTime"] = end
        };

        return Task.FromResult(CallGSResult.Ok(response.ToJsonString(), sync));
    }
}
