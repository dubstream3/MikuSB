using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Game.Repression;
using MikuSB.Proto;
using MikuSB.Util;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Repression;

/// <summary>
/// 压抑区 / 冰原哨所 (Repression) level settlements. They go out over the shared reconnect channel
/// (Misc/Reconnect.lua Reconnect.Send_SettleInfo) as Chapter_DealLevelSettlement with
/// sCmd = "Repression_Chapter_LevelSettlement" (Launch/Repression/Repression_Chapter.lua:1008).
///
/// Updates:
///   * Pass counter (22, levelId) -> chapter completion & difficulty unlock (GetMaxUnlockDiff).
///   * For boss levels (Type=1): calculates score from level.Score thresholds and stores
///     (31, 11) = levelId and (31, 12) = score so umg_settlement shows real score + new-record toggle,
///     and Repression_Chapter_LevelScoreSelect can commit (31, 100+...) + recorded lineup (31, 200+...).
///   * For sublevels (Type=0): recalculates cumulative total score at (31, 3).
/// </summary>
internal static class RepressionSettlement
{
    private static readonly Logger Logger = new("Repression");

    public static ValueTask<(JsonNode Payload, NtfSyncPlayer? Sync)> HandleLevelSettlementAsync(
        PlayerInstance player,
        JsonNode? tbParam)
    {
        var levelId = ReadUint(tbParam, "nID");
        var chapterId = ReadUint(tbParam, "nChapterID");
        var star = ReadUint(tbParam, "nStar");
        var sync = new NtfSyncPlayer();

        if (levelId == 0)
        {
            Logger.Info($"Repression settlement for uid={player.Uid} carried no level id; nothing written.");
            return ValueTask.FromResult<(JsonNode, NtfSyncPlayer?)>((new JsonArray(), null));
        }

        var passAttr = player.Attributes.Add(AttrIds.Launch.LevelPassGid, levelId, 1);
        player.Attributes.SyncTo(sync, passAttr);

        var ver = RepressionService.ResolveActiveVersion(player);
        var chapter = RepressionService.FindChapterByLevel(ver, levelId);
        var effectiveVer = chapter?.Aid ?? ver;

        if (GameData.RepressionLevelData.TryGetValue(levelId, out var levelCfg) && levelCfg.IsBoss)
        {
            var bossScore = levelCfg.CalculateBossScore(tbParam);
            var levelAttr = player.Attributes.Set(AttrIds.Repression.Gid, AttrIds.Repression.TempLevelIdSid, levelId);
            var scoreAttr = player.Attributes.Set(AttrIds.Repression.Gid, AttrIds.Repression.TempScoreSid, bossScore);
            player.Attributes.SyncTo(sync, levelAttr);
            player.Attributes.SyncTo(sync, scoreAttr);

            Logger.Info(
                $"Repression boss level {levelId} settled for uid={player.Uid} (ver={effectiveVer}, " +
                $"chapter={chapterId}, score={bossScore}, pass={passAttr.Val}).");
        }
        else
        {
            var totalScore = RepressionService.RecalculateTotalScore(player, effectiveVer, sync);
            Logger.Info(
                $"Repression sublevel {levelId} cleared for uid={player.Uid} (ver={effectiveVer}, " +
                $"chapter={chapterId}, star={star}, totalScore={totalScore}, pass={passAttr.Val}).");
        }

        DatabaseHelper.SaveDatabaseType(player.Data);

        return ValueTask.FromResult<(JsonNode, NtfSyncPlayer?)>((new JsonArray(), sync));
    }

    private static uint ReadUint(JsonNode? node, string key)
    {
        if (node is not JsonObject obj)
            return 0;

        var raw = obj[key]?.ToString().Trim().Trim('[', ']', '"');
        return uint.TryParse(raw, out var value) ? value : 0;
    }
}
