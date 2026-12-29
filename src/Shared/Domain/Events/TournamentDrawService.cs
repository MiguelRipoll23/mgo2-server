using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>What asking for a draw did.</summary>
public enum TournamentDrawOutcome
{
    /// <summary>The field was drawn.</summary>
    Drawn,

    /// <summary>The event's bracket is being played, or another lobby drew it first.</summary>
    AlreadyRunning,

    /// <summary>The event is closed, or its teams cannot be seeded.</summary>
    NotDrawable,
}

/// <summary>
/// Draws a Tournament field, and fills its empty places with bot teams.
/// <para>
/// The human teams are seeded first, in their own order, so they meet each other before
/// they meet bots; adjacent seeds play the first round.
/// </para>
/// </summary>
/// <param name="bracketService">Service that owns the bracket.</param>
/// <param name="scheduleService">Service that states the event's field size.</param>
/// <param name="teamService">Service that owns the teams.</param>
/// <param name="botTeamService">Service that forms the bot teams.</param>
/// <param name="sweepSignal">Signal that wakes the sweep that pairs the fixtures.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class TournamentDrawService(
    TournamentBracketService bracketService,
    EventScheduleService scheduleService,
    EventTeamService teamService,
    EventBotTeamService botTeamService,
    EventSweepSignalService sweepSignal,
    ILogger<TournamentDrawService> logger)
{
    /// <summary>Draws an event's field from the human teams that came to play.</summary>
    /// <param name="eventIdentifier">Event to draw.</param>
    /// <param name="teamIdentifiers">Human teams in seed order.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>What happened.</returns>
    public async Task<TournamentDrawOutcome> DrawAsync(
        int eventIdentifier,
        IReadOnlyList<int> teamIdentifiers,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(teamIdentifiers);

        if (await bracketService.IsRunningAsync(eventIdentifier, cancellationToken))
        {
            return TournamentDrawOutcome.AlreadyRunning;
        }

        var schedule = await scheduleService.FindOpenAsync(
            eventIdentifier,
            EventConstants.TournamentRegistrationSelector,
            cancellationToken);
        if (schedule is null
            || !TournamentSeedingUtils.IsSeedable(teamIdentifiers)
            || await teamService.FindAsync(teamIdentifiers[0], cancellationToken) is not { } firstTeam)
        {
            return TournamentDrawOutcome.NotDrawable;
        }

        var places = Math.Max(EventScheduleService.TeamCapacityOf(schedule), EventConstants.MinimumFieldSize);
        List<int> seeds = [.. teamIdentifiers];
        while (seeds.Count < places
            && await botTeamService.CreateOpponentAsync(firstTeam, cancellationToken) is { } botTeam)
        {
            seeds.Add(botTeam.Identifier);
        }

        if (seeds.Count < EventConstants.MinimumFieldSize)
        {
            return TournamentDrawOutcome.NotDrawable;
        }

        // Bot teams of a draw another lobby won are removed by the pairing sweep.
        if (!await bracketService.FreezeAsync(eventIdentifier, seeds, cancellationToken))
        {
            return TournamentDrawOutcome.AlreadyRunning;
        }

        logger.LogInformation(
            "Tournament {EventIdentifier} drew {TeamCount} teams and {BotTeamCount} bot teams",
            eventIdentifier,
            teamIdentifiers.Count,
            seeds.Count - teamIdentifiers.Count);
        sweepSignal.Raise();
        return TournamentDrawOutcome.Drawn;
    }
}
