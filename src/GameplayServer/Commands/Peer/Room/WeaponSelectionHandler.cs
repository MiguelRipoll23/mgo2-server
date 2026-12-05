using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Commands.Peer.Room;

/// <summary>
/// Takes the weapon a client reports — one of the three weapon families, each on
/// its own record identifier, as a two-byte body of the value and the player's own
/// slot — records it against that family and slot, and publishes the block the row
/// belongs to.
/// </summary>
/// <remarks>
/// <para>
/// <b>It is a choice on a screen, not a ready and not a round.</b> The report
/// arrives in the pre-game pass beside the client's <c>0x025c</c> and its join
/// report, and in a played round it arrives with the same clean slot byte
/// (<c>mgo2-started-on-game-round1</c>: <c>12e4 ff 11</c> · <c>12e3 ff 11</c> ·
/// <c>12e2 ff 11</c> at the client's own slot <c>0x11</c>). Nothing here opens
/// anything: the round's opener reads the synced-table request, and this record only
/// moves one value of the room's pre-game state.
/// </para>
/// <para>
/// <b>The publication is the row with the trailer on it.</b> The reference host
/// answers each of the client's three reports with a three-byte row under the
/// same identifier and the same two leading bytes, in the same datagram as the
/// bare <c>0x52eN</c> answers — <c>12e4 ff 11</c> draws <c>52e4</c> and
/// <c>12e4 ff 11 18</c>. The rows go to the reporting peer as one frame and to
/// the rest of the room as the room's own records, which is the split every
/// publication in this server makes (<see cref="RosterRunSendUtils"/> and
/// <see cref="MatchRecords.ScoreboardPublishService"/>).
/// </para>
/// <para>
/// <b>One row per report.</b> The reference host answers each report with the
/// reported family's own row and nothing else in that pass. Answering every
/// report with the slot's six-row block put eighteen reliable records a second on
/// the wire, and a client closes its host session when the records it has not yet
/// read fill its queue (<see cref="WeaponSelectionService.RowFor"/>).
/// </para>
/// </remarks>
/// <param name="selections">The room's weapon-select values, which this report is recorded in.</param>
/// <param name="logger">Logger of this handler.</param>
public sealed class WeaponSelectionHandler(
    WeaponSelectionService selections,
    ILogger<WeaponSelectionHandler> logger) : IPeerCommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(PeerContext context)
    {
        var body = context.Message.Body;
        if (!WeaponSelectionBodiesUtils.IsReport(context.Message.Type, body))
        {
            // The identifier carries the reporting client's own two-byte record
            // and nothing else. A body of another length is not a choice this
            // host can file, so it is logged and left rather than relayed as if
            // it were the room's.
            logger.LogDebug(
                "UDP {LocalPort}: 0x{MessageType:x4} of {BodyLength} bytes from {RemoteAddress} is not a "
                + "weapon-select report; left alone",
                context.LocalPort,
                context.Message.Type,
                body.Length,
                context.Remote);

            return;
        }

        // The identifier says which of the three weapon families the choice is
        // for; the body says which weapon, and whose slot it was made in. The
        // block's other three identifiers carry no family, so a record on one of
        // them is a choice this host cannot file and is left alone.
        if (!WeaponSelectionBodiesUtils.TryGetFamily(context.Message.Type, out var family))
        {
            logger.LogDebug(
                "UDP {LocalPort}: 0x{MessageType:x4} from {RemoteAddress} is one of the "
                + "weapon-select block's records but not one of the three weapon families; left alone",
                context.LocalPort,
                context.Message.Type,
                context.Remote);

            return;
        }

        var slot = body[WeaponSelectionBodiesUtils.SlotIndex];
        var value = (WeaponIdentifier)body[WeaponSelectionBodiesUtils.ValueIndex];
        selections.Note(family, slot, value);

        // Written back on the set the report came on, whichever form it took: a
        // briefing-set report (0x1ae2) is answered on 0x1ae2 and a class-bit one
        // (0x92e4) with the plain row of its own set, as the synced-table request's
        // publication is.
        var row = selections.RowFor(family, slot, WeaponSelectionBodiesUtils.GenerationOf(context.Message.Type));
        logger.LogDebug(
            "UDP {LocalPort}: {RemoteAddress} reported {Family} weapon 0x{Value:x2} on "
            + "0x{MessageType:x4} for slot {Slot}; publishing row 0x{RowType:x4} to it and the room",
            context.LocalPort,
            context.Remote,
            family,
            (byte)value,
            context.Message.Type,
            slot,
            row.Type);

        await RosterRunSendUtils.SendAsync(context, [row]);
        await context.Broadcast(row.Type, row.Body, row.Ordinal);
    }
}
