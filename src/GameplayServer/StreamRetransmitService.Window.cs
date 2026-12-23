using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Udp;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The outstanding records of a stream, measured the way the image measures its queue, and the
/// drain that keeps the window under the queue's capacity.
/// </summary>
public sealed partial class StreamRetransmitService
{
    /// <summary>
    /// One stream's outstanding records, held in the order the peer reads them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The list is ordered by the stream, not by the socket.</b> A record's fourth byte is
    /// its place in an ordered channel, but two writers can number their records and then
    /// reach the send path in the other order — the round-start run of 2026-11-18 does
    /// exactly that, writing <c>0x67</c>/<c>0x68</c> one frame before the <c>0x5e…0x66</c>
    /// they follow. A list in call order would put those two ahead of the hole they belong
    /// behind, and a re-send would write them ahead of it. Placing every entry by its
    /// sequence keeps the head the byte the peer is waiting for, which is the byte a re-send
    /// has to start at.
    /// </para>
    /// <para>
    /// <b>The sequence is the byte, unwrapped.</b> The stream's counter is one byte wide, so
    /// the place of a new record is read from its distance to the newest one already held:
    /// a small forward distance extends the sequence, a large one is a record from before
    /// it. That is enough for a window the size of this one — a drain keeps it near a
    /// dozen — and it survives the wrap, which a plain comparison of bytes cannot.
    /// </para>
    /// </remarks>
    private sealed class StreamWindow
    {
        /// <summary>
        /// How far behind the newest record an answered position is remembered. A byte-wide
        /// counter cannot name a record further back than half its range, so nothing older can
        /// be told apart from a new record anyway.
        /// </summary>
        private const long AnsweredMemory = 0x80;

        /// <summary>Records held, oldest first: the order the peer reads and a re-send keeps.</summary>
        public List<Pending> Pending { get; } = [];

        private readonly HashSet<long> answered = [];
        private bool started;
        private byte newestOrdinal;
        private long newestSequence;

        /// <summary>
        /// Holds one written record, placed by its stream position, unless the peer has
        /// already taken that position.
        /// </summary>
        /// <remarks>
        /// A copy of a held record keeps the byte it already carries rather than entering
        /// the window a second time: the peer answers a byte, and two entries under one byte
        /// would make that answer ambiguous. A copy whose position the peer has already
        /// answered — a scoreboard delta's later copy, written after its answer arrived — is
        /// not held at all. Holding it would put a byte the peer has already passed at the
        /// head of the window, where every re-send would start with it and the attempts it
        /// spends would end a stream that has nothing wrong with it.
        /// </remarks>
        /// <param name="message">Record just written.</param>
        /// <param name="now">Instant of the write, in milliseconds since boot.</param>
        public void Hold(UdpMessage message, long now)
        {
            var held = Pending.Find(entry => entry.Type == message.Type && entry.Ordinal == message.Flags);
            if (held is not null)
            {
                held.WrittenAt = now;
                return;
            }

            var sequence = SequenceOf(message.Flags);
            if (answered.Contains(sequence))
            {
                return;
            }

            var at = Pending.FindIndex(entry => entry.Sequence > sequence);
            Pending.Insert(
                at < 0 ? Pending.Count : at,
                new Pending(message.Type, message.Flags, message.Body, now, sequence));
        }

        /// <summary>Records written since the oldest one that is still unanswered.</summary>
        public long Reach => Pending.Count == 0 ? 0 : newestSequence - Pending[0].Sequence;

        /// <summary>
        /// Frees the one record the peer's answer names, and nothing before it.
        /// </summary>
        /// <remarks>
        /// <b>An answer is not cumulative.</b> <c>decode_p2p_datagram</c> answers a record as it
        /// queues it, and the reader (<c>read_queued_p2p_message</c>, <c>0x26b5c8</c>) takes a
        /// sequenced record only when its byte is the one the stream expects — on a mismatch it
        /// stops at the head and keeps everything queued. So an answer for byte W says W arrived,
        /// not that the bytes before it did. The client of 2026-12-04 answered 0xc1 onwards
        /// while 0xbf and 0xc0 had been lost in one datagram; a cumulative free stopped
        /// re-sending them, its queue filled behind 0xc0 and the session closed
        /// (<i>CONNECTION NOT STABLE</i>). Whatever stays held after this is exactly the set the
        /// peer never answered, which is what the re-send paths write again.
        /// </remarks>
        /// <param name="ordinal">Fourth byte the answer echoes.</param>
        public void Free(byte ordinal)
        {
            var index = Pending.FindIndex(entry => entry.Ordinal == ordinal);
            if (index < 0)
            {
                return;
            }

            answered.Add(Pending[index].Sequence);
            answered.RemoveWhere(sequence => sequence < newestSequence - AnsweredMemory);
            Pending.RemoveAt(index);
        }

