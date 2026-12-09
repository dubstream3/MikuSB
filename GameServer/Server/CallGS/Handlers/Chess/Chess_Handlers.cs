using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.GameServer.Game.Chess;
using MikuSB.Proto;
using MikuSB.Util;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Chess;

// DLC1 board (chess.txt ID 1) and the shared "enter a board / fight a board fight" entry points.
//
// The three CheckOpenAct handlers in this family all answer the same shape:
//   { bOpen, nId, nBeginTime, nEndTime }
// nId decides which UI the client opens (ChessLogic.lua:151-157: 2/4 -> Richman, else ChessActivity;
// RichmanLogic.lua:418-419 only accepts 2/4; RichManLoveLogic.lua:462 only accepts 3). The two time
// fields must be supplied *together* -- the client only overwrites its own tbTimeConf row when all
// three of nId/nBeginTime/nEndTime are present (ChessLogic.lua:146-150), otherwise the stale config
// window keeps the board locked.
[CallGSApi("ChessLogic_CheckOpenAct")]
public class ChessLogic_CheckOpenAct : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // 灯火照途明 is chess.txt row 1 (maps dlc1/1..6) and this entry point is only reachable from
        // ChessLogic.CheckOpenAct. The bundled resource snapshot still carries row 1's 2022-2023 window,
        // while the 3.6 client ships [202601010400]-[203012310400] (verified with LoadCsv in-game), so
        // SelectActivity(now, 4, 2, 1) skipped row 1 and answered with the 2025 Richman row -- the client
        // then opened Richman (nId 4) instead of the board. Pin row 1 here and reply the era window.
        var row = ChessActivityService.Row(1) ?? ChessActivityService.SelectActivity(DateTime.Now, 4, 2);
        if (row == null)
            return Task.FromResult(CallGSResult.Ok(new JsonObject { ["bOpen"] = false }));

        // The attribute has to ride on the same reply: the client reads ChessLogic.GetOpenID() when the
        // board UI builds its map list, so a silent Set() would leave it on the previous activity id.
        var sync = new NtfSyncPlayer();
        if (player != null && player.Attributes.GetValue(AttrIds.Chess.Gid, AttrIds.Chess.ActivitySid) != row.Id)
        {
            var attr = player.Attributes.Set(AttrIds.Chess.Gid, AttrIds.Chess.ActivitySid, row.Id);
            player.Attributes.SyncTo(sync, attr);
        }

        return Task.FromResult(CallGSResult.Ok(new JsonObject
        {
            ["bOpen"] = true,
            ["nId"] = row.Id,
            ["nBeginTime"] = now - 3600,
            ["nEndTime"] = now + 30L * 24 * 60 * 60
        }, sync));
    }
}

// 3 fixed slots, each [itemId, isTrial]; an empty slot is the one element array [0]
// (ChessLogic.lua:300-318). The reply body is not read at all (only CloseConnection), so the state
// only has to survive into ChessLogic.GetLineup, which json.decodes (12, 51) and walks it with pairs
// (ChessLogic.lua:270-285).
[CallGSApi("ChessLogic_ChangeFormation")]
public class ChessLogic_ChangeFormation : CallGSHandler<ChessFormationParam>
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, ChessFormationParam request)
    {
        var player = context.Connection.Player;
        if (player == null)
            return Task.FromResult(CallGSResult.Error("error.BadParam"));

        var raw = request.Formation?.ToJsonString() ?? "[]";
        var sync = new NtfSyncPlayer();
        var attr = player.Attributes.SetString(AttrIds.Chess.Gid, AttrIds.Chess.TeamInfoSid, raw);
        player.Attributes.SyncTo(sync, attr);

        return Task.FromResult(CallGSResult.Ok(new JsonObject(), sync));
    }
}

// ChessLogic.lua:163-185: the callback reads nId/nMapId and then dereferences GetMapConf() without a
// nil check, so this handler must always answer with the echoed pair -- an error reply turns into a
// Lua exception inside the board UI.
[CallGSApi("ChessLogic_EnterMap")]
public class ChessLogic_EnterMap : CallGSHandler<ChessEnterMapParam>
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, ChessEnterMapParam request)
    {
        var player = context.Connection.Player;
        NtfSyncPlayer? sync = null;
        if (player != null && player.Attributes.GetValue(AttrIds.Chess.Gid, AttrIds.Chess.OperationFinishSid) == 0)
        {
            sync = new NtfSyncPlayer();
            var attr = player.Attributes.Set(AttrIds.Chess.Gid, AttrIds.Chess.OperationFinishSid, 1);
            player.Attributes.SyncTo(sync, attr);
            DatabaseHelper.SaveDatabaseType(player.Data);
        }

        return Task.FromResult(CallGSResult.Ok(new JsonObject
        {
            ["nId"] = request.Id,
            ["nMapId"] = request.MapId
        }, sync));
    }
}

