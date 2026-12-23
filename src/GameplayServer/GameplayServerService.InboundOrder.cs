using System.Diagnostics.CodeAnalysis;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The order a peer's records are read in: each stream's one after another, whatever order
/// their datagrams arrived in.
/// </summary>
public sealed partial class GameplayServerService
{
    /// <summary>The records that arrived ahead of a missing one.</summary>
    private readonly EarlyRecordService earlyRecords = new();

    /// <summary>
    /// Reads a peer's next record: a held one its stream has reached, or the oldest queued.
    /// </summary>
    /// <param name="session">Peer to read from.</param>
    /// <param name="record">The record read.</param>
    /// <returns><c>false</c> when there is nothing left to read.</returns>
    private bool TryReadRecord(PeerSession session, [NotNullWhen(true)] out QueuedRecord? record)
    {
        record = earlyRecords.TakeReadable(session, held => IsReadable(session, held));
        if (record is not null)
        {
            return true;
        }

        if (inboundRecords.TryDequeue(session.RemoteAddress, out var queued))
        {
            record = queued;
            return true;
        }

        return false;
    }

    /// <summary>Whether a held record is the next of its stream, or opens it again.</summary>
    private bool IsReadable(PeerSession session, QueuedRecord record) =>
        inboundGate.ExpectedOf(session.RemoteAddress, record.Type) is not { } expected
        || (record.Flags == expected && !earlyRecords.AwaitsRestart(session, record.Type))
        || OpensAgain(session, record, expected);

    /// <summary>
    /// Whether a record is read now. One that is ahead of its stream is held instead, and
    /// read when the missing record has been.
    /// </summary>
    /// <param name="session">Peer the record arrived from.</param>
    /// <param name="record">Record that arrived.</param>
    /// <returns><c>true</c> when the record goes to its handler now.</returns>
    private bool TakeInOrder(PeerSession session, QueuedRecord record)
    {
        var expected = inboundGate.ExpectedOf(session.RemoteAddress, record.Type);
        var opensLater = expected is { } waiting && receivedRecords.IsAheadOfRestart(session, record, waiting);
        var waitsForRestart = opensLater
            || (earlyRecords.AwaitsRestart(session, record.Type) && !receivedRecords.IsCopy(session, record));
        if (!waitsForRestart && inboundGate.TryTake(session.RemoteAddress, record.Type, record.Flags))
        {
            return true;
        }

        if (earlyRecords.TryHold(session, record, opensLater))
        {
            logger.LogDebug(
                "[{LogPrefix}] IN {RemoteAddress} holds 0x{MessageType:x4} ordinal 0x{Ordinal:x2}: the stream is waiting for 0x{Expected:x2}",
                LogPrefix,
                session.RemoteAddress,
                record.Type,
                record.Flags,
                expected ?? 0);
        }
        else
        {
            logger.LogWarning(
                "[{LogPrefix}] IN {RemoteAddress} lost 0x{MessageType:x4} ordinal 0x{Ordinal:x2}: too many records wait for 0x{Expected:x2}",
                LogPrefix,
                session.RemoteAddress,
                record.Type,
                record.Flags,
                expected ?? 0);
        }

        return false;
    }

    /// <summary>Whether a record at ordinal <c>0</c> starts its stream over.</summary>
    private bool OpensAgain(PeerSession session, QueuedRecord record, byte expected) =>
        record.Flags == 0
        && receivedRecords.Restarts(session, record, expected, MatchSequences.RelayEpochOf(record.Type));
}
