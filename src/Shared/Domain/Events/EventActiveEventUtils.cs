using Mgo2Server.Shared.Utils;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Codec of the active-event screen records: the start record the client
/// restores its live-event state from, the detail's row updates, and the
/// streamed list the event screens open with. The short push records — the
/// result, the states, the counter pair and the roster shapes — live in
/// <see cref="EventRecordUtils"/>.
/// <para>
/// Several records carry a variable number of per-item state bytes and never
/// repeat their count on the wire, so a writer cannot know how many to emit and
/// a reader cannot know how many to expect. Each such writer takes the states
/// explicitly and asserts the size that follows from them.
/// </para>
/// </summary>
public static class EventActiveEventUtils
{
    /// <summary>
    /// Writes the active-event start record. The client clears its event caches
    /// on the snapshot reply that precedes it, so this is what restores the live
    /// event state afterwards.
    /// </summary>
    /// <param name="writer">Writer to append to.</param>
    /// <param name="teamIdentifier">
    /// Identity of the recipient's team record, which every record written for
    /// that team quotes: the client compares the leading word against its open
    /// record and discards the record with the active-state-mismatch code when
    /// they differ, before reading another byte. Never an assignment's own
    /// selector, and never one team's identity written for the other.
    /// </param>
    /// <param name="teamSerial">Serial of that same team record, validated with it.</param>
    /// <param name="eventIdentifier">Event being started; never zero.</param>
    /// <param name="globalState">Global phase byte.</param>
    /// <param name="participantStates">Eight participant states.</param>
    /// <param name="hostEnvironment">Environment the event runs with.</param>
    /// <param name="baseTimeSeconds">Absolute event base time.</param>
    /// <param name="flagByte">Flag byte whose meaning is not established.</param>
    /// <param name="detailByte">Detail byte whose meaning is not established.</param>
    public static void WriteActiveEventState(
        PacketWriter writer,
        int teamIdentifier,
        int teamSerial,
        int eventIdentifier,
        int globalState,
        byte[] participantStates,
        EventHostEnvironment hostEnvironment,
        int baseTimeSeconds,
        int flagByte,
        int detailByte)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(hostEnvironment);
        RequireParticipants(participantStates);

        var start = writer.Size;
        WritePrefix(writer, teamIdentifier, teamSerial);
        writer.WriteInt32(eventIdentifier);
        writer.WriteUInt8(globalState);
        WriteParticipantStates(writer, participantStates);
        EventHostEnvironmentUtils.Write(writer, hostEnvironment);
        writer.WriteInt32(baseTimeSeconds);
        writer.WriteUInt8(flagByte);
        writer.WriteUInt8(detailByte);

