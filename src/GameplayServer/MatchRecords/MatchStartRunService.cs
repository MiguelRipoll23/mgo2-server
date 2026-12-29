using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// Opens a round for the room and ends it again.
/// </summary>
/// <remarks>
/// <para>
/// <b>A round opens on the report that follows the room's briefing, and on nothing
/// else.</b> The client sits on its briefing screen for the room's whole briefing
/// time — writing its own briefing rows, sending nothing — and then reports once
/// more, when it has left the screen for the weapon select it shows next and its
/// spawn; that report is what opens the round. Measured: a client's report at
/// t+304.686 is followed by its own briefing rows and ninety seconds of silence, its
/// report at t+395.811 is followed by the round 0.2 s later with the clock at 2 400
/// (`working-server-4-sessions.pcapng`), and that capture holds no ready record in
/// its briefing at all. An earlier reading that gated the round on the room's ready
/// set — <c>1f &lt;slot&gt; &lt;state&gt;</c> — was wrong on both halves: the record is
/// not a readiness a round waits on, and the briefing's time running out starts no
/// round either (<see cref="OnSyncedTableRequest"/>).
/// </para>
/// <para>
/// <b>A room's clients are briefed before they are started, and the briefing is
/// answered on its own set.</b> A client joins the room, reports that join, and is
/// briefed; what the host writes while it waits is the briefing's own
/// run, under the set that first report arrived on, and not a round. The round
/// opens on the room's ready records, or on the next synced-table request once the briefing's
/// time is out — the two reports per round the reference shows
/// (<c>docs/protocol/BRIEFING_FLOW.md</c> §1–§2). The earlier reading
/// that held a sole client's first report back was withdrawn for the wrong
/// reason: the report *is* answered, but with the briefing's run, and a report a
/// capture answers with a round is the second one.
/// </para>
/// <para>
/// <b>The client's own briefing timer is the room's, and the round follows it.</b> A
/// client in a briefing waits out its own timer and leaves the screen when it
/// expires, and its timing is the room's briefing time as the lobby's room details
/// state it (<c>docs/protocol/GAME_SETTINGS_WIRE.md</c>). The count the host writes
/// while the room waits is that same time (<see cref="BriefingCountdownService"/>):
/// held at the room's whole briefing time for a room of one, moved once the room has
/// a second player, and written for the screen to show — it opens nothing.
/// **The synced-table request is therefore not a readiness**: it asks for the room's states and says the client is on
/// the briefing screen, and every report before the briefing's time is out is that
/// screen still being waited on. A briefing no player has answered opens nothing: a
/// round is still something a report asks for, and a room nothing has answered has
/// no set to open one under (<see cref="BriefingGeneration"/>).
/// </para>
/// <para>
/// <b>What ends a round.</b> The round's own clock, which is the length its
/// operations record carries, and that length is the room's own: the round the
/// rotation names, timed by this instance's settings for it
/// (<see cref="MatchSettingsService"/>, and
/// <c>docs/protocol/GAME_SETTINGS_WIRE.md</c> §2 for the measurement). The
/// round's ticket limit is the other end: the death that spends a side's last
/// ticket closes the round through <see cref="End"/>
/// (<c>Commands.Peer.Gameplay.OperationsStreamHandler</c>,
/// <c>Commands.Peer.Gameplay.PlayerVitalsHandler</c> and
/// <c>Bots.BotActorPublishService</c>). A goal is not
/// visible on this channel — the objective is scored in the round's own state
/// block and the end-of-round report travels over the lobby's TCP channel — so
/// <see cref="End"/> is the seam a goal would use, and no round ends early for
/// one here.
/// </para>
/// <para>
/// <b>The room's settings are this instance's own.</b> A round carries a rule, a
/// map and a clock, and the dedicated host is the one that chose all three: they
/// are its configuration (<see cref="MatchSettingsService"/>), the same settings
/// its room row is written from, so a round is opened on the very rotation the
/// client was handed. There is nothing to read to open one, and a host whose room
/// is not published yet opens no round at all — the client goes on reporting,
/// which is the state a server with nothing to serve should leave it in.
/// </para>
/// </remarks>
/// <param name="roundState">The room's round, which this service opens and closes.</param>
/// <param name="briefingStates">
/// The room's briefing states — who has joined and who has readied — which a
/// round's end re-arms.
/// </param>
/// <param name="matchSettings">Resolver of the room's own rule, map and clock.</param>
/// <param name="score">
/// The host's own score for the round, cleared when a round opens.
/// </param>
/// <param name="persistence">Writer of the round's report to the room's own rows.</param>
/// <param name="results">
/// The round's result: the winner a clock's end is written with, and the state
/// write that publishes it once the round has closed.
/// </param>
/// <param name="scoreboard">
/// Publisher of the scoreboard, which writes the round-start reset a newly
/// opened round leaves queued.
/// </param>
/// <param name="roster">
/// The room's roster exchange, whose counter numbers the run's records: the
/// lobby-slot pair takes the two values after the join's own records and the
/// burst's, which is what keeps the pair consecutive and every record of that
/// identifier in one ascending sequence.
/// </param>
/// <param name="spawnPoints">The points players start on, dealt again when a round opens.</param>
/// <param name="botSimulation">
/// The bots' simulation, whose bodies are returned to their spawns when a round
/// opens.
/// </param>
/// <param name="race">
/// Race's rule, whose sides' spawns a run joined into a playing Race round writes as
/// the sides' team areas.
/// </param>
/// <param name="lateJoiners">Says whether a lone player is in the round or only waits for the next.</param>
/// <param name="ticks">The room's tick clock its waits are counted on.</param>
/// <param name="logger">Logger of this service.</param>
public sealed partial class MatchStartRunService(
    MatchRoundStateService roundState,
    Rooms.BriefingStateService briefingStates,
    MatchSettingsService matchSettings,
    Rooms.RoomRosterService roster,
    Rooms.TeamArrayService teamArrays,
    Rooms.LobbySlotService lobbySlots,
    Rooms.EventMatchEndingService eventEnding,
    MatchScoreService score,
    MatchPersistenceService persistence,
    MatchResultService results,
    ScoreboardPublishService scoreboard,
    BriefingCountdownService countdown,
    MatchRecordSequenceService sequences,
    Gameplay.PlayerVitalsService vitals,
    Gameplay.PlayerSpawnProtectionService spawnProtection,
    Rooms.SpawnPointService spawnPoints,
    Bots.BotSimulationService botSimulation,
    Rules.RaceRuleService race,
    Rooms.LateJoinerService lateJoiners,
    GameTickService ticks,
    ILogger<MatchStartRunService> logger)
{
    /// <summary>
    /// The most reports the briefing's count and its deadline wait for: a room of
    /// one is armed by its own report, and a room of two or more by the second —
    /// the report that gives a frozen room somebody else to wait for. Which of the
    /// two it is, is the room's population (<see cref="OnSyncedTableRequest"/>).
    /// </summary>
    private const int CountingSyncedTableRequestCount = 2;

    private int briefingNumber;
    private ushort? lastSyncedTableRequestIdentifier;
    private MatchRecordGenerationUtils? briefingGeneration;

    /// <summary>
    /// Briefing number whose count has been started, or <c>null</c> while the
    /// briefing current has not started one. A briefing starts its count once, at
    /// the report that gives it a second player, so the reports after that one cost
    /// nothing (<see cref="StartBriefingCount"/>).
    /// </summary>
    private int? countStartedBriefing;

    /// <summary>
    /// Identifier the room's briefing last heard a synced-table request on, or <c>null</c>
    /// while the briefing current has heard from nobody. It is the set the ready set
    /// is repeated under while the room waits
    /// (<see cref="BriefingReadyPublishService"/>), and the set a briefing that runs
    /// out opens its round under.
    /// </summary>
    public ushort? LastSyncedTableRequestIdentifier
    {
        get
        {
            return lastSyncedTableRequestIdentifier;
        }
    }

    /// <summary>
    /// The set the room's briefing is being written under: the one its first
    /// report named, or <c>null</c> while the briefing has heard from nobody.
    /// </summary>
    /// <remarks>
    /// <b>The briefing has its own generation and the round has the next one.</b>
    /// The reference writes the run the first report asks for under that report's
    /// own set, and only opens the round — under the set the next report arrives
    /// on — once the briefing's time is out
    /// (<c>docs/protocol/BRIEFING_FLOW.md</c> §1–§2). The run worker reads this to
    /// write the briefing's run (<see cref="MatchStartRunService.Runs"/>).
    /// </remarks>
    public MatchRecordGenerationUtils? BriefingGeneration
    {
        get
        {
            return briefingGeneration;
        }
    }

    /// <summary>
    /// The state the room states about itself, which a peer is told on the phase
    /// record: the briefing while the room waits, the solo start in a room that
    /// holds one player and no bots, and the ordinary start otherwise.
    /// </summary>
    /// <remarks>
    /// <b>The roster decides and not the round's number.</b> The state is what the
    /// room is, so it is read when it is written: a second player mid-round moves
    /// it off the solo start, and the clock that was held for the first player is
    /// given back (<see cref="MatchRoundStateService.NoteSolo"/>,
    /// <see cref="Rooms.RoomState"/>).
    /// </remarks>
    private Rooms.RoomState CurrentRoomState => roundState.State(lateJoiners.HoldsClock);

    /// <summary>
    /// The peers a run worker is already running for.
    /// </summary>
    private readonly HashSet<PeerSession> writing = [];

    /// <summary>
    /// Starts writing the round's opening run to a peer, once. A joining client
    /// re-sends its profile while it waits for the roster and every one of those
    /// answers reaches this service; only the first starts the worker, and the
    /// worker goes on to serve every round the room opens.
    /// </summary>
    /// <param name="context">Context of the message the join was answered through.</param>
    public void Start(PeerContext context)
    {
        if (!writing.Add(context.Session))
        {
            return;
        }

        BeginBriefingForEntry();

        logger.LogDebug(
            "UDP {LocalPort}: watching for rounds to open for {RemoteAddress}",
            context.LocalPort,
            context.Remote);
        _ = RunAsync(context);
    }

    /// <summary>
    /// Opens the room's round, under the identifier set a report arrived on.
    /// </summary>
    /// <param name="generation">The set the round plays under.</param>
    /// <param name="openedBy">
    /// What asked for the round, for the log: the report it arrived on. The set the
    /// round plays under is the caller's (<paramref name="generation"/>) and is not
    /// read from this.
    /// </param>
    /// <returns><c>true</c> when this call opened the round.</returns>
    private bool OpenRound(
        MatchRecordGenerationUtils generation,
        string openedBy)
    {
        // A round that is already playing is answered with the settings it opened
        // on — resolving them below is what a round about to open costs, and a
        // report the room has already answered does not pay it twice.
        var nextRound = roundState.RoundSettings ?? ReadRound();
        if (nextRound is null)
        {
            return false;
        }

        // The clock a round opens on is whole and counts from the round's start, 8 s behind
        // the open (`RoundSetUtils.StartDelayMilliseconds`): the captures write 2 400 at the
        // run and 2 368 four seconds after the room states that the round has started.
        // Measured: `briefing-then-solo-game` writes its zero at t+145.098, opens at
        // t+146.007, and writes the run's clock whole, `01 60 09` = 2 400 units, at
        // t+147.650, with nothing held over before it.
        // The roster's answer is noted before the round opens: a round of one player
        // and no bots opens in RoundStartSolo with its clock held, and a round of
        // anybody else opens counting.
        roundState.NoteSolo(roster.IsSolo);
        teamArrays.ReleaseTeams();
        var round = roundState.Open(
            generation,
            nextRound,
            RoundSetUtils.StartDelayMilliseconds(solo: false));
        if (round is null)
        {
            // A client reports until it is answered, so a second report for a
            // round already playing is the same round and not another one.
            return false;
        }

        // The round opens its own streams **at zero**. The run's three records take
        // the first values of the operations stream and the beat's clocks go on from
        // there — the recorded run carries 00 01 02 and its beat 03 — and the item-box
        // pair restarts with it, because the working host opens the group as one act
        // (<see cref="MatchRecordGenerationUtils.OpenedStreams"/>). It is a drop and
        // not the guarded restart: the peer's handle for the round is new, so it
        // expects zero whatever the briefing or the sibling round left the counter at
        // (`rounded-ended-by-reaching-tickets-limit` runs 0x1250 through 0x00…0x17 and
        // opens round 2 with 0x00). Left counting, the round's opening set is refused
        // with everything behind it (<see cref="MatchRecordSequenceService.Forget"/>).
        sequences.Forget(generation);

        // **A round begins with every player alive.** A hit this host landed in
        // the round that ended is held against the client's own reports until a
        // respawn clears it (PlayerVitalsService.NoteDamage), and the round
        // boundary is that respawn: left held, the beat writes the dead value
        // under the next round's actor identifier, which is a character that does
        // not come back.
        vitals.BeginRound();
        spawnProtection.BeginRound();
        spawnPoints.BeginRound();

        // A round inside a game goes on from the score the last one ended on, and a
        // game's first round starts from nothing (MatchScoreService.BeginRound).
        score.BeginRound();

        // **The bots come back to their spawns with the round.** Their bodies are
        // kept from the round that ended, so without this a bot starts the next one
        // where it was left and with the death the last round still owed it.
        botSimulation.BeginRound();

        logger.LogInformation(
            "Opening round {RoundNumber} for the room: {OpenedBy}, so the round plays under that set",
            round,
            openedBy);

        // The reports that belonged to the boundary just crossed are not the next
        // round's; a round opens once, and its own reports are collected from here.
        roundDeparted.Clear();

        _ = EndWhenTimeRunsOutAsync(
            round.Value,
            RoundClockUtils.TimeLimitMilliseconds(nextRound));
        return true;
    }

    /// <summary>
    /// The round the room's own rotation names for the round that is about to
    /// open: what this host is configured to run.
    /// </summary>
    /// <remarks>
    /// The round number counted is the next one and not the one playing, because
    /// the rotation is walked by the round that opens: a room whose first round is
    /// playing answers here with its second entry. Nothing is resolved while a
    /// round is already open — the report that would open one has been answered,
    /// and a second resolution would only be settings nobody is asking for.
    /// </remarks>
    /// <returns>The round to open, or <c>null</c> when the room has none published.</returns>
    private MatchRotationEntry? ReadRound()
    {
        var settings = matchSettings.FindPublished();
        if (settings is null)
        {
            logger.LogWarning(
                "This host's room is not published, so no round is opened for it; the client goes on "
                + "reporting until it is");
            return null;
        }

        var round = settings.Round(roundState.RoundNumber + 1);
        logger.LogDebug(
            "Match {GameIdentifier} ({GameName}) plays round {RoundNumber} on rule {Rule}, map {Map} for "
            + "{TimeLimitMinutes} minutes; the room's briefing lasts {BriefingTimeMinutes} minutes",
            settings.GameIdentifier,
            settings.Name,
            roundState.RoundNumber + 1,
            round.Rule,
            round.Map,
            round.TimeLimitMinutes,
            settings.BriefingTimeMinutes);
        return round;
    }

    /// <summary>
    /// Forgets a peer's entry, whether or not the run that answers it was ever written.
    /// </summary>
    /// <remarks>
    /// <b>The note outlives a run nobody wrote.</b> The worker drops its own peer's note in its
    /// `finally`, which only a peer whose run it reached ever gets to
    /// (<see cref="MatchStartRunService.Runs"/>): a peer reaped inside the entry's dwell leaves
    /// `entered` behind, and that set is keyed by the session object. A client that starts its
    /// handshake over is handed the same object back
    /// (<see cref="GameplayServerService.ReopenHandshake"/>), so its next echo is read as the
    /// duplicate of an entry this host still holds — <see cref="OnRoomEntry"/> returns
    /// <c>false</c> and the run the client waits for is never written.
    /// </remarks>
    /// <param name="session">Session whose peer has left.</param>
    public void ForgetPeer(PeerSession session)
    {
        entered.Remove(session);
        stageOpeningPublished.Remove(session);
        ForgetEntry(session);
    }

    /// <summary>
    /// Forgets the room's record streams, for a room no session reads any more
    /// (<see cref="MatchRecordSequenceService.Reset"/>).
    /// </summary>
    public void ForgetRecordStreams() => sequences.Reset();
}
