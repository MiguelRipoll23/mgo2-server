using System.Net;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.Shared.Types;

/// <summary>
/// Negotiated peer-to-peer session with one peer, keyed by its remote endpoint.
/// </summary>
public sealed class PeerSession
{
    /// <summary>Remote endpoint this session is keyed by, formatted as "address:port".</summary>
    public required string RemoteAddress { get; init; }

    /// <summary>Endpoint frames are sent back to, which may differ from <see cref="RemoteAddress"/>.</summary>
    public required IPEndPoint DialBack
    {
        get => dialBack;
        set
        {
            dialBack = value;
            DialBackAddress = value.ToString();
        }
    }

    /// <summary>
    /// <see cref="DialBack"/> formatted as "address:port", the key the room's per-peer
    /// state is filed under. It is formatted once when the endpoint is set rather than
    /// on every lookup, because the relay and the beat look it up for every record.
    /// </summary>
    public string DialBackAddress { get; private set; } = string.Empty;

    private IPEndPoint dialBack = null!;

    /// <summary>
    /// <see cref="PeerIdentifier"/> as the character id the room files a player's
    /// own values under. It is the one key a player keeps across every endpoint it is
    /// known by: the handshake's source, the dial-back, the profile's source, and the
    /// new source port of a client that joins again.
    /// </summary>
    public int CharacterId => (int)PeerIdentifier;

    /// <summary>Counter base the peer announced in its handshake.</summary>
    public required uint CounterBase { get; set; }

    /// <summary>
    /// The session's place in the host's connection pool: the lowest one free when the
    /// session was opened, as the image takes it (<c>create_p2p_session</c>,
    /// <c>0x261fe0</c>). The tick's datagrams are written in this order.
    /// </summary>
    public int PoolSlot { get; set; }

    /// <summary>Shared outbound frame counter; every outbound frame draws from it.</summary>
    public ushort OutboundCounter { get; set; }

    /// <summary>
    /// Fourth byte each numbered stream of this session will carry next, keyed by the
    /// identifier's low twelve bits.
    /// </summary>
    private readonly Dictionary<ushort, byte> streamOrdinals = [];
    private readonly Dictionary<ushort, int> streamEpochs = [];
    private readonly Dictionary<ushort, int> openedEpochs = [];

    /// <summary>
    /// Takes the fourth byte a record of a numbered stream travels with, and advances
    /// that stream.
    /// </summary>
    /// <remarks>
    /// <b>This is the image's own counter, and the send path owns it.</b>
    /// <c>P2P_ChannelStateInit</c> (<c>0x26b178</c>) starts each stream's byte at zero, and
    /// <c>P2P_SendRecord</c> (<c>0x26b778</c>) reads it from the record's channel entry, stamps
    /// it into the record it is about to queue, and increments it in the same call — so a
    /// record is numbered when it is sent and never when it is built (`docs/GHIDRA.md`).
    /// Calling this in the same synchronous write that puts the record on the wire is what
    /// keeps the numbering and the wire order one sequence, however many publishers write to
    /// the session: they all write on the game thread, one write at a time.
    /// </remarks>
    /// <param name="stream">Identifier's low twelve bits.</param>
    /// <returns>The byte the record travels with.</returns>
    /// <param name="epoch">
    /// How many times the room has restarted the stream. A restart opens the stream at
    /// zero for every session at once, so a session that last numbered it under an
    /// earlier restart starts again from zero.
    /// </param>
    /// <param name="opens">Whether this is the stream's first record since it was opened or restarted.</param>
    public byte TakeStreamOrdinal(ushort stream, int epoch, out bool opens)
    {
        if (streamEpochs.GetValueOrDefault(stream) != epoch)
        {
            streamEpochs[stream] = epoch;
            streamOrdinals.Remove(stream);
        }

        opens = !streamOrdinals.TryGetValue(stream, out var ordinal);
        streamOrdinals[stream] = (byte)(ordinal + 1);
        return ordinal;
    }

    /// <summary>
    /// Opens one of this session's numbered streams at zero again, because the peer has
    /// opened its own end of it again.
    /// </summary>
    /// <remarks>
    /// Only for a stream whose reader on the peer is new: a reader still counting would
    /// refuse every value below the one it waits for. Call it from the write path, on the game thread.
    /// </remarks>
    /// <param name="stream">Identifier's low twelve bits.</param>
    /// <returns>The byte the stream would have carried next, or <c>null</c> when it had carried none.</returns>
    public byte? RestartStreamOrdinal(ushort stream) =>
        streamOrdinals.Remove(stream, out var next) ? next : null;

    /// <summary>
    /// Notes that the peer opened a stream, and says whether it had already opened it since
    /// the room last restarted it.
    /// </summary>
    /// <param name="stream">Identifier's low twelve bits.</param>
    /// <param name="epoch">How many times the room has restarted the stream.</param>
    /// <returns><c>true</c> when the peer's reader is newer than this session's numbering.</returns>
    public bool OpensStreamAgain(ushort stream, int epoch)
    {
        var again = openedEpochs.TryGetValue(stream, out var opened) && opened == epoch;
        openedEpochs[stream] = epoch;
        return again;
    }

