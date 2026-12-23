using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer;

public sealed partial class GameplayServerService
{
    /// <summary>
    /// The streams a client reports on and this host answers on under the same
    /// identifier: the synced-table request and the weapon-select block, both sets, keyed by
    /// their low twelve bits.
    /// </summary>
    private static readonly HashSet<ushort> ReportStreams =
    [
        .. MatchRecordGenerationUtils.SyncedTableRequestIdentifiers
            .Concat(WeaponSelectionBodiesUtils.ReportIdentifiers)
            .Select(MatchRecordSequenceService.StreamOf),
    ];

    /// <summary>
    /// Answers a report stream from <c>0x00</c> again when the client opens it again.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A client that enters a set opens that set's report streams afresh, and its reader
    /// then waits for <c>0x00</c>.</b> The live run of 2026-12-05 17:39:29 UTC sent
    /// <c>0x12de</c>, <c>0x12e2</c>, <c>0x12e3</c> and <c>0x12e4</c> at <c>00</c> twice within
    /// the same second. This host answered both openings on one count (<c>00</c>, then
    /// <c>01</c>), and the client's reader stayed at <c>00</c>:
    /// its descriptor for vid <c>0x2de</c> held <c>+0xe = 00</c> and
    /// <c>+0xb = 0x72</c>, exactly the 114 reports from the second opening on.
    /// Behind it, the 116 answers <c>01</c>–<c>0x74</c> sat unread in its inbound queue.
    /// The queue reached 8188 of 8192 bytes, <c>P2P_Session_Close</c> ran, and the
    /// client showed CONNECTION NOT STABLE and left.
    /// </para>
    /// <para>
    /// <b>The client's code and the reference agree.</b> <c>SyncedValueTable_Destruct</c>
    /// (0x7376f0) closes the <c>0x2de</c> channel, and <c>SyncedValueTable_GetOrCreate</c>
    /// (0x7382b8) registers it again, so a new table counts both directions from
    /// <c>00</c>. Its <c>SyncedValueTable_Tick</c> (0x739578) repeats <c>e1 &lt;slot&gt;</c> until
    /// a snapshot naming that slot is read, so a snapshot the reader never takes means a
    /// request for every repeat. <c>rounded-ended-by-reaching-tickets-limit</c> shows the
    /// reference doing the same: the client opens <c>0x12de</c> at <c>00</c> again at
    /// t+97.286, and the host answers it at <c>00</c> (t+97.516). It does the same for
    /// <c>0x1ade</c> at t+211.038 and t+211.359.
    /// </para>
    /// <para>
    /// <b>Only these streams, and only this peer's numbering.</b> The room's other members
    /// read the rows under their own counts, and the room's own exchange never reopens
    /// mid-session.
    /// </para>
    /// </remarks>
    /// <param name="session">Session the record arrived on.</param>
    /// <param name="identifier">Identifier the record travelled under.</param>
    /// <param name="ordinal">Fourth byte the record carries.</param>
    /// <param name="body">The record's body, whose slot a reopened table's request names.</param>
    private void RestartReopenedReportStream(PeerSession session, ushort identifier, byte ordinal, byte[] body)
    {
        var stream = MatchRecordSequenceService.StreamOf(identifier);
        if (ObjectStreams.Contains(stream))
        {
            RestartReopenedObjectStream(session, identifier, ordinal, body);
            return;
        }

        if (!ReportStreams.Contains(stream) || !ReopenInbound(session, identifier, ordinal))
        {
            return;
        }

        // A new table on the client is a new mask on the host: the slot's snapshot is owed
        // again (`SyncedTableSnapshotService`).
        if (MatchStartBodiesUtils.IsSyncedTableRequest(body))
        {
            serviceProvider.GetRequiredService<SyncedTableSnapshotService>()
                .Release(identifier, body[MatchStartBodiesUtils.SyncedTableRequestValueIndex]);
        }

        byte? abandoned;
        abandoned = session.RestartStreamOrdinal(stream);

        logger.LogDebug(
            "[{LogPrefix}] IN {RemoteAddress} opened report stream 0x{Stream:x3} again with 0x{MessageType:x4}/00; "
            + "its answers restart at 0x00 (they would have taken 0x{Abandoned:x2})",
            LogPrefix,
            session.RemoteAddress,
            stream,
            identifier,
            abandoned ?? 0);
    }

