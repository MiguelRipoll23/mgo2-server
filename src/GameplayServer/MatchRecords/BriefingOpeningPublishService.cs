using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// Opens a stage-end briefing for a peer before that peer reports: the lobby-slot
/// confirmation, the room's hold, release and state records, every player's stage
/// reset, the next pair and the held countdown.
/// </summary>
/// <remarks>
/// <para>
/// <b>The result screens are the stage end's, and the briefing behind them is the
/// host's to write.</b> The reference host does not wait for a report there:
/// `rounded-ended-by-reaching-tickets-limit.pcapng` writes <c>81 02</c>,
/// the players' settings payloads and the held <c>0b 3c</c> countdown at
/// t+207.4–210.2, and its client reports at t+211.0. A host that waits for the
/// report has no record to send, so the client stays on the result screen and its
/// session goes quiet — the black screen and the missing player this service
/// closes.
///
/// <b>And the opening is not the round.</b> The report that arrives inside the
/// paced opening is the client's map-loaded state, and what it is owed is the
/// briefing's own run and the room's briefing time. The round behind the
/// briefing opens when that time is out, not when this opening ends
/// (<c>MatchStartRunService.EntryRun</c>).
/// </para>
/// <para>
/// <b>What it writes is the room's, read at the stage end.</b> The confirmation
/// and the next pair move the array exchange on; no player's settings are written
/// again, because the client keeps the join's; and the countdown is
/// the briefing's own held record
/// (<see cref="BriefingCountdownService.PublishStageOpeningAsync"/>). The
/// publication that keeps the rules pair and the count running through the
/// briefing is started beside this one
/// (<see cref="BriefingRoomPublishService"/>).
/// </para>
/// <para>
/// <b>It does not fault.</b> A failed send says what the peer's session already
/// says, so the failure is logged and the publication ends.
/// </para>
/// </remarks>
/// <param name="teamArrays">The lobby-slot exchange, which confirms the peer's sequence.</param>
/// <param name="roster">The room's roster, whose exchange numbers the records.</param>
/// <param name="countdowns">The briefing's clock, which writes its held count.</param>
/// <param name="rotations">The room's rotation, whose next slot the hold states.</param>
/// <param name="roundState">The room's round, which says which round comes next.</param>
/// <param name="ticks">The room's tick clock its waits are counted on.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class BriefingOpeningPublishService(
    TeamArrayService teamArrays,
    RoomRosterService roster,
    BriefingCountdownService countdowns,
    Match.MatchRotationService rotations,
    MatchRoundStateService roundState,
    GameTickService ticks,
    ILogger<BriefingOpeningPublishService> logger)
{
    /// <summary>
    /// Writes the opening of the stage-end briefing to one peer.
    /// </summary>
    /// <param name="context">Context the records are written through.</param>
    public async Task PublishAsync(PeerContext context)
    {
        try
        {
            // **The client's array exchange is confirmed before anything else.** The
            // reference's first record at a stage end is the confirmation
            // (`rounded-ended-by-reaching-tickets-limit` t+207.448, `81 02`), and its
            // pair at the next sequence follows three seconds later (t+210.237). The
            // pair at the answered sequence is not written: the client has already
            // read and answered it, and a copy in front of the confirmation is a
            // sequence it answers again instead of advancing (TeamArrayService).
            var sequence = roster.PairSequenceOf(context.Remote.ToString());
            // The confirmation goes out alone: the reference's stage end writes no
            // next-sequence group, and that group's own hold and `1` would reach the
            // client before the stage's hold below clears the round's fields.
            var next = await teamArrays.ConfirmAsync(
                context,
                sequence,
                writeAnsweredPair: false,
                writeNextSequenceGroup: false);
            roster.NotePairSequence(context.Remote.ToString(), next);

            // **The stage's hold and release, paced like the round open's.** The
            // hold moves field 9 to the next game's rotation slot and clears 13 and 20,
            // which the stage's last round left at "follows another round" and its own
            // number; with field 13 still `1`
            // the client treats the briefing as a round inside a stage and draws the
            // briefing camera without the briefing screen
            // (StageEndTransferBodiesUtils, live session of 2026-11-30 12:22).
            var nextRound = roundState.RoundNumber + (roundState.IsOpen ? 0 : 1);
            var transfers = StageEndTransferBodiesUtils.Build(next, rotations.RotationSlotOf(nextRound));

            // A Snake was told his Sneaking rounds without Drebin Points: he is no Snake
            // of the next game yet, so everybody goes back to the room's own rotation.
            var hold = SnakeRotationUtils.IsNeeded(rotations.Exposed)
                ? SnakeRotationUtils.AddRotation(transfers[0], rotations.Exposed)
                : transfers[0];
            await ticks.DelayAsync(MatchScreenTimingsUtils.RoundOpenTransfersGapMilliseconds);
            // The hold's field 51 moves the client to the briefing's channel set.
            context.Session.SetChangeAnnounced = true;
            await context.Send(UdpCommandConstants.RoomRecord, hold, roster.TakeRunOrdinal());

            // **Every player's stage is reset beside the hold.** The reference writes
            // each player's kills, score, rounds-closed counters, last result and
            // streak back to zero in the hold's own frame (t+205.952). Left at the
            // stage's values, the rounds-closed fields told the reloaded stage two
            // of its rounds had already closed (live session of 2026-11-30 12:48).
            var resets = roster.Snapshot()
                .OrderBy(member => member.SessionSlot)
                .Select(member => new RosterRecord(
                    UdpCommandConstants.RoomRecord,
                    StageEndTransferBodiesUtils.PlayerResetBody((byte)member.SessionSlot),
                    roster.TakeRunOrdinal()))
                .ToList();
            await RosterRunSendUtils.SendAsync(context, resets);
            await ticks.DelayAsync(MatchScreenTimingsUtils.RoundOpenReleaseGapMilliseconds);
            await context.Send(UdpCommandConstants.RoomRecord, transfers[1], roster.TakeRunOrdinal());

            // **The state pair waits for the pace the reference gives it.** The
            // confirmation is at t+205.601 and the transfers that open the briefing
            // at t+208.389; a client handed the whole stage-end opening in one
            // instant answers none of it (live session of 2026-11-28 02:40, whose
            // last answer was the record before the confirmation). The count and the
            // room's publication are already running beside this wait, so the client
            // has the stage's own records to read while the screens cross.
            await ticks.DelayAsync(Math.Max(
                0,
                MatchScreenTimingsUtils.StageOpeningStateGapMilliseconds
                    - MatchScreenTimingsUtils.RoundOpenTransfersGapMilliseconds
                    - MatchScreenTimingsUtils.RoundOpenReleaseGapMilliseconds));

            // **The room crosses the boundary and then states the briefing.** The
            // reference writes field 0 at `1` and then at `2` at t+210.237, the two
            // ten-byte transfers the client leaves its result screen on. Written
            // ahead of the confirmation they reached a client still in its result
            // screen's exchange, which is the map that never faded (live session of
            // 2026-11-28 02:28). Field 51 is not one of these two: the capture's
            // pair is ten bytes each, and field 51 rode the hold above.
            await context.Send(
                UdpCommandConstants.RoomRecord,
                RoundStateBodiesUtils.RoomStateBody(RoomState.Transition),
                roster.TakeRunOrdinal());
            await context.Send(
                UdpCommandConstants.RoomRecord,
                RoundStateBodiesUtils.RoomStateBody(RoomState.Briefing),
                roster.TakeRunOrdinal());

            // The pair the confirmation named is the one the client answers next,
            // and the one the briefing's run names. It follows the state pair, which
            // is where the reference publishes it (t+210.237).
            await teamArrays.PublishNextPairAsync(context, next);

            // The held count is the record that tells the client its briefing screen
            // is open, and the reference writes it in front of the settings, not
            // behind them (t+210.237). The countdown task takes over once the
            // briefing's run is written.
            await countdowns.PublishStageOpeningAsync(context);

            // **The stage end writes no player's settings again.** The reference's
            // stage end writes no header or loadout for a player who stays in its
            // slot: the client keeps the ones the join gave it, level and appearance
            // included. Its one full record there is a bot it moves to another slot
            // (`rounded-ended-by-reaching-tickets-limit` t+208.389, `07 38 … BOT-01`
            // and `0b 04 02 …`). A loadout written here from its recorded template
            // replaced the player's own and showed the wrong level on the briefing
            // (live session of 2026-11-30 13:05).

            logger.LogInformation(
                "UDP {LocalPort}: opened the stage-end briefing for {RemoteAddress}",
                context.LocalPort,
                context.Remote);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "UDP {LocalPort}: the stage-end briefing to {RemoteAddress} ended on a failed send",
                context.LocalPort,
                context.Remote);
        }
    }
}
