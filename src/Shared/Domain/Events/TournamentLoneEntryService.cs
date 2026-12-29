using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Gives a match to the player left on "Searching for a team to join" in the Tournament
/// lobby because nobody else entered.
/// <para>
/// Such a player holds a place without a team, and <see cref="TournamentFormationService"/>
/// needs two players before it can make two teams. One who has waited the whole bot fallback
/// gets a team of their own, in a bracket filled with bot teams. While the event's bracket is
/// already being played, the team joins the waiting queue instead, which pairs it as Survival
/// does: with a human team when one is waiting, and with bots otherwise. The room it is then given
/// (<c>0x4961</c>) is what takes the client off that screen.
/// </para>
/// <para>
/// The wait is counted from when this lobby first sees the player waiting, not from when the
/// place was taken: a place can be taken long before the player comes to the lobby. Only the
/// lobby's pairing sweep calls this, one run at a time.
/// </para>
/// </summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
/// <param name="scheduleService">Service that says whether an event is still open.</param>
/// <param name="arrivalService">Service that says which teams have come to play.</param>
/// <param name="formationService">Service that forms the player's team.</param>
/// <param name="bracketService">Service that says whether a bracket is being played.</param>
/// <param name="drawService">Service that draws the field and fills it with bots.</param>
/// <param name="matchmakingService">Service that owns the waiting queue.</param>
/// <param name="sessionDirectory">Lookup of the sessions this process is serving.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class TournamentLoneEntryService(
    IDbContextFactory<Mgo2DatabaseContext> contextFactory,
    EventScheduleService scheduleService,
    TournamentArrivalService arrivalService,
    TournamentFormationService formationService,
    TournamentBracketService bracketService,
    TournamentDrawService drawService,
    EventMatchmakingService matchmakingService,
    EventSessionDirectoryService sessionDirectory,
    ILogger<TournamentLoneEntryService> logger)
    : DomainService(contextFactory)
{
    private readonly Dictionary<int, DateTimeOffset> waitingSince = [];

    /// <summary>Queues the players of a lobby who have waited long enough with nobody to join.</summary>
    /// <param name="lobbyIdentifier">Tournament lobby this process serves.</param>
    /// <param name="fallback">How long a player waits for other players first.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Whether any player of the lobby holds a place without a team.</returns>
    public async Task<bool> QueueWaitedAsync(
        int lobbyIdentifier,
        TimeSpan fallback,
        CancellationToken cancellationToken = default)
    {
        var places = await FindWaitingPlacesAsync(lobbyIdentifier, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var present = places.Select(place => place.CharacterIdentifier).ToHashSet();
        foreach (var departed in waitingSince.Keys.Where(character => !present.Contains(character)).ToList())
        {
            waitingSince.Remove(departed);
        }

        foreach (var character in present)
        {
            waitingSince.TryAdd(character, now);
        }

        foreach (var field in places.GroupBy(place => place.EventIdentifier))
        {
            var due = field.Where(place => now - waitingSince[place.CharacterIdentifier] >= fallback).ToList();
            if (due.Count == 0 || await CanStillBeGroupedAsync(field.Key, field.Count(), cancellationToken))
            {
                continue;
            }

            // Nobody else is coming, so this is the only player the field has.
            if (due.Count == 1 && !await bracketService.IsRunningAsync(field.Key, cancellationToken))
            {
                await DrawAsync(due[0], lobbyIdentifier, cancellationToken);
                continue;
            }

            foreach (var place in due)
            {
                await QueueAsync(place, lobbyIdentifier, cancellationToken);
            }
        }

        return places.Count > 0;
    }

    private async Task<List<TournamentRegistration>> FindWaitingPlacesAsync(
        int lobbyIdentifier,
        CancellationToken cancellationToken)
    {
        List<int> characters = [.. sessionDirectory.LobbySessions(lobbyIdentifier)
            .Where(session => session.CharacterIdentifier is not null && session.EventTeamIdentifier is null)
            .Select(session => session.CharacterIdentifier!.Value)
            .Distinct()];
        if (characters.Count == 0)
        {
            return [];
        }

        List<TournamentRegistration> places;
        await using (var context = await CreateContextAsync(cancellationToken))
        {
            places = await context.TournamentRegistrations
                .AsNoTracking()
                .Where(registration => registration.TeamIdentifier == null
                    && characters.Contains(registration.CharacterIdentifier))
                .ToListAsync(cancellationToken);
        }

        var open = new List<TournamentRegistration>();
        foreach (var field in places.GroupBy(place => place.EventIdentifier))
        {
            if (await scheduleService.FindPublishedAsync(field.Key, cancellationToken) is not null)
            {
                open.AddRange(field);
            }
        }

        return open;
    }

    /// <summary>
    /// Whether the event's own formation will still give its waiting players a match: the
    /// field is not drawn yet, and it holds another player or a team to play against.
    /// </summary>
    private async Task<bool> CanStillBeGroupedAsync(
        int eventIdentifier,
        int waitingPlayers,
        CancellationToken cancellationToken)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        if (await context.TournamentBrackets
                .AnyAsync(
                    bracket => bracket.EventIdentifier == eventIdentifier
                        && bracket.Status == TournamentBracketStatus.Running,
                    cancellationToken))
        {
            return false;
        }

        return waitingPlayers >= EventConstants.MinimumFieldSize
            || (await arrivalService.ListAsync(eventIdentifier, cancellationToken))
                .Any(entry => entry.Arrival != TournamentArrival.Absent);
    }

    /// <summary>
    /// Draws a field for one player. When another lobby draws the event first, the team
    /// keeps its place and <see cref="TournamentLoneTeamService"/> finds it a match.
    /// </summary>
    private async Task DrawAsync(
        TournamentRegistration place,
        int lobbyIdentifier,
        CancellationToken cancellationToken)
    {
        // Read again: the player may have left or joined a team while the queries ran.
        var session = sessionDirectory.FindByCharacter(place.CharacterIdentifier);
        if (session is null
            || session.EventTeamIdentifier is not null
            || await formationService.FormTeamAsync(
                place.EventIdentifier,
                lobbyIdentifier,
                slot: 0,
                [place],
                cancellationToken) is not { } team)
        {
            return;
        }

        session.EventTeamIdentifier = team;
        await drawService.DrawAsync(place.EventIdentifier, [team], cancellationToken);
    }

    private async Task QueueAsync(
        TournamentRegistration place,
        int lobbyIdentifier,
        CancellationToken cancellationToken)
    {
        // Read again: the player may have left or joined a team while the queries ran.
        var session = sessionDirectory.FindByCharacter(place.CharacterIdentifier);
        if (session is null
            || session.EventTeamIdentifier is not null
            || await formationService.FormLoneTeamAsync(place, lobbyIdentifier, cancellationToken) is not { } team)
        {
            return;
        }

        // The match is announced to the team's sessions, so the player is attached first.
        session.EventTeamIdentifier = team;
        await matchmakingService.QueueWaitedAsync(
            team,
            waitingSince[place.CharacterIdentifier],
            cancellationToken);
        logger.LogInformation(
            "Tournament {EventIdentifier} queued team {TeamIdentifier}: character {CharacterIdentifier} "
            + "found no team to join",
            place.EventIdentifier,
            team,
            place.CharacterIdentifier);
    }
}