        /// <summary>
        /// The unwrapped place of a record carrying this byte, advancing the stream when it
        /// is a new record and not when it is one from before the newest.
        /// </summary>
        /// <param name="ordinal">Fourth byte the record carries.</param>
        /// <returns>Its sequence, counted across the byte's wrap.</returns>
        private long SequenceOf(byte ordinal)
        {
            if (!started)
            {
                started = true;
                newestOrdinal = ordinal;
                newestSequence = 0;
                return 0;
            }

            var delta = (ordinal - newestOrdinal) & 0xff;
            if (delta == 0)
            {
                return newestSequence;
            }

            if (delta < 0x80)
            {
                newestSequence += delta;
                newestOrdinal = ordinal;
                return newestSequence;
            }

            return newestSequence - (0x100 - delta);
        }
    }

    /// <summary>
    /// Capacity of one stream's window, in bytes: the record queue's own capacity word.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The header is established; the number is stated with what it rests on.</b> A queue's
    /// header is a pair of halfwords — capacity at <c>+0</c>, used at <c>+2</c> — which is what
    /// <c>P2P_QueueRecordHandles</c> (<c>0x269ca8</c>) tests when it refuses with
    /// <c>0xffffffff</c> for <c>capacity &lt; used + size</c>, and what
    /// <c>P2P_CompactRecordQueue</c> (<c>0x269ea8</c>) shrinks as it drops delivered entries.
    /// <b>No function writes the capacity:</b> <c>P2P_ResetRecordHandleTable</c>
    /// (<c>0x269808</c>) sets only the used halfword, to <c>0xc</c>, and the slots' queue
    /// pointers are already in place when it runs, so the capacity is laid out before any of
    /// this code.
    /// </para>
    /// <para>
    /// <b>The number is read from a live client, not the code.</b> The queue
    /// <c>P2P_FlushChannelQueues</c> (<c>0x285b58</c>) drains is the session's sent-record
    /// queue, the pointer at session <c>+0x34</c>, and its header reads capacity
    /// <c>0x4000</c> in every one of the 24 sessions of an RPCS3 dump taken mid-briefing
    /// (2026-12-05); the received-record queue beside it, at <c>+0x3c</c>, reads
    /// <c>0x2000</c>. An earlier figure, <c>0x578</c>, was the receive buffer applied to this
    /// queue by inference, and it drained at 700 bytes — a dozen records of the settings
    /// burst, written before any answer could arrive. On a remote Survival join two of the
    /// burst's datagrams were lost, the drain had already forgotten them, and the client's
    /// <c>0x001</c> reader waited at <c>0x1c</c> for the rest of the session with the briefing
    /// never built (<c>docs/analysis/join-stall-after-mode2.md</c> §95). The <i>rule</i> below
    /// — half, then a quarter, oldest first — is the image's.
    /// </para>
    /// </remarks>
    private const int WindowCapacityBytes = 0x4000;

    /// <summary>Where a stream's window is drained: half its capacity, 8 192 bytes.</summary>
    private const int DrainThresholdBytes = WindowCapacityBytes >> 1;

    /// <summary>
    /// What a drain leaves: everything under a quarter of the capacity, 4 096 bytes.
    /// </summary>
    /// <remarks>
    /// The image takes <c>used − (capacity &gt;&gt; 2)</c> as the amount to free and walks the
    /// oldest entries subtracting each one's size from it until nothing of that budget is left.
    /// </remarks>
    private const int DrainTargetBytes = WindowCapacityBytes >> 2;

