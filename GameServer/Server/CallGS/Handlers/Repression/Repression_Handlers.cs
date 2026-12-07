using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.GameServer.Game.Repression;
using MikuSB.Proto;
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
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var ver = RepressionService.ResolveActiveVersion(player);
        var sync = new NtfSyncPlayer();
        var attr = player.Attributes.Set(AttrIds.Repression.Gid, AttrIds.Repression.FirstEnterSid, ver);
        player.Attributes.SyncTo(sync, attr);
        DatabaseHelper.SaveDatabaseType(player.Data);

        // Client registers no s2c handler for Repression_Chapter_FirstEnter, so push NtfSyncAttr directly.
        await player.SendPacket(CmdIds.NtfSyncAttr, sync);
        Logger.GetByClassName().Info($"Repression first enter recorded ver={ver} for uid={player.Uid}.");
        return CallGSResult.NoResponse();
    }
}

[CallGSApi("Repression_Chapter_Difficult_Select")]
public class Repression_Chapter_Difficult_Select : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var req = JsonNode.Parse(string.IsNullOrWhiteSpace(param) ? "{}" : param) as JsonObject
                  ?? new JsonObject();
        var diff = ReadUInt(req["nDiff"], 1);

        var sync = new NtfSyncPlayer();
        var attr = player.Attributes.Set(AttrIds.Repression.Gid, AttrIds.Repression.DiffDotSid, diff);
        player.Attributes.SyncTo(sync, attr);
        DatabaseHelper.SaveDatabaseType(player.Data);

        Logger.GetByClassName().Info($"Repression difficulty select diff={diff} for uid={player.Uid}.");
        return Task.FromResult(CallGSResult.Ok("{}", sync));
    }

    internal static uint ReadUInt(JsonNode? node, uint fallback = 0)
    {
        if (node == null)
            return fallback;
        return uint.TryParse(node.ToString().Trim('"'), out var val) ? val : fallback;
    }

    internal static bool ReadBool(JsonNode? node)
    {
        if (node == null)
            return false;
        if (node is JsonValue val && val.TryGetValue<bool>(out var b))
            return b;
        return bool.TryParse(node.ToString().Trim('"'), out var parsed) && parsed;
    }
}

[CallGSApi("Repression_Chapter_LevelScoreSelect")]
public class Repression_Chapter_LevelScoreSelect : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var req = JsonNode.Parse(string.IsNullOrWhiteSpace(param) ? "{}" : param) as JsonObject
                  ?? new JsonObject();
        var keepNewRecord = Repression_Chapter_Difficult_Select.ReadBool(req["nType"]);

        var sync = new NtfSyncPlayer();
        var ver = RepressionService.ResolveActiveVersion(player);
        var committed = false;

        if (keepNewRecord)
        {
            committed = RepressionService.CommitBossRecord(player, ver, sync);
            if (committed)
                DatabaseHelper.SaveDatabaseType(player.Data);
        }

        Logger.GetByClassName().Info(
            $"Repression_Chapter_LevelScoreSelect keep={keepNewRecord} committed={committed} for uid={player.Uid}.");
        return Task.FromResult(CallGSResult.Ok("{}", sync.Custom.Count > 0 ? sync : null));
    }
}

[CallGSApi("Repression_Chapter_ResetLevel")]
public class Repression_Chapter_ResetLevel : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var req = JsonNode.Parse(string.IsNullOrWhiteSpace(param) ? "{}" : param) as JsonObject
                  ?? new JsonObject();
        var chapterId = Repression_Chapter_Difficult_Select.ReadUInt(req["nChapterID"]);
        var difficult = Repression_Chapter_Difficult_Select.ReadUInt(req["nDifficult"]);
        var levelId = Repression_Chapter_Difficult_Select.ReadUInt(req["nLevelID"]);

        var ver = RepressionService.ResolveActiveVersion(player);
        if ((chapterId == 0 || difficult == 0) && levelId > 0)
        {
            var found = RepressionService.FindChapterByLevel(ver, levelId);
            if (found != null)
            {
                ver = found.Aid;
                chapterId = found.Id;
                difficult = found.Difficult;
            }
        }
        else if (chapterId > 0 && difficult > 0)
        {
            var matched = RepressionService.FindChapter(ver, difficult, chapterId);
            if (matched != null)
                ver = matched.Aid;
        }

        var sync = new NtfSyncPlayer();
        RepressionService.ResetChapterRecord(player, ver, chapterId, difficult, sync);
        DatabaseHelper.SaveDatabaseType(player.Data);

        Logger.GetByClassName().Info(
            $"Repression reset chapter={chapterId} diff={difficult} ver={ver} for uid={player.Uid}.");
        return Task.FromResult(CallGSResult.Ok("{}", sync));
    }
}

