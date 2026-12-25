using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.Rules;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Shares the round's rule out over a team's bots: who takes, carries, plants,
/// defuses, captures, escorts and guards.
/// </summary>
/// <remarks>
/// <para>
/// <b>Attackers and defenders are asked for different things.</b> Only the attackers
/// of Rescue, Team Sneaking and Bomb may take the target
/// (<see cref="BotObjectiveActionService.MayTake"/>), so their defenders guard it and
/// its goal and go after whoever carries it.
/// </para>
/// <para>
/// Every bot of a team works the same list out from the same facts, so no two of
/// them have to agree on it. A bot left without an order patrols.
/// </para>
/// </remarks>
public static class BotOrderUtils
{
    /// <summary>How far from what it guards a bot stands, in stage units.</summary>
    public const float GuardRadius = 3_500f;

    /// <summary>How far from the carrier an escort walks, in stage units.</summary>
    public const float EscortRadius = 2_500f;

    /// <summary>How far from the middle of a base a bot stands to take it, in stage units.</summary>
    private const float BaseRadius = 1_800f;

    /// <summary>A place on the list and how many bots it is worth.</summary>
    private readonly record struct Duty(BotOrder Order, int Bots);

    /// <summary>The order of one bot, or <c>null</c> when the rule asks nothing of it.</summary>
    /// <param name="briefing">The round's rule.</param>
    /// <param name="slot">The bot's slot.</param>
    /// <param name="team">Its team.</param>
    /// <param name="mates">The living bots of its team, itself among them.</param>
    /// <param name="actors">Every living actor.</param>
    /// <returns>The order.</returns>
    public static BotOrder? OrderOf(
        RuleObjectiveBriefing briefing,
        byte slot,
        short team,
        IReadOnlyList<BotActorView> mates,
        IReadOnlyList<BotActorView> actors)
    {
        ArgumentNullException.ThrowIfNull(briefing);
        ArgumentNullException.ThrowIfNull(mates);
        ArgumentNullException.ThrowIfNull(actors);
        if (briefing.Targets.FirstOrDefault(target => target.Carrier == slot) is { } carried)
        {
            return CarryOrder(briefing, carried, team, mates.FirstOrDefault(mate => mate.SessionSlot == slot));
        }

        var carriers = briefing.Targets.Select(target => target.Carrier).ToHashSet();
        var free = mates.Where(mate => !carriers.Contains(mate.SessionSlot)).ToList();
        foreach (var duty in DutiesOf(briefing, team, free.Count, actors))
        {
            var chosen = free
                .OrderBy(mate => DistanceSquared(mate, duty.Order.Position))
                .ThenBy(mate => mate.SessionSlot)
                .Take(duty.Bots)
                .ToList();
            if (chosen.Any(mate => mate.SessionSlot == slot))
            {
                return duty.Order;
            }

            free.RemoveAll(chosen.Contains);
        }

        return null;
    }

    /// <summary>A point of the stage's own tables as a place to stand.</summary>
    /// <param name="point">The point, on the floor.</param>
    /// <returns>The place, at a standing body's height.</returns>
    public static BotPosition StandAt(RuleStagePoint point) =>
        new(point.X, point.Y + BotPathfindingService.BodyAboveFloor, point.Z);

    private static BotOrder? CarryOrder(RuleObjectiveBriefing briefing, RuleTargetBriefing carried, short team, BotActorView? carrier)
    {
        var goals = GoalsOf(briefing, team);
        if (goals.Count == 0 || carrier is null)
        {
            // Sneaking Capture has no goal: whoever holds the target keeps moving with it.
            return null;
        }

        var goal = goals.Select(StandAt).MinBy(at => DistanceSquared(carrier, at))!;
        return new BotOrder(
            briefing.Rule == MatchRuleUtils.Bomb ? BotOrderKind.Plant : BotOrderKind.Carry,
            goal,
            Subject: carried.Index);
    }

    private static IEnumerable<Duty> DutiesOf(
        RuleObjectiveBriefing briefing,
        short team,
        int bots,
        IReadOnlyList<BotActorView> actors) => briefing.Rule switch
        {
            MatchRuleUtils.Base => BaseDuties(briefing, team),
            MatchRuleUtils.Bomb => BombDuties(briefing, team, bots, actors),
            MatchRuleUtils.Sneaking => HuntSnake(briefing, bots, actors),
            MatchRuleUtils.Rescue or MatchRuleUtils.TeamSneaking when team != briefing.Attacker =>
                DefenceDuties(briefing, bots, actors),
            _ => TargetDuties(briefing, team, bots, actors),
        };

