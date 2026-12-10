using Mgo2Server.Shared.Domain.Presence;
using Mgo2Server.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Removes the Survival teams a lobby process left behind when it stopped without
/// processing its disconnects.
/// <para>
/// A Survival team is formed here and now, and it is removed when its members'
/// connections end — but only by the process holding those connections. A lobby
/// that crashes or is killed takes that cleanup with it, so its teams stay in the
/// table for good: the game's team list and the web's Survival page keep showing
/// a roster nobody is behind. The lobby that comes back is the one that cleans up.
/// </para>
/// <para>
/// <b>Never a team that may still be live.</b> A rolling update starts the new
/// process while the old one is still serving its players, so "this lobby just
/// started" does not mean "nobody is in this lobby's teams". A team is removed
/// only when none of its members is connected anywhere — the presence window,
/// read before this lobby clears its own presence rows — and it is in no live
/// match, whose state the match sweeps own and settle on their own. Bot teams are
/// left to <see cref="EventBotTeamService.RemoveIdleAsync"/>, which already
/// removes one once its match is over.
/// </para>
/// </summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
/// <param name="presenceService">Service that says which characters are connected.</param>
public sealed class EventOrphanedTeamService(
    IDbContextFactory<Mgo2DatabaseContext> contextFactory,
    CharacterPresenceService presenceService)
    : DomainService(contextFactory)
{
    /// <summary>
    /// Removes the lobby's Survival teams that have no connected member and no
    /// live match. Their rosters cascade away with them.
    /// </summary>
    /// <param name="lobbyIdentifier">Lobby whose teams are checked.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>How many teams were removed.</returns>
    public async Task<int> RemoveOrphanedSurvivalTeamsAsync(
        int lobbyIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var candidates = await context.EventTeams
            .Include(team => team.Members)
            .Where(team => team.LobbyIdentifier == lobbyIdentifier
                && team.MatchType == EventConstants.SurvivalSelector
                && !team.Name.StartsWith(EventBotTeamService.TeamNamePrefix)
                && !context.EventMatches.Any(match =>
                    (match.State == EventConstants.MatchPairedState
                        || match.State == EventConstants.MatchAssignedState)
                    && (match.FirstTeamIdentifier == team.Identifier
                        || match.SecondTeamIdentifier == team.Identifier)))
            .ToListAsync(cancellationToken);

        if (candidates.Count == 0)
        {
            return 0;
        }

        var members = candidates
            .SelectMany(team => team.Members)
            .Select(member => member.CharacterIdentifier)
            .Distinct()
            .ToList();
        var connected = await presenceService.FindLocationsAsync(members, cancellationToken);

        var orphaned = candidates
            .Where(team => !team.Members.Any(member => connected.ContainsKey(member.CharacterIdentifier)))
            .ToList();

        if (orphaned.Count == 0)
        {
            return 0;
        }

        context.EventTeams.RemoveRange(orphaned);
        await context.SaveChangesAsync(cancellationToken);
        return orphaned.Count;
    }
}
