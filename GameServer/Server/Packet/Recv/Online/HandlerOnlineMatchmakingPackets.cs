using System.Text.Json;
using MikuSB.Configuration;
using MikuSB.GameServer.Server.CallGS;
using MikuSB.Proto;
using MikuSB.Util;

namespace MikuSB.GameServer.Server.Packet.Recv.Online;

/// <summary>
/// Handles ReqMatch(301) sent by Online.MatchSwitch(bState) when clicking the matchmaking toggle.
/// Always replies with RspMatch(302) first so the client's UI.ShowConnection() spinner closes,
/// then dispatches based on ServerOption.OnlineMatchmakingMode:
/// - "SoloFallback" (default): immediately starts the solo level via NtfOnlineStart.
/// - "RejectWithTip": resets the match toggle and shows a tip on the client.
/// - "P2PLan": reserved for future P2P matchmaking pool.
/// </summary>
[Opcode(CmdIds.ReqMatch)]
public class HandlerReqMatch : Handler
{
    private static readonly Logger Logger = new("ReqMatch");

    public override async Task OnHandle(Connection connection, byte[] data, ushort seqNo)
    {
        var values = OnlineRoomService.Varints(data);
        var bState = values.Count > 0 ? values[0] : 0;
        var mode = ConfigManager.Config.ServerOption.OnlineMatchmakingMode ?? "SoloFallback";

        Logger.Info($"ReqMatch: {data.Length} byte(s) [{Convert.ToHexString(data)}] " +
                    $"bState={bState} mode={mode} onlineId={connection.OnlineRoomId}");

        // Always close the client's UI.ShowConnection() spinner first.
        await connection.SendPacket(CmdIds.RspMatch);

        if (mode.Equals("P2PLan", StringComparison.OrdinalIgnoreCase))
        {
            // TODO(P2P): enqueue into P2P matchmaking pool and push NtfOnlineState(1035) updates.
            var ntf = new NtfOnlineState
            {
                RoomId = 1,
                Onlineid = connection.OnlineRoomId,
                Matchflag = bState != 0 ? 2u : 1u,
                Nowtime = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            };
            ntf.Stateflag.Add(1u);
            await connection.SendPacket(CmdIds.NtfOnlineState, ntf);
            return;
        }

        if (mode.Equals("RejectWithTip", StringComparison.OrdinalIgnoreCase))
        {
            if (bState != 0)
            {
                var lua = "if UI ~= nil then UI.Call2([[Formation]], [[CallOnlineFunction]], [[SetCheckBtnState]], false) UI.ShowTip([[tip.not_open]]) end";
                var payload = JsonSerializer.Serialize(new { code = lua });
                await CallGSRouter.SendScript(connection, "GM", payload);
            }
            return;
        }

        // SoloFallback (default)
        if (bState == 0)
        {
            Logger.Info("ReqMatch cancel in SoloFallback mode; ack only.");
            return;
        }

        if (connection.OnlineRoomStarted || connection.Player is null)
        {
            Logger.Info($"ReqMatch SoloFallback skipped: started={connection.OnlineRoomStarted}, hasPlayer={connection.Player is not null}.");
            return;
        }

        var decision = OnlineRoomService.DecideRoomAddress(connection, out var roomAddr);
        if (decision != OnlineRoomService.RoomAddressDecision.Send)
        {
            Logger.Warn($"ReqMatch SoloFallback: room address decision is {decision} for onlineId={connection.OnlineRoomId}; staying in lobby.");
            return;
        }

        connection.OnlineRoomStarted = true;
        await OnlineRoomService.PushRoomRoster(connection);
        await OnlineRoomService.ApplyOnlineLevel(connection);
        Logger.Info($"ReqMatch SoloFallback: sending NtfOnlineStart RoomId=1 RoomAddr='{roomAddr}'.");
        await connection.SendPacket(CmdIds.NtfOnlineStart, new NtfOnlineStart { RoomId = 1, RoomAddr = roomAddr });
    }
}

/// <summary>
/// Handles ReqOnlineRecruit(329) when clicking the world-channel recruit button.
/// </summary>
[Opcode(CmdIds.ReqOnlineRecruit)]
public class HandlerReqOnlineRecruit : Handler
{
    private static readonly Logger Logger = new("ReqOnlineRecruit");

    public override async Task OnHandle(Connection connection, byte[] data, ushort seqNo)
    {
        Logger.Info($"ReqOnlineRecruit: {data.Length} byte(s) [{Convert.ToHexString(data)}] onlineId={connection.OnlineRoomId}");
        await connection.SendPacket(CmdIds.RspOnlineRecruit);
        // TODO(P2P): in P2PLan mode, broadcast NtfOnlineRecruit(1044) to connected peers.
    }
}

/// <summary>
/// Handles ReqOnlineChat(327) for room chat messages.
/// </summary>
[Opcode(CmdIds.ReqOnlineChat)]
public class HandlerReqOnlineChat : Handler
{
    private static readonly Logger Logger = new("ReqOnlineChat");

    public override async Task OnHandle(Connection connection, byte[] data, ushort seqNo)
    {
        Logger.Info($"ReqOnlineChat: {data.Length} byte(s) [{Convert.ToHexString(data)}] onlineId={connection.OnlineRoomId}");
        await connection.SendPacket(CmdIds.RspOnlineChat);
        // TODO(P2P): in P2PLan mode, forward NtfOnlineChat(1043) to room members.
    }
}

/// <summary>
/// Handles ReqRoomStart(2001) for in-room ready/start confirmation.
/// </summary>
[Opcode(CmdIds.ReqRoomStart)]
public class HandlerReqRoomStart : Handler
{
    private static readonly Logger Logger = new("ReqRoomStart");

    public override async Task OnHandle(Connection connection, byte[] data, ushort seqNo)
    {
        Logger.Info($"ReqRoomStart: {data.Length} byte(s) [{Convert.ToHexString(data)}] onlineId={connection.OnlineRoomId}");
        await connection.SendPacket(CmdIds.RspRoomStart, new RspRoomStart());
    }
}
