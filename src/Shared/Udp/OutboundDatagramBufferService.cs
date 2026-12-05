using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.Shared.Udp;

/// <summary>
/// The datagram a channel is filling: entries appended one at a time until the next one no
/// longer fits, advanced by the same four-byte-aligned rule as the inbound queue.
/// </summary>
/// <remarks>
/// <para>
/// <b>It is the send path's half of the image's queue pair.</b>
/// <c>append_udp_datagram_to_send_buffer</c> (<c>0x2696d8</c>) copies one record header and
/// its body into the datagram under construction, advances the write offset by
/// <c>(3 + size) &amp; 0xfffc</c>, and returns the entry's size — or <c>0xffffffff</c> when the
/// record does not fit, which is how the send path learns that this datagram is full and the
/// next record starts a new one. It clears the entry's retransmit byte on the way, because a
/// record that has just gone out is no longer waiting to.
/// </para>
/// <para>
/// <b>Both paths therefore pack by the same arithmetic.</b> A frame carries records while
/// <c>aligned(4 + body)</c> still fits, and the remainder becomes the next frame, which is the
/// split <see cref="Split"/> reproduces. Nothing is padded on the wire: the alignment is
/// bookkeeping between entries, and the slack it leaves is never written, exactly as the
/// image's buffer leaves it.
/// </para>
/// </remarks>
public static class OutboundDatagramBufferService
{
    /// <summary>
    /// Capacity of the buffer being filled, which is the frame's <b>content region</b> and not
    /// the datagram: the image appends records to the content and the chain, keys and tail
    /// digest are added around it afterwards, so the bound it tests is the content's own.
    /// </summary>
    public const int CapacityBytes = UdpCommandConstants.MaximumContentSize;

    /// <summary>
    /// Capacity of the queue a peer files a session's received records in until its game
    /// reads them: <c>0x578</c>, the receive buffer <c>receive_p2p_datagrams</c>
    /// (<c>0x2620d8</c>) hands to <c>recvfrom</c>. The figure is an inference, and a
    /// conservative one: an RPCS3 dump of 2026-12-05 reads the received-record queue's own
    /// capacity word (session <c>+0x3c</c>) as <c>0x2000</c>, so a datagram bounded by it costs
    /// the peer far less than the queue holds.
    /// </summary>
    public const int PeerQueueCapacityBytes = 0x578;

    /// <summary>
    /// The most one datagram may file in the peer's received-record queue: the quarter of the
    /// queue the peer always has free when a datagram arrives, 350 bytes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A datagram is bounded by what it costs the reader, not only by its wire size.</b>
    /// The peer files every record of a datagram as a twelve-byte entry header and its body,
    /// four-byte aligned (<c>P2P_QueueInboundRecord</c>, <c>0x269b00</c>), so a 500-byte
    /// datagram of small records costs it up to 900 bytes. Before it decodes a datagram, the
    /// peer frees its unsequenced entries only when the queue is more than three quarters
    /// full (<c>receive_p2p_datagrams</c> calling <c>P2P_Session_MarkConsumedRecords</c>,
    /// <c>0x263df0</c>), and it closes the session when an entry does not fit
    /// (<c>decode_p2p_datagram</c>, <c>0x2666c8</c>, through vtable slot 2,
    /// <c>P2P_Session_Close</c>) — the <c>0x2001</c> disconnect, after the red "connection not
    /// stable" its closed session raises first.
    /// </para>
    /// <para>
    /// <b>So a datagram never files more than the quarter above that threshold.</b> A queue at
    /// or under three quarters takes it whole, and one over three quarters is emptied of its
    /// unsequenced entries first. The bots' tick records are what this bounds: fifteen players'
    /// ticks ride this one session, where a real room gives each peer its own, and the room's
    /// two tick datagrams written back to back filed 1 300 to 1 800 bytes whenever a client
    /// read both in one pass (local Survival run of 2026-12-04: about sixteen such pairs a
    /// second once the bots fought, and the host session closed 24 s later).
    /// </para>
    /// </remarks>
    public const int PeerQueueHeadroomBytes =
        PeerQueueCapacityBytes - ((PeerQueueCapacityBytes * 3) >> 2);

