using Mgo2Server.Shared.Persistence.Entities;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Finds the assigned matches nobody is playing.
/// </summary>
public sealed partial class EventAssignmentService
{
    /// <summary>
    /// Lists the lobby's assigned matches that hold a room no member of either
    /// team is in, once the join window since the assignment has passed — or at
    /// once, when the room itself is gone.
    /// <para>
    /// Bots are seated by the host rather than written to the roster, so only the
    /// teams' human members are looked for. A match being played always has at
    /// least one of them in the room; one that has none after the window is a
    /// claim the room will never be given back from by a result.
    /// </para>
    /// </summary>
    /// <param name="lobbyIdentifier">Lobby whose matches are read.</param>
    /// <param name="joinWindow">How long the players have to reach the room.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The matches to give up.</returns>
    public async Task<List<EventMatch>> FindAbandonedAsync(
        int lobbyIdentifier,
        TimeSpan joinWindow,
        CancellationToken cancellationToken = default)
    {
        var joinedBy = DateTimeOffset.UtcNow - joinWindow;
        var abandoned = new List<EventMatch>();

        foreach (var match in await matchService.FindActiveByLobbyAsync(lobbyIdentifier, cancellationToken))
        {
            if (match.State != EventConstants.MatchAssignedState
                || match.GameIdentifier is not { } gameIdentifier)
            {
                continue;
            }

            var room = await gameService.FindByIdAsync(gameIdentifier, cancellationToken);
            if (room is null)
            {
                abandoned.Add(match);
                continue;
            }

            if (match.AssignedAt is not { } assignedAt || assignedAt > joinedBy)
            {
                continue;
            }

            var players = await gameService.GetPlayersAsync(gameIdentifier, 0, cancellationToken);
            if (!await AnyMemberPresentAsync(match, players, cancellationToken))
            {
                abandoned.Add(match);
            }
        }

        return abandoned;
    }

    /// <summary>Whether any member of either team of a match is in the room's roster.</summary>
    /// <param name="match">Match to read the teams of.</param>
    /// <param name="players">Characters in the room.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    private async Task<bool> AnyMemberPresentAsync(
        EventMatch match,
        List<int> players,
        CancellationToken cancellationToken)
    {
        if (players.Count == 0)
        {
            return false;
        }

        foreach (var teamIdentifier in new[] { match.FirstTeamIdentifier, match.SecondTeamIdentifier })
        {
            var team = await teamService.FindAsync(teamIdentifier, cancellationToken);
            if (team is not null
                && team.Members.Any(member => member.CharacterIdentifier > 0
                    && players.Contains(member.CharacterIdentifier)))
            {
                return true;
            }
        }

        return false;
    }
}
