using System.Diagnostics.CodeAnalysis;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The order a peer's records are read in: each channel's one after another, whatever order
/// their datagrams arrived in (<see cref="InboundChannelService"/>).
/// </summary>
public sealed partial class GameplayServerService
{
    private InboundChannelService? inboundChannels;

    /// <summary>The channels each peer writes its numbered records on.</summary>
    private InboundChannelService InboundChannels => inboundChannels ??= new InboundChannelService(logger);

    /// <summary>Reads a peer's next record: a waiting one whose turn has come, or the oldest queued.</summary>
    /// <param name="session">Peer to read from.</param>
    /// <param name="record">The record read.</param>
    /// <param name="isCopy">Whether the record has been read before.</param>
    /// <returns><c>false</c> when there is nothing left to read.</returns>
    private bool TryReadRecord(
        PeerSession session,
        [NotNullWhen(true)] out QueuedRecord? record,
        out bool isCopy)
    {
        isCopy = false;
        if (InboundChannels.TryReadWaiting(session, out record))
        {
            return true;
        }

        while (inboundRecords.TryDequeue(session.RemoteAddress, out var queued))
        {
            InboundChannels.EnterSet(session, queued);
            RestartReopenedReportStream(session, queued.Type, queued.Flags, queued.Body);
            var turn = InboundChannels.Read(session, queued);
            if (turn != InboundRecordTurn.Later)
            {
                record = queued;
                isCopy = turn == InboundRecordTurn.Copy;
                return true;
            }
        }

        return false;
    }
}
