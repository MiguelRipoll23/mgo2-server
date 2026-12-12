using Microsoft.Extensions.Logging;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The briefing's clock: when it began, how long it runs for, how much of it is
/// left, and whether its count is moving yet.
/// </summary>
/// <remarks>
/// The service itself — what the clock is sent as, and the tick that writes it — is
/// in <c>BriefingCountdownService.cs</c>; this file is the time those writes are
/// about, so a reader asking "how long is left" has one place to look. Two readings
/// live here on purpose: <see cref="Remaining"/> is the count a peer is sent, which
/// a room of one has held at the whole briefing time because that is what the
/// reference writes, and <see cref="TimeRemaining"/> is the time the room is being
/// given before its round opens on its own, which is what the round's clock hold
/// reads and what a room of one does not get.
/// </remarks>
public sealed partial class BriefingCountdownService
{
    /// <summary>
    /// Arms the countdown for a briefing whose first synced-table request has arrived.
    /// </summary>
    /// <remarks>
    /// <b>It is the count a client is shown and not the room's deadline.</b> The
    /// report that arms this is the client saying it is on the briefing screen
    /// (<see cref="MatchStartRunService.OnSyncedTableRequest"/>), and what it is owed is the
    /// count that screen carries, held at the room's whole briefing time until a
    /// second player joins (<see cref="StartCounting"/>). The deadline that ends the
    /// briefing belongs to the room and is armed where the room gets its second
    /// player, by the same call that starts this count moving. A briefing with no
    /// time recorded — the room is not published yet — arms nothing and publishes
    /// nothing, which is the same answer <see cref="MatchStartRunService"/> gives the
    /// round.
    /// </remarks>
    /// <param name="begun">When the briefing's count began.</param>
    /// <param name="minutes">How long the briefing runs for, in minutes.</param>
    /// <param name="operationsIdentifier">
    /// The operations stream the briefing is written on: the one the report that
    /// armed this count named. The countdown and the ready set travel under it, so
    /// a briefing on the sibling generation is not written on the first one's
    /// stream (`mgo2-started-on-game-round1` writes `0x1254` through the briefing
    /// whose run is on `0x1254`, and `0x1a54` through the one on `0x1a54`).
    /// </param>
    public void Begin(DateTimeOffset begun, int minutes, ushort operationsIdentifier)
    {
        if (minutes <= 0)
        {
            return;
        }

        lock (gate)
        {
            startedAt = begun;
            countingFrom = null;
            length = TimeSpan.FromMinutes(minutes);
            countdownIdentifier = operationsIdentifier;
            ended = false;
            openingPeers.Clear();
        }

        logger.LogDebug(
            "A briefing's {BriefingTime}-minute count is now armed; its peers are sent the countdown, "
            + "held at the whole briefing time until a second player reports",
            minutes);
    }

    /// <summary>
    /// Starts the countdown moving, because the room now has a second player.
    /// </summary>
    /// <remarks>
    /// <b>A room of one has no briefing to count down.</b> The reference holds
    /// the count at the room's whole briefing time for as long as a single player
    /// is in the room — <c>mgo2-game-started-on-briefing</c> writes
    /// <c>0b 3c …</c> unchanged for tens of seconds — and moves it only once a
    /// second player has reported, at which point the room's own deadline starts
    /// from the same moment (<see cref="MatchStartRunService"/>)
    /// (<c>mgo2-game-joined-when-red-team-then-briefing</c> holds <c>0b 3c</c> at
    /// the briefing's start and then counts it down). The count is the briefing's
    /// own time and not the room's age, so it runs from the moment the second
    /// report arrives and not from the briefing's start
    /// (<see cref="BriefingCountdownBodiesUtils"/>).
    /// </remarks>
    /// <param name="now">The moment the second player reported.</param>
    public void StartCounting(DateTimeOffset now)
    {
        // A stage's result screens hold the next briefing's count. The report that
        // completes the room may arrive while the client is still on them, so the
        // count starts at the stage-end instant and not at the report: the capture's
        // next count opens at t+208.389, 44.8 s after the result, with 60 s on it.
        var start = roundState.StageEndAt is { } stageEnd && stageEnd > now
            ? stageEnd
            : now;

        lock (gate)
        {
            if (startedAt is null || length <= TimeSpan.Zero || countingFrom is not null)
            {
                return;
            }

            countingFrom = start;
        }

        logger.LogDebug(
            start > now
                ? "The room's reports are complete; the stage's result screens hold its briefing count until "
                    + "{StageEnd}, and it moves from there"
                : "A second player has reported, so the room's briefing countdown starts moving from now",
            start);
    }

