using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Domain.Games;
using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Keeps the room's bots: how many there are, which sides they hold and what they
/// are doing.
/// </summary>
/// <remarks>
/// <para>
/// <b>It reconciles rather than reacts.</b> Every pass it reads the room — the
/// humans on the roster, the sides their own rows hold, the round the room is on —
/// and brings the bots in line with the settings. A reconcile is what makes
/// a fill work without a hook in the join path: a human who takes a slot simply
/// moves the room's human count, and the next pass gives the bot's slot up. It also
/// means a bot that was removed by hand, or a room that emptied and filled again, is
/// corrected the same way.
/// </para>
/// <para>
/// <b>A bot is a roster member and a ready state, and nothing else on the wire.</b>
/// The recorded dedicated hosts add their bots the same way: the entry appears in
/// the roster run and is ready in the record that adds it, and never sends a report
/// (<c>docs/GAMEPLAY_SERVER.md</c>, the ready-set reading). This host writes the
/// same two things and no third: a bot is not sent state records of its own, because
/// no peer answers at its endpoint, and its slot is what the lobby-slot arrays name.
/// </para>
/// <para>
/// The bots' decisions are taken at the end of the pass. They are recorded and
/// logged and are not sent; the combat and navigation systems state, with reasons,
/// what they cannot yet do.
/// </para>
/// </remarks>
public sealed partial class BotPopulationService : PeriodicWorker
{
    private readonly RoomRosterService roster;
    private readonly BotIdentityService identities;
    private readonly BotCharacterService characters;
    private readonly BotTeamAssignmentService teamAssignment;
    private readonly BotRoleAssignmentService roleAssignment;
    private readonly BriefingStateService briefings;
    private readonly Gameplay.PlayerSpawnProtectionService spawnProtection;
    private readonly MatchRoundStateService roundState;
    private readonly MatchScoreService score;
    private readonly MatchService match;
    private readonly GameService gameService;
    private readonly BotPlayService play;
    private readonly BotSideService sides;
    private readonly RoomSideCacheService roomSides;
    private readonly MatchRotationService rotations;
    private readonly BotOptions botOptions;
    private readonly ServerOptions serverOptions;
    private readonly ILogger<BotPopulationService> logger;
    private readonly Dictionary<string, BotParticipant> bots = [];
    private readonly Dictionary<string, long> incomingPlayers = [];

    /// <summary>
    /// Serializes the passes: the worker's own and the one a synced-table request runs, so
    /// two passes cannot seat a bot each.
    /// </summary>
    private readonly SemaphoreSlim reconcileGate = new(1, 1);

