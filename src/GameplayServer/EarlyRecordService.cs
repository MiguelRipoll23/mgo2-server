using System.Runtime.CompilerServices;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Udp;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// Holds the numbered records that arrive ahead of a missing one, until it arrives.
/// </summary>
/// <remarks>
/// A record is answered when it arrives, so the peer never sends it again and dropping it
/// would leave a hole nothing fills. The game keeps it queued and stops reading the stream
/// until the missing record comes (<c>read_queued_p2p_message</c>, <c>0x26B5C8</c>).
/// </remarks>
public sealed class EarlyRecordService
{
    /// <summary>
    /// The most a peer's held records may take: the capacity of the game's own
    /// received-record queue (session <c>+0x3c</c>).
    /// </summary>
    private const int CapacityBytes = 0x2000;

    /// <summary>Records by peer, held weakly so a session that is gone takes its own with it.</summary>
    private readonly ConditionalWeakTable<PeerSession, Dictionary<(ushort Stream, byte Ordinal), Held>> peers = [];

    /// <summary>
    /// Half the ordinal's range: what a stream that starts over keeps, since a held record
    /// further on was left by its last opening.
    /// </summary>
    private const byte HalfRange = 0x80;

    /// <summary>Holds a record.</summary>
    /// <param name="session">Peer the record arrived from.</param>
    /// <param name="record">Record that cannot be read yet.</param>
    /// <param name="opensLater">Whether it shows that its stream is about to start over.</param>
    /// <returns><c>false</c> when the peer's held records leave no room for it.</returns>
    public bool TryHold(PeerSession session, QueuedRecord record, bool opensLater)
    {
        var records = peers.GetOrCreateValue(session);
        DropExpired(records);
        var key = (MatchRecordSequenceService.StreamOf(record.Type), record.Flags);
        records.Remove(key);
        if (records.Values.Sum(held => SizeOf(held.Record)) + SizeOf(record) > CapacityBytes)
        {
            return false;
        }

        records[key] = new Held(record, GameClockUtils.NowMilliseconds, opensLater);
        return true;
    }

    /// <summary>
    /// Whether a held record shows that its stream is about to start over, so that nothing
    /// but its record <c>0</c> can be read from it.
    /// </summary>
    /// <param name="session">Peer the stream belongs to.</param>
    /// <param name="recordType">Identifier its records travel under.</param>
    public bool AwaitsRestart(PeerSession session, ushort recordType) =>
        peers.TryGetValue(session, out var records)
        && records.Any(entry =>
            entry.Value.OpensLater && entry.Key.Stream == MatchRecordSequenceService.StreamOf(recordType));

    /// <summary>Takes a held record that can be read now.</summary>
    /// <param name="session">Peer to read from.</param>
    /// <param name="isReadable">Whether a record's stream has reached it.</param>
    /// <returns>The record, or <c>null</c> when every held one still waits.</returns>
    public QueuedRecord? TakeReadable(PeerSession session, Func<QueuedRecord, bool> isReadable)
    {
        if (!peers.TryGetValue(session, out var records) || records.Count == 0)
        {
            return null;
        }

        DropExpired(records);
        foreach (var (key, held) in records)
        {
            if (isReadable(held.Record))
            {
                records.Remove(key);
                return held.Record;
            }
        }

        return null;
    }

    /// <summary>
    /// Drops what a stream that starts over left behind, and keeps the records of its new
    /// opening that arrived before the first one.
    /// </summary>
    /// <param name="session">Peer the stream belongs to.</param>
    /// <param name="recordType">Identifier its records travel under.</param>
    public void Restart(PeerSession session, ushort recordType)
    {
        if (!peers.TryGetValue(session, out var records))
        {
            return;
        }

        var stream = MatchRecordSequenceService.StreamOf(recordType);
        foreach (var (key, held) in records)
        {
            if (key.Stream != stream)
            {
                continue;
            }

            if (key.Ordinal >= HalfRange)
            {
                records.Remove(key);
            }
            else if (held.OpensLater)
            {
                records[key] = held with { OpensLater = false };
            }
        }
    }

    /// <summary>Drops the records whose missing one the peer has given up sending.</summary>
    private static void DropExpired(Dictionary<(ushort Stream, byte Ordinal), Held> records)
    {
        var oldest = GameClockUtils.NowMilliseconds - ReceivedRecordService.CopyMilliseconds;
        foreach (var (key, held) in records)
        {
            if (held.At < oldest)
            {
                records.Remove(key);
            }
        }
    }

    private static int SizeOf(QueuedRecord record) =>
        RecordEntryFramingUtils.AlignedSize(RecordEntryFramingUtils.EntrySize(record.Body.Length));

    private readonly record struct Held(QueuedRecord Record, long At, bool OpensLater);
}
