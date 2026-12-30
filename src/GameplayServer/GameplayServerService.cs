using System.Net;
using System.Net.Sockets;
using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.Identity;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Domain.Games;
using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Udp;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The standalone Gameplay server: it owns one UDP port, decodes the peer-to-peer
/// frames, keeps a session per peer and dispatches the messages to their
/// handlers. Handshake acceptance and keep-alive handling are ordinary command
/// handlers, so this class stays transport-only. The frame pipeline it
/// feeds lives in the dispatch half of this class.
/// </summary>
public sealed partial class GameplayServerService : IAsyncDisposable
{
    private readonly IServiceProvider serviceProvider;
    private readonly GameService gameService;
    private readonly CharacterService characterService;
    private readonly AccountService accountService;
    private readonly MatchService matchService;
    private readonly RoomRosterService roster;

    /// <summary>
    /// The records each peer has not answered yet, which are the ones its stream cannot
    /// move past.
    /// </summary>
    private readonly StreamRetransmitService retransmit;

    /// <summary>The timed exchange a peer's answer measures, and the cadence it paces.</summary>
    private readonly TimedExchangeService timedExchange;
    private readonly RetransmitPacingService pacing;
    private readonly RoomMemberAnnouncementService roomMembers;
    private readonly MatchRecords.MatchStartRunService matchStart;
    private readonly MatchRecords.MatchRoundStateService roundStates;
    private readonly BriefingStateService briefingStates;
    private readonly PeerControlByteService controlBytes;
    private readonly TeamArrayService teamArrays;
    private readonly PlayerSettingsBurstSchedulerService settingsBurstScheduler;
    private readonly MatchRecords.MatchScoreService score;
    private readonly Match.MatchSettingsService matchSettings;
    private readonly PlayerVitalsService vitals;
    private readonly PlayerPositionService positions;
    private readonly PlayerEquipmentService equipment;
    private readonly PlayerSpawnProtectionService spawnProtection;
    private readonly Bots.BotPopulationService bots;
    private readonly Bots.BotSimulationService botSimulation;
    private readonly Bots.BotActorPublishService botActors;
    private readonly Rules.RuleEngineService rules;
    private readonly Rooms.RosterAnswerService rosterAnswers;
    private readonly Rooms.RoomSideCacheService roomSides;
    private readonly Bots.BotWeaponUnlockService botWeaponUnlocks;
    private readonly HostIdentityService hostIdentity;
    private readonly PeerCommandRegistry registry;
    private readonly ILogger<GameplayServerService> logger;
    private readonly ServerOptions options;
    private readonly PeerSessionService sessions;
    private readonly CancellationTokenSource receiveLifetime = new();

    /// <summary>The ordered loop datagrams and room changes run on.</summary>
    private readonly GameplayLoopService loop;
    private readonly int port;
    private UdpClient? socket;

    /// <summary>
    /// Set once a stop has been asked for. Peers already in a match keep being
    /// served, and no further peer is taken on: a handshake answered by an
    /// instance that is on its way out would be a joiner waiting on a host that
    /// is going to leave.
    /// </summary>
    private bool draining;

