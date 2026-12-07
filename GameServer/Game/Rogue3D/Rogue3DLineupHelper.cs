using MikuSB.Database;
using MikuSB.GameServer.Game.Player;

namespace MikuSB.GameServer.Game.Rogue3D;

/// <summary>
/// Ensures mode-specific lineup slots exist in Player.Solutions / lineup_data:
///   * 14 = Formation.REPRESSION_TEAM_INDEX (冰原哨所编队槽)
///   * 20 = Formation.ROGUE_TEAM_INDEX (悖论迷宫常规编队槽)
///   * 21 = Formation.ROGUE_SEASON_TEAM_INDEX (悖论迷宫迭战模式编队槽)
///
/// When a lineup slot is missing from Solutions, client LineupLogic.New(me:GetLineup(id)) sees
/// #me:GetLineupMembers(id) == 0, which leaves tbMember empty and breaks lineup editing/saving.
/// </summary>
public static class Rogue3DLineupHelper
{
    public const int RepressionTeamIndex = 14;
    public const int RogueTeamIndex = 20;
    public const int RogueSeasonTeamIndex = 21;

    private static readonly int[] RequiredLineupIds = [RepressionTeamIndex, RogueTeamIndex, RogueSeasonTeamIndex];

    public static async ValueTask EnsureModeLineupsAsync(PlayerInstance player, bool sendPacket)
    {
        var lineups = player.LineupManager.LineupData.LineupInfo;
        var baseLineup = lineups.GetValueOrDefault(1) ?? lineups.Values.FirstOrDefault();
        var m1 = baseLineup?.Member1 ?? 0;
        var m2 = baseLineup?.Member2 ?? 0;
        var m3 = baseLineup?.Member3 ?? 0;

        var changed = false;
        foreach (var lineupId in RequiredLineupIds)
        {
            if (lineups.ContainsKey(lineupId))
                continue;

            await player.LineupManager.UpdateLineup(lineupId, m1, m2, m3, sendPacket);
            changed = true;
        }

        if (changed)
            DatabaseHelper.SaveDatabaseType(player.LineupManager.LineupData);
    }
}
