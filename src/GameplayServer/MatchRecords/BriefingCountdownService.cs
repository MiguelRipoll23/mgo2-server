using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// Tells a peer how much of its briefing is left, on the operations stream,
/// while the room is still briefing.
/// </summary>
/// <remarks>
/// <para>
/// <b>What this closes.</b> A client in a briefing waits either for every player
/// to be ready or for its own timer, so the countdown is how it learns which of the
/// two it is about to be, and a host that never sends it leaves every client timing
/// its own silence. What it is: the seven-byte <c>0x0b</c> operations record,
/// carrying the seconds of the room's briefing that are left and the room's
/// readied players as a bit set (<see cref="BriefingCountdownBodiesUtils"/>), which
/// is how a client learns which of the room's players are waiting to play.
/// </para>
/// <para>
/// <b>Its window is the briefing's own run, and not the join.</b> Both reference
/// hosts write their first countdown <em>after</em> the run the peer's first
/// report asks for and none before it: <c>mgo2-game-started-on-briefing</c> runs
/// at t+58.255 and counts from t+93.127 to its round, and
/// <c>mgo2-started-briefing-then-solo-game</c> runs at t+57.626 and writes its
/// countdown only at t+167.992, two seconds before its round is asked for. A peer
/// that has not reported has no run and is owed no countdown either, which is what
/// the wait for the run below is (<c>docs/analysis/join-stall-after-mode2.md</c>
/// §15).
/// </para>    /// <para>
    /// <b>It ends on the round's open and on the briefing's own time running out,
    /// and the room's ready set completes at a third instant of its own.</b>
    /// Either end is the same record: the count at zero carrying the room's whole
    /// ready set, written once. A complete ready set writes that record beside the
    /// ticking count (`mgo2-game-joined-when-red-team-then-briefing` t+113.758,
    /// one second after its last ready record, with the count still running at 21 s
    /// and going on afterwards); what it opens is nothing, the run behind that
    /// briefing arriving 19 s later. The captures place the end's zero 3 to 6 s before the
    /// round it belongs to — <c>started-briefing-then-solo</c> writes