    /// <summary>Creates the gameplay server of one port.</summary>
    /// <param name="serviceProvider">Container the handlers are resolved from.</param>
    /// <param name="options">Options of this instance.</param>
    /// <param name="logger">Logger of this host.</param>
    public GameplayServerService(
        IServiceProvider serviceProvider,
        IOptions<ServerOptions> options,
        ILogger<GameplayServerService> logger)
    {
        this.serviceProvider = serviceProvider;
        this.logger = logger;
        this.options = options.Value;
        port = this.options.GameplayServerPort;
        loop = new GameplayLoopService(
            HandleDatagramAsync,
            lane => sessions!.Get(lane)?.PoolSlot,
            logger,
            $"udp:{port}");

        // What the reaper drops is the peer's room state, so the drop runs on that
        // peer's own lane, between two of its datagrams (GameplayLoopService).
        sessions = new PeerSessionService(
            PeerSessionService.DefaultIdleTimeout,
            logger,
            $"udp:{port}",
            session => loop.Post(session.RemoteAddress, () => DropReapedPeer(session)));
        gameService = serviceProvider.GetRequiredService<GameService>();
        characterService = serviceProvider.GetRequiredService<CharacterService>();
        accountService = serviceProvider.GetRequiredService<AccountService>();
        matchService = serviceProvider.GetRequiredService<MatchService>();
        roster = serviceProvider.GetRequiredService<RoomRosterService>();
        retransmit = serviceProvider.GetRequiredService<StreamRetransmitService>();
        timedExchange = serviceProvider.GetRequiredService<TimedExchangeService>();
        pacing = serviceProvider.GetRequiredService<RetransmitPacingService>();
        roomMembers = serviceProvider.GetRequiredService<RoomMemberAnnouncementService>();
        matchStart = serviceProvider.GetRequiredService<MatchRecords.MatchStartRunService>();
        roundStates = serviceProvider.GetRequiredService<MatchRecords.MatchRoundStateService>();
        briefingStates = serviceProvider.GetRequiredService<BriefingStateService>();
        controlBytes = serviceProvider.GetRequiredService<PeerControlByteService>();
        teamArrays = serviceProvider.GetRequiredService<TeamArrayService>();
        settingsBurstScheduler = serviceProvider.GetRequiredService<PlayerSettingsBurstSchedulerService>();
        score = serviceProvider.GetRequiredService<MatchRecords.MatchScoreService>();
        matchSettings = serviceProvider.GetRequiredService<Match.MatchSettingsService>();
        vitals = serviceProvider.GetRequiredService<PlayerVitalsService>();
        positions = serviceProvider.GetRequiredService<PlayerPositionService>();
        equipment = serviceProvider.GetRequiredService<PlayerEquipmentService>();
        spawnProtection = serviceProvider.GetRequiredService<PlayerSpawnProtectionService>();
        bots = serviceProvider.GetRequiredService<Bots.BotPopulationService>();
        botSimulation = serviceProvider.GetRequiredService<Bots.BotSimulationService>();
        botActors = serviceProvider.GetRequiredService<Bots.BotActorPublishService>();
        rules = serviceProvider.GetRequiredService<Rules.RuleEngineService>();
        rosterAnswers = serviceProvider.GetRequiredService<Rooms.RosterAnswerService>();
        roomSides = serviceProvider.GetRequiredService<Rooms.RoomSideCacheService>();
        botWeaponUnlocks = serviceProvider.GetRequiredService<Bots.BotWeaponUnlockService>();
        hostIdentity = serviceProvider.GetRequiredService<HostIdentityService>();
        registry = serviceProvider.GetRequiredService<PeerCommandRegistry>();

        serviceProvider.GetRequiredService<Rooms.EventMatchEndingService>()
            .UseNoticeWriter(NotifyEventGameEnded);

        // Every tick ends by writing what it queued for each peer (Outbox).
        serviceProvider.GetRequiredService<GameTickService>().OnTickEnd(FlushOutboxes);
    }

    private string LogPrefix => $"udp:{port}";

