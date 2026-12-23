using System.Runtime.CompilerServices;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Udp;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// Remembers the numbered records each peer sent, to tell a record it sends again from a new
/// one, and a stream it has opened again from one that goes on.
/// </summary>
/// <remarks>
/// <para>
/// The inbound gate lets a copy through so its handler can answer it
/// (<see cref="InboundRecordGateService"/>), and only compares ordinals, so it can tell
/// neither of the two.
/// </para>
/// <para>
/// A copy repeats the ordinal and the body of a record sent moments ago. The client gives a
/// record up after 30 s, and a round's streams come back only after a whole round of the
/// other set, so the age keeps the two apart.
/// </para>
/// </remarks>
public sealed class ReceivedRecordService
{
    /// <summary>How long a client keeps sending a record that is not answered.</summary>
    public const int CopyMilliseconds = 30_000;

    /// <summary>Half the ordinal's range: a record this far back can no longer be sent again.</summary>
    private const byte HalfRange = 0x80;

    /// <summary>
    /// The first stream that rounds open again: the ones below it outlive them
    /// (<c>register_p2p_channel_record</c>, <c>0x261AB0</c>).
    /// </summary>
    private const ushort FirstRoundStream = 0x40;

    /// <summary>
    /// The most records a client leaves unanswered on a stream, and so the furthest one can
    /// arrive from the ordinal its stream waits for (<c>P2P_SendRecord</c>, <c>0x26B778</c>).
    /// </summary>
    public const byte ClientWindow = 24;

    /// <summary>Streams by peer, held weakly so a session that is gone takes its own with it.</summary>
    private readonly ConditionalWeakTable<PeerSession, Dictionary<ushort, ReceivedStream>> peers = [];

    /// <summary>Notes a record the gate took, and says whether the peer had already sent it.</summary>
    /// <param name="session">Peer the record arrived from.</param>
    /// <param name="message">Record that arrived.</param>
    /// <param name="epoch">How many times the room has restarted the record's stream.</param>
    /// <returns><c>true</c> for a copy; <c>false</c> for a new record or an unnumbered one.</returns>
    public bool Note(PeerSession session, UdpMessage message, int epoch)
    {
        if (!RecordEntryFramingUtils.DeclaresSequenced(message.Type)
            || !PeerAcknowledgementUtils.WaitsForAcknowledgement(message))
        {
            return false;
        }

        var streams = peers.GetOrCreateValue(session);
        var identifier = MatchRecordSequenceService.StreamOf(message.Type);
        if (!streams.TryGetValue(identifier, out var stream))
        {
            stream = new ReceivedStream();
            streams[identifier] = stream;
        }

        var isCopy = stream.Holds(message.Flags, message.Body);
        stream.Epoch = epoch;
        stream.Records[message.Flags] = new Received(message.Body, GameClockUtils.NowMilliseconds);
        stream.Records.Remove((byte)(message.Flags + HalfRange));
        return isCopy;
    }

    /// <summary>
    /// Whether a record at ordinal <c>0</c> opens its stream again, rather than being a copy,
    /// a record that arrived late, or the turn of the ordinal after <c>0xff</c>.
    /// </summary>
    /// <param name="session">Peer the record arrived from.</param>
    /// <param name="record">Record at ordinal <c>0</c>.</param>
    /// <param name="expected">Ordinal the stream is waiting for.</param>
    /// <param name="epoch">How many times the room has restarted the stream.</param>
    /// <returns><c>true</c> when the stream starts over with this record.</returns>
    public bool Restarts(PeerSession session, QueuedRecord record, byte expected, int epoch)
    {
        var identifier = MatchRecordSequenceService.StreamOf(record.Type);
        if (expected == 0
            || identifier < FirstRoundStream
            || !RecordEntryFramingUtils.DeclaresSequenced(record.Type)
            || (record.Type & PeerAcknowledgementUtils.AcknowledgementBit) != 0
            || Find(session, record.Type) is not { } stream
            || stream.Holds(record.Flags, record.Body))
        {
            return false;
        }

        // Just past zero, a record never seen is the stream's own first one arriving late.
        if (expected <= ClientWindow)
        {
            return !IsLateOpening(session, record.Type, expected);
        }

        // Just short of the turn, zero is usually the next count with a record missing
        // before it. Only the room's own restart says otherwise.
        return expected <= byte.MaxValue - ClientWindow || stream.Epoch != epoch;
    }

