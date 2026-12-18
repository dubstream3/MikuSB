using MikuSB.Database;
using MikuSB.Database.Lineup;
using MikuSB.GameServer.Game.Player;
using MikuSB.GameServer.Server.Packet.Send.Lineup;

namespace MikuSB.GameServer.Game.Lineup;

public class LineupManager(PlayerInstance player, LineupData? workingCopy = null) : BasePlayerManager(player)
{
    public LineupData LineupData { get; } = workingCopy ?? DatabaseHelper.GetInstanceOrCreateNew<LineupData>(player.Uid);

    public async ValueTask<LineupDataInfo?> UpdateLineup(int lineupId, uint member1, uint member2, uint member3, bool sendPacket = true, string? name = null)
    {
        if (lineupId < 0)
            return null;

        // Prevent duplicate non-zero member GUIDs in the same lineup.
        if ((member1 != 0 && (member1 == member2 || member1 == member3)) ||
            (member2 != 0 && member2 == member3))
        {
            return null;
        }

        if (!LineupData.LineupInfo.TryGetValue(lineupId, out var formation))
        {
            formation = new LineupDataInfo
            {
                Index = (uint)lineupId,
                Name = string.IsNullOrWhiteSpace(name) ? lineupId.ToString() : name
            };

            LineupData.LineupInfo[lineupId] = formation;
        }
        else if (!string.IsNullOrWhiteSpace(name))
        {
            formation.Name = name;
        }
        formation.Member1 = member1;
        formation.Member2 = member2;
        formation.Member3 = member3;

        if (sendPacket) await Player.SendPacket(new PacketNtfSyncLineup(formation));

        return formation;
    }
}