    /// <summary>
    /// Lets a peer's stream start over when a new round has opened its channel again.
    /// </summary>
    /// <remarks>
    /// Without it the gate keeps the count of the last round played on the set, and refuses
    /// the new round's first records after they have been answered.
    /// </remarks>
    /// <param name="session">Session the record arrived on.</param>
    /// <param name="record">Record that arrived.</param>
    private void RestartReopenedStream(PeerSession session, QueuedRecord record)
    {
        if (inboundGate.ExpectedOf(session.RemoteAddress, record.Type) is not { } expected
            || !OpensAgain(session, record, expected))
        {
            return;
        }

        ReopenInbound(session, record.Type, record.Flags);
        logger.LogDebug(
            "[{LogPrefix}] IN {RemoteAddress} opened stream 0x{Stream:x3} again; it was waiting for 0x{Expected:x2}",
            LogPrefix,
            session.RemoteAddress,
            MatchRecordSequenceService.StreamOf(record.Type),
            expected);
    }

    /// <summary>
    /// Starts a peer's stream over at its record <c>0</c>, unless that record is only late:
    /// the ones behind it have been read, and the stream goes on from them.
    /// </summary>
    /// <returns><c>true</c> when the stream had been opened before and now starts over.</returns>
    private bool ReopenInbound(PeerSession session, ushort identifier, byte ordinal)
    {
        if (ordinal != 0
            || inboundGate.ExpectedOf(session.RemoteAddress, identifier) is not { } expected
            || receivedRecords.IsLateOpening(session, identifier, expected)
            || !inboundGate.Reopen(session.RemoteAddress, identifier, ordinal))
        {
            return false;
        }

        receivedRecords.Forget(session, identifier);
        earlyRecords.Restart(session, identifier);
        return true;
    }

    /// <summary>The streams of the stage objects and the dog tags, keyed by their low twelve bits.</summary>
    private static readonly HashSet<ushort> ObjectStreams =
    [
        .. StageObjects.StageObjectIdentifiersUtils.Identifiers
            .Concat(StageObjects.StageObjectIdentifiersUtils.DogTagIdentifiers)
            .Select(MatchRecordSequenceService.StreamOf),
    ];

    /// <summary>
    /// Takes a client's reopening of a stage object's stream: its records count from
    /// <c>0x00</c> again and its slot is owed the object's state again.
    /// </summary>
    /// <remarks>
    /// Unlike a report stream, an object's stream is also written to the clients that did not
    /// ask, so one of them can have read records before its own first request arrives. The
    /// room restarts these streams where a set is entered
    /// (<see cref="MatchRecordGenerationUtils.ReportStreams"/>), and the client's first opening
    /// after that restart is the one it already counts for. Only a second one restarts it.
    /// </remarks>
    private void RestartReopenedObjectStream(PeerSession session, ushort identifier, byte ordinal, byte[] body)
    {
        if (ordinal != 0 || (identifier & PeerAcknowledgementUtils.AcknowledgementBit) != 0)
        {
            return;
        }

        var stream = MatchRecordSequenceService.StreamOf(identifier);
        ReopenInbound(session, identifier, ordinal);
        if (body.Length >= 2)
        {
            serviceProvider.GetRequiredService<SyncedTableSnapshotService>().Release(identifier, body[1]);
        }

        if (session.OpensStreamAgain(stream, MatchSequences.EpochOf(identifier)))
        {
            session.RestartStreamOrdinal(stream);
        }
    }
}
