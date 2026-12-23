using Mgo2Server.Shared.Utils;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Codec of the Tournament bracket records: the round the bracket advanced to,
/// the whole bracket state, and the final standings with the reward a team was
/// paid.
/// <para>
/// Layouts are the 1.36 parsers' (<c>0x4A20</c> at <c>0xF22688</c>, <c>0x4A21</c>
/// at <c>0xF22328</c>, <c>0x4A28</c> at <c>0xF21738</c>). Each record echoes the
/// event identifier <c>0x4A00</c> opened the event with (<c>session+0x22CF8</c>)
/// and is dropped with -1106 when it names any other; the two that open with a
/// team header also carry the team's identity and sequence, which the client
/// checks against its team record.
/// </para>
/// <para>
/// Two lengths on the wire come from the client's own state rather than from a
/// count: the per-entrant status column is one byte per entrant, and the bracket
/// state's rows are one per round. Both are passed in, so a caller cannot write
/// the record without deciding them.
/// </para>
/// </summary>
public static class EventBracketUtils
{
    /// <summary>
    /// Writes one round's result (<c>0x4A20</c>): the bitmap of the entrants that
    /// won it and the status column of the whole field. The client stores the
    /// bitmap as row <c>round</c> of its bracket, which is why the round number is
    /// validated here rather than clamped.
    /// </summary>
    /// <param name="writer">Writer to append to.</param>
    /// <param name="teamIdentifier">The recipient team's identity; never zero.</param>
    /// <param name="sequence">Sequence the client holds for that team.</param>
    /// <param name="eventIdentifier">Event identifier <c>0x4A00</c> opened the event with.</param>
    /// <param name="teamState">The team's state byte, which the client stores at <c>team+0x04</c>.</param>
    /// <param name="phase">Event phase byte.</param>
    /// <param name="round">Round the bracket advanced to, counted from one.</param>
    /// <param name="bitmapWords">The round's eight-word entrant bitmap.</param>
    /// <param name="entrantStatuses">One status byte per entrant of the field.</param>
    public static void WriteRoundResult(
        PacketWriter writer,
        int teamIdentifier,
        int sequence,
        int eventIdentifier,
        int teamState,
        int phase,
        int round,
        int[] bitmapWords,
        byte[] entrantStatuses)
    {
        ArgumentNullException.ThrowIfNull(writer);
        RequireLength(bitmapWords, EventConstants.BracketBitmapWordCount, "round bitmap");
        ArgumentNullException.ThrowIfNull(entrantStatuses);
        RequireRound(round);

        var start = writer.Size;
        WriteIdentity(writer, teamIdentifier, sequence);
        writer.WriteInt32(eventIdentifier);
        writer.WriteUInt8(teamState);
        writer.WriteUInt8(phase);

        // The half whose meaning is not established, and which the parser reads
        // before the round number. Zero is the only value this server can state:
        // an invented one would be indistinguishable from a correct field.
        writer.WriteUInt16(0);
        writer.WriteUInt16(round);
        WriteBitmap(writer, bitmapWords);
        writer.WriteBytes(entrantStatuses);

        AssertSize(
            writer,
            start,
            EventConstants.RoundResultBaseWireSize + entrantStatuses.Length,
            "round result");
    }

    /// <summary>
    /// Writes one row of the bracket state (<c>0x4A21</c>). 1.36 reads a single
    /// row per record and stores it at the index the record names, so the whole
    /// bracket is one record per round. It carries no team header.
    /// </summary>
    /// <param name="writer">Writer to append to.</param>
    /// <param name="eventIdentifier">Event identifier <c>0x4A00</c> opened the event with.</param>
    /// <param name="row">
    /// Row the bitmap belongs to, counted from zero: row 0 holds the winners of the
    /// first round, which <see cref="WriteRoundResult"/> numbers one.
    /// </param>
    /// <param name="bitmapWords">That round's eight-word entrant bitmap.</param>
    /// <param name="entrantStatuses">One status byte per entrant of the field.</param>
    public static void WriteBracketRow(
        PacketWriter writer,
        int eventIdentifier,
        int row,
        int[] bitmapWords,
        byte[] entrantStatuses)
    {
        ArgumentNullException.ThrowIfNull(writer);
        RequireLength(bitmapWords, EventConstants.BracketBitmapWordCount, "bracket row");
        ArgumentNullException.ThrowIfNull(entrantStatuses);
        RequireRound(row + 1);

        var start = writer.Size;
        writer.WriteInt32(eventIdentifier);
        writer.WriteUInt16(row);
        WriteBitmap(writer, bitmapWords);
        writer.WriteBytes(entrantStatuses);

        AssertSize(
            writer,
            start,
            EventConstants.BracketStateBaseWireSize + EventConstants.BracketBitmapWireSize + entrantStatuses.Length,
            "bracket row");
    }