    /// <summary>
    /// Publishes the host account, binds the port, registers the host endpoint
    /// and starts the match maintenance, then receives until it is stopped.
    /// </summary>
    /// <param name="cancellationToken">
    /// Token that stops the host. The call returns once the peers it was serving
    /// have left.
    /// </param>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        logger.LogDebug(
            "[{LogPrefix}] Preparing gameplay host account, character and connection endpoint",
            LogPrefix);

        // The account owns the character the host plays as, and the registered
        // endpoint references it, so it has to exist before anything is written.
        //
        // The order below is the room's own: the character, then its host settings
        // row, then — behind RegisterConnection and MatchService — the room itself.
        // The row is written in between because it is what the lobby answers a
        // browsing client's game details from, so a room published before its rows
        // is a room whose first browsers are told it briefs for no minutes and
        // plays rounds of no length.
        await EnsureHostCharacterAsync(cancellationToken);
        logger.LogDebug(
            "[{LogPrefix}] Host character {CharacterIdentifier} ({CharacterName}) is ready",
            LogPrefix,
            hostIdentity.PeerIdentifier,
            hostIdentity.CharacterName);
        await StartupUtils.RetryAsync("register the host endpoint", RegisterConnectionAsync, logger, cancellationToken);

        socket = new UdpClient(new IPEndPoint(IPAddress.Any, port));
        logger.LogDebug(
            "[{LogPrefix}] UDP socket bound to 0.0.0.0:{Port}",
            LogPrefix,
            port);
        sessions.Start();
        logger.LogDebug("[{LogPrefix}] Peer idle-session reaper started", LogPrefix);
        matchService.Start();

        // Everything a join and a beat read about the room is kept in memory and
        // read in the background, so no datagram waits on the database for it: the
        // room's sides, refreshed while it has players, and the bots' characters,
        // made before the first player arrives. The settings that hold weapons back from
        // the bots are read the same way.
        _ = roomSides.RunAsync(receiveLifetime.Token);
        _ = botWeaponUnlocks.RunAsync(receiveLifetime.Token);
        _ = bots.WarmCharactersAsync(receiveLifetime.Token);
        bots.Start();
        logger.LogDebug(
            "[{LogPrefix}] Bot population started; a pass reconciles the room's bots on an interval",
            LogPrefix);
        logger.LogDebug(
            "[{LogPrefix}] Match publisher started; match heartbeats are intentionally not logged",
            LogPrefix);
        logger.LogInformation("[{LogPrefix}] Listening on port {Port}", LogPrefix, port);

        // Receiving does not run on the token that asks for the stop. A stop ends
        // the matches that are playing when they end, not where they are, and a
        // datagram nobody reads is a match that has already broken. The loop is
        // held open until the peers have gone, and closed below instead.
        var gameplayLoop = loop.RunAsync();
        var receiveLoop = ReceiveLoopAsync(receiveLifetime.Token);
        await WaitForStopAsync(cancellationToken);

        draining = true;
        logger.LogDebug(
            "[{LogPrefix}] Stop requested; entering drain mode with {SessionCount} peer sessions",
            LogPrefix,
            sessions.Count);
        await ConnectionDrainUtils.WaitForConnectionsToLeaveAsync(LogPrefix, () => sessions.Count, logger);

        receiveLifetime.Cancel();
        await receiveLoop;
        loop.Complete();
        await gameplayLoop;
        logger.LogDebug("[{LogPrefix}] Receive loop stopped after peer drain", LogPrefix);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        logger.LogDebug("[{LogPrefix}] Disposing gameplay server services", LogPrefix);
        await bots.StopAsync();
        await matchService.StopAsync();
        sessions.Stop();
        socket?.Dispose();
        socket = null;
        receiveLifetime.Dispose();
        logger.LogDebug("[{LogPrefix}] Gameplay server services disposed", LogPrefix);
    }

    /// <summary>Completes once a stop has been asked for.</summary>
    /// <param name="cancellationToken">Token that stops the host.</param>
    private static async Task WaitForStopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // The stop that was waited for.
        }
    }

    private async Task RegisterConnectionAsync(CancellationToken cancellationToken)
    {
        hostIdentity.LogAdvertisedEndpoints(logger);

        // The address published here is the same one the host puts in its own
        // handshake, read from the same property, so a joining client is never
        // handed one endpoint and given another to answer on.
        logger.LogDebug(
            "[{LogPrefix}] Registering host endpoint {Address}:{Port} for character {PeerIdentifier}",
            LogPrefix,
            hostIdentity.AdvertisedAddress,
            port,
            hostIdentity.PeerIdentifier);
        await gameService.SaveConnectionInformationAsync(
            (int)hostIdentity.PeerIdentifier,
            new ConnectionInformation(
                hostIdentity.AdvertisedAddress,
                port,
                hostIdentity.AdvertisedAddress,
                port),
            cancellationToken);
        logger.LogDebug(
            "[{LogPrefix}] Host endpoint registered for character {PeerIdentifier}",
            LogPrefix,
            hostIdentity.PeerIdentifier);
    }

    private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && socket is not null)
        {
            UdpReceiveResult received;
            try
            {
                received = await socket.ReceiveAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException exception)
            {
                // A dial-back send to an unreachable endpoint surfaces as an
                // ICMP port-unreachable on the next receive.
                logger.LogDebug("[{LogPrefix}] Receive failed: {Message}", LogPrefix, exception.Message);
                continue;
            }

            try
            {
                await loop.PostDatagramAsync(received.Buffer, received.RemoteEndPoint, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}
