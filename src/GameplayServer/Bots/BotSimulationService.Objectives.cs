using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.Rules;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// A bot's part in the round's rule: its order, the way to it, and the hands it needs
/// to plant or defuse.
/// </summary>
public sealed partial class BotSimulationService
{
    /// <summary>How long an order stands before it is worked out again, in milliseconds.</summary>
    private const int OrderMilliseconds = 1_000;

    /// <summary>How long a bot leaves an order no way leads to, in milliseconds.</summary>
    private const int UnreachableMilliseconds = 8_000;

    /// <summary>How long a bot stands at one spot of what it guards, in milliseconds.</summary>
    private const int MinimumPostMilliseconds = 4_000;
    private const int MaximumPostMilliseconds = 10_000;

    /// <summary>Distance at which an exact point counts as reached: inside the reach a target is taken from.</summary>
    private const float OrderArrivalDistance = 500f;

    /// <summary>
    /// The bot's order, worked out once a second, or <c>null</c> when it is left to patrol.
    /// </summary>
    private BotOrder? OrderOf(
        BotParticipant bot,
        BotBodyState body,
        RuleObjectiveBriefing? briefing,
        IReadOnlyList<BotActorView> actors,
        long now)
    {
        var tactics = body.Tactics;
        if (briefing is null || bot.Team is not { } team)
        {
            tactics.Order = null;
            return null;
        }

        // A target that changed hands, or a bomb that was planted, cannot wait for the second.
        var stamp = HashCode.Combine(
            briefing.PlantedBomb is not null,
            briefing.IsAlert,
            briefing.Targets.Aggregate(0, (hash, target) => HashCode.Combine(hash, target.Carrier, target.IsPlaced)));
        if (now >= tactics.NextOrderMilliseconds || stamp != tactics.OrderStamp)
        {
            tactics.OrderStamp = stamp;
            tactics.NextOrderMilliseconds = now + OrderMilliseconds;
            var mates = actors.Where(actor => actor.IsBot && actor.Side == team).ToList();
            var order = BotOrderUtils.OrderOf(briefing, bot.SessionSlot, team, mates, actors);
            if (order is null || !order.IsSameTask(tactics.Order))
            {
                tactics.Post = null;
                tactics.OrderBlockedUntilMilliseconds = 0;
            }

            tactics.Order = order;
        }

        return now < tactics.OrderBlockedUntilMilliseconds ? null : tactics.Order;
    }

    /// <summary>
    /// The point the bot's order sends it to, or <c>null</c> when it stands where the
    /// order wants it. <paramref name="stands"/> tells that from an order given up.
    /// </summary>
    private BotPosition? DestinationOf(BotBodyState body, int map, BotOrder order, long now, out bool stands)
    {
        var tactics = body.Tactics;
        stands = false;
        if (order.Radius <= 0f || !Reached(body, order.Position, order.Radius * 1.5f))
        {
            tactics.Post = null;
            if (Reached(body, order.Position, OrderArrivalDistance))
            {
                stands = true;
                return null;
            }

            return IsRouteSpent(body, order.Position) ? GiveUp(tactics, now) : order.Position;
        }

        if (tactics.Post is null || now >= tactics.PostUntilMilliseconds || !IsNear(tactics.Post, order))
        {
            tactics.Post = destinations.ChooseNear(map, order.Position, order.Radius) ?? order.Position;
            tactics.PostUntilMilliseconds = now + Random.Shared.Next(MinimumPostMilliseconds, MaximumPostMilliseconds);
        }

        stands = Reached(body, tactics.Post, OrderArrivalDistance) || IsRouteSpent(body, tactics.Post);
        return stands ? null : tactics.Post;
    }

    /// <summary>
    /// Plants or defuses while the bot stands where its order wants it. A bot that sees
    /// an enemy fights first, and a hit takes its hands off.
    /// </summary>
    /// <returns><c>true</c> while its hands are busy.</returns>
    private static bool AdvanceAction(BotBodyState body, BotOrder? order, BotActorView? target, bool isFree, long now)
    {
        var tactics = body.Tactics;
        var action = !isFree || target is not null || body.HitReacting || now < tactics.ThreatUntilMilliseconds
            ? RuleBotAction.None
            : order?.Kind switch
            {
                BotOrderKind.Plant when Reached(body, order.Position, RuleObjectiveUtils.GoalRadius / 2f) => RuleBotAction.Planting,
                BotOrderKind.Defuse when Reached(body, order.Position, BotObjectiveActionService.DefuseRadius * 0.8f) =>
                    RuleBotAction.Defusing,
                _ => RuleBotAction.None,
            };
        if (action != tactics.Action)
        {
            tactics.Action = action;
            tactics.ActionStartedMilliseconds = now;
            body.NextStateMilliseconds = 0;
        }

        if (action == RuleBotAction.None)
        {
            return false;
        }

        body.TargetSlot = BotBodyState.NoTarget;
        body.WasFiring = false;
        body.Moving = false;
        body.ClearRoute();
        if (action == RuleBotAction.Defusing)
        {
            body.Yaw = BotLocomotionService.YawTowards(order!.Position.X - body.X, order.Position.Z - body.Z);
            body.AimX = order.Position.X;
            body.AimY = order.Position.Y - BotPathfindingService.BodyAboveFloor;
            body.AimZ = order.Position.Z;
        }

        return true;
    }

    /// <summary>
    /// Whether the rule dresses the bot in stealth camouflage: the sneaking team of Team
    /// Sneaking until its alert, and a player of Stealth Deathmatch nobody gave away.
    /// </summary>
    private static bool WearsStealth(BotParticipant bot, RuleObjectiveBriefing? briefing) => briefing?.Rule switch
    {
        MatchRuleUtils.TeamSneaking => bot.Team == briefing.Attacker && !briefing.IsAlert,
        MatchRuleUtils.StealthDeathmatch => !briefing.RevealedSlots.Contains(bot.SessionSlot),
        _ => false,
    };

    /// <summary>A bot that is down, asleep, stunned, held or staggering has its hands on nothing.</summary>
    private static void DropActionWhenOut(BotBodyState body, long now)
    {
        if (body.IsDead || body.Sleeping || body.StunnedUntilMilliseconds > now || body.HeldUntilMilliseconds > now
            || body.Tactics.Outage.IsActive(now))
        {
            body.Tactics.Action = RuleBotAction.None;
        }
    }

    private static BotPosition? GiveUp(BotTacticsState tactics, long now)
    {
        tactics.OrderBlockedUntilMilliseconds = now + UnreachableMilliseconds;
        return null;
    }

    private static bool IsNear(BotPosition post, BotOrder order)
    {
        var x = post.X - order.Position.X;
        var z = post.Z - order.Position.Z;
        return (x * x) + (z * z) <= order.Radius * order.Radius;
    }

    /// <summary>Whether the walk to a point ran out of route without arriving.</summary>
    private static bool IsRouteSpent(BotBodyState body, BotPosition point) =>
        body.RouteKey == BotLocomotionService.RouteKeyOf(point) && body.RouteIndex >= body.Route.Count;
}
