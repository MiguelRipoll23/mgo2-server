using Mgo2Server.Shared.Domain.Events;
using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.GameLobbyServer.Maintenance;

/// <summary>
/// Looks for a host for the matches that are waiting for one, and tells the two
/// teams when it finds one.
/// <para>
/// This is the second matchmaking step: pairing named the two teams, and this
/// one finds them a room. It runs every
/// <see cref="EventOptions.MatchmakingSweepMilliseconds"/>, and a match is offered
/// a room only once it has been paired for
/// <see cref="EventOptions.PhraseGapMilliseconds"/>, so "opponent found" and
/// "game found" are two screens the client keeps. Survival and Tournament
/// matches are both assigned here.
/// </para>
/// <para>
/// Each run first gives up the matches nobody reached the room of within
/// <see cref="EventOptions.RoomJoinWindowMilliseconds"/>, so a failed join hands
/// the host back to the next pair instead of holding it forever. The pool is
/// then read fresh, so a released room is available on the same run.
/// </para>
/// <para>
/// Both steps start from the lobby's live matches, so the run reads them once
/// and stops there when there are none: an idle lobby costs one read per
/// <see cref="EventOptions.IdleSweepMilliseconds"/>, and a match created in this
/// process wakes the sweep through <see cref="EventSweepSignalService"/>.
/// </para>
/// </summary>
/// <param name="assignmentService">Service that assigns and publishes a match.</param>
/// <param name="matchmakingService">Service that gives up an abandoned match.</param>
/// <param name="matchService">Service that lists the lobby's live matches.</param>
/// <param name="scheduleService">Service that keeps a Tournament event open.</param>
/// <param name="formationService">Service that forms teams from the players who entered a Tournament alone.</param>
/// <param name="sweepSignal">Signal that wakes the sweep when a match is created.</param>
/// <param name="options">Event configuration, which sets the tick interval.</param>
/// <param name="logger">Logger of the worker.</param>
public sealed class EventAssignmentTickerService(
    EventAssignmentService assignmentService,
    EventMatchmakingService matchmakingService,
    EventMatchService matchService,
    EventScheduleService scheduleService,
    TournamentFormationService formationService,
    EventSweepSignalService sweepSignal,
    IOptions<EventOptions> options,
    ILogger<EventAssignmentTickerService> logger)
    : PeriodicWorker(
        Interval(options),
        logger,
        FailureBackoffCeiling,
        TimeSpan.FromMilliseconds(options.Value.IdleSweepMilliseconds))
{
    /// <summary>
    /// Longest a failing sweep waits before trying again. Short, because two
    /// teams are watching a match-found screen that has not been sent yet.
    /// </summary>
    private static readonly TimeSpan FailureBackoffCeiling = TimeSpan.FromMinutes(1);

    private int lobbyIdentifier;
    private int lobbySubtype;

    /// <summary>Starts the sweep for the lobby this instance registered.</summary>
    /// <param name="lobbyIdentifier">Identifier of the registered lobby.</param>
    /// <param name="lobbySubtype">Mode of that lobby, which a host has to match.</param>
    public void StartFor(int lobbyIdentifier, int lobbySubtype)
    {
        // A lobby that cannot hold a match has no match to look for a host for,
        // and no room it could qualify as one.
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

        // A Tournament lobby always has an event players can enter, the way
        // Survival always has its window.
        await scheduleService.EnsureTournamentOpenAsync(lobbySubtype, cancellationToken);
        if (lobbySubtype == EventConstants.TournamentSelector)
        {
            await scheduleService.EnsureTournamentOpenAsync(
                EventConstants.TournamentRegistrationSelector,
                cancellationToken);
        }

        // Abandoned and waiting matches are both live matches of the lobby, so a
        // lobby with none has nothing below to do.
        if ((await matchService.FindActiveByLobbyAsync(lobbyIdentifier, cancellationToken)).Count == 0)
        {
            return;
        }

        StayAwake();

        var joinWindow = TimeSpan.FromMilliseconds(options.Value.RoomJoinWindowMilliseconds);
        foreach (var match in await assignmentService.FindAbandonedAsync(lobbyIdentifier, joinWindow, cancellationToken))
        {
            if (await matchmakingService.ReleaseAbandonedAsync(match, cancellationToken))
            {
                logger.LogWarning(
                    "Event match {MatchIdentifier} released room {GameIdentifier}: nobody from either team reached it",
                    match.Identifier,
                    match.GameIdentifier);
            }
        }

        // A team formed from players who entered alone has no session of its own yet, and the
        // match is announced to the team's sessions.
        if (lobbySubtype is EventConstants.TournamentSelector or EventConstants.TournamentRegistrationSelector)
        {
            await formationService.AttachSessionsAsync(lobbyIdentifier, cancellationToken);
        }

        var assignments = await assignmentService.TryAssignWaitingAsync(
            lobbyIdentifier,
            TimeSpan.FromMilliseconds(options.Value.PhraseGapMilliseconds),
            cancellationToken);

        foreach (var assignment in assignments)
        {
            logger.LogInformation(
                "Event match {MatchIdentifier} assigned to room {GameIdentifier} and published",
                assignment.MatchIdentifier,
                assignment.GameIdentifier);
        }
    }

    private static TimeSpan Interval(IOptions<EventOptions> options) =>
        TimeSpan.FromMilliseconds(Math.Clamp(
            options.Value.MatchmakingSweepMilliseconds,
            100,
            10_000));
}
