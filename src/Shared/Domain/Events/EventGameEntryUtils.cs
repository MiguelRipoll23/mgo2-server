using Mgo2Server.Shared.Utils;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// One entry of the game-entry information table: the room a character has been
/// assigned to, or the Tournament place it holds while no room exists yet.
/// </summary>
public sealed record EventGameEntry
{
    /// <summary>
    /// Lobby the entry is played in. It is also the entry's key, which the client
    /// matches against the lobby list and returns when the entry is cancelled.
    /// </summary>
    public required int LobbyIdentifier { get; init; }

    /// <summary>Subtype of that lobby.</summary>
    public required int LobbySubtype { get; init; }

    /// <summary>
    /// Event the entry is for. The client only opens a Tournament lobby to an
    /// entry that names one, and offers "Cancel Entry" on the event it names.
    /// </summary>
    public required int EventIdentifier { get; init; }

    /// <summary>State of the event, in the values its list row carries.</summary>
    public required byte EventState { get; init; }

    /// <summary>When the event starts, in epoch seconds, or -1 when it names no moment.</summary>
    public required int StartTimeSeconds { get; init; }

    /// <summary>Team the entry plays for, or zero before a team is submitted.</summary>
    public int TeamIdentifier { get; init; }

    /// <summary>Name of that team.</summary>
    public string TeamName { get; init; } = string.Empty;
}

/// <summary>
/// Codec of the game-entry information reply. The record carries four slots, and
/// the client reads all four whatever the count word says, so the unused slots
/// are written as zeroes rather than omitted: a zero key is how the client is
/// told a slot is empty.
/// <para>
/// The record is the 41-byte one of 1.36 (<c>0xF15E88</c>); the disc build's was 57
/// bytes. The table is what the lobby-select screen decides from
/// (<c>0x994410</c>): a Tournament lobby opens only to an entry whose key and lobby
/// are that lobby's and whose event is not zero.
/// </para>
/// </summary>
public static class EventGameEntryUtils
{
    /// <summary>Entries the record can hold, given the slot entries start at.</summary>
    public static int Capacity => EventConstants.GameEntrySlotCount - EventConstants.GameEntryFirstSlot;

    /// <summary>Writes the reply: a success result, the count, and four records.</summary>
    /// <param name="writer">Writer to append to.</param>
    /// <param name="entries">Entries to place, in slot order.</param>
    public static void WriteGameEntryInfo(PacketWriter writer, IReadOnlyList<EventGameEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count > Capacity)
        {
            // The client's loop is a fixed four, so a fifth entry would have no
            // row and would silently not be shown.
            throw new ArgumentException(
                $"The game-entry information record holds at most {Capacity} entries.",
                nameof(entries));
        }

        var start = writer.Size;
        writer.WriteInt32(0);
        writer.WriteInt32(entries.Count);

        var slot = 0;
        for (; slot < EventConstants.GameEntryFirstSlot; slot++)
        {
            writer.WritePadding(EventConstants.GameEntryRecordWireSize);
        }

        foreach (var entry in entries)
        {
            WriteEntry(writer, entry);
            slot++;
        }

        for (; slot < EventConstants.GameEntrySlotCount; slot++)
        {
            writer.WritePadding(EventConstants.GameEntryRecordWireSize);
        }

        AssertSize(writer, start, EventConstants.GameEntryInfoWireSize, "game entry information");
    }

    private static void WriteEntry(PacketWriter writer, EventGameEntry entry)
    {
        // A lobby is a u16 further down the record, and one that does not fit is a
        // caller bug rather than something to truncate into a different lobby. A
        // zero key would present the entry as an empty slot.
        if (entry.LobbyIdentifier is <= 0 or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(entry),
                $"A game-entry lobby identifier is a nonzero u16, not {entry.LobbyIdentifier}.");
        }

        var start = writer.Size;
        writer.WriteInt32(entry.LobbyIdentifier);
        writer.WriteUInt8(entry.LobbySubtype);

        // A byte and a word the client stores and never reads.
        writer.WriteUInt8(0);
        writer.WriteInt32(0);

        writer.WriteInt32(entry.TeamIdentifier);
        writer.WriteFixedString(entry.TeamName, 16);
        writer.WriteUInt16(entry.LobbyIdentifier);
        writer.WriteInt32(entry.EventIdentifier);
        writer.WriteUInt8(entry.EventState);
        writer.WriteInt32(entry.StartTimeSeconds);

        AssertSize(writer, start, EventConstants.GameEntryRecordWireSize, "game entry");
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
