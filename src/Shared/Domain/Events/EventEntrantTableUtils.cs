using Mgo2Server.Shared.Utils;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Codec of the records that fill the client's entrant table: the Tournament
/// update that states its size and round, and the rows themselves.
/// <para>
/// Layouts are the 1.36 parsers' (<c>0x4A01</c> at <c>0xF20BFC</c>, <c>0x4A11</c>
/// at <c>0xF22C44</c>).
/// </para>
/// </summary>
public static class EventEntrantTableUtils
{
    private const int RowWireSize = 47;
    private const int UpdateBaseWireSize = 96;
    private const int WinRewardCount = 10;
    private const int PrizeGearSize = 10;

    /// <summary>
    /// Writes the Tournament update (<c>0x4A01</c>). The row count it states is
    /// the most rows the client then accepts, so it goes before them.
    /// </summary>
    /// <param name="writer">Writer to append to.</param>
    /// <param name="team">Recipient's team, whose identity and serial open the record.</param>
    /// <param name="table">Field being described.</param>
    /// <param name="teamState">The team's state byte.</param>
    /// <param name="startTimeSeconds">When the match starts, in epoch seconds.</param>
    /// <param name="winRewards">Reward per round counted back from the final.</param>
    /// <param name="participationReward">Reward for losing.</param>
    /// <param name="lobbyIdentifier">Lobby the match is played in, whose name the versus screen prints.</param>
    public static void WriteTournamentUpdate(
        PacketWriter writer,
        EventSnapshot team,
        EventEntrantTable table,
        int teamState,
        int startTimeSeconds,
        IReadOnlyList<int> winRewards,
        int participationReward,
        int lobbyIdentifier)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(team);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(winRewards);

        var start = writer.Size;
        writer.WriteInt32(team.SnapshotIdentifier);
        writer.WriteUInt16(team.Sequence);
        writer.WriteInt32(table.EventIdentifier);
        writer.WriteUInt8(teamState);
        writer.WriteUInt8(EventConstants.ActiveEventAssignedState);

        // Most rows, a half nothing reads, rows, rounds, a half nothing reads, and
        // the current round, followed by three halves nothing reads.
        writer.WriteUInt16(table.Entrants.Count);
        writer.WriteUInt16(0);
        writer.WriteUInt16(table.Entrants.Count);
        writer.WriteUInt16(table.RoundCount);
        writer.WriteUInt16(0);
        writer.WriteUInt16(table.CurrentRound);
        writer.WritePadding(6);
        writer.WriteInt32(startTimeSeconds);
        writer.WriteBytes(table.Statuses());
        writer.WriteUInt8(0);
        writer.WriteUInt8(0);
        writer.WriteInt32(0);
        for (var index = 0; index < WinRewardCount; index++)
        {
            writer.WriteInt32(index < winRewards.Count ? winRewards[index] : 0);
        }

        writer.WriteInt32(participationReward);
        writer.WritePadding(PrizeGearSize);
        writer.WriteUInt16(lobbyIdentifier);

        AssertSize(writer, start, UpdateBaseWireSize + table.Entrants.Count, "Tournament update");
    }

    /// <summary>Writes every row of the table (<c>0x4A11</c>).</summary>
    /// <param name="writer">Writer to append to.</param>
    /// <param name="table">Field being described.</param>
    public static void WriteRows(PacketWriter writer, EventEntrantTable table)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(table);

        var start = writer.Size;
        for (var index = 0; index < table.Entrants.Count; index++)
        {
            var entrant = table.Entrants[index];
            writer.WriteUInt16(index);
            writer.WriteInt32(entrant.TeamIdentifier);
            writer.WriteFixedString(entrant.Name, 16);
            writer.WriteUInt8(entrant.Status);
            writer.WriteUInt8(0);
            writer.WriteFixedString(entrant.LeaderName, 16);
            writer.WriteUInt8(0);
            writer.WriteUInt8(entrant.MemberCount);
            writer.WriteUInt8(0);
            writer.WriteInt32(entrant.AverageExperience);
        }

        AssertSize(writer, start, RowWireSize * table.Entrants.Count, "entrant rows");
    }

    private static void AssertSize(PacketWriter writer, int start, int expected, string name)
    {
        var written = writer.Size - start;
        if (written != expected)
        {
            throw new InvalidOperationException(
                $"The {name} record is {written} bytes, expected {expected}.");
        }
    }
}