    /// <summary>
    /// What a record costs the peer that files it: the entry header, the body as its length
    /// field states it, and the four-byte alignment the queue advances by.
    /// </summary>
    /// <remarks>
    /// An unsequenced record's length field counts the byte where a sequenced record keeps its
    /// ordinal, and the peer copies that byte as the body's first, so its entry is one byte
    /// longer than its body (<c>MessageCodecUtility.ReadBodyLength</c>).
    /// </remarks>
    /// <param name="message">The record to cost.</param>
    /// <returns>Bytes the record takes in the peer's received-record queue.</returns>
    public static int PeerQueueFootprint(UdpMessage message)
    {
        var filedLength = RecordEntryFramingUtils.DeclaresSequenced(message.Type)
            ? message.Body.Length
            : message.Body.Length + 1;
        return RecordEntryFramingUtils.AlignedSize(RecordEntryFramingUtils.EntrySize(filedLength));
    }

    /// <summary>
    /// Whether one more record fits, which is the image's own test before it copies.
    /// </summary>
    /// <param name="used">Bytes already in the datagram.</param>
    /// <param name="recordSize">Size of the record about to be appended, header included.</param>
    /// <returns><c>true</c> when the record fits.</returns>
    public static bool Fits(int used, int recordSize) => recordSize + used <= CapacityBytes;

    /// <summary>
    /// Advances the datagram's write offset past a record, by the image's aligned rule.
    /// </summary>
    /// <param name="used">Bytes already in the datagram.</param>
    /// <param name="recordSize">Size of the record appended, header included.</param>
    /// <returns>The datagram's new size.</returns>
    public static int Append(int used, int recordSize) =>
        used + RecordEntryFramingUtils.AlignedSize(recordSize);

    /// <summary>The image's refusal answer, <c>0xffffffff</c>.</summary>
    public const int Refused = -1;

    /// <summary>
    /// Appends one record if it fits, and answers the image's way: a refusal when the
    /// datagram has no room, and otherwise where the buffer now ends.
    /// </summary>
    /// <remarks>
    /// <b>This is one call, not two.</b> <c>append_udp_datagram_to_send_buffer</c> tests the
    /// room and copies in the same body, so a caller that tested with <see cref="Fits"/> and
    /// then advanced with <see cref="Append"/> would be keeping the same decision in two
    /// places. The image returns the record's size; what its caller needs is only "taken or
    /// not", and what this packer needs is where the next record starts, so the answer is the
    /// new offset — the size plus the alignment, or <see cref="Refused"/>.
    /// </remarks>
    /// <param name="used">Bytes already in the datagram.</param>
    /// <param name="recordSize">Size of the record, its header included.</param>
    /// <returns>The datagram's new size, or <see cref="Refused"/>.</returns>
    public static int AppendToBuffer(int used, int recordSize) =>
        Fits(used, recordSize) ? Append(used, recordSize) : Refused;

    /// <summary>
    /// Groups messages into datagrams by that rule: as many as fit, in order, each record's
    /// size being its four-byte header and its body, and no datagram filing more than
    /// <see cref="PeerQueueHeadroomBytes"/> in the reader's queue.
    /// </summary>
    /// <param name="messages">Messages to write, in order.</param>
    /// <returns>The groups, in order, each one datagram.</returns>
    public static List<IReadOnlyList<UdpMessage>> Split(IReadOnlyList<UdpMessage> messages)
    {
        var groups = new List<IReadOnlyList<UdpMessage>>();
        var group = new List<UdpMessage>();
        var used = 0;
        var filed = 0;

        foreach (var message in messages)
        {
            // A record's wire size is its identifier, its length byte, its fourth byte and
            // the body; that whole record is what the image's buffer appends.
            var recordSize = UdpCommandConstants.MessageHeaderSize + message.Body.Length;
            var footprint = PeerQueueFootprint(message);

            // The gate's own answer decides the split: a refusal starts the next datagram,
            // which is the image's append answering -1 and its caller beginning a new
            // buffer (RecordSendGateService). A record the reader's queue could not take
            // beside the rest of this datagram starts the next one as well.
            var appended = RecordSendGateService.TryAppend(used, recordSize);
            if (group.Count > 0
                && (appended == Refused || filed + footprint > PeerQueueHeadroomBytes))
            {
                groups.Add(group);
                group = [message];
                used = Append(0, recordSize);
                filed = footprint;
                continue;
            }

            group.Add(message);
            filed += footprint;

            // A record larger than a whole datagram's content region travels alone rather
            // than being cut, so its refusal is answered with a buffer that starts at it.
            used = appended == Refused ? Append(0, recordSize) : appended;
        }

        if (group.Count > 0)
        {
            groups.Add(group);
        }

        return groups;
    }
}
