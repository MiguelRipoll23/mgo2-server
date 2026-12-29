using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Gives a match to an entered team that no draw will: the only one that came, or one
/// that came after the field was drawn.
/// <para>
/// It is the team's counterpart of <see cref="TournamentLoneEntryService"/>. After the
/// bot fallback the only team gets a bracket filled with bot teams. A team that came while
/// a bracket is played gives up its place and joins the waiting queue, which pairs it with
/// another waiting team or with bots for a single match. Only the lobby's pairing
/// sweep calls this, one run at a time.
/// </para>
/// </summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
/// <param name="arrivalService">Service that says which teams have come to play.</param>
/// <param name="bracketService">Service that owns the drawn fields.</param>
/// <param name="drawService">Service that draws the field and fills it with bots.</param>
/// <param name="matchmakingService">Service that owns the waiting queue.</param>
/// <param name="sessionDirectory">Lookup of the sessions this process is serving.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class TournamentLoneTeamService(
    IDbContextFactory<Mgo2DatabaseContext> contextFactory,
    TournamentArrivalService arrivalService,
    TournamentBracketService bracketService,
    TournamentDrawService drawService,
    EventMatchmakingService matchmakingService,
    EventSessionDirectoryService sessionDirectory,
    ILogger<TournamentLoneTeamService> logger)
    : DomainService(contextFactory)
{
    private readonly Dictionary<int, DateTimeOffset> waitingSince = [];

    /// <summary>Queues the teams of a lobby that have waited long enough with nobody to meet.</summary>
    /// <param name="lobbyIdentifier">Tournament lobby this process serves.</param>
    /// <param name="fallback">How long a team waits for other teams first.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Whether any team is waiting for its fallback.</returns>
    public async Task<bool> QueueWaitedAsync(
        int lobbyIdentifier,
        TimeSpan fallback,
        CancellationToken cancellationToken = default)
    {
        var alone = new List<EventTeam>();
        foreach (var eventIdentifier in await ListEventsAsync(lobbyIdentifier, cancellationToken))
        {
            alone.AddRange(await FindUnmatchedAsync(eventIdentifier, lobbyIdentifier, cancellationToken));
        }

        var now = DateTimeOffset.UtcNow;
        var identifiers = alone.Select(team => team.Identifier).ToHashSet();
        foreach (var departed in waitingSince.Keys.Where(team => !identifiers.Contains(team)).ToList())
        {
            waitingSince.Remove(departed);
        }

        foreach (var team in alone)
        {
            waitingSince.TryAdd(team.Identifier, now);
            if (now - waitingSince[team.Identifier] < fallback)
            {
                continue;
            }

            var outcome = await drawService.DrawAsync(
                team.EventIdentifier,
                [team.Identifier],
                cancellationToken);

            // The outcome sweep may have drawn this team since it was read as alone.
            if (outcome == TournamentDrawOutcome.NotDrawable
                || (outcome == TournamentDrawOutcome.AlreadyRunning
                    && !(await bracketService.LoadFrozenSeedOrderAsync(team.EventIdentifier, cancellationToken))
                        .Contains(team.Identifier)))
            {
                await QueueAsync(team, cancellationToken);
            }
        }

        return alone.Count > 0;
    }

    private async Task<List<int>> ListEventsAsync(int lobbyIdentifier, CancellationToken cancellationToken)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.TournamentRegistrations
            .Where(registration => context.EventTeams.Any(team =>
                team.Identifier == registration.TeamIdentifier && team.LobbyIdentifier == lobbyIdentifier))
            .Select(registration => registration.EventIdentifier)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    private async Task<List<EventTeam>> FindUnmatchedAsync(
        int eventIdentifier,
        int lobbyIdentifier,
        CancellationToken cancellationToken)
    {
        var teams = await arrivalService.ListAsync(eventIdentifier, cancellationToken);
        var arrived = teams
            .Where(entry => entry.Arrival == TournamentArrival.Arrived
                && entry.Team.LobbyIdentifier == lobbyIdentifier)
            .Select(entry => entry.Team)
            .ToList();
        if (await bracketService.IsRunningAsync(eventIdentifier, cancellationToken))
        {
            var drawn = await bracketService.LoadFrozenSeedOrderAsync(eventIdentifier, cancellationToken);
            return [.. arrived.Where(team => !drawn.Contains(team.Identifier))];
        }

        // Another team, or a player here who will be formed into one, is an opponent.
        var isAnyoneElseComing = teams.Count(entry => entry.Arrival != TournamentArrival.Absent) > 1
            || await IsAnyoneWaitingAloneAsync(eventIdentifier, lobbyIdentifier, cancellationToken);
        return isAnyoneElseComing ? [] : arrived;
    }

    private async Task<bool> IsAnyoneWaitingAloneAsync(
        int eventIdentifier,
        int lobbyIdentifier,
        CancellationToken cancellationToken)
    {
        List<int> characters = [.. sessionDirectory.LobbySessions(lobbyIdentifier)
            .Where(session => session.CharacterIdentifier is not null && session.EventTeamIdentifier is null)
            .Select(session => session.CharacterIdentifier!.Value)];
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.TournamentRegistrations.AnyAsync(
            registration => registration.EventIdentifier == eventIdentifier
                && registration.TeamIdentifier == null
                && characters.Contains(registration.CharacterIdentifier),
            cancellationToken);
    }

    private async Task QueueAsync(EventTeam team, CancellationToken cancellationToken)
    {
        await using (var context = await CreateContextAsync(cancellationToken))
        {
            await context.TournamentRegistrations
                .Where(registration => registration.TeamIdentifier == team.Identifier)
                .ExecuteDeleteAsync(cancellationToken);
        }

        // The match is announced to the team's sessions, so its members are attached first.
        foreach (var member in team.Members)
        {
            if (sessionDirectory.FindByCharacter(member.CharacterIdentifier) is { EventTeamIdentifier: null } session)
            {
                session.EventTeamIdentifier = team.Identifier;
            }
        }

        await matchmakingService.QueueWaitedAsync(
            team.Identifier,
            waitingSince[team.Identifier],
            cancellationToken);
        logger.LogInformation(
            "Tournament {EventIdentifier} queued team {TeamIdentifier}: no other team came to play it",
            team.EventIdentifier,
            team.Identifier);
    }
}