    /// <summary>
    /// Forgets a stream's window, because its next record opens the stream at zero again.
    /// </summary>
    /// <remarks>
    /// The peer has closed the channel the held records were for, and an ordinal it answered
    /// there says nothing about the same ordinal here.
    /// </remarks>
    /// <param name="session">Peer the stream is written to.</param>
    /// <param name="stream">Identifier's low twelve bits.</param>
    public void Reopen(PeerSession session, ushort stream)
    {
        if (windows.TryGetValue(session, out var byStream))
        {
            byStream.Remove(stream);
        }
    }

    /// <summary>How far past an unanswered record a paced stream may run.</summary>
    private const int PacedReach = 64;

    /// <summary>
    /// Whether a stream can take more records without losing the one its peer still waits for.
    /// </summary>
    /// <remarks>
    /// For a writer that can wait, which is the one that writes a late spectator the whole
    /// room. A byte cannot tell a record half its range ahead from an old copy, so a peer
    /// that is written that far past a hole answers those records and discards them, and
    /// nothing writes them again. Staying under a quarter of the queue also keeps the drain
    /// (<see cref="DrainIfFull"/>) from forgetting the hole itself.
    /// </remarks>
    /// <param name="session">Peer the records would be written to.</param>
    /// <param name="recordType">Identifier the next record travels under.</param>
    /// <returns><c>true</c> when the next record can be written now.</returns>
    public bool HasRoom(PeerSession session, ushort recordType) =>
        !windows.TryGetValue(session, out var byStream)
        || !byStream.TryGetValue(MatchRecordSequenceService.StreamOf(recordType), out var window)
        || (window.Reach < PacedReach && UsedBytes(window.Pending) < DrainTargetBytes);

    /// <summary>
    /// The bytes a stream's window is using, by the queue's own accounting: every entry's
    /// twelve-byte header and body, advanced by <c>(3 + size) &amp; 0xfffc</c>.
    /// </summary>
    /// <param name="pending">Records held, oldest first.</param>
    /// <returns>Bytes the image's queue would be holding them in.</returns>
    private static int UsedBytes(List<Pending> pending) =>
        pending.Sum(entry => SizeBytes(entry.Body.Length));

    /// <summary>The bytes one held record takes in the image's queue.</summary>
    /// <param name="bodyLength">Length of the record's body.</param>
    /// <returns>Its entry size, aligned.</returns>
    private static int SizeBytes(int bodyLength) =>
        RecordEntryFramingUtils.AlignedSize(RecordEntryFramingUtils.EntrySize(bodyLength));

    /// <summary>
    /// Drops the oldest records of a stream that has reached half the queue's capacity, until
    /// what is held fits under a quarter of it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The image's drain, in the image's unit.</b> <c>P2P_FlushChannelQueues</c>
    /// (<c>0x285b58</c>) drains a queue that has reached <c>capacity &gt;&gt; 1</c> back under
    /// <c>capacity &gt;&gt; 2</c>, oldest first, subtracting each entry's size from the amount to
    /// free until none of it is left. Each freed sequenced entry has its acknowledged base at
    /// <c>+0xc</c> set to its write count at <c>+0xb</c>, so a record it forgets is one it will
    /// neither count nor write again.
    /// </para>
    /// <para>
    /// Removing the entry here is that same decision: the window is the outstanding set, and
    /// what leaves it stops being re-sent.
    /// </para>
    /// </remarks>
    /// <param name="stream">Stream the records belong to, for the log line.</param>
    /// <param name="pending">Records held for it, oldest first.</param>
    private void DrainIfFull(ushort stream, List<Pending> pending)
    {
        var used = UsedBytes(pending);
        if (used < DrainThresholdBytes)
        {
            return;
        }

        var freed = 0;
        var remaining = used;
        while (freed < pending.Count && remaining >= DrainTargetBytes)
        {
            remaining -= SizeBytes(pending[freed].Body.Length);
            freed++;
        }

        logger.LogDebug(
            "Stream 0x{Stream:x3} drains {Count} record(s), leaving {Bytes} of {Limit} bytes: the "
            + "window reached half the queue's capacity",
            stream,
            freed,
            remaining,
            WindowCapacityBytes);
        pending.RemoveRange(0, freed);
    }
}
