using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The round clock: the time a round has left, and the hold a solo room puts on it.
/// </summary>
public sealed partial class MatchRoundStateService
{
    /// <summary>
    /// The state the room states about itself, from the round it has and whether
    /// the room holds one player or more.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>It is a state and not the round counter.</b> The value repeats while the
    /// phase it names lasts — a room of one plays a whole round on
    /// <see cref="Rooms.RoomState.RoundStartSolo"/> — where the counter moved at
    /// every round. The values and the flow they are written in are
    /// <see cref="Rooms.RoomState"/>'s.
    /// </para>
    /// <para>
    /// <b>The result screens are a state of their own.</b> The client's host states
    /// <see cref="Rooms.RoomState.RoundResult"/> from the verdict until the room reloads, for
    /// a round inside a stage and for a stage's last (<c>Match_HostTickDecideMatchResult</c>,
    /// <c>0x783400</c>). A client that joins on it waits, sees the screens and enters with
    /// the round or the briefing that follows. A round that a vote ended has no screens and
    /// is already <see cref="Rooms.RoomState.Reloading"/>.
    /// </para>
    /// </remarks>
    /// <param name="solo">
    /// Whether the room holds one player and no bots, the roster's own count.
    /// </param>
    /// <returns>The room state.</returns>
    public Rooms.RoomState State(bool solo)
    {
        if (!isOpen)
        {
            if (IsRoundEnding || IsStageEnding)
            {
                return skipsScreens ? Rooms.RoomState.Reloading : Rooms.RoomState.RoundResult;
            }

            return hasRoundEnded && !lastRoundClosedGame
                ? Rooms.RoomState.Transition
                : Rooms.RoomState.Briefing;
        }

        // The host stays on the transition for the start wait and only then states that the
        // round has started, which is what lets the players spawn
        // (Match_HostTickStartRound, 0x7829B0).
        if (IsStarting)
        {
            return Rooms.RoomState.Transition;
        }

        if (IsRoundSet)
        {
            return Rooms.RoomState.RoundSet;
        }

        return solo ? Rooms.RoomState.RoundStartSolo : Rooms.RoomState.RoundStart;
    }

    /// <summary>
    /// Whether the round's clock is being held because the room holds one player.
    /// </summary>
    public bool IsClockFrozen
    {
        get
        {
            return clockFrozenAt is not null;
        }
    }

    /// <summary>
    /// Notes whether the room now holds one player and no bots: a solo round's
    /// clock is held where it stood, and the clock a room of more players plays is
    /// given back the time it was held for.
    /// </summary>
    /// <remarks>
    /// <b>The time held is time that does not count.</b> The clock is measured from
    /// when it started counting, so a thaw moves that instant forward by the stretch
    /// it stood still: a second player joining a solo round is handed the round with
    /// the time its first player had, and not the time the room was alone. Nothing is
    /// moved while no round is open — a briefing holds its own clock, which is the
    /// round's whole time until its report opens one
    /// (<see cref="RemainingUnits"/>).
    /// </remarks>
    /// <param name="solo">Whether the room holds one player and no bots.</param>
    public void NoteSolo(bool solo)
    {
        if (solo == isSolo)
        {
            return;
        }

        isSolo = solo;
        var now = GameClockUtils.Now.ToUnixTimeMilliseconds();

        if (solo)
        {
            if (isOpen)
            {
                clockFrozenAt = now;
            }

            return;
        }

        if (clockFrozenAt is { } frozenAt)
        {
            clockStartsAt += now - frozenAt;
            clockRefillsAt += now - frozenAt;
            objectiveClockEndsAt += now - frozenAt;
            clockFrozenAt = null;
        }

        ResumePlay(now);
        logger.LogInformation(
            "The room holds more than its one player now, so round {RoundNumber}'s clock counts "
            + "again from where it was held",
            roundNumber);
    }

    /// <summary>
    /// Units of the round clock still to run, in the stream's own 125 ms ticks,
    /// counted from the round's own rule time and the moment it opened.
    /// </summary>
    /// <remarks>
    /// <b>The clock is the round's, and it counts.</b> A recorded host writes the
    /// round's remaining time under the operations clock opcode and moves it by a
    /// tick every 125 ms; the two captured rooms that play a round through both do
    /// it, from 3 360 and from 2 400, and a host that wrote the opening value for
    /// the life of the round would show its clients a timer that never moves — the
    /// shape of a replayed byte rather than a running round.
    /// <para>
    /// <b>It is held at its whole length while the round's own briefing runs.</b>
    /// A round the report opens inside a briefing is a round whose client is still
    /// in that briefing: the captures write the run while the clock stays whole and
    /// only move it once the briefing's time is out
    /// (<c>mgo2-started-briefing-then-solo-game</c> t+57.6 s to the end of its
    /// capture, <c>mgo2-game-started-on-briefing</c> t+198.4 s), so the clock counts
    /// from <see cref="clockStartsAt"/> rather than from the open. A clock that
    /// counted from the open would run the round out while the client was still
    /// being briefed.
    /// </para>
    /// <para>
    /// <b>While the room is briefed it is held whole, and not zero.</b> A room
    /// being briefed has a round in front of it and no round playing: the
    /// reference writes that round's whole clock from the briefing's own run
    /// onward and leaves it there until the round opens —
    /// <c>mgo2-started-briefing-then-solo-game</c> writes <c>01 60 09</c> (2 400
    /// units, five minutes) from t+65 to t+170, and the round the report opens at
    /// t+174.371 is the one that clock belongs to. Zero is therefore the reading
    /// for a room with nothing in front of it rather than for a briefing
    /// (<see cref="BriefingClockUnits"/>).
    /// </para>
    /// </remarks>
    public int RemainingUnits => ObjectiveRemainingUnits ?? RoundRemainingUnits;

    /// <summary>
    /// Units of the round's own time still to run, which goes on under an objective's
    /// clock (<see cref="StartObjectiveClock"/>).
    /// </summary>
    public int RoundRemainingUnits
    {
        get
        {
            if (roundSettings is not { } settings || !isOpen)
            {
                // **A round whose screens are up holds the clock it stopped
                // on.** The beat re-states the round's clock in every state
                // block it writes and the clock record re-sends it every four
                // seconds, and both read this value until the next round's
                // clock replaces it: `rounded-ended-by-reaching-tickets-limit`
                // writes `01 c7 07` from t+65.497 to t+85.495, unchanged. The
                // briefing's held value was read here instead, which is the
                // whole clock for a briefing and zero for a round whose
                // screens followed it — so every state block the screens
                // carried said the clock had run out, and the client drew a
                // clock still running against a round that had stopped (the
                // live session of 2026-11-28 00:34:53).
                if (roundScreensAt is not null || stageEndAt is not null)
                {
                    return screensClockUnits;
                }

                // The room is briefed and no round plays yet. The clock is
                // still a clock: the reference holds it whole — the same
                // value the briefing's own run carries — so the beat's
                // insertions are the round's whole time until the round
                // opens and not a zero the client would read as a round
                // that is over (BriefingClockUnits).
                return BriefingClockUnits;
            }

            // A held clock is read at the instant it stopped: that is the
            // time the room still holds for a solo round, whatever the wall
            // clock has done since (NoteSolo).
            var now = ClockNow;
            if (clockRefillsAt is { } refillsAt)
            {
                return RoundClockUtils.RefilledRemainingUnits(refillsAt, now);
            }

            return now >= clockStartsAt
                ? RoundClockUtils.RemainingUnits(settings, clockStartsAt, now)
                : settings.TimeLimitUnits;
        }
    }
}
