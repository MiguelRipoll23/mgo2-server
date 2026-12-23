using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Udp;
using Microsoft.Extensions.DependencyInjection;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The stream numbering of the gameplay server: the fourth byte each numbered record it
/// writes carries, stamped on the send path.
/// </summary>
public sealed partial class GameplayServerService
{
    private MatchRecords.MatchRecordSequenceService? matchSequences;

    private MatchRecords.MatchRecordSequenceService MatchSequences =>
        matchSequences ??= serviceProvider.GetRequiredService<MatchRecords.MatchRecordSequenceService>();

    /// <summary>
    /// Stamps the numbered records of a write with the fourth byte their stream will carry,
    /// in the order they are about to be written.
    /// </summary>
    /// <remarks>
    /// <p>
    /// <b>A relayed record is numbered like this host's own.</b> The image's relay reads the
    /// record off the sender's queue and sends it to each other player with
    /// <c>P2P_SendRecord</c> (<c>P2P_DrainRecordQueues</c>, <c>0x277E78</c>), which stamps it
    /// from that player's own handle. The recipient keeps one expectation per stream for
    /// everything its host writes, so a relayed record carrying its sender's byte is a hole
    /// the reader stops at (<c>read_queued_p2p_message</c>, <c>0x26b5c8</c>). An answer is
    /// left alone: it echoes the byte of the record it answers.
    /// </p>
    /// <p>
    /// <b>Every numbered stream is stamped here, per session.</b> A stream's byte is the
    /// peer's own count of what it has been written, so a second peer's briefing opens each
    /// stream at zero and not at the value the first peer's records left the room's counter
    /// on: the room's counter numbers one reader, and a peer handed its values reads a hole
    /// at the first one it never received and refuses the rest (2026-12-02: the second
    /// client's countdown, ready states and round start were written from <c>0x16</c> and
    /// its briefing never drew). A restart of a stream by the room (<see cref="MatchRecords.MatchRecordSequenceService.Forget(ushort)"/>)
    /// restarts every session's count. The roster exchange's records come from several
    /// publishers — the join's run, the scoreboard, the ticket count, the team arrays — and
    /// its counter is read before the write, so a record can be numbered in build order and
    /// written in another. That is the run the client refuses with everything behind it, and
    /// the reason the number belongs to the send path. The other streams are numbered by
    /// <c>MatchRecordSequenceService</c> when their frames are built, and are left as they
    /// are.
    /// </p>
    /// <p>
    /// <b>A record below the numbered range or already carrying the answer bit is left
    /// alone.</b> The tick is numbered by its class rather than by a counter, the handshake
    /// has no place in a stream, and the frame acknowledgement is not a record. The image
    /// gates on the same bit and descriptor (`P2P_SendRecord`, 0x26b778).
    /// </p>
    /// </remarks>
    /// <param name="session">Session the records are written through.</param>
    /// <param name="messages">Records of the write, in order.</param>
    /// <param name="ofThisHost">Whether this host built the records.</param>
    /// <returns>The records with their fourth bytes stamped, or the same list when none needed one.</returns>
    private IReadOnlyList<UdpMessage> NumberRecords(
        PeerSession session,
        IReadOnlyList<UdpMessage> messages,
        bool ofThisHost)
    {
        List<UdpMessage>? numbered = null;
        for (var index = 0; index < messages.Count; index++)
        {
            var message = messages[index];
            if (message.FixedOrdinal
                || !RecordEntryFramingUtils.DeclaresSequenced(message.Type)
                || !PeerAcknowledgementUtils.WaitsForAcknowledgement(message))
            {
                continue;
            }

            var stream = MatchRecords.MatchRecordSequenceService.StreamOf(message.Type);
            var isExchange = stream == MatchRecords.MatchRecordSequenceService.StreamOf(
                UdpCommandConstants.RoomRecord);
            var epoch = ofThisHost
                ? MatchSequences.EpochOf(message.Type)
                : MatchSequences.RelayEpochOf(message.Type);
            numbered ??= [.. messages];
            var ordinal = session.TakeStreamOrdinal(stream, isExchange ? 0 : epoch, out var opens);
            if (opens)
            {
                // The window still holds the count the stream was restarted from, and would
                // read this record as one the peer has already answered.
                retransmit.Reopen(session, stream);
            }

            numbered[index] = message with { Flags = ordinal };
        }

        return numbered ?? messages;
    }
}
