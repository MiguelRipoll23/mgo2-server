using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The round ends a passed room vote asks for: restart the round, restart the stage, or
/// go on to the next stage.
/// </summary>
/// <remarks>
/// <para>
/// <b>The client's host does these itself, and only the host.</b> <c>Vote_End</c>
/// (<c>0x777F10</c>) hands kinds 2, 3 and 4 to <c>Vote_ApplyRestartRound</c>
/// (<c>0x77A9F0</c>), <c>Vote_ApplyRestartStage</c> (<c>0x77AE10</c>) and
/// <c>Vote_ApplyNextStage</c> (<c>0x77A8D8</c>) only when <c>P2P_IsHost</c>. Each ends
/// the playing round early (phase <c>9</c>, or <c>8</c> for the skip) and leaves an
/// "after this round" code at <c>+0xA8</c>: <c>1</c> plays the round again, <c>2</c>
/// returns the stage to its briefing and first round, <c>4</c> goes to the next stage's
/// briefing (<see cref="RoundEndKind"/>). A dedicated room has no client host, so this host
/// does it, and the peers follow the rounds it opens.
/// </para>
/// <para>
/// <b>The round count only moves forward.</b> The settings generation and the record
/// streams are numbered from it, so a replay moves where the count lands in the plan
/// (<see cref="Match.MatchSettingsService.ShiftPlan"/>) rather than winding it back.
/// The plan is moved before the round is ended, so everything the close and its
/// screens read already names the round that follows.
/// </para>
/// <para>
/// A round ended by a vote has no result and no result screens: no side is credited with
/// it, and what follows opens at once. Both ways to a briefing start the stage's rounds won
/// over; only the replayed round keeps them.
/// </para>
/// </remarks>
public sealed partial class MatchStartRunService
{
    /// <summary>Ends the playing round and plays it again.</summary>
    /// <returns><c>true</c> when a round was playing and has ended.</returns>
    public bool RestartRound()
    {
        if (!roundState.IsOpen)
        {
            return false;
        }

        matchSettings.ShiftPlan(-1);
        if (!End("a restart-round vote passed", kind: RoundEndKind.RestartRound))
        {
            matchSettings.ShiftPlan(1);
            return false;
        }

        roundState.DiscardStageRounds(1);
        score.ReplayRound();
        logger.LogInformation("A restart-round vote passed: the round is played again");
        return true;
    }

    /// <summary>Ends the playing round and returns its stage to the briefing of its first round.</summary>
    /// <returns><c>true</c> when a round was playing and has ended.</returns>
    public bool RestartStage()
    {
        if (!roundState.IsOpen)
        {
            return false;
        }

        var roundsIntoStage = matchSettings.RoundsInGame(roundState.RoundNumber);
        matchSettings.ShiftPlan(-roundsIntoStage);
        if (!End("a restart-stage vote passed", kind: RoundEndKind.RestartStage))
        {
            matchSettings.ShiftPlan(roundsIntoStage);
            return false;
        }

        score.ResetRoundWins();
        logger.LogInformation(
            "A restart-stage vote passed: the stage returns to the briefing of its first round, "
            + "{RoundCount} round(s) back",
            roundsIntoStage);
        return true;
    }

    /// <summary>Ends the playing round and its stage, so the next stage's briefing follows.</summary>
    /// <returns><c>true</c> when a round was playing and has ended.</returns>
    public bool SkipToNextStage()
    {
        if (!roundState.IsOpen)
        {
            return false;
        }

        // The round ends as the stage's last: the plan is moved past the stage's
        // remaining rounds, so the stage end and the briefing behind it both name the
        // next stage's first round.
        var roundsLeft = matchSettings.RoundsLeftInStage(roundState.RoundNumber);
        matchSettings.ShiftPlan(roundsLeft);
        if (!End("a next-stage vote passed", kind: RoundEndKind.NextStage))
        {
            matchSettings.ShiftPlan(-roundsLeft);
            return false;
        }

        score.ResetRoundWins();
        logger.LogInformation(
            "A next-stage vote passed: the stage ends {RoundCount} round(s) early",
            roundsLeft);
        return true;
    }
}