    /// <summary>
    /// Writes the final standings and a reward (<c>0x4A28</c>). The client prints
    /// the first standing as the winning team's name and copies the reward into
    /// its event record (<c>rec+0x8C</c>), the amount its result modal says "you"
    /// received, so the recipient's own payment belongs there. Three more words
    /// follow it into <c>rec+0x90..0x98</c>; nothing this server knows fills them.
    /// </summary>
    /// <param name="writer">Writer to append to.</param>
    /// <param name="teamIdentifier">The recipient team's identity; never zero.</param>
    /// <param name="sequence">Sequence the client holds for that team.</param>
    /// <param name="eventIdentifier">Event identifier <c>0x4A00</c> opened the event with.</param>
    /// <param name="standings">Eight standing words; the first is the champion.</param>
    /// <param name="reward">Reward the recipient was paid.</param>
    public static void WriteFinalStandings(
        PacketWriter writer,
        int teamIdentifier,
        int sequence,
        int eventIdentifier,
        int[] standings,
        int reward)
    {
        ArgumentNullException.ThrowIfNull(writer);
        RequireLength(standings, EventConstants.BracketStandingWordCount, "final standings");

        var start = writer.Size;
        WriteIdentity(writer, teamIdentifier, sequence);
        writer.WriteInt32(eventIdentifier);
        foreach (var standing in standings)
        {
            writer.WriteInt32(standing);
        }

        writer.WriteInt32(reward);
        writer.WriteInt32(0);
        writer.WriteInt32(0);
        writer.WriteInt32(0);

        AssertSize(writer, start, EventConstants.BracketFinalStandingWireSize, "final standings");
    }

    /// <summary>
    /// Builds the bitmap of one round: bit <c>n</c> is set for entrant <c>n</c>
    /// when its team won a fixture of that round. A fixture that is ready but
    /// unplayed has no bit, because the bitmap records what advanced rather than
    /// who is waiting to play.
    /// </summary>
    /// <param name="tree">Bracket to read.</param>
    /// <param name="seedTeamIdentifiers">Entrants in seed order, one per bit.</param>
    /// <param name="round">Round to describe, counted from one.</param>
    /// <returns>The round's eight-word bitmap.</returns>
    public static int[] BuildRoundBitmap(
        TournamentBracketTree tree,
        IReadOnlyList<int> seedTeamIdentifiers,
        int round)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(seedTeamIdentifiers);

        var words = new int[EventConstants.BracketBitmapWordCount];
        for (var node = 1; node < tree.Size; node++)
        {
            if (tree.RoundOf(node) != round)
            {
                continue;
            }

            var winner = tree.WinnerAt(node);
            if (winner == 0)
            {
                continue;
            }

            var seedIndex = IndexOf(seedTeamIdentifiers, winner);
            if (seedIndex < 0)
            {
                continue;
            }

            words[seedIndex / 32] |= 1 << (seedIndex % 32);
        }

        return words;
    }

    /// <summary>Builds every round's bitmap, from round one to the final.</summary>
    /// <param name="tree">Bracket to read.</param>
    /// <param name="seedTeamIdentifiers">Entrants in seed order.</param>
    /// <returns>One bitmap per round; empty for a field with no rounds to play.</returns>
    public static List<int[]> BuildRoundBitmaps(
        TournamentBracketTree tree,
        IReadOnlyList<int> seedTeamIdentifiers)
    {
        ArgumentNullException.ThrowIfNull(tree);

        var rows = new List<int[]>();
        for (var round = 1; round <= tree.RoundCount; round++)
        {
            rows.Add(BuildRoundBitmap(tree, seedTeamIdentifiers, round));
        }

        return rows;
    }

    /// <summary>
    /// Builds the eight standing words. The first is the champion, which is the
    /// only one the client prints by name; the runner-up follows it and the rest
    /// are zero.
    /// </summary>
    /// <param name="championTeamIdentifier">Winning team, or zero while undecided.</param>
    /// <param name="runnerUpTeamIdentifier">Team it beat in the final, or zero.</param>
    /// <returns>The standing words.</returns>
    public static int[] BuildStandings(int championTeamIdentifier, int runnerUpTeamIdentifier)
    {
        var standings = new int[EventConstants.BracketStandingWordCount];
        standings[0] = Math.Max(0, championTeamIdentifier);
        standings[1] = Math.Max(0, runnerUpTeamIdentifier);
        return standings;
    }

    private static int IndexOf(IReadOnlyList<int> values, int value)
    {
        for (var index = 0; index < values.Count; index++)
        {
            if (values[index] == value)
            {
                return index;
            }
        }

        return -1;
    }

    private static void WriteIdentity(PacketWriter writer, int teamIdentifier, int sequence)
    {
        if (teamIdentifier == 0)
        {
            throw new ArgumentException(
                "A bracket record needs a nonzero team identifier.",
                nameof(teamIdentifier));
        }

        writer.WriteInt32(teamIdentifier);
        writer.WriteUInt16(sequence);
    }

    private static void RequireRound(int round)
    {
        if (round < 1 || round > EventConstants.BracketMaximumRound)
        {
            // A round the client cannot address would write its bitmap over the
            // snapshot the renderer diffs against.
            throw new ArgumentOutOfRangeException(
                nameof(round),
                $"A bracket round is numbered from one to {EventConstants.BracketMaximumRound}.");
        }
    }

    private static void WriteBitmap(PacketWriter writer, int[] words)
    {
        foreach (var word in words)
        {
            writer.WriteInt32(word);
        }
    }

    private static void RequireLength<T>(T[] values, int expected, string name)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length != expected)
        {
            throw new ArgumentException($"{name} must contain exactly {expected} values.", nameof(values));
        }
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
