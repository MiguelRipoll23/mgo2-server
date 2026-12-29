using Mgo2Server.GameLobbyServer.Commands;
using Mgo2Server.GameLobbyServer.Coordination;
using Mgo2Server.GameLobbyServer.Maintenance;
using Mgo2Server.GameLobbyServer.Servers;
using Mgo2Server.Shared.Domain.Automatch;
using Mgo2Server.Shared.Domain.Events;
using Mgo2Server.Shared.Domain.Lobbies;
using Mgo2Server.Shared.Domain.Presence;
using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Tcp;
using Mgo2Server.Shared.Telemetry;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.GameLobbyServer;

/// <summary>
/// Starts the one gameplay lobby this instance hosts. The lobby is described by
/// the environment rather than by a seeded row, so the server registers it in
/// the database when it starts. Each lobby is its own process, so a lobby can
/// be restarted independently of the others.
/// </summary>
/// <param name="serviceProvider">Container the services come from.</param>
/// <param name="lobbyOptions">Identity of the lobby this process hosts.</param>
/// <param name="logger">Logger of the runner.</param>
public sealed class GameLobbyServerRunner(
    IServiceProvider serviceProvider,
    IOptions<LobbyOptions> lobbyOptions,
    ILogger<GameLobbyServerRunner> logger)
{
    private readonly LobbyOptions lobbyOptions = lobbyOptions.Value;
    private GameplayLobbyServer? server;
    private LobbyCoordinationClientService? coordination;
    private LobbyHeartbeatService? heartbeat;
    private LobbyCleanupService? cleanup;
    private GameCleanupService? gameCleanup;
    private AutomatchTickerService? automatch;
    private CharacterPresenceTickerService? presenceTicker;
    private EventOutcomeTickerService? outcomeTicker;
    private EventPairingTickerService? pairingTicker;
    private EventAssignmentTickerService? assignmentTicker;
    private CharacterPresenceCleanupService? presenceCleanup;

    /// <summary>
    /// Registers this instance's lobby and starts it. The schema is not changed
    /// here: the deployment applies the migrations, and this waits for them.
    /// </summary>
    /// <param name="cancellationToken">
    /// Token that stops the listener. The call returns once the connections that
    /// listener was serving have left, so the lobby keeps the players in it.
    /// </param>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        GameCommandHandlerRegistration.RegisterCommandHandlers(serviceProvider.GetRequiredService<CommandRegistry>());

        await serviceProvider.GetRequiredService<SchemaReadinessService>().WaitUntilReadyAsync(cancellationToken);

        var lobbyService = serviceProvider.GetRequiredService<LobbyService>();
        var lobby = await StartupUtils.RetryAsync(
            "register this lobby's row",
            token => lobbyService.RegisterGameLobbyAsync(lobbyOptions, token),
            logger,
            cancellationToken);

        logger.LogInformation(
            "Registered lobby {LobbyName} as {LobbyIdentifier} on port {Port}",
            lobby.Name,
            lobby.Identifier,
            lobby.Port);

        // The console host never starts the meter provider on its own, so it is
        // activated here and the population of this lobby is published once,
        // before any change can happen. Every join and leave publishes it again.
        serviceProvider.ActivateServerTelemetry();
        var lobbyTracker = serviceProvider.GetRequiredService<LobbyTrackerService>();
        // Bound before the first join: every population this process publishes then
        // carries the name this lobby registered with, never a second label for it.
        lobbyTracker.SetLobby(lobby.Identifier, lobby.Name);
        var metricsService = serviceProvider.GetRequiredService<ServerMetricsService>();
        await StartupUtils.BestEffortAsync(
            "publish this lobby's totals",
            token => metricsService.ReportLobbyTotalsAsync(
                lobby.Identifier,
                lobby.Name,
                lobbyTracker.GetPlayerCount(lobby.Identifier),
                token),
            logger,
            cancellationToken);

        // A Survival team is removed when its members disconnect, which a lobby
        // that crashed never got to process, so its teams stay behind. They are
        // cleared before this lobby's presence is: presence is what says a team's
        // members are still connected — to the instance a rolling update is
        // replacing, say — and a team any of them is connected to is kept.
        if (lobby.SubtypeIdentifier == EventConstants.SurvivalSelector)
        {
            var orphanedTeamService = serviceProvider.GetRequiredService<EventOrphanedTeamService>();
            await StartupUtils.BestEffortAsync(
                "clear this lobby's orphaned Survival teams",
                async token =>
                {
                    var removed = await orphanedTeamService.RemoveOrphanedSurvivalTeamsAsync(lobby.Identifier, token);
                    if (removed > 0)
                    {
                        logger.LogWarning(
                            "Removed {TeamCount} Survival teams left behind in lobby {LobbyIdentifier}",
                            removed,
                            lobby.Identifier);
                    }
                },
                logger,
                cancellationToken);
        }

        // Nobody is connected to a process that has just started, so every
        // presence row naming this lobby is stale by definition: they are
        // cleared exactly, rather than left for the sweep to time out. A count
        // above zero means a previous run stopped without processing its
        // departures, which is worth knowing about rather than hiding.
        var presenceService = serviceProvider.GetRequiredService<CharacterPresenceService>();
        var clearedPresences = await StartupUtils.RetryAsync(
            "clear this lobby's stale presence",
            token => presenceService.ClearLobbyAsync(lobby.Identifier, token),
            logger,
            cancellationToken);
        if (clearedPresences > 0)
        {
            logger.LogWarning(
                "Cleared {PresenceCount} presence rows left behind in lobby {LobbyIdentifier}",
                clearedPresences,
                lobby.Identifier);
        }

        // The population the row publishes is stale for the same reason, and unlike
        // presence nothing clears it: the row is keyed by port, so a restart lands on
        // the previous instance's row carrying the count that instance published, and
        // that count only moves on a join or a leave — neither of which can happen
        // until a client is served, long after this line. Every connection to this
        // lobby died with the process it was talking to, so the population is zero,
        // and it is published before the listener opens rather than after the first
        // player arrives.
        await StartupUtils.RetryAsync(
            "publish this lobby's empty population",
            token => lobbyService.UpdatePlayerCountAsync(lobby.Identifier, 0, token),
            logger,
            cancellationToken);

        // The matchmaker is bound to the lobby this instance registered before it
        // is started: it asks the game layer about rooms in that lobby, and it
        // pushes only to sessions that are in it.
        var automatchService = serviceProvider.GetRequiredService<AutomatchService>();
        automatchService.SetLobby(
            lobby.Identifier,
            serviceProvider.GetRequiredService<AutomatchHooksService>());

        // Started before the listener, so the coordination stream is open before
        // the first player can arrive and the snapshot it registers with is the
        // empty population the lobby actually starts from.
        coordination = serviceProvider.GetRequiredService<LobbyCoordinationClientService>();
        coordination.StartFor(lobby.Identifier, lobby.Name);

        heartbeat = serviceProvider.GetRequiredService<LobbyHeartbeatService>();
        cleanup = serviceProvider.GetRequiredService<LobbyCleanupService>();
        gameCleanup = serviceProvider.GetRequiredService<GameCleanupService>();
        automatch = serviceProvider.GetRequiredService<AutomatchTickerService>();
        presenceTicker = serviceProvider.GetRequiredService<CharacterPresenceTickerService>();
        presenceCleanup = serviceProvider.GetRequiredService<CharacterPresenceCleanupService>();
        heartbeat.StartFor(lobby.Identifier);
        cleanup.Start();
        gameCleanup.Start();
        automatch.StartFor(lobby.Identifier, lobby.SubtypeIdentifier);
        // Bound to this lobby so a missing row can be recorded again under the right
        // one: the ticker heals the rows it owns.
        presenceTicker.StartFor(lobby.Identifier);

        // The event sweeps are only started in a lobby that can hold event rows.
        // A team's match type must equal the lobby that forms it, so matches are
        // born in a survival or tournament lobby and nowhere else; a registration
        // lobby holds entries, never a match. Resolving the services here rather
        // than above keeps a broken event registration from taking down a lobby
        // that would never use them.
        if (EventConstants.IsEventSelector(lobby.SubtypeIdentifier))
        {
            outcomeTicker = serviceProvider.GetRequiredService<EventOutcomeTickerService>();
            pairingTicker = serviceProvider.GetRequiredService<EventPairingTickerService>();
            assignmentTicker = serviceProvider.GetRequiredService<EventAssignmentTickerService>();

            // The event sweep decides matches whose reports have settled. It is
            // bound to this lobby for the same reason the others are: a match
            // belongs to one lobby, and the sessions its outcome is pushed to are
            // this lobby's. Its tournament draw is not bound to a lobby: it walks
            // every field, so any event lobby that is running keeps it advancing.
            outcomeTicker.StartFor(lobby.Identifier, lobby.SubtypeIdentifier);

            // The pairing sweep is the first of the two matchmaking steps: it
            // turns the teams waiting in this lobby's field into matches on its
            // own interval, so an entry and its opponent are two moments rather
            // than one. It is told this lobby's mode because only an event lobby
            // has a field to pair.
            pairingTicker.StartFor(lobby.Identifier, lobby.SubtypeIdentifier);

            // The assignment sweep is the second step: it looks for a room for
            // every match that is waiting for one, and it is told this lobby's
            // mode because a host is dedicated to one mode and may not host
            // another.
            assignmentTicker.StartFor(lobby.Identifier, lobby.SubtypeIdentifier);
        }

        // The daily sweeps do not run on start — they wait for midnight UTC — so
        // starting them here only arms them. The rows they are for are the ones a
        // process that is not running left behind, and those are already unlisted.
        presenceCleanup.Start();

        server = new GameplayLobbyServer(serviceProvider, lobby.Port, lobby.Name, lobby.Identifier);
        await server.StartAsync(cancellationToken);

        // The listener is closed and nobody new can arrive, so what is left is to
        // let the players in this lobby leave on their own. It is the long wait of
        // the four: a player can sit in a lobby for hours, and a rollout that ended
        // this instance on the spot would drop every one of them mid-room. The
        // workers other than the lobby heartbeat stay up for the duration, so the
        // lobby still answers with the population it has while it waits to be
        // replaced.
        //
        // The notice is written before that wait and not after it: the players the
        // drain is holding are the players it is for, and it is what tells one of
        // them why their lobby is about to go and to reconnect once it has. It is
        // given no cancellation token because the one that stopped the listener —
        // the only token this method has — is already cancelled, and a notice that
        // is abandoned on the way out is a rollout nobody was warned about.
        var rolloutNotice = serviceProvider.GetRequiredService<RolloutNoticeService>();
        await rolloutNotice.AnnounceAsync();

        // A lobby whose listener is closed cannot be joined, so it comes off the
        // lists now rather than when its heartbeat ages out — up to two hours later,
        // for the whole of a drain that can itself last hours.
        if (heartbeat is not null)
        {
            await heartbeat.RetireAsync();
        }

        await server.WaitForConnectionsToLeaveAsync();
        server.CloseConnections();
    }

    /// <summary>Stops the listener and the workers of this instance.</summary>
    public async Task StopAsync()
    {
        server?.Stop();
        server = null;

        if (coordination is not null)
        {
            await coordination.StopAsync();
            coordination = null;
        }

        if (heartbeat is not null)
        {
            await heartbeat.RetireAsync();
            heartbeat = null;
        }

        if (cleanup is not null)
        {
            await cleanup.StopAsync();
            cleanup = null;
        }

        if (gameCleanup is not null)
        {
            await gameCleanup.StopAsync();
            gameCleanup = null;
        }

        if (automatch is not null)
        {
            await automatch.StopAsync();
            automatch = null;
        }

        if (presenceTicker is not null)
        {
            await presenceTicker.StopAsync();
            presenceTicker = null;
        }

        if (outcomeTicker is not null)
        {
            await outcomeTicker.StopAsync();
            outcomeTicker = null;
        }

        if (pairingTicker is not null)
        {
            await pairingTicker.StopAsync();
            pairingTicker = null;
        }

        if (assignmentTicker is not null)
        {
            await assignmentTicker.StopAsync();
            assignmentTicker = null;
        }

        if (presenceCleanup is not null)
        {
            await presenceCleanup.StopAsync();
            presenceCleanup = null;
        }
    }
}
