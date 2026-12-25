using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Race: each side carries a target to a goal the host draws from the stage's
/// twelve points, the goal moves on every score, and the first side through its
/// goals takes the round.
/// </summary>
/// <remarks>
/// <para>
/// <b>The host's draw, the image's own.</b> <c>Race_TickAndJudge</c> (ELF
/// <c>0x7719C8</c>) scores a side whose carried target is inside the side's goal
/// for the rule's hold time (<c>Race_ConfigureFromStage</c> <c>0x772A00</c>:
/// <c>-sec</c>, which no stage sets, so a carrier scores on arrival). A score
/// steps the side's counter (state write offset <c>0x5c + 4·team</c>), feeds
/// <c>04 12 &lt;carrier&gt;</c> (a reader turns it into 0x12 or 0x13 by its own side, <c>P2P_HandleQueuedOpcode04</c>), and draws a new goal from the points outside the mask
/// of both goals, both spawns and the old goal's neighbours; the side's new spawn
/// is its old goal, and both go out as <c>12 &lt;team | 0x80&gt; &lt;goal&gt; &lt;spawn&gt;</c>
/// (<c>Race_ApplyGoalUpdate</c>, <c>0x7716E0</c>). The replays agree: on all 14
/// scores of <c>replay_347079_2</c> the spawn written is the side's previous goal.
/// A side whose counter reaches zero feeds <c>04 15</c> and wins.
/// </para>
/// <para>
/// <b>A level round with extra time on plays to the next goal.</b> At time-up with
/// equal counters and the room's extra-time byte set (state block <c>0x9d</c>, room
/// body <c>0x99</c>), <c>P2P_ResolveRoundOverByTeamCounters</c> (<c>0x7703E0</c>)
/// feeds <c>04 14</c> — "Entering Extra Time! The first team to score a goal wins!" —
/// and from then any goal feeds <c>04 15</c> and wins (<see cref="EnterExtraTime"/>).
/// </para>
/// <para>
/// **[I]** the goals a side needs: <c>-ticket</c> is unset on every stage, so the
/// count is the room's checkpoint setting, and the counter's byte order is the
/// PS3's native big-endian one the state write copies.
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class RaceRuleService(ILogger<RaceRuleService> logger)
{
    /// <summary>Distance from a goal point inside which a carrier scores, in stage units (the goal square's half side, 3 m).</summary>
    public const int GoalRadius = 3_000;

    private readonly int[] goals = new int[2];
    private readonly int[] spawns = new int[2];
    private readonly int[] remaining = new int[2];
    private RuleRacePoints? points;

    /// <summary>The side that has scored its last goal, or <c>null</c>.</summary>
    public short? Finished { get; private set; }

    /// <summary>Whether the round's stage has a course this host has read: goals it can score.</summary>
    public bool HasCourse
    {
        get
        {
            return points is not null;
        }
    }

    /// <summary>Whether the round is in extra time, where the next goal wins.</summary>
    public bool InExtraTime { get; private set; }

    /// <summary>
    /// Puts a level round into extra time once and returns the notice owed.
    /// </summary>
    /// <param name="noticeSlot">A seated player's slot: a reader drops a notice naming nobody.</param>
    /// <returns>The <c>04 14</c> feed, or <c>null</c> when the round is already in extra time or decided.</returns>
    public RuleRecord? EnterExtraTime(byte noticeSlot)
    {
        if (InExtraTime || Finished is not null || points is null)
        {
            return null;
        }

        InExtraTime = true;
        logger.LogInformation("The Race round is level at time-up; extra time: the next goal wins");
        return Feed(RuleRecordBodiesUtils.FeedRaceExtraTime, noticeSlot);
    }

    /// <summary>
    /// Each side's spawn point, numbered as <see cref="RuleRacePointTableUtils"/> numbers
    /// them, while a round with a course plays; the run writes them as the sides' team
    /// areas (<c>Match.StageAreaUtils</c>).
    /// </summary>
    public (int TeamZero, int TeamOne)? Spawns => points is null || Finished is not null ? null : (spawns[0], spawns[1]);

    /// <summary>Goals each side still needs.</summary>
    /// <returns>Team 0's and team 1's.</returns>
    public (int TeamZero, int TeamOne) Remaining()
    {
        return (remaining[0], remaining[1]);
    }

    /// <summary>Where a team brings a target next, or <c>null</c> without a course.</summary>
    /// <param name="team">The team.</param>
    /// <returns>The goal's point.</returns>
    public RuleStagePoint? GoalOf(short team) =>
        points is { } course && Finished is null && team is 0 or 1 ? course.Points[goals[team]] : null;

    /// <summary>Opens a round's race and returns the records it opens with.</summary>
    /// <param name="map">The round's map.</param>
    /// <param name="goalsToWin">Goals a side needs.</param>
    /// <param name="sidesInPlace">Whether team 0 plays side A this round.</param>
    /// <returns>The opening records.</returns>
    public List<RuleRecord> Begin(int map, int goalsToWin, bool sidesInPlace)
    {
        Finished = null;
        InExtraTime = false;
        points = RuleRacePointTableUtils.TryFor(map, out var stage) ? stage : null;
        Array.Fill(remaining, Math.Max(goalsToWin, 1));
        if (points is not { } race)
        {
            return [];
        }

        // Gcl_RaceSetFirstGoals swaps the two first goals when the sides are
        // swapped; the spawns are the two home gates, points 0 and 1.
        goals[0] = sidesInPlace ? race.FirstGoalA : race.FirstGoalB;
        goals[1] = sidesInPlace ? race.FirstGoalB : race.FirstGoalA;
        spawns[0] = sidesInPlace ? 0 : 1;
        spawns[1] = sidesInPlace ? 1 : 0;
        return Restate();
    }

    /// <summary>
    /// Scores every side whose carrier stands in its goal, and returns what the
    /// scores owe the room.
    /// </summary>
    /// <param name="targets">The carried targets.</param>
    /// <param name="participants">The round's players.</param>
    /// <returns>
    /// The records, the slots that scored, and the target set down by the round's last
    /// goal. A carrier keeps the target through every other goal: <c>Race_TickAndJudge</c>
    /// changes no holder for it, and in the four Race replays no score is followed by
    /// a drop or a return.
    /// </returns>
    public (List<RuleRecord> Records, List<byte> Scorers, List<int> TargetsSetDown) Advance(
        IReadOnlyList<ObjectiveTarget> targets,
        IReadOnlyList<RuleParticipant> participants)
    {
        var records = new List<RuleRecord>();
        var scorers = new List<byte>();
        var setDown = new List<int>();
        if (points is not { } race || Finished is not null)
        {
            return (records, scorers, setDown);
        }

        foreach (var target in targets.Where(target => target.Carrier is not null))
        {
            var carrier = participants.FirstOrDefault(participant => participant.Slot == target.Carrier);
            if (carrier is not { Team: 0 or 1, Position: { } at } || !carrier.Alive)
            {
                continue;
            }

            var team = carrier.Team!.Value;
            if (!RuleObjectiveUtils.IsAt(at, race.Points[goals[team]], GoalRadius))
            {
                continue;
            }

            remaining[team] = Math.Max(0, remaining[team] - 1);
            scorers.Add(carrier.Slot);
            records.Add(new RuleRecord(RuleRecordStream.Operations, 0, RuleRecordBodiesUtils.TeamCounter(team, remaining[team])));
            if (remaining[team] == 0 || InExtraTime)
            {
                Finished = team;
                setDown.Add(target.Index);
                records.Add(Feed(RuleRecordBodiesUtils.FeedRaceFinished, carrier.Slot));
                logger.LogInformation("Team {Team} scored its last Race goal through slot {Slot}", team, carrier.Slot);
                break;
            }

            records.Add(Feed(RuleRecordBodiesUtils.FeedRaceGoal, carrier.Slot));
            var oldGoal = goals[team];
            goals[team] = DrawGoal(race, team);
            spawns[team] = oldGoal;
            records.Add(new RuleRecord(
                RuleRecordStream.Operations,
                0,
                RuleRecordBodiesUtils.RaceGoal(team, scored: true, goals[team], spawns[team])));
            logger.LogInformation(
                "Slot {Slot} scored team {Team}'s Race goal at point {Old}; its next goal is point {Goal}, "
                + "{Remaining} to go",
                carrier.Slot,
                team,
                oldGoal,
                goals[team],
                remaining[team]);
        }

        return (records, scorers, setDown);
    }

    /// <summary>Both sides' goals and counters as they stand.</summary>
    /// <returns>The records.</returns>
    public List<RuleRecord> Restate()
    {
        if (points is null)
        {
            return [];
        }

        var records = new List<RuleRecord>();
        for (short team = 0; team < 2; team++)
        {
            records.Add(new RuleRecord(
                RuleRecordStream.Operations,
                0,
                RuleRecordBodiesUtils.RaceGoal(team, scored: false, goals[team], spawns[team])));
            records.Add(new RuleRecord(RuleRecordStream.Operations, 0, RuleRecordBodiesUtils.TeamCounter(team, remaining[team])));
        }

        return records;
    }

    /// <summary>
    /// A new goal for a side: a random point outside both goals, both spawns and
    /// the neighbours of the side's current goal — the image's own mask — or the
    /// side's spawn when every point is excluded.
    /// </summary>
    private int DrawGoal(RuleRacePoints race, short team)
    {
        var mask = (1 << spawns[0]) | (1 << spawns[1]) | (1 << goals[0]) | (1 << goals[1]) | race.LinkMasks[goals[team]];
        var free = Enumerable.Range(0, race.Points.Length).Where(point => (mask & (1 << point)) == 0).ToList();
        return free.Count == 0 ? spawns[team] : free[Random.Shared.Next(free.Count)];
    }

    private static RuleRecord Feed(byte kind, byte slot) =>
        new(RuleRecordStream.Operations, 0, RuleRecordBodiesUtils.ObjectiveFeed(kind, slot));
}