    /// <summary>Session key: the peer's counter base exclusive-ORed with the host's counter base.</summary>
    public required uint SessionKey { get; set; }

    /// <summary>Character identifier the peer announced (its handshake peer identifier).</summary>
    public required uint PeerIdentifier { get; set; }

    /// <summary>Public and private IPv4 endpoint pairs the peer announced in its handshake, in roster wire format.</summary>
    public byte[] PeerAddressData { get; set; } = [];

    /// <summary>Handshake shape the peer used when establishing this session.</summary>
    public HandshakeShape PeerHandshakeShape { get; set; } = HandshakeShape.Native;

    /// <summary>Peer identifier the host announced to this peer (its own character identifier).</summary>
    public required uint HostPeerIdentifier { get; init; }

    /// <summary>True once the session key has been established.</summary>
    public bool Established { get; set; }

    /// <summary>
    /// True once the peer has reported the map it loaded at least once on this session.
    /// </summary>
    /// <remarks>
    /// Latched, unlike the briefing's own record of the report, which a round's end
    /// clears. The one-byte <c>00</c> poll is held only on the join's loading screen,
    /// and a peer between two rounds of the same session is past it.
    /// </remarks>
    public bool HasReportedLoadedMap { get; set; }

    /// <summary>
    /// True once a newer session has replaced this one for the same peer.
    /// </summary>
    /// <remarks>
    /// A peer that starts its handshake over gets a fresh session, and the
    /// workers of the old one are watching this object: they are waiting on a
    /// report or on a round for a peer that has already told this host to start
    /// again. Retiring it is what ends them, because nothing else does — there
    /// is no close to watch, and the peer keeps sending, so the idle window
    /// would never run out for the object nobody reads any more.
    /// </remarks>
    public bool Retired { get; set; }

    /// <summary>
    /// Whether the peer has been sent the number of a new channel set, state field
    /// <c>0xa1</c>, since it last moved to one. It cannot change set without it
    /// (<c>P2P_ApplyFieldA1Record</c>, <c>0x26DD60</c>).
    /// </summary>
    public bool SetChangeAnnounced { get; set; }

    /// <summary>
    /// When the last datagram from this peer arrived, on <see cref="GameClockUtils.NowMilliseconds"/>.
    /// </summary>
    public long LastSeenAt { get; set; }

    /// <summary>
    /// Highest inbound frame sequence processed; zero means none yet. Every
    /// newly observed sequence is acknowledged and duplicates are not
    /// re-acknowledged. Gaps self-heal, because a lost frame returns as a
    /// re-send with a fresh sequence.
    /// </summary>
    public ushort LastInboundSequence { get; set; }

    private readonly HashSet<(ushort Type, byte Ordinal)> acknowledgedRecords = [];

    /// <summary>Records of ours this peer has acknowledged, each with its fourth byte.</summary>
    public IReadOnlyCollection<(ushort Type, byte Ordinal)> AcknowledgedRecords => acknowledgedRecords;

    /// <summary>
    /// The record of ours this peer answered last, or <c>null</c> while it has
    /// answered none.
    /// </summary>
    /// <remarks>
    /// <b>The answers are the only thing a peer still says after its roster.</b> A
    /// client that skips its briefing screen keeps answering this host's records,
    /// and one that never draws it stops, so the last answer says where a stream the
    /// peer no longer follows had reached. It is read when a briefing ends for a
    /// peer that never readied (<see cref="MatchRecordPeerUtils.AnswersSoFar"/>).
    /// </remarks>
    public (ushort Type, byte Ordinal)? LastAcknowledgedRecord { get; private set; }

    /// <summary>
    /// Instant <see cref="LastAcknowledgedRecord"/> arrived, on
    /// <see cref="GameClockUtils.NowMilliseconds"/>; zero while the peer has answered none.
    /// </summary>
    public long LastAcknowledgedAt { get; private set; }

    /// <summary>
    /// Notes that the peer answered one of our records, and reports whether it
    /// is the first answer to the record's latest write.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A client answers a roster run once and then stops, so the count is the
    /// evidence and the boolean only keeps a re-sent answer from being logged
    /// twice. Nothing here changes what is sent: an inbound answer needs no
    /// reply, and treating it as an unhandled record is what used to log a
    /// roster acknowledgement as a dropped message.
    /// </para>
    /// <para>
    /// <b>An ordinal is a byte, so a stream spends each value again once it wraps.</b>
    /// Keyed on the pair alone, every answer after a stream's first lap read as one
    /// already seen: the Free Battle drop of 2026-12-04 showed no answer to the
    /// roster stream for its last 11 seconds although the peer was answering each
    /// write. An answer is therefore new when its pair has never been answered or
    /// when it settles a write still waiting for one.
    /// </para>
    /// </remarks>
    /// <param name="recordType">Identifier of the record being answered, answer bit cleared.</param>
    /// <param name="ordinal">Fourth byte of the answer, which names the record's place.</param>
    /// <returns><c>true</c> when this answer is the first to the record's latest write.</returns>
    public bool NoteAcknowledgement(ushort recordType, byte ordinal)
    {
        LastAcknowledgedRecord = (recordType, ordinal);
        LastAcknowledgedAt = GameClockUtils.NowMilliseconds;
        var settledWrite = NoteRoundTrip(recordType, ordinal);
        return acknowledgedRecords.Add((recordType, ordinal)) || settledWrite;
    }

