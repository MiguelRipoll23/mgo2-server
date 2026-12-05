using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Commands.Peer.Room;

/// <summary>
/// The snapshot half of <see cref="SyncedTableRequestHandler"/>: which requests are owed the
/// table's <c>e0 &lt;slot&gt;</c>, split out to keep each file under the size limit.
/// </summary>
public sealed partial class SyncedTableRequestHandler
{
    /// <summary>
    /// The slot whose snapshot this request is owed, or <c>null</c> when that slot already
    /// had one from this opening of its table: the host's tick writes <c>e0 &lt;slot&gt;</c>
    /// only while bit <c>slot</c> of its <c>+0x474</c> mask is clear, and sets it as it writes
    /// (<c>SyncedValueTable_Tick</c>, MGO2.ELF 0x739578; <see cref="SyncedTableSnapshotService"/>).
    /// A repeat is answered by its acknowledgement alone.
    /// </summary>
    private byte? OwedSnapshot(PeerContext context, byte slot, string player)
    {
        if (snapshots.TryClaim(context.Message.Type, slot, player))
        {
            return slot;
        }

        logger.LogDebug(
            "UDP {LocalPort}: slot {Slot} already has its 0x{MessageType:x4} snapshot; {RemoteAddress}'s repeat "
            + "is answered by its acknowledgement alone",
            context.LocalPort,
            slot,
            context.Message.Type,
            context.Remote);
        return null;
    }

    /// <summary>Writes the table's snapshot to the requester when its slot is owed one.</summary>
    private async Task SendSnapshotAsync(
        PeerContext context,
        MatchRecordGenerationUtils generation,
        byte slot,
        string player)
    {
        if (OwedSnapshot(context, slot, player) is { } owed)
        {
            await context.Send(generation.MatchStartPayload, MatchStartBodiesUtils.MatchStartPayload(owed), 0);
        }
    }
}
