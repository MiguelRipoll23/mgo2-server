using Mgo2Server.GameplayServer;
using Mgo2Server.GameplayServer.Bots;
using Mgo2Server.GameplayServer.Commands;
using Mgo2Server.GameplayServer.Commands.Grpc;
using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.Identity;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Infrastructure.DependencyInjection;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Telemetry;
using Mgo2Server.Shared.Udp;
using Mgo2Server.Shared.Utils;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.AddServerLogging(builder.Configuration);

// The control listener has a TCP port of its own, named from the gameplay port.
// It cannot reuse that number: the room that plays on the gate's port 5731 shares
// it with the gate's TCP service, which forwards every call to the gate pod. The
// game lobby and the HTTP API dial the port the host registers, and the console
// never opens this one. HTTP/2 without TLS is enough: this is a server-to-server
// call on the private network, and adding a certificate would replace one
// endpoint with two.
var controlPort = GameplayControlPortUtils.For(
    int.TryParse(builder.Configuration["GAMEPLAY_SERVER_PORT"], out var configuredPort)
        ? configuredPort
        : PortConstants.GameplayServerPort);
builder.WebHost.ConfigureKestrel(kestrel =>
    kestrel.ListenAnyIP(controlPort, listen => listen.Protocols = HttpProtocols.Http2));
builder.Services.AddGrpc();

builder.Services.AddServerServices(builder.Configuration);

// The same exporter every lobby registers, under this server's own service
// name: a gameplay host's logs are read beside the lobby that leased the match,
// and they are only in one place if they arrive through the same collector.
builder.Services.AddServerTelemetry(builder.Configuration, "mgo2-gameplay");

builder.Services.AddSingleton<HostIdentityService>();
builder.Services.AddSingleton<AccountService>();
builder.Services.AddSingleton<MatchService>();
builder.Services.AddSingleton<MatchSettingsService>();
builder.Services.AddSingleton<DedicatedSettingsService>();
builder.Services.AddSingleton<RoomRosterService>();
builder.Services.AddSingleton<LobbySlotService>();
builder.Services.AddSingleton<EventRoomService>();

// The roster entry's clan id is read through the characters domain's service, and
// the handler that does it is resolved per datagram: a missing registration does
// not fail at startup but on every profile, so the join is never answered and the
// client reports that it could not reach the host (0x0b02) rather than a slow room.
builder.Services.AddSingleton<RosterClanLookupService>();
builder.Services.AddSingleton<PeerControlByteService>();
builder.Services.AddSingleton<LobbyLoadoutService>();
builder.Services.AddSingleton<PlayerSettingsBurstService>();
builder.Services.AddSingleton<PlayerSettingsBurstSchedulerService>();
builder.Services.AddSingleton<MatchRecordSequenceService>();
builder.Services.AddSingleton<TimedExchangeService>();
builder.Services.AddSingleton<RetransmitPacingService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.StreamRetransmitService>();
builder.Services.AddSingleton<MatchRecordService>();
builder.Services.AddSingleton<BriefingCountdownService>();
builder.Services.AddSingleton<BriefingReadyPublishService>();
builder.Services.AddSingleton<BriefingRoomPublishService>();
builder.Services.AddSingleton<BriefingOpeningPublishService>();
builder.Services.AddSingleton<MatchRoundStateService>();
builder.Services.AddSingleton<MatchStartRunService>();
builder.Services.AddSingleton<MatchScoreService>();
builder.Services.AddSingleton<MatchPersistenceService>();
builder.Services.AddSingleton<ScoreboardPublishService>();
builder.Services.AddSingleton<MatchResultService>();
builder.Services.AddSingleton<BriefingStateService>();
builder.Services.AddSingleton<PlayerVitalsService>();
builder.Services.AddSingleton<PlayerPositionService>();
builder.Services.AddSingleton<WeaponSelectionService>();
builder.Services.AddSingleton<SyncedTableSnapshotService>();
builder.Services.AddSingleton<TeamArrayService>();
// The bots are assembled from their parts: the identity service names them, the
// population service holds them, and the decision stack is what a bot's tick
// calls in order. Every one of them is a singleton, because a room and its bots
// are one room for the life of the process.
builder.Services.AddSingleton<BotIdentityService>();
builder.Services.AddSingleton<BotCharacterService>();
builder.Services.AddSingleton<BotRosterPublishService>();
builder.Services.AddSingleton<BotSeatAnnouncementService>();
builder.Services.AddSingleton<BotTeamAssignmentService>();
builder.Services.AddSingleton<BotRoleAssignmentService>();
builder.Services.AddSingleton<BotObjectiveService>();
builder.Services.AddSingleton<BotPerceptionService>();
builder.Services.AddSingleton<BotDecisionService>();
builder.Services.AddSingleton<BotWeaponCatalogService>();
builder.Services.AddSingleton<BotTargetSelectorService>();
builder.Services.AddSingleton<BotCombatService>();
builder.Services.AddSingleton<BotNavigationCatalogService>();
builder.Services.AddSingleton<BotPathfindingService>();
builder.Services.AddSingleton<BotGridNavigationService>();
builder.Services.AddSingleton<IBotNavigationProvider>(
    provider => provider.GetRequiredService<BotGridNavigationService>());