// Board fights go through the normal level pipeline: Client.Req_EnterLevel -> Chess_EnterLevel just
// needs to hand back a seed (ChessClient.lua:487-491); the settlement arrives later as
// 'Chess_LevelSettlement' through Chapter_DealLevelSettlement.
[CallGSApi("Chess_EnterLevel")]
public class Chess_EnterLevel : CallGSHandler<ChessEnterLevelParam>
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, ChessEnterLevelParam request)
    {
        return Task.FromResult(CallGSResult.Ok(new JsonObject
        {
            ["nSeed"] = ChessActivityService.NewSeed()
        }));
    }
}

// No s2c registration in the whole script tree (ChessClient.lua:518-529 only sends), so answering
// would make Misc/S2C.lua:29-36 raise "cmd not found".
[CallGSApi("Chess_LevelFail")]
public class Chess_LevelFail : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param) =>
        Task.FromResult(CallGSResult.NoResponse());
}

// Fire-and-forget map save notification sent by ChessData:C2S_OnMapSave (ChessData.lua:578);
// board state itself is already persisted via SetStrAttribute, and there is no s2c.Register.
// Also mark each saved mapId as entered in (12, 2) so map intro/new flags stay persisted.
[CallGSApi("chess.apply_on_map_save")]
public class Chess_ApplyOnMapSave : CallGSHandler<ChessOnMapSaveParam>
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, ChessOnMapSaveParam request)
    {
        var player = context.Connection.Player;
        if (player != null && request.MapIds != null)
        {
            var sync = new NtfSyncPlayer();
            var dirty = false;
            foreach (var node in request.MapIds)
            {
                if (node is JsonValue val && val.TryGetValue(out uint mapId) && mapId > 0 && !ChessActivityService.IsMapEntered(player, mapId))
                {
                    ChessActivityService.SetMapEntered(player, mapId, sync);
                    dirty = true;
                }
            }

            if (dirty)
            {
                DatabaseHelper.SaveDatabaseType(player.Data);
                await player.SendPacket(CmdIds.NtfSyncAttr, sync);
            }
        }

        return CallGSResult.NoResponse();
    }
}

// ChessData:SetMapComplete (ChessData.lua:519): no s2c.Register, persist map entered flag.
[CallGSApi("chess.apply_map_complete")]
public class Chess_ApplyMapComplete : CallGSHandler<ChessMapCompleteParam>
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, ChessMapCompleteParam request)
    {
        var player = context.Connection.Player;
        if (player != null && request.MapId > 0 && !ChessActivityService.IsMapEntered(player, request.MapId))
        {
            var sync = new NtfSyncPlayer();
            ChessActivityService.SetMapEntered(player, request.MapId, sync);
            DatabaseHelper.SaveDatabaseType(player.Data);
            await player.SendPacket(CmdIds.NtfSyncAttr, sync);
        }

        return CallGSResult.NoResponse();
    }
}

// ChessData:SetReward (ChessData.lua:483-501): request is "chess.apply_get_reward" while the
// client listens on "chess.get_reward_callback" and invokes ChessData.SetRewardCallback().
[CallGSApi("chess.apply_get_reward")]
public class Chess_ApplyGetReward : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param) =>
        Task.FromResult(CallGSResult.Ok(new JsonArray(), api: "chess.get_reward_callback"));
}

// Telemetry log from ChessClient:WriteOperationLog (ChessClient.lua:561); no s2c.Register.
[CallGSApi("chess.client_operation_log")]
public class Chess_ClientOperationLog : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param) =>
        Task.FromResult(CallGSResult.NoResponse());
}

public sealed class ChessOnMapSaveParam
{
    [JsonPropertyName("tbMapId")] public JsonArray? MapIds { get; set; }
    [JsonPropertyName("activityId")] public uint ActivityId { get; set; }
    [JsonPropertyName("activityType")] public uint ActivityType { get; set; }
    [JsonPropertyName("moduleName")] public string? ModuleName { get; set; }
}

public sealed class ChessMapCompleteParam
{
    [JsonPropertyName("activityId")] public uint ActivityId { get; set; }
    [JsonPropertyName("activityType")] public uint ActivityType { get; set; }
    [JsonPropertyName("mapId")] public uint MapId { get; set; }
    [JsonPropertyName("QuitGame")] public JsonNode? QuitGame { get; set; }
}

public sealed class ChessFormationParam
{
    [JsonPropertyName("tbFormation")] public JsonNode? Formation { get; set; }
}

public sealed class ChessEnterMapParam
{
    [JsonPropertyName("nId")] public uint Id { get; set; }
    [JsonPropertyName("nMapId")] public uint MapId { get; set; }
}

public sealed class ChessEnterLevelParam
{
    [JsonPropertyName("activityId")] public uint ActivityId { get; set; }
    [JsonPropertyName("activityType")] public uint ActivityType { get; set; }
    [JsonPropertyName("moduleName")] public string? Module { get; set; }
    [JsonPropertyName("fightId")] public uint FightId { get; set; }
    [JsonPropertyName("nTeamID")] public uint TeamId { get; set; }
    [JsonPropertyName("tbLog")] public JsonNode? Log { get; set; }
}
