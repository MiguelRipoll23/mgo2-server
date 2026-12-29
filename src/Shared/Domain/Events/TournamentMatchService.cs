using Mgo2Server.Shared.Domain;
using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Turns a bracket into matches: it closes the field, seeds it, and pairs every
/// fixture the bracket is ready to play.
/// <para>
/// This is what makes a Tournament a played draw rather than a list. The
/// pairings are the bracket's own — the two teams of a fixture, in the order the
/// seed order put them — so the match a team is assigned is the opponent the
/// draw named, and the result that comes back resolves the fixture it was played
/// as rather than whichever fixture happens to contain the winner.
/// </para>
/// <para>
/// The pass is idempotent and safe to run from more than one process: a match is
/// created only for a fixture whose two teams have no live match, and the partial
/// unique indexes on the two team columns are what settles a race the check
/// loses. Running it again after a result pairs the round that result opened.
/// </para>
/// </summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
/// <param name="bracketService">Service that owns the seeds and the bracket.</param>
/// <param name="matchService">Service that persists the pairings.</param>
/// <param name="scheduleService">Service that states each event's field size.</param>
/// <param name="arrivalService">Service that says which teams have come to play.</param>
/// <param name="formationService">Service that forms teams from the players who entered alone.</param>
/// <param name="drawService">Service that draws the field and fills it with bots.</param>
/// <param name="teamService">Service that owns the teams.</param>
/// <param name="options">Event configuration, which sets the break between two rounds.</param>
/// <param name="sweepSignal">Signal that wakes this process's sweeps when a fixture becomes a match.</param>
public sealed class TournamentMatchService(
    IDbContextFactory<Mgo2DatabaseContext> contextFactory,
    TournamentBracketService bracketService,
    EventMatchService matchService,
    EventScheduleService scheduleService,
    TournamentArrivalService arrivalService,
    TournamentFormationService formationService,
    TournamentDrawService drawService,
    EventTeamService teamService,
    IOptions<EventOptions> options,
    EventSweepSignalService sweepSignal)
    : DomainService(contextFactory)
{
    /// <summary>Pairs every fixture the brackets of every field are ready to play.</summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Matches created.</returns>
    public async Task<int> PairReadyFixturesAsync(CancellationToken cancellationToken = default)
    {
        var paired = 0;
        foreach (var eventIdentifier in await ListFieldEventsAsync(cancellationToken))
        {
            paired += await PairEventAsync(eventIdentifier, cancellationToken);
        }

        if (paired > 0)
        {
            sweepSignal.Raise();
        }

        return paired;
    }

    /// <summary>Closes, seeds and pairs one event's field, when it has closed.</summary>
    /// <param name="eventIdentifier">Event to advance.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Matches created.</returns>
    public async Task<int> PairEventAsync(
        int eventIdentifier,
        CancellationToken cancellationToken = default)
    {
        if (eventIdentifier <= 0)
        {
            return 0;
        }

        // The field size is the event's own, read from the same schedule the
        // submission admitted teams against. An event nobody may enter has no
        // field to close, so there is nothing here to draw.
        var schedule = await scheduleService.FindOpenAsync(
            eventIdentifier,
            EventConstants.TournamentRegistrationSelector,
            cancellationToken);
        if (schedule is null)
        {
            return 0;
        }

        // A drawn bracket keeps the seed order it was drawn with.
        if (!await bracketService.IsRunningAsync(eventIdentifier, cancellationToken))
        {
            if (!await AreEntriesClosedAsync(eventIdentifier, schedule, cancellationToken))
            {
                // An open field is still taking teams, and seeding it now would draw
                // a bracket around a field that is not finished.
                return 0;
            }

            var seeds = await LoadArrivedSeedsAsync(eventIdentifier, cancellationToken);
            if (seeds.Count < EventConstants.MinimumFieldSize || !TournamentSeedingUtils.IsSeedable(seeds))
            {
                return 0;
            }

            await drawService.DrawAsync(eventIdentifier, seeds, cancellationToken);
        }

        var tree = await bracketService.RebuildAsync(eventIdentifier, cancellationToken);
        if (tree is null)
        {
            return 0;
        }

        // A team that just won is still on its way back from the room, so its next match
        // waits as long as a Survival winner waits for bots.
        var restedBy = DateTimeOffset.UtcNow - TimeSpan.FromMilliseconds(options.Value.BotFallbackMilliseconds);
        var paired = 0;
        foreach (var fixture in tree.ReadyFixtures())
        {
            // A fixture nobody can play is settled by TournamentUnplayedFixtureService.
            if (await teamService.FindAsync(fixture.FirstTeamIdentifier, cancellationToken) is not { } first
                || await teamService.FindAsync(fixture.SecondTeamIdentifier, cancellationToken) is not { } second
                || (EventBotTeamService.IsBotTeam(first) && EventBotTeamService.IsBotTeam(second))
                || await bracketService.HasResultSinceAsync(
                    eventIdentifier,
                    first.Identifier,
                    second.Identifier,
                    restedBy,
                    cancellationToken))
            {
                continue;
            }

            if (await HasLiveMatchAsync(fixture.FirstTeamIdentifier, cancellationToken)
                || await HasLiveMatchAsync(fixture.SecondTeamIdentifier, cancellationToken))
            {
                // A fixture stays ready until its result is recorded, so without
                // this the same draw would be paired again on every pass.
                continue;
            }

            try
            {
                await matchService.CreateAsync(
                    first.LobbyIdentifier,
                    EventConstants.TournamentSelector,
                    fixture.FirstTeamIdentifier,
                    fixture.SecondTeamIdentifier,
                    cancellationToken);
                paired++;
            }
            catch (DbUpdateException)
            {
                // Another process paired one of these teams between the check and
                // the write. The index decided it, and its match is the live one.
            }
        }

        return paired;
    }

    /// <summary>Lists the events that have a field: entrants, or a seeded bracket.</summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<List<int>> ListFieldEventsAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var registered = await context.TournamentRegistrations
            .Select(registration => registration.EventIdentifier)
            .Distinct()
            .ToListAsync(cancellationToken);
        var seeded = await context.TournamentBrackets
            .Select(bracket => bracket.EventIdentifier)
            .Distinct()
            .ToListAsync(cancellationToken);

        return [.. registered.Union(seeded).OrderBy(identifier => identifier)];
    }

    private async Task<bool> AreEntriesClosedAsync(
        int eventIdentifier,
        EventSchedule schedule,
        CancellationToken cancellationToken)
    {
        // The players who entered alone are grouped before the field closes, because a
        // drawn field takes no more teams.
        var teamCapacity = EventScheduleService.TeamCapacityOf(schedule);
        var isClosed = await IsFieldClosedAsync(eventIdentifier, teamCapacity, cancellationToken);
        var formed = await formationService.FormAsync(eventIdentifier, teamCapacity, isClosed, cancellationToken);
        return formed > 0
            ? await IsFieldClosedAsync(eventIdentifier, teamCapacity, cancellationToken)
            : isClosed;
    }

    /// <summary>
    /// Whether the teams that came to play make a finished field. A team still on its way
    /// from the registration lobby holds the draw; one that never came does not.
    /// </summary>
    private async Task<bool> IsFieldClosedAsync(
        int eventIdentifier,
        int teamCapacity,
        CancellationToken cancellationToken)
    {
        var teams = await arrivalService.ListAsync(eventIdentifier, cancellationToken);
        if (teams.Any(entry => entry.Arrival == TournamentArrival.Expected))
        {
            return false;
        }

        List<bool> readiness = [.. teams
            .Where(entry => entry.Arrival == TournamentArrival.Arrived)
            .Select(_ => true)];
        return TournamentSeedingUtils.EntriesClosed(readiness.Count, teamCapacity, readiness);
    }

    /// <summary>The seed order of the teams that came to play.</summary>
    private async Task<IReadOnlyList<int>> LoadArrivedSeedsAsync(
        int eventIdentifier,
        CancellationToken cancellationToken)
    {
        var arrived = (await arrivalService.ListAsync(eventIdentifier, cancellationToken))
            .Where(entry => entry.Arrival == TournamentArrival.Arrived)
            .Select(entry => entry.Team.Identifier)
            .ToHashSet();
        return [.. (await bracketService.LoadSeedOrderAsync(eventIdentifier, cancellationToken))
            .Where(arrived.Contains)];
    }

    private async Task<bool> HasLiveMatchAsync(int teamIdentifier, CancellationToken cancellationToken) =>
        await matchService.FindActiveByTeamAsync(teamIdentifier, cancellationToken) is not null;
}
