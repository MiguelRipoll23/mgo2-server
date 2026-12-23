namespace Mgo2Server.Shared.Domain.Games;

/// <summary>What the detail counters of a round report hold and how they add up.</summary>
public static class RoundDetailCounterUtils
{
    /// <summary>Counters a report carries.</summary>
    public const int Count = 66;

    /// <summary>
    /// Whether a counter states the stage's best rather than what the round added, so a
    /// lifetime is the greatest of its reports and not their sum. The client's builder
    /// subtracts the last report's value from every counter but these.
    /// </summary>
    /// <param name="counter">Counter to test.</param>
    /// <returns><c>true</c> for the streaks.</returns>
    public static bool IsBest(RoundDetailCounter counter) => counter
        is RoundDetailCounter.ConsecutiveKills
        or RoundDetailCounter.ConsecutiveDeaths
        or RoundDetailCounter.ConsecutiveHeadshots
        or RoundDetailCounter.TeamDeathmatchSurvivals;
}
