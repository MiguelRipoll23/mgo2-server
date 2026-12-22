namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The arithmetic of a bot population: how many bots a room should hold for the
/// humans in it and the teams the bots may stand on.
/// </summary>
/// <remarks>
/// <para>
/// <b>The humans are counted first and the bots get what is left</b>, which is what
/// makes a joining player displace a bot rather than be refused. A stated count is
/// the number of bots under either policy, bounded by the free seats alone. With no
/// count the policy decides what a full population is: every free seat for
/// <see cref="BotTeamPolicy.Both"/>, and one team's half of the room for
/// <see cref="BotTeamPolicy.Enemy"/>, because the other half is the players'.
/// </para>
/// <para>
/// <b>An empty room is nobody's to fill.</b> With no human on the roster the answer
/// is zero and the room's bots are removed; the first human to arrive brings them
/// back.
/// </para>
/// </remarks>
public static class BotPopulationUtils
{
    /// <summary>The bots a room should hold.</summary>
    /// <param name="policy">Which teams bots fill.</param>
    /// <param name="configured">The deployment's bot count; zero fills.</param>
    /// <param name="humanCount">Humans on the roster, the host not counted.</param>
    /// <param name="capacity">Player slots the room has.</param>
    /// <returns>The number of bots the room should hold.</returns>
    public static int TargetCount(
        BotTeamPolicy policy,
        int configured,
        int humanCount,
        int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(configured);
        ArgumentOutOfRangeException.ThrowIfNegative(humanCount);
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);

        if (policy == BotTeamPolicy.None || humanCount == 0)
        {
            return 0;
        }

        var free = Math.Max(0, capacity - humanCount);
        if (configured > 0)
        {
            return Math.Min(configured, free);
        }

        return policy == BotTeamPolicy.Enemy
            ? Math.Min(Math.Max(1, capacity / 2), free)
            : free;
    }
}