    /// <summary>
    /// Whether a record belongs to a stream's new opening whose record <c>0</c> has not
    /// arrived: it reuses an ordinal the stream is past, with another record.
    /// </summary>
    /// <param name="session">Peer the record arrived from.</param>
    /// <param name="record">Record that arrived.</param>
    /// <param name="expected">Ordinal the stream is waiting for.</param>
    /// <returns><c>true</c> when the record has to wait for the stream to start over.</returns>
    public bool IsAheadOfRestart(PeerSession session, QueuedRecord record, byte expected) =>
        record.Flags is > 0 and <= ClientWindow
        && record.Flags < expected
        && RecordEntryFramingUtils.DeclaresSequenced(record.Type)
        && (record.Type & PeerAcknowledgementUtils.AcknowledgementBit) == 0
        && MatchRecordSequenceService.StreamOf(record.Type) >= FirstRoundStream
        && Find(session, record.Type) is { } stream
        && stream.Records.ContainsKey(record.Flags)
        && !stream.Holds(record.Flags, record.Body);

    /// <summary>
    /// Whether a stream's record <c>0</c> is its first one arriving after the ones behind it.
    /// </summary>
    /// <param name="session">Peer the stream belongs to.</param>
    /// <param name="recordType">Identifier its records travel under.</param>
    /// <param name="expected">Ordinal the stream is waiting for.</param>
    public bool IsLateOpening(PeerSession session, ushort recordType, byte expected) =>
        expected is > 0 and <= ClientWindow
        && Find(session, recordType) is { } stream
        && !stream.Records.ContainsKey(0);

    /// <summary>Whether the peer has sent a record before, without noting it.</summary>
    /// <param name="session">Peer the record arrived from.</param>
    /// <param name="record">Record that arrived.</param>
    public bool IsCopy(PeerSession session, QueuedRecord record) =>
        Find(session, record.Type)?.Holds(record.Flags, record.Body) ?? false;

    private ReceivedStream? Find(PeerSession session, ushort recordType) =>
        peers.TryGetValue(session, out var streams)
            ? streams.GetValueOrDefault(MatchRecordSequenceService.StreamOf(recordType))
            : null;

    /// <summary>Forgets the records of a stream that starts over.</summary>
    /// <param name="session">Peer the stream belongs to.</param>
    /// <param name="recordType">Identifier its records travel under.</param>
    public void Forget(PeerSession session, ushort recordType)
    {
        if (peers.TryGetValue(session, out var streams))
        {
            streams.Remove(MatchRecordSequenceService.StreamOf(recordType));
        }
    }

    /// <summary>One stream's recent records, by ordinal.</summary>
    private sealed class ReceivedStream
    {
        /// <summary>Records of the last half turn of the ordinal.</summary>
        public Dictionary<byte, Received> Records { get; } = [];

        /// <summary>The room's restart count when the last record was noted.</summary>
        public int Epoch { get; set; }

        /// <summary>Whether a record is a copy of a recent one.</summary>
        /// <param name="ordinal">Ordinal it carries.</param>
        /// <param name="body">Body it carries.</param>
        public bool Holds(byte ordinal, byte[] body) =>
            Records.TryGetValue(ordinal, out var earlier)
            && GameClockUtils.NowMilliseconds - earlier.At < CopyMilliseconds
            && earlier.Body.AsSpan().SequenceEqual(body);
    }

    private readonly record struct Received(byte[] Body, long At);
}