builder.Services.AddSingleton<BotNavigationAgent>();
builder.Services.AddSingleton<BotMovementDestinationService>();
builder.Services.AddSingleton<BotTeamCoordinationService>();
builder.Services.AddSingleton<BotSideService>();
builder.Services.AddSingleton<BotPlayService>();
builder.Services.AddSingleton<BotController>();
builder.Services.AddSingleton<BotPopulationService>();
// The simulation moves, aims and fires the bots: it is what gives an actor block
// a pose that changes between beats, and what a client's hit against a bot is
// applied to.
builder.Services.AddSingleton<BotLocomotionService>();
builder.Services.AddSingleton<BotPauseService>();
builder.Services.AddSingleton<BotSimulationService>();
builder.Services.AddSingleton<BotActorPublishService>();
// The round's rule: the carried targets, Capture's clocks, Base's gauges and each
// rule's judge. It ticks on the actor writer's room beat and its records ride it.
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.RuleClockVerdictService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.RuleParticipantService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.ObjectiveTargetService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.BaseCaptureService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.BaseDestabilizerService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.RaceRuleService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.SneakingCaptureRuleService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.BombRuleService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.SneakingRuleService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.RuleEngineService>();
builder.Services.AddSingleton<GameplayControlGrpcService>();
builder.Services.AddSingleton<PeerCommandRegistry>();
// The peer command handlers are registered beside the types their messages are
// bound to, so a handler cannot be mapped without being resolvable.
builder.Services.AddCommandHandlers();
builder.Services.AddSingleton<GameplayServerService>();

var app = builder.Build();

var options = app.Services.GetRequiredService<IOptions<ServerOptions>>().Value;
var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("GameplayServer");

// The room's rotation is named in this instance's configuration and nowhere
// else, so a name that is no rule or no map is a round the client cannot play,
// and a zero-length briefing or an empty rotation is a room nothing can start.
// Both are refused here, before a peer is answered, rather than by a round that
// never opens: a named fault, in a process that has served nothing yet.
MatchSettingsUtils.Validate(options);

// The settings players changed from the web are applied before any service reads
// the room's settings, and only when they pass the same validation.
var dedicatedSettings = app.Services.GetRequiredService<DedicatedSettingsService>();
await dedicatedSettings.ApplyAsync(options, controlPort, MatchSettingsUtils.Validate, CancellationToken.None);

// The bots are configured the way the room is: a value that names no policy stops
// the process before a peer is answered, rather than a room that silently holds
// the population a default happened to name.
var botSettings = app.Services.GetRequiredService<IOptions<BotOptions>>().Value;
var botFaults = BotOptionsUtils.Validate(botSettings);
if (botFaults.Count > 0)
{
    throw new InvalidOperationException(
        "The bot settings are not readable:" + Environment.NewLine
        + string.Join(Environment.NewLine, botFaults));
}

logger.LogInformation(
    "Bots: {TeamPolicy} sides, {PopulationMode} population, {BotCount} configured",
    BotOptionsUtils.Team(botSettings),
    BotOptionsUtils.PopulationMode(botSettings),
    botSettings.Count);

var rotation = MatchSettingsUtils.Rotation(options);
logger.LogInformation(
    "The room plays {RoundCount} round(s) for {BriefingMinutes}-minute briefings: {Rotation}",
    rotation.Count,
    options.GameplayServerBriefingMinutes,
    string.Join(
        ", ",
        rotation.Select(
            round => $"{MatchRuleUtils.Name(round.Rule)} on {MatchMapUtils.Name(round.Map)} for "
                + $"{round.TimeLimitMinutes} min"
                + (round.Tickets is { } limit ? $" to {limit} kills" : string.Empty))));

var registry = app.Services.GetRequiredService<PeerCommandRegistry>();
PeerCommandHandlerRegistration.RegisterCommandHandlers(registry);
app.MapGrpcService<GameplayControlGrpcService>();

var GameplayServer = app.Services.GetRequiredService<GameplayServerService>();

logger.LogInformation(
    "Starting Gameplay server on port {Port} (lobby {LobbyName})",
    options.GameplayServerPort,
    options.GameplayLobbyName);

using var cancellation = new CancellationTokenSource();

// Ends the host when a person interrupts it or a deployment asks it to terminate.
// The gameplay server finds the second one on every rollout, and without it the
// process is gone the moment the signal lands, taking the match with it.
using var stopSignals = ShutdownSignalUtils.OnStopRequested(cancellation.Cancel, logger);

// The control listener starts before the room so a lobby that finds the room in
// the database can reach it immediately; the room identifier check still refuses
// a command until the room itself exists.
await app.StartAsync(cancellation.Token);

// A change from the web ends this process: the HTTP API calls the control
// channel once the notice is out, and the deployment starts it again on the new
// settings.
dedicatedSettings.OnRestart(cancellation.Cancel);

try
{
    await GameplayServer.RunAsync(cancellation.Token);
}
catch (OperationCanceledException)
{
    // Normal shutdown.
}
finally
{
    await GameplayServer.DisposeAsync();
    await app.StopAsync();
    await app.DisposeAsync();
}
