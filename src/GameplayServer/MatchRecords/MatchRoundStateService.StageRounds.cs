namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The rounds the current stage has closed, which the per-player round state
/// carries and a stage end returns to zero.
/// </summary>
/// <remarks>
/// <b>Measured in <c>rounded-ended-by-reaching-tickets-limit</c>.</b> Each player's
/// fields 19, 20 and 55 step to <c>1</c> and <c>2</c> as the stage's two rounds
/// close (t+74.571, t+163.597) and are written <c>0</c> at the stage end
/// (t+205.952). <see cref="RoundsClosed"/> is the room's own count and only
/// restarts when the room empties, so a briefing that carried it told the
/// reloaded stage that two rounds of it had already closed.
/// </remarks>
public sealed partial class MatchRoundStateService
{
    /// <summary><see cref="roundsClosed"/> at the last stage end.</summary>
    private int stageRoundsBaseline;

    /// <summary>Rounds the current stage has closed, zero once a stage end has released.</summary>
    public int StageRoundsClosed
    {
        get
        {
            return Math.Max(0, roundsClosed - stageRoundsBaseline);
        }
    }

    /// <summary>
    /// Stops counting closed rounds toward the stage: a restarted round, or every round
    /// of a restarted stage, is played again and is not one of the stage's rounds.
    /// </summary>
    /// <param name="rounds">Closed rounds to stop counting.</param>
    public void DiscardStageRounds(int rounds) =>
        stageRoundsBaseline = Math.Min(roundsClosed, stageRoundsBaseline + Math.Max(0, rounds));

    /// <summary>Starts the stage's count over.</summary>
    private void StartStageRoundCount() => stageRoundsBaseline = roundsClosed;
}
