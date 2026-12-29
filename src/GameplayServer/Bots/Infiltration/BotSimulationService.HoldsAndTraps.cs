using Mgo2Server.GameplayServer.Gameplay;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// An infiltrator's CQC hold, from the reach to the choke or the cut, and the setting down
/// of its traps.
/// </summary>
/// <remarks>
/// A bot in the hold is moved, choked and killed as one in a player's hold is
/// (<see cref="GrabSlot"/>). A player's body is its own client's: the client reads the held
/// slot at the end of the holder's position record, as it does another player's, and plays
/// the captured body itself (<c>PlayerCqc_SelectStateFromMotion</c>, ELF <c>0x85ab10</c>).
/// It does so for whoever the record names, at any distance, unless the player is in another
/// hold already; a client that does not answer is let go unharmed.
/// </remarks>
public sealed partial class BotSimulationService
{
    private bool CanGrab(BotBodyState body, BotActorView target, float distance, long now) =>
        distance <= BotInfiltrationUtils.GrabReach && MayGrab(body, target, now);

    private bool MayGrab(BotBodyState body, BotActorView target, long now) =>
        now >= body.Infiltration.NextGrabMilliseconds
        && now >= body.Tactics.ReactionUntilMilliseconds
        && target.Posture == ActorPosture.Standing
        && !BotInfiltrationUtils.IsCaptured(target.Motion)
        && BotInfiltrationUtils.IsOnFloorOf(body, target)
        && !IsHeldByAnother(target.SessionSlot, body.SessionSlot);

    private bool IsHeldByAnother(byte slot, byte holder) =>
        Bodies().Any(other =>
            (other.SessionSlot == slot && other.HeldBySlot != BotBodyState.NoTarget && other.HeldBySlot != holder)
            || (other.SessionSlot != holder && other.Infiltration.GrabbedSlot == slot));

    private BotAdvance ContinueGrab(BotBodyState body, IReadOnlyList<BotActorView> actors, long now)
    {
        var state = body.Infiltration;
        var elapsed = now - state.GrabStartedMilliseconds;
        StandStill(body);
        if (actors.FirstOrDefault(actor => actor.SessionSlot == state.GrabbedSlot) is not { IsProtected: false } victim
            || (state.GrabLandedMilliseconds != 0
                && now - state.GrabLandedMilliseconds >= BotInfiltrationUtils.LandedMilliseconds))
        {
            return LetGo(body, now);
        }

        state.Motion = BotInfiltrationUtils.GrabMotionAt(elapsed, state.GrabCuts);
        if (elapsed < BotInfiltrationUtils.ReachMilliseconds)
        {
            body.Yaw = BotEngagementUtils.Bearing(body, victim);
            return new BotAdvance(body, false, null);
        }

        var distance = BotEngagementUtils.Distance(body, victim);
        var missed = !state.GrabCaught
            && (distance > BotInfiltrationUtils.CatchReach || IsHeldByAnother(victim.SessionSlot, body.SessionSlot));
        var unanswered = !victim.IsBot && state.GrabLandedMilliseconds == 0
            && elapsed >= BotInfiltrationUtils.AnswerMilliseconds
            && (!BotInfiltrationUtils.IsCaptured(victim.Motion) || distance > BotInfiltrationUtils.CatchReach);
        if (missed || unanswered)
        {
            return LetGo(body, now);
        }

        if (!state.GrabCaught)
        {
            state.GrabCaught = true;
            body.Yaw = BotEngagementUtils.Bearing(body, victim);
            logger.LogDebug("Bot in slot {BotSlot} caught slot {VictimSlot} in a hold", body.SessionSlot, victim.SessionSlot);
        }

        state.HeldSlotOnWire = victim.SessionSlot;
        var grab = new CqcGrab(
            victim.SessionSlot,
            state.Motion.Value,
            BotActorRecordUtils.ToTenths(body.X),
            BotActorRecordUtils.ToTenths(body.Y + BotPositionBodiesUtils.WireHeightOffset),
            BotActorRecordUtils.ToTenths(body.Z),
            body.Yaw);
        var outcome = victim.IsBot
            ? GrabSlot(grab, body.SessionSlot, Combat.CqcStrengthUtils.Extended, now)
            : state.GrabLandedMilliseconds != 0
                ? BotGrabOutcome.Held
                : BotInfiltrationUtils.PlayerOutcomeAt(elapsed, state.GrabCuts);
        if (outcome == BotGrabOutcome.None)
        {
            return LetGo(body, now);
        }

        if (outcome != BotGrabOutcome.Held)
        {
            state.GrabLandedMilliseconds = now;
        }

        return new BotAdvance(body, false, null) { Grab = new BotGrabEffect(grab, outcome) };
    }

