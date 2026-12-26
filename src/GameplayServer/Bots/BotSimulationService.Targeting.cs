using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.Match;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Which enemy a bot takes, and where it walks while it has none: split from the
/// tick so each file stays inside the repository's size limit.
/// </summary>
public sealed partial class BotSimulationService
{
    /// <summary>How long a bot hunts the spot it last saw an enemy at, in milliseconds.</summary>
    public const int ChaseMilliseconds = 6_000;

    /// <summary>How long a bot keeps turning to an enemy that shot at it, in milliseconds.</summary>
    public const int ThreatMilliseconds = 3_000;

    /// <summary>Distance at which a patrol or chase point counts as reached, in stage units.</summary>
    private const float ArrivalDistance = 600f;

    /// <summary>How long a bot walks to a patrol point before it picks another, in milliseconds.</summary>
    private const int PatrolGiveUpMilliseconds = 45_000;

    /// <summary>
    /// The enemy this bot holds: one it can see, inside its field of view or the
    /// one that just shot at it, preferring the enemy fewest bots already hold.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A bot fires only at what it can see.</b> An enemy is a candidate when a
    /// line from the bot's eye reaches its chest or its head without crossing the
    /// stage's bullet collision (<see cref="BotLineOfSightUtils"/>), so a bot no
    /// longer shoots through a wall at a player it cannot see.
    /// </para>
    /// <para>
    /// <b>The enemy the fewest bots already hold comes first</b> — slot 2 of the
    /// capture holds <c>8</c> for 190 records, <c>5</c> for 133 and <c>1</c> for
    /// 69 — then the nearest. An enemy that shot at the bot is seen whichever way
    /// the bot faces, so a bot shot in the back turns on its attacker.
    /// </para>
    /// </remarks>
    /// <param name="bot">The bot choosing.</param>
    /// <param name="body">Its body.</param>
    /// <param name="map">The round's map.</param>
    /// <param name="rule">The round's rule.</param>
    /// <param name="actors">Every actor in the room.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The actor it holds, or <c>null</c>.</returns>
    private BotActorView? ChooseTarget(
        BotParticipant bot,
        BotBodyState body,
        int map,
        int rule,
        IReadOnlyList<BotActorView> actors,
        long now)
    {
        // Deathmatch and Stealth Deathmatch have no team mates, whatever side a row states.
        var isAlone = MatchRuleUtils.IsFreeForAll(rule);
        if (bot.Team is null && !isAlone)
        {
            return null;
        }

        var tactics = body.Tactics;
        var threat = now < tactics.ThreatUntilMilliseconds ? tactics.ThreatSlot : BotBodyState.NoTarget;
        var claims = Bodies()
            .Where(other => other.SessionSlot != bot.SessionSlot)
            .Select(other => other.TargetSlot)
            .ToList();
        var eye = new BotPosition(body.X, body.Y + BotShotUtils.EyeHeightOf(body), body.Z);

        var profile = difficulty.ProfileOf(bot.CharacterId);
        var target = actors
            .Where(actor => actor.SessionSlot != bot.SessionSlot && (isAlone || actor.Side != bot.Team)
                && !actor.IsProtected
                && (!actor.IsHidden || actor.SessionSlot == body.TargetSlot || actor.SessionSlot == threat
                    || BotEngagementUtils.Distance(body, actor) <= BotInfiltrationUtils.BoxGivenAwayDistance)
                && BotEngagementUtils.Distance(body, actor) <= ShotRange
                && (actor.SessionSlot == threat
                    || BotEngagementUtils.InView(
                        body,
                        actor,
                        actor.SessionSlot == body.TargetSlot
                            ? BotEngagementUtils.TrackHalfAngle
                            : BotEngagementUtils.NoticeHalfAngle))
                && BotSkillUtils.Notices(
                    profile,
                    actor,
                    BotEngagementUtils.Distance(body, actor),
                    isHeld: actor.SessionSlot == body.TargetSlot,
                    isThreat: actor.SessionSlot == threat)
                && Sees(map, eye, actor))
            .OrderBy(actor => actor.SessionSlot == body.TargetSlot ? 0 : 1)
            .ThenBy(actor => claims.Count(claim => claim == actor.SessionSlot))
            .ThenBy(actor => BotEngagementUtils.Distance(body, actor))
            .ThenBy(actor => (actor.SessionSlot + 24 - bot.SessionSlot) % 24)
            .FirstOrDefault();

        if (target is not null)
        {
            tactics.LastSeenSlot = target.SessionSlot;
            tactics.LastSeenPosition = new BotPosition(target.X, target.Y, target.Z);
            tactics.LastSeenMilliseconds = now;
        }

        return target;
    }

