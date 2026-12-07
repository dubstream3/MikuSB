using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Dlc;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;

namespace MikuSB.GameServer.Game.Repression;

/// <summary>
/// Shared attribute-layout helper for 冰原哨所 / 压抑区 (Repression, group 31).
/// Matches client storage in Launch/Repression/Repression_Chapter.lua verbatim:
///   * (31, 6)  = active Ver already dismissed HelpImages popup
///   * (31, 3)  = cumulative TotalScore for the active Ver
///   * (31, 2)  = claimed milestone bitmask (1-based bit per award row)
///   * (31, 11) = temp settled boss level id
///   * (31, 12) = temp settled boss score
///   * (31, 13..27) = temp team snapshot (3 slots x [guidOrTrialId, weaponId, sup1, sup2, sup3])
///   * (31, 100 + (diff - 1) * 10 + chapterId - 1) = recorded best boss score
///   * (31, 200 + ((diff - 1) * 10 + chapterId - 1) * 15 + 0..14) = recorded boss lineup
///   * (31, 551) = last selected difficulty dot
/// </summary>
public static class RepressionService
{
    public static uint ResolveActiveVersion(PlayerInstance? player = null)
    {
        var era = DlcRuntimeOverrides.EffectiveDlcId;
        uint? mapped = era switch
        {
            2 => 1u,
            4 => 2u,
            6 => 3u,
            8 => 4u,
            _ => null
        };
        if (mapped.HasValue)
            return mapped.Value;

        if (player != null)
        {
            var actVer = player.Attributes.GetValue(AttrIds.Repression.Gid, AttrIds.Repression.ActivitySid);
            if (actVer > 0)
                return actVer;
        }

        return era == 0 ? 1u : 4u;
    }

    public static RepressionChapterExcel? FindChapterByLevel(uint ver, uint levelId)
    {
        if (levelId == 0)
            return null;

        var preferred = GameData.RepressionChapterList.FirstOrDefault(
            c => c.Aid == ver && c.Levels.Contains(levelId));
        if (preferred != null)
            return preferred;

        return GameData.RepressionChapterList.FirstOrDefault(c => c.Levels.Contains(levelId));
    }

    public static RepressionChapterExcel? FindChapter(uint ver, uint difficult, uint chapterId)
    {
        return GameData.RepressionChapterList.FirstOrDefault(
            c => c.Aid == ver && c.Difficult == difficult && c.Id == chapterId);
    }

    public static void WriteTempTeamFromFormation(PlayerInstance player, JsonArray? tbFormation, NtfSyncPlayer sync)
    {
        for (var i = 0; i < (int)AttrIds.Repression.TeamSlotCount; i++)
        {
            uint id = 0;
            uint weapon = 0;
            uint sup1 = 0;
            uint sup2 = 0;
            uint sup3 = 0;

            if (tbFormation != null && i < tbFormation.Count && tbFormation[i] is JsonArray entry && entry.Count > 0)
            {
                id = uint.TryParse(entry[0]?.ToString(), out var parsedId) ? parsedId : 0;
                var isTrial = entry.Count > 1 && entry[1] != null &&
                              bool.TryParse(entry[1]!.ToString(), out var b) && b;

                if (id > 0 && !isTrial)
                {
                    var card = player.CharacterManager.GetCharacterByGUID(id);
                    if (card != null)
                    {
                        weapon = card.WeaponUniqueId;
                        sup1 = card.SupportSlots.GetValueOrDefault(1u);
                        sup2 = card.SupportSlots.GetValueOrDefault(2u);
                        sup3 = card.SupportSlots.GetValueOrDefault(3u);
                    }
                }
            }

            WriteTeamSlot(player, AttrIds.Repression.TempTeamStartSid, i, id, weapon, sup1, sup2, sup3, sync);
        }
    }

    public static bool HasNonEmptyTempTeam(PlayerInstance player)
    {
        for (var i = 0; i < (int)AttrIds.Repression.TeamSlotCount; i++)
        {
            var sid = AttrIds.Repression.TempTeamStartSid + ((uint)i * AttrIds.Repression.TeamItemStride);
            if (player.Attributes.GetValue(AttrIds.Repression.Gid, sid) > 0)
                return true;
        }
        return false;
    }

