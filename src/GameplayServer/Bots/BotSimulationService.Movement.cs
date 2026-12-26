namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The walking half of a bot's tick, split from the aiming and firing half so
/// both files stay inside the repository's size limit.
/// </summary>
public sealed partial class BotSimulationService
{
    /// <summary>Shortest wait between two side-steps in a fight, in milliseconds.</summary>
    private const int StrafeMinimumMilliseconds = 1_300;

    /// <summary>Longest wait between two side-steps in a fight, in milliseconds.</summary>
    private const int StrafeMaximumMilliseconds = 2_600;

    /// <summary>
    /// Walks a bot for this beat: towards the enemy it holds, sideways while it
    /// fights one, to where it last saw one, or along its patrol — or holds it
    /// still while it crouches or the room's bots are paused.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A bot stands to shoot, as a player does.</b> It holds still through each
    /// burst; in the pause behind one it now and then takes a short side-step across
    /// its line to the enemy, to a point it can walk to in a straight line and still
    /// see the enemy from (<see cref="BotMovementDestinationService.ChooseStrafe"/>),
    /// and it closes in only on an enemy past <see cref="AdvanceDistance"/>.
    /// </para>
    /// <para>
    /// <b>An enemy that breaks line of sight is hunted.</b> For
    /// <see cref="ChaseMilliseconds"/> the bot walks to the spot it last saw it,
    /// and only then goes back to its patrol.
    /// </para>
    /// <para>
    /// <b>A paused bot plans no route and takes no step.</b> It keeps its aim and
    /// its target, so a player can still be seen and a hit still lands on it, but
    /// it stands where the pause found it.
    /// </para>
    /// </remarks>
    /// <param name="bot">The bot being moved.</param>
    /// <param name="body">Its body, which the step changes.</param>
    /// <param name="map">Map the round plays.</param>
    /// <param name="rule">Round's rule, which picks the placement family.</param>
    /// <param name="target">The enemy it holds, or <c>null</c>.</param>
    /// <param name="shot">The shot this beat fired, when it fired one.</param>
    /// <param name="botsPaused">Whether the room's bots are held in place.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    private void MoveOrHold(
        BotParticipant bot,
        BotBodyState body,
        int map,
        int rule,
        BotActorView? target,
        BotOrder? order,
        BotShot? shot,
        bool botsPaused,
        long now)
    {
        var tactics = body.Tactics;
        if (botsPaused || tactics.Crouched)
        {
            body.ClearRoute();
            body.NextRouteMilliseconds = 0;
            body.Moving = false;
            body.LastAdvanceMilliseconds = now;
        }
        else
        {
            var destination = Ordered(body, map, order, target, now, out var stands);
            if (destination is null && !stands)
            {
                destination = target is null
                    ? Wander(bot, body, map, rule, now)
                    : Fight(body, map, target, now);
            }

            locomotion.PlanRoute(bot, body, map, rule, destination, now);
            locomotion.Step(body, map, now);
        }

        // A bot that holds an enemy faces where it aims, whichever way it walks: the client poses
        // the gun against this heading, and the hits name it (BotShotUtils). Only a hop
        // keeps the heading it left the ground with.
        if (target is not null && body.Hop is null)
        {
            body.Yaw = shot?.Bearing ?? BotLocomotionService.YawTowards(body.AimX - body.X, body.AimZ - body.Z);
        }
        else if (target is null && !body.Moving && now < tactics.ThreatUntilMilliseconds
            && tactics.LastSeenPosition is { } seen)
        {
            body.Yaw = BotLocomotionService.YawTowards(seen.X - body.X, seen.Z - body.Z);
        }

        if (BotWeaponReadyUtils.IsWalkingReady(body))
        {
            body.ReadyDirection = BotWeaponReadyUtils.DirectionOf(body);
        }
    }

    /// <summary>
    /// Where the bot's order sends it. An urgent one is kept to while an enemy is held;
    /// any other waits for the fight, and for the enemy it just lost sight of.
    /// </summary>
    private BotPosition? Ordered(
        BotBodyState body,
        int map,
        BotOrder? order,
        BotActorView? target,
        long now,
        out bool stands)
    {
        stands = false;
        var tactics = body.Tactics;
        var isFighting = target is not null
            || (tactics.LastSeenPosition is not null && now - tactics.LastSeenMilliseconds < ChaseMilliseconds);
        return order is null || (!order.IsUrgent && isFighting) ? null : DestinationOf(body, map, order, now, out stands);
    }

    /// <summary>
    /// Where a bot walks while it holds an enemy: closer while it is out of reach,
    /// and a side-step now and then once it is in it.
    /// </summary>
    /// <param name="body">The bot's body.</param>
    /// <param name="map">The round's map.</param>
    /// <param name="target">The enemy it holds.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The point it walks to, or <c>null</c> to stand.</returns>
    private BotPosition? Fight(BotBodyState body, int map, BotActorView target, long now)
    {
        // A real player stands to shoot: 2 of the 260 rounds measured in pcapng1
        // and pcapng2 were fired walking. A bot holds still through a burst and
        // moves, if at all, in the pause behind it.
        var tactics = body.Tactics;
        if (body.BurstRemaining > 0)
        {
            tactics.StrafeTarget = null;
            return null;
        }

        var isBlade = BotWeaponUseUtils.IsBlade(body.Weapon);
        if (BotEngagementUtils.Distance(body, target) > (isBlade ? BotWeaponUseUtils.BladeStandoff : AdvanceDistance))
        {
            tactics.StrafeTarget = null;
            return BotEngagementUtils.Standoff(
                body,
                target,
                isBlade ? BotWeaponUseUtils.BladeStandoff : EngagementDistance);
        }

        if (now >= tactics.NextStrafeMilliseconds)
        {
            var chest = new BotPosition(target.X, target.Y + BotShotUtils.ImpactHeightOf(target.Posture, false), target.Z);
            tactics.StrafeTarget = Random.Shared.NextDouble() < 0.3
                ? destinations.ChooseStrafe(map, new BotPosition(body.X, body.Y, body.Z), chest, BotShotUtils.EyeHeightOf(body))
                : null;
            tactics.NextStrafeMilliseconds = now + Random.Shared.Next(StrafeMinimumMilliseconds, StrafeMaximumMilliseconds);
        }

        if (tactics.StrafeTarget is { } strafe && Reached(body, strafe, within: 200f))
        {
            tactics.StrafeTarget = null;
        }

        return tactics.StrafeTarget;
    }
}
