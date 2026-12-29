using Mgo2Server.GameplayServer.Hud;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The host's rule object for every rule but Team Deathmatch's tickets: it keeps
/// the round's objectives, writes what they owe the room, and ends the round the
/// way the rule's own judge does.
/// </summary>
/// <remarks>
/// <para>
/// <b>It runs on the room's beat.</b> The actor writer builds one beat for the room
/// and writes it to every peer (<c>BotActorPublishService.Beats.cs</c>); the rules
/// advance once per beat and their records ride it, so every peer reads the same
/// objective change in the same frame.
/// </para>
/// <para>
/// <b>What a rule owes, by rule.</b> Capture opens with both capture clocks at thirty — <c>02 2a 04 1e 1e 1e 1e</c>, the
/// reference's own Capture round — and a side's clock loses a second for every
/// second it has a target standing in its goal. Rescue, Team Sneaking and Bomb carry
/// their targets to a goal or a site. Base steps its five gauges. Every rule that
/// places a target settles its carrier (<see cref="ObjectiveTargetService"/>).
/// </para>
/// <para>
/// <b>A late peer gets the standing state again.</b> A beat is written to the peers
/// that are there; the holders, the clocks and the gauges are restated every two
/// seconds so a peer that entered the round after a change still draws it.
/// </para>
/// </remarks>
public sealed partial class RuleEngineService(
    MatchRoundStateService roundState,
    MatchSettingsService matchSettings,
    MatchStartRunService matchStart,
    MatchScoreService score,
    RuleParticipantService participants,
    ObjectiveTargetService targets,
    CarriedItemService carriedItems,
    PlacedDeviceService devices,
    BaseCaptureService bases,
    BaseDestabilizerService destabilizers,
    RaceRuleService race,
    SneakingCaptureRuleService sneakingCapture,
    BombRuleService bomb,
    SneakingRuleService sneaking,
    RuleClockVerdictService clockVerdicts,
    FriendlyFireService friendlyFire,
    DrebinPointService drebinPoints,
    HudNoticeService hudNotices,
    StreakNoticeService streaks,
    AssistService assists,
    WakeService wakes,
    SneakingDiscoveryService discoveries,
    UniqueCharacterEndingService endings,
    SnakeMusicService snakeMusic,
    SopLinkService sopLinks,
    SopHackService sopHacks,
    BotObjectiveActionService botActions,
    Bots.BotOutageService botOutages,
    DogTagService dogTags,
    StageObjects.StageObjectService stageObjects,
    MatchRecordSequenceService sequences,
    ILogger<RuleEngineService> logger)
{
    /// <summary>Milliseconds between two restatements of the standing objectives.</summary>
    private const int RestateMilliseconds = 2_000;

    /// <summary>Milliseconds a round plays before a side's fall can end it: everyone has spawned by then.</summary>
    private const int EliminationGraceMilliseconds = 15_000;

    private readonly SemaphoreSlim tickGate = new(1, 1);
    private readonly int[] captureClocks = new int[2];
    private int round;
    private int rule = -1;
    private bool sidesSwapped;
    private RuleStagePoints? points;
    private long openedAt;
    private long nextSecondAt;
    private long nextRestateAt;
    private int baseCount;
    private readonly List<RuleRecord> pendingModeRecords = [];
    private bool bombDefusePending;
    private int endedRound;
    private DateTimeOffset? roundOpenedAt;
    private IReadOnlyDictionary<byte, short?> sides = new Dictionary<byte, short?>();
    private RuleExtraTime extraTime;
    private byte? lastBombCarrier;
    private long nextCarrierLogAt;

    /// <summary>
    /// Advances the round's rule one beat and returns the records it owes the room.
    /// </summary>
    /// <param name="generation">The round's identifier set.</param>
    /// <param name="map">The round's map.</param>
    /// <param name="roundRule">The round's rule.</param>
    /// <param name="now">The beat's time, in milliseconds of <see cref="Environment.TickCount64"/>.</param>
    /// <param name="playing">Whether the round is playing rather than showing its result.</param>
    /// <returns>The records, and whether a score moved and owes the scoreboard.</returns>
    public async Task<(IReadOnlyList<UdpMessage> Records, bool ScoreChanged)> TickAsync(
        MatchRecordGenerationUtils generation,
        int map,
        int roundRule,
        long now,
        bool playing)
    {
        if (!playing || !roundState.IsOpen)
        {
            return ([], false);
        }

        await tickGate.WaitAsync();
        try
        {
            var owed = new List<RuleRecord>();
            if (roundState.RoundNumber != round || roundState.OpenedAt != roundOpenedAt || roundRule != rule)
            {
                pendingModeRecords.Clear();
                owed.AddRange(Begin(roundRule, map, now));
            }

            owed.AddRange(pendingModeRecords);
            pendingModeRecords.Clear();

            var players = await participants.SnapshotAsync(map, now);
            sides = players
                .GroupBy(player => player.Slot)
                .ToDictionary(group => group.Key, group => group.First().Team);
            sopLinks.Advance(players, now);
            var hasWakes = CreditWakes(players, now);
            assists.Advance(players, now);
            AdvanceBots(players, now);
            targets.Advance(players, GoalOf, now);
            LogCaptureCarriers(players, now);
            owed.AddRange(DropCarriedItems(players));
            var (targetRecords, events) = targets.Drain();
            owed.AddRange(targetRecords);
            var scoreChanged = Note(events, players, now, owed) || hasWakes;

            endings.Note(rule, players);
            owed.AddRange(endings.Drain());
            owed.AddRange(AdvanceDiscoveries(players, now));
            owed.AddRange(AdvanceSnakeMusic());
            owed.AddRange(AdvanceClocks(now));
            owed.AddRange(AdvanceModes(players, now, ref scoreChanged));
            var seated = players.Select(player => player.Slot).ToHashSet();
            owed.AddRange(friendlyFire.Drain(seated));
            owed.AddRange(drebinPoints.Drain(players.Where(player => !player.IsBot).Select(player => player.Slot).ToHashSet()));
            standings = score.Scores();
            owed.AddRange(streaks.Drain(players.Where(player => player.IsBot).Select(player => player.Slot).ToHashSet())
                .Select(body => new RuleRecord(RuleRecordStream.HudAnnouncement, 0, body)));
            owed.AddRange(hudNotices.Drain(seated, now).Select(body => new RuleRecord(RuleRecordStream.HudAnnouncement, 0, body)));

            if (now >= nextRestateAt)
            {
                nextRestateAt = now + RestateMilliseconds;
                owed.AddRange(Restate());
            }

            owed.AddRange(Judge(players, now));
            return ([.. Stamp(generation, owed), .. AdvanceStageObjects(players, now)], scoreChanged);
        }
        finally
        {
            tickGate.Release();
        }
    }

    /// <summary>A peer wrote on a carried target's object: a take request or a release.</summary>
    /// <param name="index">The target.</param>
    /// <param name="slot">The writer's slot.</param>
    /// <param name="body">The record's body.</param>
    /// <param name="position">Where the writer stands, in stage units.</param>
    /// <returns><c>true</c> when the record was a request or a release this host answered.</returns>
    public bool NoteTargetRecord(int index, byte slot, ReadOnlySpan<byte> body, RuleStagePoint? position)
    {
        if (!roundState.IsOpen || RuleObjectiveUtils.TargetCount(rule) <= index || index < 0)
        {
            return false;
        }

        if (RuleRecordBodiesUtils.IsTakeRequest(body))
        {
            // The request names the asker's own slot; a body naming another is not
            // this peer's to make.
            if (body[1] != slot)
            {
                return false;
            }

            if (!targets.RequestTake(index, slot))
            {
                logger.LogDebug("Slot {Slot} asked for target {Index}, which someone already holds", slot, index);
            }

            return true;
        }

        if (RuleRecordBodiesUtils.IsRelease(body))
        {
            targets.Release(index, slot, position, GameClockUtils.NowMilliseconds);
            return true;
        }

        // A carrier's client lets go of the target itself, with where it fell: the
        // host answers with its own lying record, so the peer's is not relayed.
        if (RuleRecordBodiesUtils.TryReadDrop(body, out var writer, out var lying, out var yaw))
        {
            if (writer == slot)
            {
                targets.DropAt(index, slot, lying, yaw, GameClockUtils.NowMilliseconds);
            }

            return true;
        }

        return false;
    }

    /// <summary>Forgets the room's round, because the room has emptied.</summary>
    public void Reset()
    {
        round = 0;
        rule = -1;
        endedRound = 0;
        roundOpenedAt = null;
        participants.Reset();
        clockVerdicts.Reset();
        friendlyFire.Reset();
        drebinPoints.Reset();
        hudNotices.Reset();
        streaks.Reset();
        assists.Reset();
        wakes.Reset();
        discoveries.Reset();
        endings.Begin(0);
        snakeMusic.Reset();
        sopLinks.Reset();
        sopHacks.Reset();
        BeginDogTags();
        stageObjects.Reset();
    }

    /// <summary>
    /// The slot an objective notice names: the one asked for while that player is
    /// still in the round, otherwise the lowest seated player, people before bots.
    /// </summary>
    /// <remarks>
    /// A reader drops a <c>04 &lt;kind&gt; &lt;slot&gt;</c> whose slot has no player
    /// entry (<c>P2P_HandleOpcode04Record</c>, ELF <c>0x753938</c>), so a notice that
    /// names nobody — Race's extra time, which the client's own host sends with slot
    /// 0 — still has to carry a seated slot.
    /// </remarks>
    /// <param name="players">The round's players.</param>
    /// <param name="preferred">The player the notice is about, when it has one.</param>
    /// <returns>The slot, or <c>null</c> when the round has nobody.</returns>
    private static byte? NoticeSlot(IReadOnlyList<RuleParticipant> players, byte? preferred = null) =>
        preferred is { } wanted && players.Any(player => player.Slot == wanted)
            ? wanted
            : players.OrderBy(player => player.IsBot).ThenBy(player => player.Slot).Select(player => (byte?)player.Slot).FirstOrDefault();

    /// <summary>An objective notice: <c>04 &lt;kind&gt; &lt;slot&gt;</c> on the operations stream.</summary>
    /// <param name="kind">The notice's kind.</param>
    /// <param name="slot">The seated slot it names.</param>
    /// <returns>The record.</returns>
    private static RuleRecord Notice(byte kind, byte slot) =>
        new(RuleRecordStream.Operations, 0, RuleRecordBodiesUtils.ObjectiveFeed(kind, slot));

    /// <summary>
    /// The goal in reach of a carrier, by rule. Bomb's areas are none: the bomb is
    /// planted by setting it down as a device, which a player's client asks for
    /// (<see cref="NotePlacedDeviceAsync"/>) and this host does for a bot
    /// (<see cref="AdvanceBots"/>).
    /// </summary>
    /// <param name="carrier">The carrier, with a side and a position.</param>
    /// <returns>The goal, or <c>null</c> when none is in reach.</returns>
    private RuleStagePoint? GoalOf(RuleParticipant carrier) =>
        carrier is { Team: { } team, Position: { } at } && rule != MatchRuleUtils.Bomb
            ? GoalsOf(team).Cast<RuleStagePoint?>().FirstOrDefault(goal => RuleObjectiveUtils.IsAt(at, goal!.Value))
            : null;

    /// <summary>
    /// Logs, every two seconds, what the rules hold for each Capture carrier: its side,
    /// whether it stands, where it is, its goal and how far it is from it. A client
    /// shows its own countdown in its goal; this says why the host's clock does or
    /// does not run.
    /// </summary>
    /// <param name="players">The round's players.</param>
    /// <param name="now">The beat's time.</param>
    private void LogCaptureCarriers(IReadOnlyList<RuleParticipant> players, long now)
    {
        if (rule != MatchRuleUtils.Capture || points is not { } stage || now < nextCarrierLogAt
            || !logger.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        nextCarrierLogAt = now + 2_000;
        foreach (var target in targets.Snapshot().Where(target => target.Carrier is not null))
        {
            var carrier = players.FirstOrDefault(player => player.Slot == target.Carrier);
            var goal = carrier?.Team is { } team ? RuleObjectiveUtils.CaptureGoalOf(stage, team, sidesSwapped) : (RuleStagePoint?)null;
            var distance = carrier?.Position is { } at && goal is { } own
                ? Math.Sqrt(Math.Pow(at.X - own.X, 2) + Math.Pow(at.Z - own.Z, 2))
                : double.NaN;
            logger.LogDebug(
                "Capture carrier of target {Index}: slot {Slot}, side {Team}, alive {Alive}, at {Position}; "
                + "goal {Goal} ({GoalPoint}) {Distance:F0} away (reach {Reach}); holder byte 0x{Holder:x2}, in goal {InGoal}",
                target.Index,
                target.Carrier,
                carrier?.Team?.ToString() ?? "none",
                carrier?.Alive.ToString() ?? "not in the round",
                carrier?.Position?.ToString() ?? "unknown",
                goal is null ? "none" : goal == stage.CaptureGoalA ? "A" : "B",
                goal,
                distance,
                RuleObjectiveUtils.GoalRadius,
                target.StateHolder,
                target.InGoal);
        }
    }

    /// <summary>The goals a side sets a carried target down in, by rule.</summary>
    /// <param name="team">The carrier's side.</param>
    /// <returns>The goals, empty when this side has none in this rule.</returns>
    private RuleStagePoint[] GoalsOf(short team)
    {
        if (points is not { } stage)
        {
            return [];
        }

        var attacker = RuleObjectiveUtils.AttackerOf(sidesSwapped);
        return rule switch
        {
            MatchRuleUtils.Capture or MatchRuleUtils.Interval => [RuleObjectiveUtils.CaptureGoalOf(stage, team, sidesSwapped)],
            MatchRuleUtils.Rescue when team == attacker => [stage.RescueGoal],
            MatchRuleUtils.TeamSneaking when team == attacker => [stage.TeamSneakingGoal],
            MatchRuleUtils.Bomb when team == attacker => stage.BombAreas,
            _ => [],
        };
    }

    /// <summary>
    /// The drops owed for the carriers of a box's item that fell or left: the head under
    /// the payload class bit and the rest plain, as the reference writes them.
    /// </summary>
    /// <param name="players">The round's players.</param>
    /// <returns>The records.</returns>
    private IEnumerable<RuleRecord> DropCarriedItems(IReadOnlyList<RuleParticipant> players) =>
        carriedItems.Advance(players).Select((body, index) => new RuleRecord(
            RuleRecordStream.WorldObject,
            index % CarriedItemBodiesUtils.DropRecords == 0 ? 1 : 0,
            body));

    /// <summary>Turns the rule's records into the round's, each numbered on its own stream.</summary>
    /// <param name="generation">The round's identifier set.</param>
    /// <param name="owed">The records.</param>
    /// <returns>The messages.</returns>
    private List<UdpMessage> Stamp(MatchRecordGenerationUtils generation, List<RuleRecord> owed)
    {
        var messages = new List<UdpMessage>(owed.Count);
        foreach (var record in owed)
        {
            var identifier = record.Stream switch
            {
                RuleRecordStream.Target => RuleRecordBodiesUtils.TargetIdentifier(generation, record.Index),
                RuleRecordStream.BaseGauge => RuleRecordBodiesUtils.BaseGaugeIdentifier(generation, record.Index),
                RuleRecordStream.HomeBase => RuleRecordBodiesUtils.HomeBaseIdentifier(generation, record.Index),
                RuleRecordStream.HudAnnouncement => generation.HudChannel,
                RuleRecordStream.WorldObject => (ushort)(generation.ItemBox | (record.Index == 1 ? RuleRecordBodiesUtils.PayloadClassBit : 0)),
                RuleRecordStream.PlacedDevice => generation.ItemBoxState,
                RuleRecordStream.DogTags => StageObjects.StageObjectIdentifiersUtils.DogTagsOf(generation.Operations),
                _ => generation.Operations,
            };
            messages.Add(UdpMessage.Create(identifier, record.Body, sequences.Take(identifier)));
        }

        return messages;
    }
}