    /// <summary>
    /// Whether this briefing's closing zero has been written: the count at zero
    /// carrying the room's whole ready set, which is the record a client's
    /// briefing screen ends on.
    /// </summary>
    /// <remarks>
    /// <b>It is the briefing's own end and not the count's.</b> A room that fills
    /// its ready set closes its briefing before its clock runs out — the zero is
    /// written once, beside the ticking count, with twenty-odd seconds still on it
    /// (<c>mgo2-game-joined-when-red-team-then-briefing</c> t+113.758) — so the
    /// record, and not the remaining time, is what says the briefing is over. The
    /// report that follows it asks for the round like the report a briefing that
    /// ran out is followed by (<see cref="MatchStartRunService.OnSyncedTableRequest"/>).
    /// </remarks>
    public bool HasEnded
    {
        get
        {
            lock (gate)
            {
                return ended;
            }
        }
    }

    /// <summary>
    /// Whether the countdown is moving at all, or is still held at the whole
    /// briefing time for a room of one.
    /// </summary>
    public bool IsCounting
    {
        get
        {
            lock (gate)
            {
                return countingFrom is { } from && from <= GameClockUtils.Now;
            }
        }
    }

    /// <summary>
    /// How much of the current briefing is left as a count, and whether a briefing
    /// is running at all.
    /// </summary>
    /// <remarks>
    /// <b>This is the count the peers are sent, and it is held for a room of one.</b>
    /// A room that has not heard a second player is held at the room's whole
    /// briefing time, because that is what the reference writes there
    /// (<see cref="IsCounting"/>). A caller asking how long the briefing itself has
    /// left wants <see cref="TimeRemaining"/> instead: a room of one is still
    /// briefed, and its briefing still ends.
    /// </remarks>
    /// <param name="now">The moment to read the clock at.</param>
    /// <param name="remaining">Time left in the briefing, when one is running.</param>
    /// <returns><c>true</c> while a briefing is current and has time left.</returns>
    public bool Remaining(DateTimeOffset now, out TimeSpan remaining)
    {
        lock (gate)
        {
            if (startedAt is null || length <= TimeSpan.Zero)
            {
                remaining = TimeSpan.Zero;
                return false;
            }

            // A briefing that has not heard a second player has no end to count
            // to, so it is held at the room's whole briefing time: the count the
            // peer is sent does not move until the room has someone to count for
            // (StartCounting).
            if (countingFrom is not { } counting)
            {
                remaining = length;
                return true;
            }

            // A count armed for the end of a stage is still held at the whole
            // briefing time until that instant, and not above it.
            if (now < counting)
            {
                remaining = length;
                return true;
            }

            remaining = (counting + length) - now;
            return remaining > TimeSpan.Zero;
        }
    }

    /// <summary>
    /// How long the briefing the room is running has left, and whether the room is
    /// being timed at all.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>It ends where the count does, and a frozen count never ends.</b> The
    /// briefing's time is the room's own — the timer its clients run on their
    /// briefing screens — so it starts where the count starts moving, at the report
    /// that gives the room a second player (<see cref="StartCounting"/>), and a room
    /// of one is not timed at all: its count is held at the whole briefing time and
    /// its briefing never runs out, which is why its round opens on its player's own
    /// ready and on nothing else (`docs/analysis/join-stall-after-mode2.md` §17).
    /// Answering with the held count here instead was the defect: a room of one would
    /// be given a briefing end it does not have, and — through the round's clock hold
    /// below — a round would open that nobody asked for, which is the frozen seven
    /// minutes <c>myserver12.pcapng</c> shows a client from t+62.371 to t+123.973 and
    /// the round <c>myserver17.pcapng</c> opens at t+113.712, 60.3 s after its only
    /// client's report.
    /// </para>
    /// <para>
    /// <b>What reads it is the round's clock hold.</b> A round opened while a
    /// briefing still has time to run holds its clock at the round's whole length
    /// for what is left of it, and a round opened once the briefing's time is out
    /// counts from its own open — as does a round in a room that was never timed.
    /// </para>
    /// </remarks>
    /// <param name="now">The moment to read the clock at.</param>
    /// <param name="remaining">Time left in the briefing, when one is running.</param>
    /// <returns><c>true</c> while the room is being timed and has time left.</returns>
    public bool TimeRemaining(DateTimeOffset now, out TimeSpan remaining)
    {
        lock (gate)
        {
            if (countingFrom is not { } counting || length <= TimeSpan.Zero)
            {
                remaining = TimeSpan.Zero;
                return false;
            }

            if (now < counting)
            {
                remaining = length;
                return true;
            }

            remaining = (counting + length) - now;
            return remaining > TimeSpan.Zero;
        }
    }
}
