using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The end of an event match, which takes the place of the next stage's briefing.
/// </summary>
public sealed partial class MatchStartRunService
{
    /// <summary>
    /// Ends the event match a stage's result screens closed, and holds the room on that
    /// stage end until its clients have left.
    /// </summary>
    /// <remarks>
    /// The stage end stays open throughout: it is what keeps a briefing or a round from
    /// starting for a client that has not left yet. An emptied room's reset moves its
    /// version, which ends the wait.
    /// </remarks>
    /// <param name="version">The stage end's version, as the close numbered it.</param>
    /// <param name="roundNumber">The stage's last round, for the log.</param>
    private async Task EndEventMatchAsync(int version, int roundNumber)
    {
        if (!HoldsStageEnd(version))
        {
            return;
        }

        logger.LogInformation(
            "The event match that closed with round {RoundNumber} has shown its result screens, so it "
            + "ends here and its clients are sent back to the lobby",
            roundNumber);

        // The result first, as the client's own host does: the room's rows and its match
        // are given back as soon as the last client has left.
        await eventEnding.RecordResultAsync(results.LastStageResult?.WinnerTeam);

        while (HoldsStageEnd(version))
        {
            eventEnding.NotifyClients();
            await ticks.DelayAsync(Rooms.EventMatchEndingService.NoticeIntervalMilliseconds);
        }
    }

    private bool HoldsStageEnd(int version) =>
        roundState.IsStageEnding && roundState.StageEndVersion == version;
}