    /// <summary>Creates the population service of one gameplay host.</summary>
    /// <param name="roster">The room's roster, which owns its members.</param>
    /// <param name="identities">The one place bot names are made.</param>
    /// <param name="characters">The character rows bots play as, created when absent.</param>
    /// <param name="teamAssignment">Resolves which side a bot holds.</param>
    /// <param name="roleAssignment">Distributes the archetypes.</param>
    /// <param name="briefings">The briefing state a bot is readied in.</param>
    /// <param name="spawnProtection">The spawn protection a bot that leaves takes with it.</param>
    /// <param name="roundState">The round the room is on.</param>
    /// <param name="score">The room's score, where a bot that takes a slot starts from nothing.</param>
    /// <param name="match">This host's own room.</param>
    /// <param name="gameService">The games domain's rows, which the bot seats are written to.</param>
    /// <param name="play">Takes the bots' ticks.</param>
    /// <param name="sides">The slots and sides the lobby-slot arrays read.</param>
    /// <param name="roomSides">The room's sides and the event match it hosts, kept in memory.</param>
    /// <param name="rotations">The rotation the room plays, whose entry names the round's rule.</param>
    /// <param name="botOptions">The deployment's bot settings.</param>
    /// <param name="serverOptions">This host's room settings.</param>
    /// <param name="logger">Logger of this service.</param>
    public BotPopulationService(
        RoomRosterService roster,
        BotIdentityService identities,
        BotCharacterService characters,
        BotTeamAssignmentService teamAssignment,
        BotRoleAssignmentService roleAssignment,
        BriefingStateService briefings,
        Gameplay.PlayerSpawnProtectionService spawnProtection,
        MatchRoundStateService roundState,
        MatchScoreService score,
        MatchService match,
        GameService gameService,
        BotPlayService play,
        BotSideService sides,
        RoomSideCacheService roomSides,
        MatchRotationService rotations,
        IOptions<BotOptions> botOptions,
        IOptions<ServerOptions> serverOptions,
        ILogger<BotPopulationService> logger)
        : base(
            TimeSpan.FromSeconds(Math.Max(1, botOptions.Value.PopulationIntervalSeconds)),
            logger,
            PeriodicWorker.NoBackoff)
    {
        this.roster = roster;
        this.identities = identities;
        this.characters = characters;
        this.teamAssignment = teamAssignment;
        this.roleAssignment = roleAssignment;
        this.briefings = briefings;
        this.spawnProtection = spawnProtection;
        this.roundState = roundState;
        this.score = score;
        this.match = match;
        this.gameService = gameService;
        this.play = play;
        this.sides = sides;
        this.roomSides = roomSides;
        this.rotations = rotations;
        this.botOptions = botOptions.Value;
        this.serverOptions = serverOptions.Value;
        this.logger = logger;
    }

    /// <summary>The room's bots, in no order.</summary>
    public IReadOnlyList<BotParticipant> Bots
    {
        get
        {
            return [.. bots.Values];
        }
    }

    /// <summary>
    /// The slots the bots hold, as the lobby-slot arrays name them.
    /// </summary>
    public IReadOnlyList<LobbyTeamSlot> TeamSlots
    {
        get
        {
            return
            [
                .. bots.Values.Select(bot => new LobbyTeamSlot(bot.SessionSlot, bot.Team)),
            ];
        }
    }

