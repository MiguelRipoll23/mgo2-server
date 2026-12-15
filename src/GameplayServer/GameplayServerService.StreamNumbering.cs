using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.DependencyInjection;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The stream numbering of the gameplay server: the fourth byte each of this host's
/// numbered records carries, stamped on the send path.
/// </summary>
public sealed partial class GameplayServerService
{
    private MatchRecords.MatchRecordSequenceService? matchSequences;

    private MatchRecords.MatchRecordSequenceService MatchSequences =>
        matchSequences ??= serviceProvider.GetRequiredService<MatchRecords.MatchRecordSequenceService>();

    /// <summary>
    /// Stamps this host's numbered records with the fourth byte their stream will carry,
    /// in the order they are about to be written.
    /// </summary>
    /// <remarks>
    /// <p>
    /// <b>Only this host's own records are numbered.</b> An answer already carries the byte
    /// of the record it answers and must echo it, and a relayed record is the peer's, not
    /// this host's — its stream is the peer's own and renumbering it would hand the room a
    /// byte the peer never sent.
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
    private IReadOnlyList<UdpMessage> NumberOwnRecords(
        PeerSession session,
        IReadOnlyList<UdpMessage> messages,
        bool ofThisHost)
    {
        if (!ofThisHost)
        {
            return messages;
        }

        List<UdpMessage>? numbered = null;
        for (var index = 0; index < messages.Count; index++)
        {
            var message = messages[index];
            if (message.FixedOrdinal || !PeerAcknowledgementUtils.WaitsForAcknowledgement(message))
            {
                continue;
            }

            var stream = MatchRecords.MatchRecordSequenceService.StreamOf(message.Type);
            var isExchange = stream == MatchRecords.MatchRecordSequenceService.StreamOf(
                UdpCommandConstants.RoomRecord);
            numbered ??= [.. messages];
            numbered[index] = message with
            {
                Flags = session.TakeStreamOrdinal(
                    stream,
                    isExchange ? 0 : MatchSequences.EpochOf(message.Type)),
            };
        }

        return numbered ?? messages;
    }
}