/// <c>0b 37 00 08 …</c> and <c>0b 00 00 08 …</c> at t+167.992 and again at
/// t+170.366, and its round follows at t+174.371 — because a briefing that runs
/// out is over whether or not the round that asks for it has opened yet. A peer
/// that arrives mid-round is served the round, not a briefing, and is sent no
/// countdown at all.
/// </para>
/// <para>
/// <b>And it is frozen while the room has one player.</b> A room of one has no
/// briefing to run out — the second player is what the wait is for — so the
/// count is held at the room's whole briefing time until a second player reports
/// and only then moves (<see cref="StartCounting"/>, <see cref="IsCounting"/>).
/// </para>
/// </remarks>
/// <param name="roundState">The room's round, whose opening is the countdown's end.</param>
/// <param name="ready">
/// The room's readied players, whose bit set the countdown carries on every tick
/// (<see cref="Rooms.BriefingStateService.ReadyMask"/>).
/// </param>
/// <param name="logger">Logger of this service.</param>
public sealed partial class BriefingCountdownService(
    MatchRoundStateService roundState,
    Rooms.BriefingStateService briefingStates,
    Match.MatchSettingsService matchSettings,
    Rooms.BotSeatAnnouncementService seats,
    MatchRecordSequenceService sequences,
    ILogger<BriefingCountdownService> logger)
{
    /// <summary>
    /// Spacing between countdown records: one second.
    /// </summary>
    /// <remarks>
    /// <b>The countdown is written once a second and not on the room's 2.35 s tick.</b>
    /// The record carries the briefing's remaining seconds, so a longer period drops a
    /// second between records and the client shows the count skipping — the symptom
    /// this period fixes. The reference's ticking records measure a median gap of
    /// 0.974 s in <c>working-server-log.pcapng</c>
    /// (<see cref="BriefingCountdownBodiesUtils.PublishPeriodMilliseconds"/>).
    /// </remarks>
    public const int PublishPeriodMilliseconds = BriefingCountdownBodiesUtils.PublishPeriodMilliseconds;

    /// <summary>How long the first count waits behind the peer's run (<c>briefing-then-solo-game</c> t+9.780 to t+12.887).</summary>
    public const int FirstCountAfterRunMilliseconds = 3000;

    /// <summary>
    /// Operations identifier the countdown travels under: the briefing's own,
    /// which the report that armed it named (<see cref="Begin"/>). It starts as the
    /// first generation's for a briefing no report has chosen a set for yet.
    /// </summary>
    private ushort countdownIdentifier = MatchRecordGenerationUtils.First.Operations;

    private DateTimeOffset? startedAt;
    private DateTimeOffset? countingFrom;
    private TimeSpan length;

    /// <summary>
    /// Whether this briefing's closing zero has been written, which is the record
    /// a client's briefing screen ends on (<see cref="HasEnded"/>).
    /// </summary>
    private bool ended;

    /// <summary>
    /// Sends the countdown to one peer from that peer's own run for as long as its
    /// room's briefing runs, and returns when the briefing's time is out, the round
    /// opens, or the peer goes.
    /// </summary>
    /// <remarks>
    /// The record is written per peer rather than per room because the channel is
    /// per peer: each session has its own counter and its own ordinal, and a
    /// record written once for the room would be numbered as though one peer had
    /// received it on the others' streams too.
    /// <para>
    /// <b>It does not fault.</b> It runs beside the round's waits rather than
    /// inside them, so a wait that throws would leave this task unawaited and its
    /// exception unobserved — and a send that fails here says the peer is gone,
    /// which is what ending the countdown already means. A failed send therefore
    /// ends the countdown quietly.
    /// </para>
    /// </remarks>
    /// <param name="context">Context the records are written through.</param>
    public async Task PublishAsync(PeerContext context)
    {
        var session = context.Session;

        // A briefing's clock is heard from the peer's own run, which is what its
        // first report asks for: the run is written two to three seconds after
        // that report and the briefing's records follow it, so a peer that has not
        // reported — and so has no run — is owed no countdown. The wait is bounded
        // by the peer (WaitForRunWrittenAsync) rather than by a timer, because a
        // report may arrive at any point in the room's briefing.
        await roundState.WaitForRunWrittenAsync(session);

        // **The first count is three seconds behind the run, not on it.**
        // `briefing-then-solo-game` writes its run at t+9.780 and its first count at
        // t+12.887; written in the run's own frame it reached a client still drawing the
        // briefing the run opened (live joins of 2026-12-16).
        await Task.Delay(FirstCountAfterRunMilliseconds);

        var ticked = false;

        // Whether this peer has already been sent the zero a complete ready set
        // draws, which is a separate instant from the briefing's own end.
        var allReadyPublished = false;

        // Whether this peer has been sent the held count, which is written once
        // and not repeated (see the send below).
        var heldCountSent = false;

        // Why the count stopped, which is what the peer's briefing ended on. It is
        // named in the log below because "ended" alone cannot tell a briefing that
        // ran its minute out from a session the reaper closed, and a room of one
        // never starts its count at all — so the two ends that are left are the
        // round opening and the peer going quiet (PeerSessionService).
        var endedBecause = "the peer's session went quiet";

        while (MatchRecordPeerUtils.IsAlive(session) && !roundState.IsOpen)
        {
            if (!Remaining(GameClockUtils.Now, out var remaining))
            {
                // The briefing's own time is out, so the briefing is over whether
                // or not the round has opened: it closes on the zero below, which
                // is the record a client waiting in its briefing acts on.
                endedBecause = "its briefing's time ran out";
                break;
            }

            var seconds = BriefingCountdownBodiesUtils.CountdownSeconds(remaining);
            try
            {
                // <b>A held count is written once, not every tick.</b> A room of
                // one holds its count at the room's whole briefing time, so the
                // record does not move: `briefing-then-solo-game` writes it once at
                // t+12.887 (`0b 3c 00 00 00 00 00`) and writes no second count for
                // the next 132 s. Repeating it puts a count back on a client whose
                // briefing screen has already been closed by the zero, which is how
                // a solo client was left black after its briefing: the host wrote
                // the zero and then re-sent 60 every tick beside it.
                if (IsCounting || !heldCountSent)
                {
                    // A stage-end opening wrote this peer's held count before the
                    // run; this task takes over with the moving count once a second
                    // player reports, and skips the held copy it already wrote.
                    bool openingAlreadySent;
                    openingAlreadySent = openingPeers.Contains(session);

                    if (!openingAlreadySent || IsCounting || ticked)
                    {
                        await MatchRecordSendUtils.SendAsync(
                            context,
                            [
                                new(
                                    countdownIdentifier,
                                    BriefingCountdownBodiesUtils.CountdownBody(seconds, briefingStates.ReadyMask),
                                    sequences.Take(countdownIdentifier)),
                            ]);
                    }

                    heldCountSent = true;
                }

                // The next round's objective points ride with the countdown, which
                // is the one thing this host writes through a briefing.
                await PublishCustomPointsAsync(context);

                // A seat a player left and a bot took is named to this peer on the tick
                // it changes hands, while the briefing is still on its screen.
                await seats.AnnounceAsync(context);
            }
            catch (Exception exception)
            {
                logger.LogDebug(
                    exception,
                    "UDP {LocalPort}: the briefing countdown to {RemoteAddress} stopped on a failed send",
                    context.LocalPort,
                    session.RemoteAddress);
                return;
            }

            ticked = true;

            // <b>The room's ready set complete is the other instant a briefing
            // writes its zero.</b> Measured: `mgo2-game-joined-when-red-team-then-
            // briefing` carries one ready record, `1f 05 01` at t+112.750, and the
            // host writes `0b 00 00 ea 01 00 00` at t+113.758 — the next tick, a
            // second later — beside the ticking `0b 15 00 ca 01`, which goes on
            // afterwards. It opens no round: the run that follows that briefing is
            // 19 s later, after the client's own records. What it means is stated
            // by the room's set and not by the count, so it is written once per
            // briefing and never in place of the tick.
            // The stage's result screens are not a briefing, so a room whose ready
            // set is already complete does not close this count on them: the zero
            // is written once the stage end has released the count
            // (`MatchScreenTimingsUtils.StageEndMilliseconds`).
            if (!allReadyPublished && briefingStates.AllReady && !roundState.IsStageEnding)
            {
                allReadyPublished = true;
                await SendBriefingEndAsync(context, session);
            }

            // Nothing follows the zero. In a room of one the count has no clock to
            // tick, and `briefing-then-solo-game` ends the count stream on its zero
            // (t+145.098). A room that counts ends it there too: `base-enemy-won-first-round`
            // writes `0b 31` at t+11.646, its zero `0b 00 00 1e` at t+12.545 and no count
            // after it, and `bomb-rule` the same at t+13.274. A tick written behind the
            // zero put the briefing's clock back on a client whose screen was already
            // fading out (`0b 38` at t+11.061 of
            // `my-server-disconnected-after-round-end-in-capture-rule`, 0.37 s after its zero).
            if (allReadyPublished && !roundState.IsStageEnding)
            {
                endedBecause = "its briefing closed on the zero";
                break;
            }

            // The tick ends the moment the round opens, and a ready cuts it short:
            // this record carries the room's set, and the reference writes it
            // between ticks when a player's ready moves the set
            // (`working-server-log.pcapng` t+516.559, beside the 1 s tick it sits
            // between). This task is awaited before the beat, and a period slept out
            // after the run was written would hold the beat's first frame behind it.
            await roundState.WaitBriefingCountdownTickAsync(
                session,
                BriefingCountdownBodiesUtils.MillisecondsToNextSecond(remaining));
        }

        // A briefing's last word to a peer is a zero, and it carries the room's
        // whole ready set. The reference writes it at the instant its round opens
        // — `mgo2-game-joined-when-red-team-then-briefing` t+113.758,
        // `0b 00 00 ea 01 00 00` — beside the round's own run, and the ticking
        // record never reaches the zero on its own in a room that fills (it opened
        // there with twenty seconds still on the count). A briefing that runs its
        // own time out instead closes on the same zero: `started-briefing-then-solo`
        // writes the pair at t+167.992 and t+170.366 and is asked for its round at
        // t+173.438. Either end writes it for a peer the briefing ran for; a peer
        // that arrives into a round already playing is served the round and no
        // countdown at all, which is what `ticked` keeps true here.
        if (roundState.IsOpen)
        {
            endedBecause = "its round opened";
        }

        // A complete ready set has already written this peer the zero, and the
        // capture writes one per briefing: the open's own zero would be the same
        // record's second copy beside the same set (`joined-when-red-team` writes
        // its zero at t+113.758 and opens the round 19 s later with none).
        if (ticked && !allReadyPublished && MatchRecordPeerUtils.IsAlive(session))
        {
            await SendBriefingEndAsync(context, session);
        }

        logger.LogDebug(
            "UDP {LocalPort}: the briefing countdown to {RemoteAddress} ended because {EndReason}; "
            + "{Answers}, which is where a client that never readied had got to",
            context.LocalPort,
            session.RemoteAddress,
            endedBecause,
            MatchRecordPeerUtils.AnswersSoFar(session));
    }

    /// <summary>
    /// Writes a peer the briefing's closing record: the count at zero, carrying
    /// the room's whole reporting set.
    /// </summary>
    /// <param name="context">Context the record is written through.</param>
    /// <param name="session">Session the record is written to.</param>
    private async Task SendBriefingEndAsync(PeerContext context, PeerSession session)
    {
        try
        {
            await MatchRecordSendUtils.SendAsync(
                context,
                [
                    new(
                        countdownIdentifier,
                        BriefingCountdownBodiesUtils.CountdownBody(
                            seconds: 0,
                            readySet: briefingStates.ReadyMask),
                        sequences.Take(countdownIdentifier)),
                ]);

            // The zero is the briefing's end for every writer that reads it, and it
            // is written once: the round's opener does not wait out a briefing whose
            // screen has already closed (HasEnded).
            ended = true;
        }
        catch (Exception exception)
        {
            logger.LogDebug(
                exception,
                "UDP {LocalPort}: the briefing countdown's closing zero to {RemoteAddress} was not sent",
                context.LocalPort,
                session.RemoteAddress);
        }
    }

    /// <summary>The stream this service writes under, named for the log and the docs.</summary>
    public ushort Identifier => countdownIdentifier;

    /// <summary>
    /// The countdown record a room's answer carries, or <c>null</c> when the room
    /// is not briefing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A briefing's answer to <c>83 NN</c> is the pair, this record and the
    /// player's settings header, and no entry</b> — `mgo2-game-started-on-briefing`
    /// t+93.127 and `mgo2-game2` t+78.987 both write
    /// <c>85 NN / 86 NN / 0b 3c 00 00 00 00 00 / 0b SS 02 …</c> under the request's
    /// own sequence, and the countdown there is the same body the tick writes, at
    /// the count the room holds at that instant. The record says which briefing the
    /// client is waiting in, which the pair alone does not.
    /// </para>
    /// <para>
    /// <b>It is the tick's own count and the tick's own stream.</b> The answer
    /// takes its fourth byte from the countdown stream, as the tick does, so the
    /// record the answer carries is one the client could have received a tick later
    /// — the same numbering, the same set — rather than a second series beside the
    /// countdown. A room whose briefing has not been armed (no synced-table request yet) has
    /// no count to answer with and returns <c>null</c>: the reference writes none
    /// before its first run either.
    /// </para>
    /// </remarks>
    /// <returns>The record, or <c>null</c> when no briefing is current.</returns>
    public Rooms.RosterRecord? AnswerRecord()
    {
        if (!Remaining(GameClockUtils.Now, out var remaining))
        {
            return null;
        }

        // The value is taken where the answer is written, from the countdown's own
        // stream, so the record carries the byte a tick of the same second would have.
        return new Rooms.RosterRecord(
            countdownIdentifier,
            BriefingCountdownBodiesUtils.CountdownBody(
                BriefingCountdownBodiesUtils.CountdownSeconds(remaining),
                briefingStates.ReadyMask),
            sequences.Take(countdownIdentifier));
    }
}
