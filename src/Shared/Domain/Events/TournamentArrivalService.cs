using Mgo2Server.Shared.Domain.Presence;
using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>Whether an entered team can be drawn.</summary>
public enum TournamentArrival
{
    /// <summary>Its members are in the lobby the event is played in.</summary>
    Arrived,

    /// <summary>It entered a moment ago and its members are still on their way.</summary>
    Expected,

    /// <summary>Nobody from it came in time; the field does not wait for it.</summary>
    Absent,
}

/// <summary>
/// Says which entered Tournament teams have come to play.
/// <para>
/// A team enters in the registration lobby and is played in the Tournament lobby,
/// so between the two its members are in neither. A match announced in that time
/// would reach nobody.
/// </para>
/// </summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
/// <param name="presenceService">Service that says which players are connected, and where.</param>
/// <param name="options">Event configuration, which sets how long a team is waited for.</param>
public sealed class TournamentArrivalService(
    IDbContextFactory<Mgo2DatabaseContext> contextFactory,
    CharacterPresenceService presenceService,
    IOptions<EventOptions> options)
    : DomainService(contextFactory)
{
    /// <summary>Reads the arrival of every team that holds a place in an event.</summary>
    /// <param name="eventIdentifier">Event to read.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The arrival of each team, with its roster loaded.</returns>
    public async Task<IReadOnlyList<(EventTeam Team, TournamentArrival Arrival)>> ListAsync(
        int eventIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var teams = await context.EventTeams
            .AsNoTracking()
            .Include(team => team.Members)
            .Where(team => context.TournamentRegistrations.Any(registration =>
                registration.EventIdentifier == eventIdentifier
                && registration.TeamIdentifier == team.Identifier))
            .OrderBy(team => team.Identifier)
            .ToListAsync(cancellationToken);
        var locations = await presenceService.FindLocationsAsync(
            [.. teams.SelectMany(team => team.Members).Select(member => member.CharacterIdentifier).Distinct()],
            cancellationToken);

        var arriveBy = DateTimeOffset.UtcNow
            - TimeSpan.FromMilliseconds(options.Value.TournamentFormationMilliseconds);
        return [.. teams.Select(team => (team, ArrivalOf(team, locations, arriveBy)))];
    }

    private static TournamentArrival ArrivalOf(
        EventTeam team,
        IReadOnlyDictionary<int, CharacterLocation> locations,
        DateTimeOffset arriveBy)
    {
        if (!EventTeamRegistrationUtils.IsReady(team.Members))
        {
            return TournamentArrival.Expected;
        }

        var present = team.Members.Count(member =>
            locations.TryGetValue(member.CharacterIdentifier, out var location)
            && location.LobbyIdentifier == team.LobbyIdentifier);
        if (present == team.Members.Count)
        {
            return TournamentArrival.Arrived;
        }

        if (team.UpdatedAt > arriveBy)
        {
            return TournamentArrival.Expected;
        }

        return present > 0 ? TournamentArrival.Arrived : TournamentArrival.Absent;
    }
}