    public static bool CommitBossRecord(PlayerInstance player, uint ver, NtfSyncPlayer sync)
    {
        var levelId = player.Attributes.GetValue(AttrIds.Repression.Gid, AttrIds.Repression.TempLevelIdSid);
        var chapter = FindChapterByLevel(ver, levelId);
        if (chapter == null || chapter.Difficult == 0 || chapter.Id == 0)
            return false;

        var tempScore = player.Attributes.GetValue(AttrIds.Repression.Gid, AttrIds.Repression.TempScoreSid);
        var slotOffset = ((chapter.Difficult - 1) * AttrIds.Repression.MaxDifficult) + (chapter.Id - 1);

        var scoreSid = AttrIds.Repression.ChapterScoreStartSid + slotOffset;
        SetAttr(player, AttrIds.Repression.Gid, scoreSid, tempScore, sync);

        var recordStartSid = AttrIds.Repression.RecordTeamStartSid + (slotOffset * AttrIds.Repression.RecordTeamStride);
        var totalEntries = AttrIds.Repression.TeamSlotCount * AttrIds.Repression.TeamItemStride;
        for (uint offset = 0; offset < totalEntries; offset++)
        {
            var val = player.Attributes.GetValue(AttrIds.Repression.Gid, AttrIds.Repression.TempTeamStartSid + offset);
            SetAttr(player, AttrIds.Repression.Gid, recordStartSid + offset, val, sync);
        }

        RecalculateTotalScore(player, chapter.Aid, sync);
        return true;
    }

    public static void ResetChapterRecord(PlayerInstance player, uint ver, uint chapterId, uint difficult, NtfSyncPlayer sync)
    {
        if (difficult == 0 || chapterId == 0)
            return;

        var slotOffset = ((difficult - 1) * AttrIds.Repression.MaxDifficult) + (chapterId - 1);
        SetAttr(player, AttrIds.Repression.Gid, AttrIds.Repression.ChapterScoreStartSid + slotOffset, 0, sync);

        var recordStartSid = AttrIds.Repression.RecordTeamStartSid + (slotOffset * AttrIds.Repression.RecordTeamStride);
        var totalEntries = AttrIds.Repression.TeamSlotCount * AttrIds.Repression.TeamItemStride;
        for (uint offset = 0; offset < totalEntries; offset++)
            SetAttr(player, AttrIds.Repression.Gid, recordStartSid + offset, 0, sync);

        RecalculateTotalScore(player, ver, sync);
    }

    public static uint RecalculateTotalScore(PlayerInstance player, uint ver, NtfSyncPlayer sync)
    {
        ulong total = 0;
        foreach (var chapter in GameData.RepressionChapterList)
        {
            if (chapter.Aid != ver)
                continue;

            var branches = chapter.LevelSort;
            var branchCount = Math.Min(4, branches.Count);
            for (var idx = 0; idx < branchCount; idx++)
            {
                var levelId = branches[idx];
                if (levelId == 0)
                    continue;

                if (player.Attributes.GetValue(AttrIds.Launch.LevelPassGid, levelId) == 0)
                    continue;

                if (GameData.RepressionLevelData.TryGetValue(levelId, out var levelCfg) && !levelCfg.IsBoss)
                    total += levelCfg.SubLevelScore;
            }

            if (chapter.Difficult > 0 && chapter.Id > 0)
            {
                var slotOffset = ((chapter.Difficult - 1) * AttrIds.Repression.MaxDifficult) + (chapter.Id - 1);
                total += player.Attributes.GetValue(AttrIds.Repression.Gid, AttrIds.Repression.ChapterScoreStartSid + slotOffset);
            }
        }

        var clamped = (uint)Math.Min(total, uint.MaxValue);
        SetAttr(player, AttrIds.Repression.Gid, AttrIds.Repression.TotalScoreSid, clamped, sync);
        return clamped;
    }

    private static void WriteTeamSlot(
        PlayerInstance player,
        uint baseStartSid,
        int slotIndex,
        uint id,
        uint weapon,
        uint sup1,
        uint sup2,
        uint sup3,
        NtfSyncPlayer sync)
    {
        var slotSid = baseStartSid + ((uint)slotIndex * AttrIds.Repression.TeamItemStride);
        SetAttr(player, AttrIds.Repression.Gid, slotSid, id, sync);
        SetAttr(player, AttrIds.Repression.Gid, slotSid + 1, weapon, sync);
        SetAttr(player, AttrIds.Repression.Gid, slotSid + 2, sup1, sync);
        SetAttr(player, AttrIds.Repression.Gid, slotSid + 3, sup2, sync);
        SetAttr(player, AttrIds.Repression.Gid, slotSid + 4, sup3, sync);
    }

    private static void SetAttr(PlayerInstance player, uint gid, uint sid, uint value, NtfSyncPlayer sync)
    {
        var attr = player.Attributes.Set(gid, sid, value);
        player.Attributes.SyncTo(sync, attr);
    }
}
