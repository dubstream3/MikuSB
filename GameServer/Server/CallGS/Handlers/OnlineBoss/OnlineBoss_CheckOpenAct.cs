using MikuSB.Data;
using MikuSB.GameServer.Game.Dlc;
using MikuSB.Proto;
using MikuSB.Util;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.OnlineBoss;

// 联机首领 entry point. Client: Launch/OnlineBoss/OnlineBoss.lua:470 CheckOpenAct ->
// CallGS("OnlineBoss_CheckOpenAct"); s2c (:476) copies nStartTime/nEndTime (and optionally nAwardTime,
// nRankTime, tbLevel, tbOnline) over OnlineBoss.tbTimeList[nId], sets LaunchType.OnlineBoss and opens
// OnlineBoss.GetCurUI() (the row's sUIName, "OnlineBoss"). Row ids are the table slots the DLC mains
// read: DLC 3 BossOnline -> OnlineBoss.GetLocalConfig()/[1] (nOnlineLevel 5), DLC 4 Online ->
// OnlineBoss.GetConfig(2)/[2]. The boss fight data layer is not implemented yet; only the entry
// handshake is served, and nAwardTime is left to the client row the patch already stamped.
// Request: {} (no parameters)
// Response: { bOpen: true, nId, nStartTime, nEndTime } with unix seconds
[CallGSApi("OnlineBoss_CheckOpenAct")]
public class OnlineBoss_CheckOpenAct : CallGSHandler
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        // Row ids follow the client table layout: OnlineBoss.tbTimeList[1] is the DLC 3 boss
        // (nOnlineLevel 5), [2] DLC 4 (8), [3] DLC 5 (9), [4] DLC 6 (14), and the file keeps one row per
        // later DLC up to DLC 11 ([9]). DLC 3..6 read a literal id (umg_dlc3_main GetLocalConfig,
        // umg_dlc4_main GetConfig(2), umg_dlc5_main:118 GetConfig(3), umg_dlc6_main:122 GetConfig(4));
        // DLC 7..11 pass self.FunConfigID.Online, whose inline comment names the same file and whose
        // value is 5..9 (umg_dlc7_main.lua:21 ... umg_dlc11_main.lua:22). Both spell row = era - 2, so
        // every era that owns a row in dlc/onlineboss/timelist.txt is served here.
        var pinnedId = DlcRuntimeOverrides.EffectiveDlcId;
        uint rowId = pinnedId >= 3 && pinnedId <= 11
            ? pinnedId - 2
            : pinnedId == 23
                ? 10u
                : 0u;

        if (rowId == 0)
        {
            Logger.GetByClassName().Warn($"No online boss table row for DLC {pinnedId}.");
            return CallGSResult.Ok("{\"bOpen\":false}");
        }

        var (start, end) = DlcRuntimeOverrides.Window();

        Logger.GetByClassName().Info(
            $"Opening online boss row {rowId} of DLC {pinnedId} for uid={context.Connection.Player?.Uid}.");

        // OnlineBoss.GetActId() (:226) reads the served period from (120, 1) and GetLocalConfig()/
        // GetCurConfig() (:161) fall back to the first row whose window is open, so the row the client
        // then uses for level/rank lookups has to be the row this reply opened.
        var player = context.Connection.Player;
        var sync = new NtfSyncPlayer();
        if (player != null &&
            player.Attributes.GetValue(AttrIds.OnlineBoss.Gid, AttrIds.OnlineBoss.ActivitySid) != rowId)
        {
            var attr = player.Attributes.Set(AttrIds.OnlineBoss.Gid, AttrIds.OnlineBoss.ActivitySid, rowId);
            player.Attributes.SyncTo(sync, attr);
            Database.DatabaseHelper.SaveDatabaseType(player.Data);
        }

        await MikuSB.GameServer.Server.Packet.Recv.Login.HandlerReqLogin.SendClientPatch(
            context.Connection,
            nameof(DlcClientPatches.OnlineBossBossIdFix),
            DlcClientPatches.OnlineBossBossIdFix);

        var response = new JsonObject
        {
            ["bOpen"] = true,
            ["nId"] = rowId,
            ["nStartTime"] = start,
            ["nEndTime"] = end
        };

        return CallGSResult.Ok(response.ToJsonString(), sync);
    }
}
