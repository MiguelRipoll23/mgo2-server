using Mgo2Server.Shared.Domain.Events;
using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Persistence.Entities;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.GameLobbyServer.Maintenance;

/// <summary>
/// Pairs the teams waiting in this lobby's field.
/// <para>
/// Pairing is a sweep rather than work the entry request does: a team that
/// enters is told it is waiting, and the sweep makes the match. The sweep runs
/// every <see cref="EventOptions.MatchmakingSweepMilliseconds"/>, but a team is
/// only paired once its "entered" screen has been up for
/// <see cref="EventOptions.PhraseGapMilliseconds"/>, because the client drops a
/// screen that is replaced faster. A human opponent is preferred; a team that is
/// still alone after <see cref="EventOptions.BotFallbackMilliseconds"/> is paired
/// with bots.
/// </para>
/// <para>
/// The fast cadence is kept only while a team is waiting in the field. With the
/// field empty the sweep runs every <see cref="EventOptions.IdleSweepMilliseconds"/>,
/// which still removes the bot teams whose match is over, and a team entering
/// wakes it through <see cref="EventSweepSignalService"/>.
/// </para>
/// </summary>
/// <param name="matchmakingService">Service that owns the queue and the pairing.</param>
/// <param name="loneEntryService">Service that queues a player nobody joined in a Tournament.</param>
/// <param name="loneTeamService">Service that queues a Tournament team no other team came to play.</param>
/// <param name="disbandService">Service that releases the members of an entered Tournament team.</param>
/// <param name="finishService">Service that disbands the Tournament teams with no match left.</param>
/// <param name="sweepSignal">Signal that wakes the sweep when a team enters.</param>
/// <param name="options">Event configuration, which sets the tick interval.</param>
/// <param name="logger">Logger of the worker.</param>
public sealed class EventPairingTickerService(
    EventMatchmakingService matchmakingService,
    TournamentLoneEntryService loneEntryService,
    TournamentLoneTeamService loneTeamService,
    TournamentTeamDisbandService disbandService,
    TournamentTeamFinishService finishService,
    EventSweepSignalService sweepSignal,
    IOptions<EventOptions> options,
    ILogger<EventPairingTickerService> logger)
    : PeriodicWorker(
        Interval(options),
        logger,
        FailureBackoffCeiling,
        TimeSpan.FromMilliseconds(options.Value.IdleSweepMilliseconds))
{
    /// <summary>
    /// Longest a failing sweep waits before trying again. Short, because two
    /// teams are sitting on a waiting screen that has not moved.
    /// </summary>
    private static readonly TimeSpan FailureBackoffCeiling = TimeSpan.FromMinutes(1);

    private int lobbyIdentifier;
    private int lobbySubtype;

    /// <summary>Starts the sweep for the lobby this instance registered.</summary>
    /// <param name="lobbyIdentifier">Identifier of the registered lobby.</param>
    /// <param name="lobbySubtype">Mode of that lobby; only an event lobby is paired.</param>
    public void StartFor(int lobbyIdentifier, int lobbySubtype)
    {
        // A lobby that cannot hold a match has no field to pair, so it never
        // starts the sweep.
        var lobbyHoldsMatches = lobbyIdentifier > 0
            && EventConstants.IsEventSelector(lobbySubtype);

        if (!lobbyHoldsMatches)
        {
            return;
        }

        this.lobbyIdentifier = lobbyIdentifier;
        this.lobbySubtype = lobbySubtype;
        sweepSignal.Subscribe(Wake);
        Start();
    }

    /// <inheritdoc />
    protected override async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        if (lobbyIdentifier <= 0)
        {
            return;
        }

        var timing = new EventMatchmakingTiming(
            TimeSpan.FromMilliseconds(options.Value.PhraseGapMilliseconds),
            TimeSpan.FromMilliseconds(options.Value.BotFallbackMilliseconds));

        var isAnyoneOnEntryScreen = await disbandService.ReleaseDueAsync(timing.PhraseGap, cancellationToken);
        var isAnyoneFinishing = await finishService.ReleaseDueAsync(timing.PhraseGap, cancellationToken);

        // A player who holds a Tournament place without a team is not in the queue
        // yet; one nobody joined is put in it before the queue is paired.
        var isAnyoneWaitingAlone = lobbySubtype == EventConstants.TournamentSelector
            && await loneEntryService.QueueWaitedAsync(lobbyIdentifier, timing.BotFallback, cancellationToken);
        var isTeamWaitingAlone = lobbySubtype == EventConstants.TournamentSelector
            && await loneTeamService.QueueWaitedAsync(lobbyIdentifier, timing.BotFallback, cancellationToken);

        foreach (EventMatch match in await matchmakingService.TryPairWaitingAsync(
            lobbyIdentifier,
            timing,
            cancellationToken))
        {
            logger.LogInformation(
                "Event teams {FirstTeamIdentifier} and {SecondTeamIdentifier} paired into match {MatchIdentifier}",
                match.FirstTeamIdentifier,
                match.SecondTeamIdentifier,
                match.Identifier);
        }

        // A team still waiting — for its phrase gap, an opponent or the bot
        // fallback — is a deadline this sweep has to meet on its fast cadence.
        if (isAnyoneOnEntryScreen
            || isAnyoneFinishing
            || isAnyoneWaitingAlone
            || isTeamWaitingAlone
            || matchmakingService.HasWaitingTeams(lobbyIdentifier))
        {
            StayAwake();
        }
    }

    private static TimeSpan Interval(IOptions<EventOptions> options) =>
        TimeSpan.FromMilliseconds(Math.Clamp(
            options.Value.MatchmakingSweepMilliseconds,
            100,
            10_000));
}