    /// <summary>Whether a bot's eye reaches an actor's chest or head.</summary>
    private bool Sees(int map, BotPosition eye, BotActorView actor)
    {
        var chest = new BotPosition(actor.X, actor.Y + BotShotUtils.ImpactHeightOf(actor.Posture, false), actor.Z);
        if (destinations.CanSee(map, eye, chest))
        {
            return true;
        }

        var head = chest with { Y = actor.Y + BotShotUtils.ImpactHeightOf(actor.Posture, true) };
        return destinations.CanSee(map, eye, head);
    }

    /// <summary>
    /// Keeps the bot's reaction, aim settle and the target's measured speed
    /// current for the enemy it holds this beat.
    /// </summary>
    /// <param name="tactics">The bot's tactical state.</param>
    /// <param name="profile">The bot's difficulty.</param>
    /// <param name="target">The enemy it holds.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    private static void Track(BotTacticsState tactics, BotDifficultyProfile profile, BotActorView target, long now)
    {
        if (tactics.AcquiredSlot != target.SessionSlot)
        {
            tactics.AcquiredSlot = target.SessionSlot;
            tactics.ReactionUntilMilliseconds = now + BotSkillUtils.ReactionMilliseconds(profile, target);
            tactics.OnTargetSinceMilliseconds = now;
            tactics.TargetTrack = null;
            tactics.TargetSpeed = 0f;
        }

        if (tactics.TargetTrack is { } track && now - track.Milliseconds >= 150)
        {
            var deltaX = target.X - track.X;
            var deltaZ = target.Z - track.Z;
            var speed = MathF.Sqrt((deltaX * deltaX) + (deltaZ * deltaZ)) * 1000f / (now - track.Milliseconds);

            // Smoothed, so one late position record is not read as a sprint.
            tactics.TargetSpeed = (tactics.TargetSpeed * 0.5f) + (speed * 0.5f);
            tactics.TargetTrack = (target.X, target.Z, now);
        }
        else if (tactics.TargetTrack is null)
        {
            tactics.TargetTrack = (target.X, target.Z, now);
        }
    }

    /// <summary>
    /// The point a bot walks to while it holds no enemy: the spot it last saw one
    /// at while that memory is fresh, and otherwise the next point of its patrol.
    /// </summary>
    /// <param name="bot">The bot walking.</param>
    /// <param name="body">Its body.</param>
    /// <param name="map">Map the round plays.</param>
    /// <param name="rule">The round's rule.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The point it walks to.</returns>
    private BotPosition Wander(BotParticipant bot, BotBodyState body, int map, int rule, long now)
    {
        var tactics = body.Tactics;
        if (tactics.LastSeenPosition is { } seen && now - tactics.LastSeenMilliseconds < ChaseMilliseconds)
        {
            if (Reached(body, seen))
            {
                tactics.LastSeenPosition = null;
            }
            else
            {
                return seen;
            }
        }

        // A patrol point is kept until it is reached, the walk to it has run out
        // of route without arriving — no route joined it — or it has taken too long.
        if (tactics.PatrolTarget is { } point
            && !Reached(body, point)
            && now < tactics.PatrolGiveUpMilliseconds
            && !(body.RouteKey == BotLocomotionService.RouteKeyOf(point) && body.RouteIndex >= body.Route.Count))
        {
            return point;
        }

        var chosen = destinations.ChoosePatrol(map, new BotPosition(body.X, body.Y, body.Z));
        if (chosen.Position is not { } next)
        {
            tactics.PatrolTarget = null;
            return locomotion.PlacementOf(bot, map, rule);
        }

        tactics.PatrolTarget = next;
        tactics.PatrolGiveUpMilliseconds = now + PatrolGiveUpMilliseconds;
        return next;
    }

    /// <summary>Whether a body stands within a distance of a point.</summary>
    private static bool Reached(BotBodyState body, BotPosition point, float within = ArrivalDistance)
    {
        var deltaX = point.X - body.X;
        var deltaZ = point.Z - body.Z;
        return (deltaX * deltaX) + (deltaZ * deltaZ) <= within * within;
    }
}
