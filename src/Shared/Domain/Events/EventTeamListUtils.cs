using Mgo2Server.Shared.Utils;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Codec of one row of the joinable-team list the client opens with
/// <c>0x4980</c>. The row is a cut-down view of the active-game snapshot rather
/// than a second model, so it is written from the same projection.
/// </summary>
public static class EventTeamListUtils
{
    /// <summary>Writes one row, asserting its exact size.</summary>
    /// <param name="writer">Writer to append to.</param>
    /// <param name="snapshot">Team the row describes.</param>
    /// <param name="startTimeSeconds">When its event starts, in epoch seconds, or zero.</param>
    public static void WriteItem(PacketWriter writer, EventSnapshot snapshot, int startTimeSeconds)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var start = writer.Size;
        writer.WriteInt32(snapshot.SnapshotIdentifier);
        writer.WriteFixedString(snapshot.Name, 16);
        writer.WriteUInt8(snapshot.State);
        writer.WriteUInt8(snapshot.FlagBits);
        writer.WriteFixedString(snapshot.HostName, 16);
        writer.WriteInt32(snapshot.ClanIdentifier);
        // The column shows "n / m" and gates the join on it, so it is the number
        // of members a team may hold rather than the number of roster slots.
        writer.WriteUInt8(EventConstants.TeamMemberLimit);
        writer.WriteUInt8(snapshot.OccupiedParticipantCount());

        // Friend and blocked marks. The team does not know who is reading its
        // row, so neither is claimed.
        writer.WriteUInt8(0);

        // The key of the lobby's list row: a player who already holds an entry
        // there is refused before asking.
        writer.WriteInt32(snapshot.LobbyIdentifier);

        // Two bytes the client stores and never reads.
        writer.WritePadding(2);
        writer.WriteInt32(EventBattleListUtils.AverageParticipantExperience(snapshot));
        writer.WriteUInt8(snapshot.Stance);
        writer.WriteUInt8(snapshot.LevelLimitTolerance);
        writer.WriteInt32(snapshot.LevelLimitBase);
        writer.WriteInt32(snapshot.EventIdentifier);
        writer.WriteInt32(startTimeSeconds);

        // The client prints the name of this lobby.
        writer.WriteUInt16(snapshot.LobbyIdentifier);

        var written = writer.Size - start;
        if (written != EventConstants.TeamListItemWireSize)
        {
            throw new InvalidOperationException(
                $"A joinable-team row is {written} bytes, expected {EventConstants.TeamListItemWireSize}.");
        }
    }
}
