using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>The wait that ends a round on its own time limit.</summary>
/// <remarks>Split from <c>MatchStartRunService.Lifecycle.cs</c> for the size rule.</remarks>
public sealed partial class MatchStartRunService
{
    /// <summary>
    /// Ends a round once its time limit has run out. A round that has already
    /// been ended — or replaced — by the time the limit lands is left alone.
    /// </summary>
    /// <remarks>
    /// The wait is the round's own time limit, which is the clock the round
    /// opened on and the room's rule setting for it
    /// (<c>docs/protocol/GAME_SETTINGS_WIRE.md</c> §2). A round that ends on a
    /// goal instead never reaches this wait, which is why the check is on the
    /// round the wait belongs to rather than on the round being open.
    /// </remarks>
    /// <param name="roundNumber">Round the wait belongs to.</param>
    /// <param name="timeLimitMilliseconds">
    /// How long the round runs: its own rule's time, which is what its opening
    /// run says the clock is worth.
    /// </param>
    private async Task EndWhenTimeRunsOutAsync(int roundNumber, int timeLimitMilliseconds)
    {
        try
        {
            // The clock is read and not waited out: a solo round's clock is held
            // while the room holds one player, so a wait of the round's whole
            // length would end a round whose timer never moved
            // (Rooms.RoomState.RoundStartSolo). Each poll re-reads what is left,
            // and a held clock keeps returning the same value without ending
            // anything.
            while (roundState.RoundNumber == roundNumber && roundState.IsOpen)
            {
                // A rule that plays on past its clock (results.HoldsPastTimeUp) ends the round itself.
                var remainingUnits = roundState.RemainingUnits;
                if (remainingUnits > 0 || roundState.IsEndingScenePlaying || results.HoldsPastTimeUp)
                {
                    var remainingMilliseconds = remainingUnits * MatchRecordBodiesUtils.ClockUnitMilliseconds;
                    await ticks.DelayAsync(Math.Clamp(remainingMilliseconds, 250, 1_000));
                    continue;
                }

                var result = await results.ClockResultAsync();
                if (results.TryPlayOn(result))
                {
                    continue;
                }

                End(
                    $"round {roundNumber}'s time limit ran out after "
                    + $"{timeLimitMilliseconds} ms",
                    result,
                    RoundOverReason.Clock);
                return;
            }
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "The round time limit for round {RoundNumber} ended without stopping it",
                roundNumber);
        }
    }
}