    /// <summary>Takes what lies free, stays with an own carrier and goes after an enemy one.</summary>
    private static IEnumerable<Duty> TargetDuties(
        RuleObjectiveBriefing briefing,
        short team,
        int bots,
        IReadOnlyList<BotActorView> actors)
    {
        var share = Math.Max(1, bots / Math.Max(1, briefing.Targets.Count));
        foreach (var target in briefing.Targets.Where(target => target.IsFree))
        {
            if (target.Position is { } at)
            {
                yield return new(new(BotOrderKind.Take, StandAt(at), Subject: target.Index), Math.Min(2, share));
            }
        }

        foreach (var (target, carrier) in Carried(briefing, actors))
        {
            yield return carrier.Side == team
                ? new(EscortOf(target, carrier), Math.Min(2, share))
                : new(HuntOf(target, carrier), Math.Max(2, share));
        }
    }

    /// <summary>The defenders of Rescue and Team Sneaking: the carrier first, then the targets and the goal.</summary>
    private static IEnumerable<Duty> DefenceDuties(RuleObjectiveBriefing briefing, int bots, IReadOnlyList<BotActorView> actors)
    {
        var isCarried = false;
        foreach (var (target, carrier) in Carried(briefing, actors))
        {
            isCarried = true;
            yield return new(HuntOf(target, carrier), Math.Max(2, bots / 2));
        }

        var guards = briefing.Targets.Where(target => target is { IsFree: true, Position: not null }).ToList();
        foreach (var target in guards)
        {
            yield return new(GuardOf(target.Position!.Value, target.Index), Math.Max(1, bots / 2 / guards.Count));
        }

        foreach (var goal in GoalsOf(briefing, briefing.Attacker))
        {
            yield return new(GuardOf(goal, 8), isCarried ? bots : Math.Max(1, bots / 4));
        }
    }

    private static IEnumerable<Duty> BombDuties(
        RuleObjectiveBriefing briefing,
        short team,
        int bots,
        IReadOnlyList<BotActorView> actors)
    {
        var attacks = team == briefing.Attacker;
        if (briefing.PlantedBomb is { } planted)
        {
            if (!attacks)
            {
                yield return new(new(BotOrderKind.Defuse, StandAt(planted)), 2);
            }

            yield return new(GuardOf(planted, 9), bots);
            yield break;
        }

        foreach (var duty in attacks
            ? TargetDuties(briefing, team, bots, actors)
            : Carried(briefing, actors).Select(pair => new Duty(HuntOf(pair.Target, pair.Carrier), Math.Max(1, bots / 3))))
        {
            yield return duty;
        }

        if (!attacks)
        {
            var areas = GoalsOf(briefing, briefing.Attacker);
            for (var index = 0; index < areas.Count; index++)
            {
                yield return new(GuardOf(areas[index], index), (bots + areas.Count - 1) / areas.Count);
            }
        }
    }

    /// <summary>Two bots on each base the team does not hold, the lone one on those it does.</summary>
    private static IEnumerable<Duty> BaseDuties(RuleObjectiveBriefing briefing, short team) => briefing.Bases
        .OrderBy(place => place.Owner == team)
        .ThenBy(place => place.Index)
        .Select(place => new Duty(
            new BotOrder(BotOrderKind.Capture, StandAt(place.Position), BaseRadius, place.Index),
            place.Owner == team ? 1 : 2));

    /// <summary>Snake is only gone after while the alert gives him away.</summary>
    private static IEnumerable<Duty> HuntSnake(RuleObjectiveBriefing briefing, int bots, IReadOnlyList<BotActorView> actors) =>
        briefing.IsAlert && actors.FirstOrDefault(actor => actor.SessionSlot == briefing.Snake) is { } snake
            ? [new(new(BotOrderKind.Hunt, BodyOf(snake), Subject: snake.SessionSlot), Math.Max(2, bots * 2 / 3))]
            : [];

    private static IEnumerable<(RuleTargetBriefing Target, BotActorView Carrier)> Carried(
        RuleObjectiveBriefing briefing,
        IReadOnlyList<BotActorView> actors)
    {
        foreach (var target in briefing.Targets)
        {
            if (target.Carrier is { } slot && actors.FirstOrDefault(actor => actor.SessionSlot == slot) is { } carrier)
            {
                yield return (target, carrier);
            }
        }
    }

    private static IReadOnlyList<RuleStagePoint> GoalsOf(RuleObjectiveBriefing briefing, short team) =>
        team >= 0 && team < briefing.Goals.Count ? briefing.Goals[team] : [];

    private static BotOrder GuardOf(RuleStagePoint point, int subject) =>
        new(BotOrderKind.Guard, StandAt(point), GuardRadius, subject);

    private static BotOrder EscortOf(RuleTargetBriefing target, BotActorView carrier) =>
        new(BotOrderKind.Escort, BodyOf(carrier), EscortRadius, target.Index);

    private static BotOrder HuntOf(RuleTargetBriefing target, BotActorView carrier) =>
        new(BotOrderKind.Hunt, BodyOf(carrier), Subject: target.Index);

    private static BotPosition BodyOf(BotActorView actor) =>
        new(actor.X, actor.Y - BotPositionBodiesUtils.WireHeightOffset, actor.Z);

    private static float DistanceSquared(BotActorView actor, BotPosition point)
    {
        var x = actor.X - point.X;
        var z = actor.Z - point.Z;
        return (x * x) + (z * z);
    }
}