    /// <summary>
    /// Records of ours written and not yet answered, each with the instant it went
    /// out: what a round trip to this peer is measured from.
    /// </summary>
    private readonly Dictionary<(ushort Type, byte Ordinal), long> unacknowledgedRecords = [];

    /// <summary>Entries kept before the oldest are dropped, which bounds a peer that answers nothing.</summary>
    private const int PendingRecordLimit = 512;

    /// <summary>Age at which an unanswered record stops being waited for.</summary>
    private const int PendingRecordMilliseconds = 10_000;

    private int roundTripMilliseconds = -1;

    /// <summary>
    /// Smoothed round trip to this peer, in milliseconds, or -1 while it has
    /// answered nothing of ours.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>It is measured from the records the peer answers, one per record.</b> A
    /// client answers a record it received with the same identifier under the
    /// answer bit and the record's own fourth byte (<c>0x5250</c> for a
    /// <c>0x1250</c> item box, <c>0x5001</c> for a <c>0x1001</c>), and that pairing
    /// is what <see cref="NoteSent"/> and the endpoint behind this property use:
    /// the instant a record leaves and the instant its answer arrives. It is an
    /// upper bound of the wire's round trip rather than the wire's alone, because
    /// the peer's own frame handling sits inside it.
    /// </para>
    /// <para>
    /// The value is smoothed over four samples so one delayed frame does not read
    /// as a slow peer, and a record answered after <see cref="PendingRecordMilliseconds"/>,
    /// or not at all, contributes nothing.
    /// </para>
    /// </remarks>
    public int RoundTripMilliseconds => Volatile.Read(ref roundTripMilliseconds);

    /// <summary>
    /// Notes that a record of ours has just gone out, which is the start of the round
    /// trip its answer will measure.
    /// </summary>
    /// <param name="recordType">Identifier of the record written.</param>
    /// <param name="ordinal">Fourth byte the record carries.</param>
    public void NoteSent(ushort recordType, byte ordinal)
    {
        var now = GameClockUtils.NowMilliseconds;
        if (unacknowledgedRecords.Count >= PendingRecordLimit)
        {
            var oldest = now - PendingRecordMilliseconds;
            foreach (var entry in unacknowledgedRecords.Where(entry => entry.Value < oldest).ToList())
            {
                unacknowledgedRecords.Remove(entry.Key);
            }

            if (unacknowledgedRecords.Count >= PendingRecordLimit)
            {
                unacknowledgedRecords.Clear();
            }
        }

        unacknowledgedRecords[(recordType, ordinal)] = now;
    }

    /// <summary>
    /// Turns one answer into a round-trip sample, if the record it answers was still
    /// being waited for.
    /// </summary>
    /// <param name="recordType">Identifier the answer names.</param>
    /// <param name="ordinal">Fourth byte the answer echoes.</param>
    /// <returns><c>true</c> when the answered write was still being waited for.</returns>
    private bool NoteRoundTrip(ushort recordType, byte ordinal)
    {
        long sentAt;
        if (!unacknowledgedRecords.Remove((recordType, ordinal), out sentAt))
        {
            return false;
        }

        var measured = (int)(GameClockUtils.NowMilliseconds - sentAt);
        if (measured < 0)
        {
            return true;
        }

        var previous = Volatile.Read(ref roundTripMilliseconds);
        Volatile.Write(
            ref roundTripMilliseconds,
            previous < 0 ? measured : (previous * 3 + measured) / 4);
        return true;
    }

    /// <summary>
    /// Whether the peer acknowledged a player-profile record, which is the only
    /// acknowledgement a roster run can draw.
    /// </summary>
    /// <remarks>
    /// The roster opens with the same <c>0x5001</c> that would otherwise be the
    /// answer to the joiner's own profile, so an accepted roster and an accepted
    /// profile are the same event on the wire and cannot be told apart here.
    /// That is the point: this is the flag that says the client took the roster,
    /// and its absence is the whole of the stalled join.
    /// </remarks>
    public bool RosterAcknowledged =>
        acknowledgedRecords.Any(acknowledged => acknowledged.Type
            is UdpCommandConstants.RoomRecord or UdpCommandConstants.JoinRequest);
}
