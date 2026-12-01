using MikuSB.Data;
using MikuSB.GameServer.Game.Dlc;
using MikuSB.Proto;
using MikuSB.Util;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.DarkZone;

// 深渊 / Explore entry point. The client asks for the current act right before opening the UI
// (Challenge/DarkZone/DarkZone.lua:987 DarkZone.CheckOpenAct -> me:CallGS("DarkZone_CheckOpenAct"))
// and its s2c callback (:994) copies nBeginTime/nEndTime over DarkZone.tbTimeConf[nId], then opens
// DarkZone.GetCurMainUI() - which reads the same table (:2412) and picks "Explore" for nExType 1,
// "DarkZoneMain" otherwise. Row ids are the client's own table slots: DLC 2 runs 暮色行动 as [1]
// (2023-08, nExType 0), DLC 3 as [2] (nExType 1). There is no dark-zone data layer on the server yet,
// so this only answers the entry handshake; the inner requests still reply ui.TxtNotOpen.
// Request: {} (no parameters)
// Response: { bOpen: true, nId, nBeginTime, nEndTime } with unix seconds
[CallGSApi("DarkZone_CheckOpenAct")]
public class DarkZone_CheckOpenAct : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var pinnedId = DlcRuntimeOverrides.EffectiveDlcId;
        uint rowId = pinnedId switch
        {
            2 => 1u,
            3 => 2u,
            _ => 0u
        };

        if (rowId == 0)
        {
            Logger.GetByClassName().Warn($"No dark zone table row for DLC {pinnedId}.");
            return Task.FromResult(CallGSResult.Ok("{\"bOpen\":false}"));
        }

        var (start, end) = DlcRuntimeOverrides.Window();

        Logger.GetByClassName().Info(
            $"Opening dark zone row {rowId} of DLC {pinnedId} for uid={context.Connection.Player?.Uid}.");

        // DarkZone.GetCurMainUI() (DarkZone.lua:2412) picks Explore vs DarkZoneMain from the row that
        // GetTimeConf() hands back, and GetTimeConf prefers the act attribute (:479) over the table.
        // Writing the served row into it keeps the s2c path aligned with the reply row (the patch also
        // pins GetTimeConf for the era; this keeps every other DarkZone.read of the attribute honest,
        // e.g. DarkZone.GetActivityId at :854).
        var player = context.Connection.Player;
        var sync = new NtfSyncPlayer();
        if (player != null)
        {
            if (player.Attributes.GetValue(AttrIds.DarkZone.Gid, AttrIds.DarkZone.ActivityIdSid) != rowId)
            {
                var attr = player.Attributes.Set(AttrIds.DarkZone.Gid, AttrIds.DarkZone.ActivityIdSid, rowId);
                player.Attributes.SyncTo(sync, attr);
            }

            // DarkZone.CheckLevelTime (DarkZone.lua:971-985) reads GetBits(tbData.nLevelID, 16, 31)
            // from StrAttribute(16, fightDataSid) and rejects entry unless it equals levelConf.nId (1).
            // Seed a valid period-1 template array for each level of the served act when empty/mismatched.
            var levels = rowId == 1u ? new[] { 11u, 12u } : new[] { 35u };
            for (var i = 0; i < levels.Length; i++)
            {
                var fightDataSid = 2u + (uint)i;
                DarkZone_Handlers.EnsureFightDataSeed(player, levels[i], fightDataSid, sync);
            }
        }

        var response = new JsonObject
        {
            ["bOpen"] = true,
            ["nId"] = rowId,
            ["nBeginTime"] = start,
            ["nEndTime"] = end
        };

        return Task.FromResult(CallGSResult.Ok(response.ToJsonString(), sync));
    }
}
