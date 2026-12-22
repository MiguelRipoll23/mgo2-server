namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// The rule that groups the players who entered a Tournament alone into teams.
/// </summary>
public static class TournamentFormationUtils
{
    /// <summary>
    /// The sizes of the teams the waiting players are grouped into, as even as they can be.
    /// </summary>
    /// <remarks>
    /// Nobody is grouped until full teams can be made for every opponent the field lacks, or
    /// until waiting longer serves nothing: the players have waited their time, or the field is
    /// about to close without them. A field with no team needs two, so that the players it
    /// groups have somebody to play.
    /// </remarks>
    /// <param name="waitingPlayers">Players without a team who are connected.</param>
    /// <param name="submittedTeams">Teams already in the field.</param>
    /// <param name="teamCapacity">Teams the field holds.</param>
    /// <param name="waitIsOver">Whether the players are grouped however few they are.</param>
    /// <returns>The size of each team to form, or an empty list.</returns>
    public static IReadOnlyList<int> TeamSizes(
        int waitingPlayers,
        int submittedTeams,
        int teamCapacity,
        bool waitIsOver)
    {
        var needed = Math.Max(1, EventConstants.MinimumFieldSize - submittedTeams);
        if (waitingPlayers < needed
            || (!waitIsOver && waitingPlayers < needed * EventConstants.TeamMemberLimit))
        {
            return [];
        }

        var fullTeams = (waitingPlayers + EventConstants.TeamMemberLimit - 1) / EventConstants.TeamMemberLimit;
        var teams = Math.Min(teamCapacity - submittedTeams, Math.Max(needed, fullTeams));
        if (teams < needed)
        {
            return [];
        }

        // A field with no room for everybody takes the ones that fit; the rest keep waiting.
        var players = Math.Min(waitingPlayers, teams * EventConstants.TeamMemberLimit);
        return [.. Enumerable.Range(0, teams).Select(team => (players / teams) + (team < players % teams ? 1 : 0))];
    }
}
