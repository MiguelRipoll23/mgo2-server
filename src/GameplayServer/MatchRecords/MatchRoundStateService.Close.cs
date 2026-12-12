using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The round's close: what a round leaves behind when it ends.
/// </summary>
public sealed partial class MatchRoundStateService
{
    /// <summary>
    /// Ends the round now playing and keeps the results it ended on. Nothing is
    /// written here: the opener that owns the transition does that, and the
    /// writers that publish the results read them from here.
    /// </summary>
    /// <param name="roundResult">
    /// The result code the round ended on, in the operations state block's own
    /// coding (<see cref="MatchRecordBodiesUtils.StateResultTeamZero"/>), or
    /// <c>null</c> when this host has no result to write for it.
    /// </param>
    /// <param name="closesGame">
    /// Whether this round was its game's last. The game's own result is decided by
    /// the writer that publishes the round's, from the rounds-won counters
    /// (<see cref="MatchResultService.DecideMatchResultAsync"/>), because that decision
    /// needs the side each player holds and the counters this service does not keep.
    /// </param>
    /// <param name="roundOverVerdict">
    /// Verdict the close is classified with (<see cref="MatchRoundOverBodiesUtils"/>);
    /// the dedicated host keeps it off the wire.
    /// </param>
    /// <returns>The round that ended, or <c>null</c> when none was playing.</returns>
    public int? Close(byte? roundResult, bool closesGame = false, RoundOverVerdict roundOverVerdict = RoundOverVerdict.None)
    {
        lock (gate)
        {
            if (!isOpen)
            {
                return null;
            }

            var closedAt = GameClockUtils.Now.ToUnixTimeMilliseconds();
            stageEndVersion++;
            var clockAtClose = roundSettings is { } settings
                ? RoundClockUtils.RemainingUnits(
                    settings,
                    clockStartsAt,
                    clockFrozenAt ?? closedAt)
                : 0;

            isOpen = false;
            hasRoundEnded = true;
            lastRoundResult = roundResult;
            lastRoundOverVerdict = roundOverVerdict;
            lastRoundClosedGame = closesGame;
            roundsClosed++;
            roundSettings = null;
            openedAt = null;
            clockStartsAt = 0;
            clockFrozenAt = null;

            // A round inside a stage writes its clock as zero and holds it there
            // until the next round opens: `joined-when-red-team` writes `01 00 00`
            // at t+423.051, one millisecond before its result write, and the round
            // that follows opens on its whole `01 60 09` again (BRIEFING_FLOW.md §4).
            // A round that ends its stage is followed by the stage's own result
            // screens, and the played clock stays where it stopped through them:
            // `rounded-ended-by-reaching-tickets-limit` writes `01 8c 07` (1 932
            // units) from t+164.479 to t+204.480, where the round ended at t+163.597.
            // Only the stage end writes the zero.
            ArmScreensEnd(closedAt, clockAtClose, closesGame);

            logger.LogInformation(
                "Round {RoundNumber} ended{Result}{StageEnd}",
                roundNumber,
                roundResult is { } result ? $" with result code {result}" : " with no result to write",
                closesGame
                    ? $"; its stage's result screens hold the next briefing for "
                        + $"{MatchScreenTimingsUtils.StageEndMilliseconds} ms"
                    : string.Empty);
            return roundNumber;
        }
    }

    /// <summary>
    /// Whether the round that just ended was its game's last, and so whether the
    /// game's rounds-won counters are owed a fresh start after the screen that
    /// states them (<see cref="MatchScoreService.ResetRoundWins"/>).
    /// </summary>
    public bool LastRoundClosedGame
    {
        get
        {
            lock (gate)
            {
                return lastRoundClosedGame;
            }
        }
    }

    /// <summary>
    /// Rounds this room has closed, counted from one and never reset — the identity
    /// a writer uses to award a round's win exactly once, where a round number
    /// cannot be one because an emptied room returns to its first round.
    /// </summary>
    public int RoundsClosed
    {
        get
        {
            lock (gate)
            {
                return roundsClosed;
            }
        }
    }
}
