using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Udp;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The per-session outbox: what a tick writes to a peer is held here and packed into
/// datagrams once, when the tick ends.
/// </summary>
/// <remarks>
/// <para>
/// <b>The image's send buffer, per peer.</b> A record the client sends is appended to the
/// peer's datagram buffer (<c>gate_p2p_record_send</c>, <c>0x263530</c>, then
/// <c>append_udp_datagram_to_send_buffer</c>, <c>0x2696d8</c>), and the buffer goes out
/// with the frame, so every record of one frame shares datagrams. Here every
/// <see cref="WriteMessages"/> of a tick appends to the session's outbox in call order, and
/// the flush packs the whole outbox with the same packer
/// (<see cref="OutboundDatagramBufferService.Split"/>): a beat, the answers to the frame
/// it crossed and a run written in the same tick reach the peer in as few datagrams as
/// they fit in, each on its own counter.
/// </para>
/// <para>
/// <b>Peers are flushed in connection pool order.</b> The image's transmit
/// (<c>send_p2p_datagrams</c>, <c>0x2625f8</c>) walks its pool slots in index order,
/// whoever the peer is and whatever it was written first
/// (<see cref="Shared.Types.PeerSession.PoolSlot"/>). The image starts that walk further
/// along only after its bandwidth budget cut one short; this host has no such budget.
/// </para>
/// <para>
/// <b>The order within a peer is the call order.</b> A record's fourth byte is stamped and its
/// retransmit window entered when it is appended, not when it is flushed, so the
/// numbering and the wire order are still one sequence: nothing reorders the outbox.
/// </para>
/// <para>
/// <b>A pre-keyed write is not held.</b> A session that has not completed its handshake
/// is written at once, as it always was: the opening keep-alive and the handshake reply
/// each travel in their own frame under the pre-handshake key, and the session is keyed
/// before the tick ends, which would otherwise encrypt them under a key the peer does
/// not hold yet. For the same reason a session's outbox is flushed before its transport
/// is reopened for a new handshake (<see cref="ReopenHandshake"/>).
/// </para>
/// </remarks>
public sealed partial class GameplayServerService
{
    /// <summary>Records each session has been written this tick, in call order.</summary>
    private readonly Dictionary<PeerSession, List<UdpMessage>> outboxes = [];

    /// <summary>
    /// Holds records for the end of the tick, or writes them at once for a session that is
    /// not keyed yet.
    /// </summary>
    /// <param name="session">Session the records are for.</param>
    /// <param name="messages">Stamped records, in wire order.</param>
    private void Enqueue(PeerSession session, IReadOnlyList<UdpMessage> messages)
    {
        if (!session.Established)
        {
            WriteNow(session, messages);
            return;
        }

        if (!outboxes.TryGetValue(session, out var outbox))
        {
            outbox = [];
            outboxes[session] = outbox;
        }

        outbox.AddRange(messages);
    }

    /// <summary>Writes every session's outbox, as the tick ends.</summary>
    private void FlushOutboxes()
    {
        if (outboxes.Count == 0)
        {
            return;
        }

        foreach (var (session, outbox) in outboxes.OrderBy(entry => entry.Key.PoolSlot).ToList())
        {
            outboxes.Remove(session);
            WriteNow(session, outbox);
        }
    }

    /// <summary>Writes one session's outbox now, ahead of the tick's flush.</summary>
    /// <param name="session">Session to flush.</param>
    private void FlushOutbox(PeerSession session)
    {
        if (outboxes.Remove(session, out var outbox))
        {
            WriteNow(session, outbox);
        }
    }

    /// <summary>Packs records into datagrams and writes them on the session's counters.</summary>
    /// <param name="session">Session to write through.</param>
    /// <param name="messages">Records, in wire order.</param>
    private void WriteNow(PeerSession session, IReadOnlyList<UdpMessage> messages)
    {
        // The image's own packing: each record appended while its aligned size still fits,
        // the rest starting the next datagram (`append_udp_datagram_to_send_buffer`).
        foreach (var group in OutboundDatagramBufferService.Split(messages))
        {
            SendFrame(session, group);
        }
    }
}
