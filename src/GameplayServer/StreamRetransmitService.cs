using System.Runtime.CompilerServices;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Udp;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// Holds the numbered records a peer has not answered yet, and writes them again when
/// an answer shows the peer refused one.
/// </summary>
/// <remarks>
/// <para>
/// <b>The peer takes a stream's records by exact byte and discards what it is not
/// expecting, so a value it never took is a hole and the stream stops at it.</b> The
/// reader is <c>read_queued_p2p_message</c>: it compares the record's fourth byte with
/// the byte the stream holds, and on a mismatch drops the record without advancing.
/// Nothing in the peer buffers or asks again, so the recovery is the sender's, and the
/// working host does it — <c>.pcapngs/pcapng1</c>'s stream <c>0x001</c> writes 1 319
/// records for 256 distinct values, and <c>pcapng2</c> 1 536 for 256. Those captures are
/// mostly re-sends.
/// </para>
/// <para>
/// <b>An answer frees the one record it names.</b> The peer answers a record when it
/// queues it, and its reader holds every later record behind the byte it is waiting for
/// (<c>read_queued_p2p_message</c>, <c>0x26b5c8</c>), so an answer for byte <c>W</c> does
/// not prove the bytes before <c>W</c> arrived. Freeing the window up to <c>W</c> forgot a
/// lost record the peer was still waiting for, and its queue filled behind it until the
/// session closed (2026-12-04, <c>docs/analysis/connection-not-stable-disconnect.md</c>).
/// </para>
/// <para>
/// <b>What is held is what was never answered, and that is what is written again.</b>
/// The records after a hole were answered and sit in the peer's queue, so only the hole
/// is re-sent. The window also re-sends on age, for the record whose answer never comes
/// at all — the peer's silence cannot otherwise be told from a lost datagram.
/// </para>
/// <para>
/// A byte-wide sequence space makes all of this load-bearing: one hole that is never
/// filled costs a full wrap of 256 values before the stream moves again, which at a
/// round's rate is minutes (<c>docs/analysis/stream-sequencing.md</c>).
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
/// <param name="pacing">The age at which each peer's records are written again.</param>
public sealed partial class StreamRetransmitService(
    ILogger<StreamRetransmitService> logger,
    RetransmitPacingService pacing)
{
    /// <summary>
    /// Writes one record may spend before its stream is abandoned: the image's own guard,
    /// <c>0xff</c>, and not a number of this host's choosing.
    /// </summary>
    /// <remarks>
    /// <b>The image keeps two bytes per record handle and refuses on their difference.</b>
    /// <c>P2P_SendRecord</c> (<c>0x26b778</c>) reads the writes at handle <c>+0xb</c> and the
    /// acknowledged base at handle <c>+0xc</c>; when <c>writes − acked == 0xff</c> it calls the
    /// channel's abort vector and returns without queueing the record, and otherwise it
    /// increments the writes and hands the record to <c>gate_p2p_record_send</c>
    /// (<c>0x263530</c>), which clears the entry's own retransmit byte, refuses while the
    /// channel is not connected, and appends — aborting the channel if the datagram is full.
    /// </remarks>
    /// <remarks>
    /// That difference is <see cref="Pending.Attempts"/> here: an entry leaves the window when
    /// the peer answers it (<see cref="NoteAnswered"/>), so the count on the oldest held record
    /// is the writes since the base. The guard is therefore checked on the oldest record before
    /// a write and the stream is dropped when it fires, rather than a peer drawing copies of a
    /// stream it stopped reading for the rest of the round.
    /// </remarks>
    private const int AttemptLimit = 0xff;



    /// <summary>
    /// Stream windows by peer and by the identifier's low twelve bits. Held weakly, so a
    /// peer that is gone takes its window with it.
    /// </summary>
    private readonly ConditionalWeakTable<PeerSession, Dictionary<ushort, StreamWindow>> windows = [];

    /// <summary>
    /// Records the records of one write, and returns the re-sends that go in front of
    /// them.
    /// </summary>
    /// <remarks>
    /// Called from the write path before the frame is built, so the re-sends and the new
    /// records travel in one frame, in the order the peer has to read them. A record is
    /// held only if the peer answers it
    /// (<see cref="PeerAcknowledgementUtils.WaitsForAcknowledgement"/>): a tick record is
    /// numbered by its class rather than by a counter and is never answered.
    /// </remarks>
    /// <param name="session">Peer the records are being written to.</param>
    /// <param name="messages">Records of the write, in order.</param>
    /// <returns>The re-sends followed by the records, or the records alone.</returns>
    public IReadOnlyList<UdpMessage> NoteWriting(PeerSession session, IReadOnlyList<UdpMessage> messages)
    {
        var due = new List<UdpMessage>();
        var now = GameClockUtils.NowMilliseconds;
        var byStream = windows.GetOrCreateValue(session);
        foreach (var message in messages)
        {
            if (!PeerAcknowledgementUtils.WaitsForAcknowledgement(message))
            {
                continue;
            }

            var stream = MatchRecordSequenceService.StreamOf(message.Type);
            if (!byStream.TryGetValue(stream, out var window))
            {
                window = new StreamWindow();
                byStream[stream] = window;
            }

            var pending = window.Pending;

            // What is still held is what the peer has not taken, and the oldest of
            // them is the one it is waiting for.
            if (pending.Count > 0 && now - pending[0].WrittenAt >= pacing.IntervalFor(session))
            {
                AddRetries(stream, pending, due, now);
            }

            // A copy of a held record keeps the byte it already carries rather than
            // entering the window a second time: the peer answers a byte, and two
            // entries under one byte would make that answer ambiguous. Its attempt
            // count is kept too, or a re-send would reset the budget it is spending
            // and a peer that stopped reading would draw copies forever. The window
            // places a record by its stream position, so a run that reaches the socket
            // out of numbering order still sits behind the hole it belongs behind
            // (`StreamWindow.Hold`).
            window.Hold(message, now);

            // The image's drain, in the image's unit: see `DrainIfFull`.
            DrainIfFull(stream, pending);
        }

        if (due.Count == 0)
        {
            return messages;
        }

        due.AddRange(messages);
        return due;
    }

    /// <summary>
    /// Frees the record the peer answered, and returns nothing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only that record goes: the peer answers on arrival, not in order
    /// (<see cref="StreamWindow.Free"/>), so an earlier record still held is one it never
    /// answered, and the age paths write it again.
    /// </para>
    /// <para>
    /// <b>Re-sending it here is what flooded a joining client.</b> Every answer used to
    /// return the whole remaining window, so one acknowledgement drew a fresh copy of
    /// every record still pending: the 2026-11-16 join wrote 549 roster records in four
    /// seconds from 72 answers, and a client reading a stream it had already been given
    /// never finished its join. The image's answer branch only marks the entry answered —
    /// its sends come from the receive path's container-order walk and from the beat — so
    /// this returns no records at all.
    /// </para>
    /// </remarks>
    /// <param name="session">Peer that answered.</param>
    /// <param name="recordType">Identifier the answered record travelled under.</param>
    /// <param name="ordinal">Fourth byte the answer echoes.</param>
    /// <returns>An empty list: an answer frees a stream, it does not re-send one.</returns>
    public IReadOnlyList<UdpMessage> NoteAnswered(PeerSession session, ushort recordType, byte ordinal)
    {
        if (windows.TryGetValue(session, out var byStream))
        {
            FreeAnswered(byStream, recordType, ordinal);
        }

        return [];
    }

    /// <summary>
    /// Frees every stream this frame's answers name, at the point the frame is decoded.
    /// </summary>
    /// <remarks>
    /// <b>Decoding is where the image frees a sent entry.</b> An answer is read by
    /// <c>decode_p2p_datagram</c> (<c>0x2666c8</c>), whose <c>0x4000</c> branch marks the entry
    /// the byte names, and the receive path's writers all run after that decode. Here the host
    /// answers the frame's own records in the dispatch that follows, and that answer pass
    /// writes — so a free taken after it re-sends entries the frame is about to acknowledge,
    /// and a peer answers a byte once. The order the capture checks is the answer list: the
    /// 2026-11-18 17:25 session carries 949 room-stream writes and 947 answers, aligned byte
    /// for byte in order, none before its write.
    /// </remarks>
    /// <param name="session">Peer that answered.</param>
    /// <param name="inboundMessages">Records the frame carried; its answers are the ones with
    /// <see cref="PeerAcknowledgementUtils.AcknowledgementBit"/> set.</param>
    public void NoteAnswers(PeerSession session, IReadOnlyCollection<UdpMessage> inboundMessages)
    {
        if (!windows.TryGetValue(session, out var byStream))
        {
            return;
        }

        foreach (var message in inboundMessages)
        {
            if (PeerAcknowledgementUtils.IsRecordAcknowledgement(message))
            {
                FreeAnswered(byStream, message.Type, message.Flags);
            }
        }
    }

    /// <summary>
    /// Frees the one record of a stream an answer names, without taking the gate.
    /// </summary>
    /// <param name="byStream">The peer's windows, by stream.</param>
    /// <param name="recordType">Identifier the answered record travelled under.</param>
    /// <param name="ordinal">Fourth byte the answer echoes.</param>
    private static void FreeAnswered(
        Dictionary<ushort, StreamWindow> byStream,
        ushort recordType,
        byte ordinal)
    {
        if (!byStream.TryGetValue(MatchRecordSequenceService.StreamOf(recordType), out var window))
        {
            return;
        }

        window.Free(ordinal);
    }

    /// <summary>
    /// Returns the records a peer has left unanswered, for the write the receive path
    /// makes — the way the game's own host re-sends.
    /// </summary>
    /// <remarks>
    /// Called once per inbound frame, before anything that frame makes this host write:
    /// the game's phase tick calls <c>receive_p2p_datagrams()</c> first for the same
    /// reason. Without it, a stream that has lost a value and then goes quiet keeps the
    /// peer waiting until this host happens to write to that stream again, which on the
    /// scoreboard stream can be seconds.
    /// <para>
    /// <b>The age it waits is the peer's paced interval, not a frame's worth.</b> At 50 ms
    /// every inbound datagram wrote the whole window again: the 2026-11-16 join produced 549
    /// roster records in four seconds, most of them duplicates of records the client had
    /// already taken but not yet answered, and a client reading that flood never sent another
    /// record of its own. The recorded host's copies of a delta are 0.6 s apart, which is what
    /// the default interval is.
    /// </para>
    /// <para>
    /// <b>And only the streams the peer's own frame names are considered.</b> That is the
    /// walk <c>P2P_FlushChannelQueues</c> (<c>0x285b58</c>) makes: it indexes the records of
    /// the peer's incoming datagram, takes each identifier's low twelve bits, and for each one
    /// walks the sent queue and re-appends the entries of <em>that</em> stream. A stream the
    /// frame says nothing about is never re-sent, however old its window is — which is the
    /// difference between the image and a timer over every stream at once, and the reason
    /// <c>myserver.pcapng</c> carried six copies of a pair whose first copy the peer had
    /// already answered.
    /// </para>
    /// </remarks>
    /// <param name="session">Peer a frame just arrived from.</param>
    /// <param name="inboundMessages">
    /// Records the frame carried: their answers free the window first, and only the streams
    /// they name are considered for a re-send.
    /// </param>
    /// <returns>The records to write again, oldest stream first.</returns>
    public IReadOnlyList<UdpMessage> NoteReceived(
        PeerSession session,
        IReadOnlyCollection<UdpMessage> inboundMessages)
    {
        var due = new List<UdpMessage>();
        var now = GameClockUtils.NowMilliseconds;
        var named = inboundMessages
            .Select(message => MatchRecordSequenceService.StreamOf(message.Type))
            .ToHashSet();

        NoteAnswers(session, inboundMessages);
        if (!windows.TryGetValue(session, out var byStream))
        {
            return due;
        }

        // The frame's answers have already been freed (`NoteAnswers`, called at decode),
        // so this walk re-appends only what the peer has not taken — which is what the
        // image's flush does with the queue the decode left behind.
        foreach (var (stream, window) in byStream)
        {
            var pending = window.Pending;
            if (!named.Contains(stream)
                || pending.Count == 0
                || now - pending[0].WrittenAt < pacing.IntervalFor(session))
            {
                continue;
            }

            AddRetries(stream, pending, due, now);
        }

        return due;
    }

    /// <summary>Takes every record a peer has left unanswered for too long, on any stream.</summary>
    /// <param name="session">Peer the records were written to.</param>
    /// <returns>The records to write again, oldest stream first.</returns>
    public IReadOnlyList<UdpMessage> TakeUnanswered(PeerSession session)
    {
        var due = new List<UdpMessage>();
        if (!windows.TryGetValue(session, out var byStream))
        {
            return due;
        }

        var now = GameClockUtils.NowMilliseconds;
        foreach (var (stream, window) in byStream)
        {
            if (window.Pending.Count > 0 && now - window.Pending[0].WrittenAt >= pacing.IntervalFor(session))
            {
                AddRetries(stream, window.Pending, due, now);
            }
        }

        return due;
    }

    /// <summary>
    /// Adds a stream's held records to a write, in order, and counts the attempt.
    /// </summary>
    /// <remarks>
    /// What is held is what the peer never answered — the hole and any record written after
    /// it that is still unanswered — and the records it did answer are queued at its end, so
    /// they are not written again. A record that has spent its attempts is left out, so a
    /// peer that has stopped reading does not draw a copy of the stream a frame.
    /// <para>
    /// <b>The guard is the image's, and it ends the stream rather than the record.</b> When the
    /// oldest record's writes have reached <c>0xff</c> the image aborts the channel
    /// (<c>P2P_SendRecord</c>, <c>0x26b778</c>); here the window of that stream is dropped, which
    /// is the same decision without tearing down a session the host is holding for other
    /// reasons. Every record of the stream goes with it, because the peer cannot be moved past
    /// the hole without the hole.
    /// </para>
    /// </remarks>
    /// <param name="stream">Stream being recovered.</param>
    /// <param name="pending">Records still held, oldest first.</param>
    /// <param name="due">The write the copies are added to.</param>
    /// <param name="now">Instant of this write, in milliseconds since boot.</param>
    private void AddRetries(ushort stream, List<Pending> pending, List<UdpMessage> due, long now)
    {
        // The image's own check, on the value before this write: writes − acked == 0xff ends
        // the stream. It is tested on the oldest record because that is the one the base is
        // measured from.
        if (pending.Count > 0 && pending[0].Attempts >= AttemptLimit)
        {
            logger.LogError(
                "Stream 0x{Stream:x3} is abandoned after {Attempts} unanswered write(s) of ordinal "
                + "0x{Ordinal:x2}: the peer never took the byte everything behind it waits for",
                stream,
                pending[0].Attempts,
                pending[0].Ordinal);
            pending.Clear();
            return;
        }

        var attempts = 0;
        foreach (var entry in pending)
        {
            if (entry.Attempts >= AttemptLimit)
            {
                continue;
            }

            entry.Attempts++;
            entry.WrittenAt = now;
            // The byte is the one the record went out with and the peer is waiting for; the
            // send path must not stamp a fresh one over it.
            due.Add(FrameBuilderUtility.MessageOf(entry.Type, entry.Body, entry.Ordinal)
                with { FixedOrdinal = true });
            attempts++;
        }

        if (attempts == 0)
        {
            return;
        }

        logger.LogDebug(
            "Stream 0x{Stream:x3} writes {Count} unanswered record(s) again, from 0x{Ordinal:x2}: "
            + "the peer did not take them and cannot move past them",
            stream,
            attempts,
            pending[0].Ordinal);
    }
}