[CallGSApi("Repression_Chapter_STAR_AWARD")]
public class Repression_Chapter_STAR_AWARD : CallGSHandler
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var requestedIndices = new List<uint>();
        if (JsonNode.Parse(string.IsNullOrWhiteSpace(param) ? "[]" : param) is JsonArray arr)
        {
            foreach (var token in arr)
            {
                if (token != null && uint.TryParse(token.ToString(), out var idx) && idx > 0)
                    requestedIndices.Add(idx);
            }
        }

        var ver = RepressionService.ResolveActiveVersion(player);
        var totalScore = player.Attributes.GetValue(AttrIds.Repression.Gid, AttrIds.Repression.TotalScoreSid);
        GameData.RepressionAwardsByVer.TryGetValue(ver, out var verAwards);

        var sync = new NtfSyncPlayer();
        var granted = new JsonArray();
        var maskAttr = player.Attributes.GetOrCreate(AttrIds.Repression.Gid, AttrIds.Repression.ScoreAwardSid);
        var mask = maskAttr.Val;
        var changed = false;

        foreach (var index in requestedIndices)
        {
            if (index is 0 or >= 32 || verAwards == null || index > verAwards.Count)
                continue;

            var bit = 1u << (int)index;
            if ((mask & bit) != 0)
                continue;

            var awardCfg = verAwards[(int)index - 1];
            if (totalScore < awardCfg.Score)
                continue;

            var rows = awardCfg.GetRewardRows();
            if (rows.Count > 0)
            {
                var items = await player.RewardManager.GrantConfiguredRewardsAsync(rows, sync);
                foreach (var item in items)
                    granted.Add(item?.DeepClone());
            }

            mask |= bit;
            changed = true;
        }

        if (changed)
        {
            maskAttr.Val = mask;
            player.Attributes.SyncTo(sync, maskAttr);
            DatabaseHelper.SaveDatabaseType(player.Data);
        }

        Logger.GetByClassName().Info(
            $"Repression_Chapter_STAR_AWARD ver={ver} score={totalScore} req=[{string.Join(",", requestedIndices)}] " +
            $"granted={granted.Count} mask=0x{mask:X} for uid={player.Uid}.");

        // Repression_Chapter.lua:965 triggers umg_repression*_main:UpdateAward(tbAward) -> Item.Gain(tbAward),
        // which iterates over a flat JSON array of [g, d, p, l, count] tuples.
        return CallGSResult.Ok(granted.ToJsonString(), changed || sync.Custom.Count > 0 ? sync : null);
    }
}

[CallGSApi("Repression_ChangeFormation")]
public class Repression_ChangeFormation : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var req = JsonNode.Parse(string.IsNullOrWhiteSpace(param) ? "{}" : param) as JsonObject
                  ?? new JsonObject();
        var tbFormation = req["tbFormation"] as JsonArray;

        var sync = new NtfSyncPlayer();
        RepressionService.WriteTempTeamFromFormation(player, tbFormation, sync);
        DatabaseHelper.SaveDatabaseType(player.Data);

        Logger.GetByClassName().Info($"Repression_ChangeFormation updated temp team for uid={player.Uid}.");
        return Task.FromResult(CallGSResult.Ok("{}", sync));
    }
}
