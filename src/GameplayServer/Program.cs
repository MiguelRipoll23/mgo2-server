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
using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Telemetry;
using Mgo2Server.Shared.Udp;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

var builder = Host.CreateApplicationBuilder(args);

builder.Logging.AddServerLogging(builder.Configuration);

builder.Services.AddServerServices(builder.Configuration);

// The same exporter every lobby registers, under this server's own service
// name: a gameplay host's logs are read beside the lobby that leased the match,
// and they are only in one place if they arrive through the same collector.
builder.Services.AddServerTelemetry(builder.Configuration, "mgo2-gameplay");

builder.Services.AddSingleton<GameTickService>();
builder.Services.AddSingleton<HostIdentityService>();
builder.Services.AddSingleton<AccountService>();
builder.Services.AddSingleton<MatchRotationService>();
builder.Services.AddSingleton<MatchService>();
builder.Services.AddSingleton<MatchSettingsService>();
builder.Services.AddSingleton<DedicatedSettingsService>();
builder.Services.AddSingleton<GameplayCoordinationClientService>();
builder.Services.AddSingleton<RewardNoticeClientService>();
builder.Services.AddSingleton<RoomRosterService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Votes.RoomVoteService>();
builder.Services.AddSingleton<RoomSideCacheService>();
builder.Services.AddSingleton<LateJoinerService>();
builder.Services.AddSingleton<LobbySlotService>();
builder.Services.AddSingleton<EventRoomService>();
builder.Services.AddSingleton<EventRoomReleaseService>();
builder.Services.AddSingleton<EventMatchEndingService>();

// A character's profile (its clan id, appearance, skills and experience) is read
// when its handshake arrives and kept, so the join and the loadout bursts read no
// rows. The handler that uses it is resolved per datagram: a missing registration
// does not fail at startup but on every profile.
builder.Services.AddSingleton<CharacterProfileCacheService>();
builder.Services.AddSingleton<PeerControlByteService>();
builder.Services.AddSingleton<LobbyLoadoutService>();
builder.Services.AddSingleton<ReportedLoadoutService>();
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
builder.Services.AddSingleton<MatchRatingService>();
builder.Services.AddSingleton<BriefingStateService>();
builder.Services.AddSingleton<PlayerVitalsService>();
builder.Services.AddSingleton<PlayerPositionService>();
builder.Services.AddSingleton<PlayerEquipmentService>();
builder.Services.AddSingleton<PlayerSpawnProtectionService>();
builder.Services.AddSingleton<SyncedTableSnapshotService>();
builder.Services.AddSingleton<SyncedValueService>();
builder.Services.AddSingleton<SpawnPointService>();
builder.Services.AddSingleton<TeamPlacementService>();
builder.Services.AddSingleton<TeamArrayService>();
// The bots are assembled from their parts: the identity service names them, the
// population service holds them, and the decision stack is what a bot's tick
// calls in order. Every one of them is a singleton, because a room and its bots
// are one room for the life of the process.
builder.Services.AddSingleton<BotIdentityService>();
builder.Services.AddSingleton<BotDifficultyService>();
builder.Services.AddSingleton<BotAdaptiveDifficultyService>();
builder.Services.AddSingleton<BotCharacterService>();
builder.Services.AddSingleton<BotRosterPublishService>();
builder.Services.AddSingleton<BotSeatAnnouncementService>();
builder.Services.AddSingleton<BotTeamAssignmentService>();
builder.Services.AddSingleton<BotRoleAssignmentService>();
builder.Services.AddSingleton<BotObjectiveService>();
builder.Services.AddSingleton<BotPerceptionService>();
builder.Services.AddSingleton<BotDecisionService>();
builder.Services.AddSingleton<BotWeaponCatalogService>();
builder.Services.AddSingleton<BotWeaponUnlockService>();
builder.Services.AddSingleton<BotWeaponSelectionService>();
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
builder.Services.AddSingleton<BotOutageService>();
builder.Services.AddSingleton<BotSimulationService>();
builder.Services.AddSingleton<BotTrapService>();
builder.Services.AddSingleton<BotActorPublishService>();
// The round's rule: the carried targets, Capture's clocks, Base's gauges and each
// rule's judge. It ticks on the actor writer's room beat and its records ride it.
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.RuleClockVerdictService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.RuleParticipantService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.ObjectiveTargetService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.BotObjectiveActionService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.CarriedItemService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.PlacedDeviceService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.BaseCaptureService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.BaseDestabilizerService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.RaceRuleService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.SneakingCaptureRuleService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.BombRuleService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rooms.UniqueCharacterHolderService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.SneakingRuleService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.FriendlyFireService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.DrebinPointService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.AssistService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.WakeService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Hud.HudNoticeService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Hud.StreakNoticeService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Hud.SnakeMusicService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.SneakingDiscoveryService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.UniqueCharacterEndingService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.SopLinkService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rooms.PlayerSkillLevelService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.SopHackService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.DogTagService>();
// The stage's usable objects, whose user the host decides.
builder.Services.AddSingleton<Mgo2Server.GameplayServer.StageObjects.TurretService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.StageObjects.HeldObjectService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.StageObjects.MortarService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.StageObjects.CatapultService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.StageObjects.StageObjectService>();
builder.Services.AddSingleton<Mgo2Server.GameplayServer.Rules.RuleEngineService>();
builder.Services.AddSingleton<PeerCommandRegistry>();
// The peer command handlers are registered beside the types their messages are
// bound to, so a handler cannot be mapped without being resolvable.
builder.Services.AddCommandHandlers();
builder.Services.AddSingleton<GameplayServerService>();

