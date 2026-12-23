using System.Diagnostics.CodeAnalysis;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Udp;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer;

/// <summary>One channel a peer writes numbered records on.</summary>
/// <param name="first">Ordinal the channel waits for first.</param>
public sealed class InboundChannel(byte first)
{
    /// <summary>
    /// The most records a client leaves unanswered on a channel, and so the furthest ahead of
    /// a missing one it writes (<c>P2P_SendRecord</c>, <c>0x26B778</c>).
    /// </summary>
    private const byte ClientWindow = 24;

    /// <summary>How long a client keeps sending a record that is not answered.</summary>
    private const int ClientResendMilliseconds = 30_000;

    /// <summary>Half the ordinal's range, which splits what is behind from what is ahead.</summary>
    private const byte HalfRange = 0x80;

    private readonly bool[] read = new bool[byte.MaxValue + 1];
    private readonly Dictionary<byte, Waiting> waiting = [];
    private byte[]? openingBody;
    private long openedAt;
    private bool wasClosed;

    /// <summary>Ordinal the channel is waiting for.</summary>
    public byte Expected { get; private set; } = first;

    /// <summary>Bytes the waiting records take in the game's queue.</summary>
    public int WaitingBytes => waiting.Values.Sum(entry => SizeOf(entry.Record));

    /// <summary>What a record takes in the game's queue.</summary>
    /// <param name="record">Record to measure.</param>
    public static int SizeOf(QueuedRecord record) =>
        RecordEntryFramingUtils.AlignedSize(RecordEntryFramingUtils.EntrySize(record.Body.Length));

    /// <summary>Closes the channel; its next record is a new channel's first.</summary>
    public void Close()
    {
        Open();
        waiting.Clear();
        wasClosed = true;
    }

    /// <summary>Starts the channel over at <c>0</c>, with the records that already wait for it.</summary>
    public void Open()
    {
        Expected = 0;
        Array.Clear(read);
        openingBody = null;
        wasClosed = false;
    }

    /// <summary>Starts the channel over for a record <c>0</c>.</summary>
    /// <returns><c>false</c> when the record only opens the channel for the first time.</returns>
    public bool OpenAgain()
    {
        if (Expected == 0 && !wasClosed)
        {
            return false;
        }

        Open();
        return true;
    }

    /// <summary>
    /// Whether a record <c>0</c> is a new channel's first, and not a copy of this one's or the
    /// ordinal after <c>0xff</c>.
    /// </summary>
    /// <remarks>
    /// A client also builds a channel's owner anew inside a set, which nothing announces.
    /// </remarks>
    /// <param name="record">Record that arrived.</param>
    public bool IsOpenedAgainBy(QueuedRecord record) =>
        record.Flags == 0
        && Expected is > 0 and <= byte.MaxValue - ClientWindow
        && (openingBody is null
            || GameClockUtils.NowMilliseconds - openedAt >= ClientResendMilliseconds
            || !openingBody.AsSpan().SequenceEqual(record.Body));

    /// <summary>Where a record stands in the channel's order.</summary>
    /// <param name="ordinal">Fourth byte it carries.</param>
    public InboundRecordTurn TurnOf(byte ordinal)
    {
        if (ordinal == Expected)
        {
            return InboundRecordTurn.Now;
        }

        // Behind and never read is a record from before the channel's first one heard, which
        // only a channel that did not start at zero can have.
        return (byte)(Expected - ordinal) >= HalfRange ? InboundRecordTurn.Later
            : read[ordinal] ? InboundRecordTurn.Copy
            : InboundRecordTurn.Now;
    }

    /// <summary>Reads a record whose turn it is.</summary>
    /// <param name="record">Record to read.</param>
    public void Take(QueuedRecord record)
    {
        read[record.Flags] = true;
        read[(byte)(record.Flags + HalfRange)] = false;
        waiting.Remove(record.Flags);
        if (record.Flags == 0)
        {
            openingBody = record.Body;
            openedAt = GameClockUtils.NowMilliseconds;
        }

        if (record.Flags == Expected)
        {
            Expected++;
        }

        wasClosed = false;
    }

    /// <summary>Keeps a record that is ahead of a missing one.</summary>
    /// <param name="record">Record to keep.</param>
    /// <param name="now">Current time.</param>
    public void Keep(QueuedRecord record, long now) => waiting.TryAdd(record.Flags, new Waiting(record, now));

    /// <summary>Reads the waiting record the channel has reached.</summary>
    /// <param name="record">The record read.</param>
    /// <returns><c>false</c> when it is not there.</returns>
    public bool TryTakeWaiting([NotNullWhen(true)] out QueuedRecord? record)
    {
        record = waiting.TryGetValue(Expected, out var entry) ? entry.Record : null;
        if (record is null)
        {
            return false;
        }

        Take(record);
        return true;
    }

    /// <summary>
    /// Moves past a missing record the client has given up sending, so that the ones behind it
    /// are read. The game drops the session there; a room should not stall on it.
    /// </summary>
    /// <param name="now">Current time.</param>
    /// <returns>The ordinal given up, or <c>null</c> when nothing was.</returns>
    public byte? SkipAbandoned(long now)
    {
        if (waiting.Count == 0
            || waiting.ContainsKey(Expected)
            || now - waiting.Values.Min(entry => entry.At) < ClientResendMilliseconds)
        {
            return null;
        }

        var missing = Expected;
        Expected = waiting.Keys.MinBy(ordinal => (byte)(ordinal - missing));
        return missing;
    }

    private readonly record struct Waiting(QueuedRecord Record, long At);
}