        AssertSize(writer, start, EventConstants.ActiveEventStateWireSize, "active event state");
    }

    /// <summary>
    /// Writes a one-based row baseline. The row number is one-based here and
    /// zero-based in the update record, which is the difference the two commands
    /// exist to express.
    /// </summary>
    /// <param name="writer">Writer to append to.</param>
    /// <param name="activeStateIdentifier">Active state the row belongs to.</param>
    /// <param name="sequence">Sequence of that active state.</param>
    /// <param name="eventIdentifier">Event being described.</param>
    /// <param name="globalState">Global phase byte.</param>
    /// <param name="uiContext">Screen context the row is for.</param>
    /// <param name="detailField">Detail u16 the row belongs to.</param>
    /// <param name="oneBasedRow">Row number, one-based.</param>
    /// <param name="bitsetRow">Eight bitset words.</param>
    /// <param name="itemStates">One state byte per list item.</param>
    public static void WriteRowResync(
        PacketWriter writer,
        int activeStateIdentifier,
        int sequence,
        int eventIdentifier,
        int globalState,
        int uiContext,
        ushort detailField,
        int oneBasedRow,
        int[] bitsetRow,
        byte[] itemStates)
    {
        ArgumentNullException.ThrowIfNull(writer);
        RequireLength(bitsetRow, EventConstants.EventRowWordCount, "bitset row");
        ArgumentNullException.ThrowIfNull(itemStates);
        if (oneBasedRow < 1 || oneBasedRow > EventConstants.EventRowWordCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(oneBasedRow),
                "A resynchronization row is numbered from one to eight.");
        }

        var start = writer.Size;
        WritePrefix(writer, activeStateIdentifier, sequence);
        writer.WriteInt32(eventIdentifier);
        writer.WriteUInt8(globalState);
        writer.WriteUInt8(uiContext);
        writer.WriteUInt16(detailField);
        writer.WriteUInt16(oneBasedRow);
        WriteBitsetRow(writer, bitsetRow);
        writer.WriteBytes(itemStates);

        AssertSize(
            writer,
            start,
            EventConstants.EventRowResyncBaseWireSize + itemStates.Length,
            "row resynchronization");
    }

    /// <summary>Writes a zero-based row update, which carries no state prefix.</summary>
    /// <param name="writer">Writer to append to.</param>
    /// <param name="eventIdentifier">Event being described; never zero.</param>
    /// <param name="zeroBasedRow">Row number, zero-based.</param>
    /// <param name="bitsetRow">Eight bitset words.</param>
    /// <param name="itemStates">One state byte per list item.</param>
    public static void WriteRowUpdate(
        PacketWriter writer,
        int eventIdentifier,
        int zeroBasedRow,
        int[] bitsetRow,
        byte[] itemStates)
    {
        ArgumentNullException.ThrowIfNull(writer);
        RequireLength(bitsetRow, EventConstants.EventRowWordCount, "bitset row");
        ArgumentNullException.ThrowIfNull(itemStates);
        if (zeroBasedRow < 0 || zeroBasedRow >= EventConstants.EventRowWordCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(zeroBasedRow),
                "An update row is numbered from zero to seven.");
        }

        var start = writer.Size;
        writer.WriteInt32(eventIdentifier);
        writer.WriteUInt16(zeroBasedRow);
        WriteBitsetRow(writer, bitsetRow);
        writer.WriteBytes(itemStates);

        AssertSize(
            writer,
            start,
            EventConstants.EventRowUpdateBaseWireSize + itemStates.Length,
            "row update");
    }

    /// <summary>Writes the record that opens or closes a streamed event list.</summary>
    /// <param name="writer">Writer to append to.</param>
    /// <param name="eventIdentifier">Event being listed; never zero.</param>
    public static void WriteEventListBoundary(PacketWriter writer, int eventIdentifier)
    {
        ArgumentNullException.ThrowIfNull(writer);

        var start = writer.Size;
        writer.WriteInt32(eventIdentifier);
        AssertSize(writer, start, EventConstants.EventListBoundaryWireSize, "event list boundary");
    }

    /// <summary>
    /// Writes the six-byte identity header every active-event record opens with.
    /// The client runs the same check on it before anything else in the record:
    /// the word is compared against the identity its team record holds and the
    /// halfword against that record's serial, and a mismatch discards the whole
    /// record with the active-state-mismatch code rather than a parse error. So
    /// the pair has to be the identity and serial the team's other records
    /// carry — the ones a snapshot reply, a roster delta and a team push quote —
    /// and it is the recipient's own team that is quoted, never the match or the
    /// assignment.
    /// </summary>
    /// <param name="writer">Writer to append to.</param>
    /// <param name="teamIdentifier">Identity of the receiving team record; never zero.</param>
    /// <param name="teamSerial">Serial of that same team record.</param>
    private static void WritePrefix(PacketWriter writer, int teamIdentifier, int teamSerial)
    {
        if (teamIdentifier == 0)
        {
            throw new ArgumentException(
                "An active-event record needs a nonzero team identity.",
                nameof(teamIdentifier));
        }

        writer.WriteInt32(teamIdentifier);
        writer.WriteUInt16(teamSerial);
    }

    private static void WriteParticipantStates(PacketWriter writer, byte[] states)
    {
        writer.WriteBytes(states);
    }

    private static void WriteBitsetRow(PacketWriter writer, int[] bitsetRow)
    {
        foreach (var word in bitsetRow)
        {
            writer.WriteInt32(word);
        }
    }

    private static void RequireParticipants(byte[] states)
    {
        ArgumentNullException.ThrowIfNull(states);
        if (states.Length != EventConstants.SnapshotParticipantCount)
        {
            throw new ArgumentException(
                $"An active-event record carries {EventConstants.SnapshotParticipantCount} participant states.",
                nameof(states));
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