var app = builder.Build();

var options = app.Services.GetRequiredService<IOptions<ServerOptions>>().Value;
var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("GameplayServer");

// A faulty spawn file is refused here too, and not by the first round on its stage.
logger.LogInformation("Spawns: {StageCount} stages", MapSpawnUtils.Load());

// The room's rotation is named in this instance's configuration and nowhere
// else, so a name that is no rule or no map is a round the client cannot play,
// and a zero-length briefing or an empty rotation is a room nothing can start.
// Both are refused here, before a peer is answered, rather than by a round that
// never opens: a named fault, in a process that has served nothing yet.
MatchSettingsUtils.Validate(options);

// The settings below are the first thing read from the database, so the schema has
// to be in place by now.
await app.Services.GetRequiredService<SchemaReadinessService>().WaitUntilReadyAsync();

// The settings players changed from the web are applied before any service reads
// the room's settings, and only when they pass the same validation.
var dedicatedSettings = app.Services.GetRequiredService<DedicatedSettingsService>();
await dedicatedSettings.ApplyAsync(options, MatchSettingsUtils.Validate, CancellationToken.None);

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
    "Bots: {TeamPolicy} sides, {BotCount} configured (0 fills), {Difficulty} difficulty",
    BotOptionsUtils.Team(botSettings),
    botSettings.Count,
    BotDifficultyUtils.Of(botSettings));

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

await app.StartAsync(cancellation.Token);

// A change from the web ends this process: the HTTP API sends it down the stream
// this server opened once the notice is out, and the deployment starts it again
// on the new settings.
dedicatedSettings.OnRestart(cancellation.Cancel);

var coordinationClient = app.Services.GetRequiredService<GameplayCoordinationClientService>();

try
{
    // Everything that touches the room runs on one game thread (GameThreadService):
    // the room itself, the stream the HTTP API reaches this server by (this server
    // dials it), and the teardown. Every coroutine started there continues there,
    // so room state has a single writer and needs no lock.
    await new GameThreadService(app.Services.GetRequiredService<GameTickService>(), logger).RunAsync(async () =>
    {
        var coordination = coordinationClient.RunAsync(cancellation.Token);
        try
        {
            await GameplayServer.RunAsync(cancellation.Token);
        }
        finally
        {
            await cancellation.CancelAsync();
            await coordination.ContinueWith(_ => { }, TaskScheduler.Current);
            await GameplayServer.DisposeAsync();
        }
    });
}
catch (OperationCanceledException)
{
    // Normal shutdown.
}
finally
{
    await cancellation.CancelAsync();
    await app.StopAsync();
    app.Dispose();
}
