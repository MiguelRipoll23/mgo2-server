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
    BaseCaptureService bases,
    BaseDestabilizerService destabilizers,
    RaceRuleService race,
    SneakingCaptureRuleService sneakingCapture,
    BombRuleService bomb,
    SneakingRuleService sneaking,
    RuleClockVerdictService clockVerdicts,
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
    private int roundInGame = 1;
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
            targets.Advance(players, GoalOf, now);
            var (targetRecords, events) = targets.Drain();
            owed.AddRange(targetRecords);
            var scoreChanged = Note(events, players, now, owed);

            owed.AddRange(AdvanceClocks(now));
            owed.AddRange(AdvanceModes(players, now, ref scoreChanged));

            if (now >= nextRestateAt)
            {
                nextRestateAt = now + RestateMilliseconds;
                owed.AddRange(Restate());
            }

            owed.AddRange(Judge(players, now));
            return (Stamp(generation, owed), scoreChanged);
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
    /// The goal in reach of a carrier, by rule. Bomb's areas count only for this
    /// host's bots: a player plants by setting the bomb down as a device
    /// (<see cref="NoteBombSetDownAsync"/>), which a bot cannot write.
    /// </summary>
    /// <param name="carrier">The carrier, with a side and a position.</param>
    /// <returns>The goal, or <c>null</c> when none is in reach.</returns>
    private RuleStagePoint? GoalOf(RuleParticipant carrier) =>
        carrier is { Team: { } team, Position: { } at } && (rule != MatchRuleUtils.Bomb || carrier.IsBot)
            ? GoalsOf(team).Cast<RuleStagePoint?>().FirstOrDefault(goal => RuleObjectiveUtils.IsAt(at, goal!.Value))
            : null;

    /// <summary>The goals a side sets a carried target down in, by rule.</summary>
    /// <param name="team">The carrier's side.</param>
    /// <returns>The goals, empty when this side has none in this rule.</returns>
    private RuleStagePoint[] GoalsOf(short team)
    {
        if (points is not { } stage)
        {
            return [];
        }

        var attacker = RuleObjectiveUtils.AttackerOf(roundInGame);
        return rule switch
        {
            MatchRuleUtils.Capture or MatchRuleUtils.Interval => [RuleObjectiveUtils.CaptureGoalOf(stage, team, roundInGame)],
            MatchRuleUtils.Rescue when team == attacker => [stage.RescueGoal],
            MatchRuleUtils.TeamSneaking when team == attacker => [stage.TeamSneakingGoal],
            MatchRuleUtils.Bomb when team == attacker => stage.BombAreas,
            _ => [],
        };
    }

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
                _ => generation.Operations,
            };
            messages.Add(UdpMessage.Create(identifier, record.Body, sequences.Take(identifier)));
        }

        return messages;
    }
}