    private BotAdvance LetGo(BotBodyState body, long now)
    {
        var state = body.Infiltration;
        var caught = state.GrabCaught;
        if (caught)
        {
            ReleaseGrabsBy(body.SessionSlot);
        }

        state.Stop();
        state.NextGrabMilliseconds = now + BotInfiltrationUtils.GrabPauseMilliseconds;
        if (caught)
        {
            state.Motion = ActorMotion.CqcRelease;
            state.HeldSlotOnWire = BotBodyState.NoTarget;
            state.GrabReleaseUntilMilliseconds = now + BotInfiltrationUtils.ReleaseMilliseconds;
        }

        return new BotAdvance(body, false, null);
    }

    /// <summary>Starts to set a trap down, when the bot has one left and its last one is far enough off.</summary>
    private bool BeginTrap(BotBodyState body, int map, long now)
    {
        var state = body.Infiltration;
        if (state.TrapsLeft == 0)
        {
            return false;
        }

        if (state.NextTrapMilliseconds == 0)
        {
            state.NextTrapMilliseconds = now + Random.Shared.Next(6_000, 15_000);
        }

        if (now < state.NextTrapMilliseconds
            || (state.TrapPosition is { } last && Reached(body, last, BotInfiltrationUtils.TrapSpacing)))
        {
            return false;
        }

        state.TrapPosition = TrapPointOf(body, map);
        state.TrapStartedMilliseconds = now;
        state.TrapLies = false;
        return true;
    }

    /// <summary>The floor before a bot's feet, or under them where a wall or a ledge is before it.</summary>
    private BotPosition TrapPointOf(BotBodyState body, int map)
    {
        var angle = body.Yaw / 65536f * 2f * MathF.PI;
        var x = body.X + (MathF.Sin(angle) * MagazineTrapUtils.PlacementDistance);
        var z = body.Z + (MathF.Cos(angle) * MagazineTrapUtils.PlacementDistance);
        var here = new BotPosition(body.X, body.Y, body.Z);
        return destinations.BodyHeightAt(map, x, z, body.Y) is { } height
            && MathF.Abs(height - body.Y) <= BotInfiltrationUtils.FloorTolerance
            && destinations.CanSee(map, here, new BotPosition(x, height, z))
                ? new BotPosition(x, height - BotPathfindingService.BodyAboveFloor, z)
                : here with { Y = body.Y - BotPathfindingService.BodyAboveFloor };
    }

    private static BotAdvance ContinueTrap(BotBodyState body, long now)
    {
        var state = body.Infiltration;
        var elapsed = now - state.TrapStartedMilliseconds;
        StandStill(body);
        if (elapsed >= BotInfiltrationUtils.TrapMilliseconds)
        {
            state.TrapStartedMilliseconds = 0;
            state.Motion = null;
            state.NextTrapMilliseconds = now + Random.Shared.Next(12_000, 25_000);
            return new BotAdvance(body, false, null);
        }

        state.Motion = BotInfiltrationUtils.TrapMotionAt(elapsed);
        if (state.TrapLies || elapsed < BotInfiltrationUtils.TrapSetMilliseconds)
        {
            return new BotAdvance(body, false, null);
        }

        state.TrapLies = true;
        state.TrapsLeft--;
        return new BotAdvance(body, false, null)
        {
            Trap = new BotTrapPlacement(state.Loadout.Trap, state.TrapPosition!),
        };
    }
}