    /// <summary>One pass over the room, as the worker runs it.</summary>
    /// <param name="cancellationToken">Token that cancels the pass.</param>
    protected override async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        await ReconcileAsync(cancellationToken);
        await characters.SaveLevelsAsync(cancellationToken);
    }

    /// <summary>
    /// Runs a pass now and answers whether it changed the room's bots.
    /// </summary>
    /// <remarks>
    /// <b>A fill is seated on the synced-table request, so the roster the client was answered
    /// is the one without them.</b> The report's own pass calls this and writes the
    /// room's roster again when it answered true, which is what puts the bots in the
    /// briefing the client is reading (<see cref="Commands.Peer.Room.SyncedTableRequestHandler"/>).
    /// Seating them at the profile instead was tried and taken back out: the room
    /// looked full before the client's join was heard and the game refused it.
    /// </remarks>
    /// <param name="cancellationToken">Token that cancels the reads.</param>
    /// <returns><c>true</c> when the pass seated or removed a bot.</returns>
    public async Task<bool> ReconcileNowAsync(CancellationToken cancellationToken)
    {
        await reconcileGate.WaitAsync(cancellationToken);
        try
        {
            var before = Bots.Count;
            await ReconcileCoreAsync(cancellationToken);
            return Bots.Count != before;
        }
        finally
        {
            reconcileGate.Release();
        }
    }

    /// <summary>
    /// Brings the bots in line with the settings and the room.
    /// </summary>
    /// <param name="cancellationToken">Token that cancels the reads.</param>
    private async Task ReconcileAsync(CancellationToken cancellationToken) =>
        await ReconcileNowAsync(cancellationToken);

    /// <summary>
    /// The seats the room advertises, which is what a population is sized from.
    /// </summary>
    /// <remarks>
    /// The seats are the room's, not the channel's: a room the client browses as
    /// eight holds eight, and a population sized from the roster's twenty-three
    /// filled seats the briefing's own list treats as unplaced. A Free Battle room
    /// is published at <c>GameplayServerMaxPlayers</c>, so the row and the settings
    /// row state one size. The protocol's own limit is the fallback for the window
    /// before this instance has published a room.
    /// <para>
    /// <b>The number is the players' and the host's seat is outside it.</b>
    /// `.pcapngs/actions/actions.pcapng` states sixteen over TCP and holds sixteen
    /// players — `BOT-01` to `BOT-15` at slots 1 to 15 and the human at 16 — with
    /// the host's entry at slot 0 above them, so the seats a population fills are
    /// the row's number exactly, less the humans. An earlier reading subtracted a
    /// seat for the host as well and seated fourteen.
    /// </para>
    /// </remarks>
    private int Capacity
    {
        get
        {
            var advertised = match.RoomCapacity > 0
                ? match.RoomCapacity
                : Math.Min(
                    RoomRosterService.SessionSlotCount - 1,
                    serverOptions.GameplayServerMaxPlayers);
            return Math.Max(1, advertised);
        }
    }

    /// <summary>
    /// The bots the room may hold right now: the policy's count, less a seat for every
    /// player of the room and for each player still on its way in.
    /// </summary>
    /// <remarks>
    /// <b>A seat a player is about to take is not a bot's to hold.</b> The pass that
    /// answers a joining profile seats the fill before that player is filed, so the
    /// player is counted here as <paramref name="incomingPlayers"/> and the bots take
    /// the seats below it — the order the working host's run names them in, its bots
    /// at 1–7 and the player at 8. The host's seat is out of <see cref="Capacity"/> and
    /// the players' out of the count, and nothing else is held back: a room filled to
    /// its whole table is a room the client calls full.
    /// </remarks>
    /// <param name="policy">Which teams bots fill.</param>
    /// <param name="members">The room's members.</param>
    /// <param name="incomingPlayers">Players about to be filed, not yet on the roster.</param>
    /// <param name="lineup">The event match the room hosts, if any.</param>
    /// <returns>The bots the room may hold.</returns>
    private int TargetFor(
        BotTeamPolicy policy,
        IReadOnlyList<RosterMember> members,
        int incomingPlayers,
        EventRoomLineup? lineup)
    {
        var filedHumans = members.Count(member => !member.IsBot);
        if (IsPlayersOnly(lineup, filedHumans))
        {
            return 0;
        }

        var humans = filedHumans + incomingPlayers;

        // The host's seat is out of `Capacity` and every joiner's is out of `humans`,
        // so the fill is the room's advertised size less the host and less the players
        // in it: fourteen bots beside one player in a room advertised at sixteen, which
        // is the population the client admitted on 2026-11-11 13:52. A fill one bot
        // larger put sixteen joiners in a room of seventeen and the client called it
        // full and went quiet (13:43).
        var seats = Capacity;
        return Math.Max(
            0,
            BotPopulationUtils.TargetCount(policy, botOptions.Count, humans, seats));
    }

    private async Task ReconcileCoreAsync(CancellationToken cancellationToken)
    {
        var policy = BotOptionsUtils.Team(botOptions);
        if (policy == BotTeamPolicy.None)
        {
            RemoveAll("BOT_TEAM is NONE");
            StoreSeats(match.MatchIdentifier);
            return;
        }

        var matchIdentifier = match.MatchIdentifier;
        if (matchIdentifier == 0)
        {
            return;
        }

        var members = roster.Snapshot();
        var humans = members.Where(member => !member.IsBot).ToList();
        var incoming = IncomingPlayerCount(members);
        var waitingForPlayer = humans.Count == 0 && incoming == 0;

        // An empty fill room with no bot seated and none stored has nothing for
        // this pass to read or write, so the pass ends before the database.
        if (waitingForPlayer && AreSeatsSettledEmpty(matchIdentifier))
        {
            return;
        }

        var teams = (await roomSides.ReadAsync(cancellationToken)).Teams;
        var humanSides = humans
            .Select(human => teams.TryGetValue(human.CharacterId, out var side) ? side : (short?)null)
            .Where(RoomSideUtils.IsSide)
            .Select(side => side!.Value)
            .ToList();

        // An empty room is nobody's to fill, and it stops being empty at the profile:
        // the fill seats its bots as soon as a player is on the roster, before that
        // player has reported itself in the briefing, so the roster the player is
        // answered names them (<see cref="MakeRoomForPlayerAsync"/>). Waiting for the
        // report instead wrote the bots as a run of their own seconds later, and the
        // game-with-bots capture names them in the join answer — `BOT-01`…`BOT-07` at
        // ordinals 1–7, the player at 8, the close at 9 and the count at 10 — with
        // nothing added after it.
        //
        // A player the fill has just made room for is not on the roster until its
        // profile is filed, so it is counted as on its way in until then: a pass that
        // ran in that gap read an empty room, trimmed every bot the answer was about
        // to name and seated them again seconds later, after the client had been told
        // a room of one (live Survival join, 2026-12-03 16:12:56).
        var lineup = (await roomSides.ReadAsync(cancellationToken)).Lineup;
        var target = waitingForPlayer ? 0 : TargetFor(policy, members, incoming, lineup);

        var roundNumber = roundState.RoundNumber;
        var entry = MatchRoundPlanUtils.At(rotations.Plan, rotations.PlanRoundOf(Math.Max(0, roundNumber) + 1)).Entry;

        // The population changes between rounds and never inside one. The
        // working-server capture writes every bot's actor block from the round's run
        // to its close, and no seat changes hands while it plays: a bot taken off the
        // roster mid-round is an actor that goes off the client's screen, because its
        // block is only written while the population holds it. A pass that trimmed
        // inside a round did exactly that — the bots appeared, walked, and then went
        // as the next pass applied a target a joining player or a reaped session had
        // moved. So the seats are settled while the room waits, and the round keeps
        // the ones it opened with.
        if (!roundState.IsOpen)
        {
            Trim(target, humans.Count, waitingForPlayer);
            await SpawnAsync(target, policy, humanSides, lineup, cancellationToken);
        }

        ResolveSides(policy, humanSides, lineup);
        StoreSeats(matchIdentifier);

        // A briefing begins with nobody ready, and a bot never sends the report that
        // would ready it, so its readiness is restated on every pass: the ready set
        // is what the round opens on, and a bot that were left out of it would hold
        // every round shut.
        RestateReady();

        // A briefing is not a round, and a bot does nothing in one but be ready.
        // The recorded hosts' bots are a roster entry and a ready state while the
        // room waits; a bot that chose an objective, picked a target and routed a
        // path through the briefing was writing a round's decisions into a room
        // that had not opened, which is what the local run's log shows for the
        // whole of its briefing.
        if (!roundState.IsOpen)
        {
            return;
        }

        await play.PlayAsync(
            Bots,
            matchIdentifier,
            roundNumber,
            entry.Rule,
            entry.Map,
            cancellationToken);
    }

    /// <summary>Restates every bot's readiness for the briefing that is open.</summary>
    /// <remarks>
    /// <b>A bot is a ready state and not a report.</b> The recorded hosts' bots are
    /// ready in the record that adds them and never send the map-loaded report a
    /// client sends, which is what this writes. The report was tried here once and
    /// taken back out: with the bots in the room's publication the client stopped
    /// readying at all in the run of 03:17, where at 03:06 — bots a ready state
    /// only — it readied twenty-two seconds after joining.
    /// </remarks>
    private void RestateReady()
    {
        foreach (var bot in Bots)
        {
            // Filed by the character the bot plays as, which its roster entry names.
            if (roster.Find(bot.RosterKey) is not { } member)
            {
                continue;
            }

            briefings.NoteBriefingReady(
                member.CharacterId,
                bot.SessionSlot,
                BriefingReadyBodiesUtils.ReadyState);
        }
    }
}
