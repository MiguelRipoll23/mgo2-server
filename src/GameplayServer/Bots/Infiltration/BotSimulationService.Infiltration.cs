using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The infiltrator: it stuns, by weapon, trap and CQC hold, and kills with the stun knife
/// and the cut throat alone. An enemy that has not seen it is walked up to from behind, or
/// waited out in the cardboard box.
/// </summary>
public sealed partial class BotSimulationService
{
    /// <summary>
    /// The actors a bot may take for a target: a sleeping bot is an infiltrator's alone, and
    /// a knocked-out enemy is nobody's to an infiltrator without a knife to kill it with.
    /// </summary>
    private static IReadOnlyList<BotActorView> SeenBy(BotParticipant bot, BotBodyState body, IReadOnlyList<BotActorView> actors)
    {
        if (bot.Role != BotRole.Infiltrator)
        {
            return actors.Any(actor => actor.IsSleepingBot) ? [.. actors.Where(actor => !actor.IsSleepingBot)] : actors;
        }

        return body.Infiltration.Loadout.CarriesKnife || !actors.Any(actor => actor.IsKnockedOut)
            ? actors
            : [.. actors.Where(actor => !actor.IsKnockedOut)];
    }

    /// <summary>Ends an infiltrator's move once a blow, a hold or the round's end takes it out of it.</summary>
    private void DropInfiltrationWhenOut(BotBodyState body, bool canAct, long now)
    {
        var state = body.Infiltration;
        if (canAct && !body.IsDead && !body.Sleeping && !body.HitReacting && body.StunnedUntilMilliseconds <= now
            && body.HeldUntilMilliseconds <= now && body.MagazineTrapStartedMilliseconds == 0
            && body.Tactics.Action == Rules.RuleBotAction.None && !body.Tactics.Outage.IsActive(now))
        {
            return;
        }

        if (state.GrabCaught)
        {
            ReleaseGrabsBy(body.SessionSlot);
        }

        if (state.WearsBox)
        {
            state.NextBoxMilliseconds = now + BotInfiltrationUtils.BoxPauseMilliseconds;
        }

        state.Stop();
    }

    /// <summary>Carries on with a hold or a trap already begun.</summary>
    /// <returns>The tick, or null when the bot is free.</returns>
    private BotAdvance? ContinueInfiltration(BotBodyState body, IReadOnlyList<BotActorView> actors, long now)
    {
        var state = body.Infiltration;
        if (state.GrabbedSlot != BotBodyState.NoTarget)
        {
            return ContinueGrab(body, actors, now);
        }

        if (state.IsPlacingTrap)
        {
            return ContinueTrap(body, now);
        }

        if (now < state.GrabReleaseUntilMilliseconds)
        {
            StandStill(body);
            return new BotAdvance(body, false, null);
        }

        if (state.HeldSlotOnWire is not null)
        {
            state.HeldSlotOnWire = null;
            state.Motion = null;
        }

        return null;
    }

    /// <summary>What an infiltrator does about the enemy it has found, or without one.</summary>
    /// <returns>The tick, or null to fight or walk as any bot does.</returns>
    private BotAdvance? Infiltrate(
        BotParticipant bot,
        BotBodyState body,
        int map,
        int rule,
        BotActorView? target,
        BotOrder? order,
        IReadOnlyList<BotActorView> actors,
        bool isFree,
        long now)
    {
        var state = body.Infiltration;
        body.Weapon = state.Loadout.Weapon;
        var isUrgent = order is { IsUrgent: true };
        if (state.WearsBox)
        {
            if (!isUrgent && StaysHidden(body, target, now))
            {
                StandStill(body);
                return new BotAdvance(body, false, null);
            }

            state.BoxStartedMilliseconds = 0;
            state.NextBoxMilliseconds = now + BotInfiltrationUtils.BoxPauseMilliseconds;
            state.Motion = null;
        }

        if (target is null)
        {
            return isFree && BeginTrap(body, map, now) ? ContinueTrap(body, now) : null;
        }

        Track(body.Tactics, difficulty.ProfileOf(bot.CharacterId), target, now);
        var distance = BotEngagementUtils.Distance(body, target);
        if (target.IsKnockedOut)
        {
            return Finish(bot, body, map, rule, target, distance, now);
        }

        if (CanGrab(body, target, distance, now))
        {
            state.GrabbedSlot = target.SessionSlot;
            state.GrabStartedMilliseconds = now;
            state.GrabCuts = state.Loadout.CarriesKnife && Random.Shared.Next(2) == 0;
            state.GrabCaught = false;
            state.GrabLandedMilliseconds = 0;
            return ContinueGrab(body, actors, now);
        }

        // Near enough to take hold of, it goes for the hold before its weapon.
        if (!isUrgent && distance <= BotInfiltrationUtils.ChargeDistance && MayGrab(body, target, now)
            && Approach(bot, body, map, rule, target, BotInfiltrationUtils.ApproachStandoff, now) is { } charge)
        {
            return charge;
        }

        var isUnarmed = body.Weapon == WeaponIdentifier.None;
        if (!isUrgent && !BotInfiltrationUtils.IsSeenBy(body, target, now))
        {
            if (!BotInfiltrationUtils.IsFacedBy(body, target))
            {
                if (distance <= BotInfiltrationUtils.SneakDistance
                    && Approach(bot, body, map, rule, target, BotInfiltrationUtils.ApproachStandoff, now) is { } sneaking)
                {
                    return sneaking;
                }
            }
            else if (distance > BotInfiltrationUtils.BoxGivenAwayDistance && now >= state.NextBoxMilliseconds)
            {
                state.BoxStartedMilliseconds = now;
                state.Motion = ActorMotion.BoxStill;
                StandStill(body);
                return new BotAdvance(body, false, null);
            }
        }

        return isUnarmed && !isUrgent
            ? Approach(bot, body, map, rule, target, BotInfiltrationUtils.ApproachStandoff, now)
            : null;
    }

    /// <summary>Whether a bot in its box sits on: nobody has found it, and somebody is still there to hide from.</summary>
    private static bool StaysHidden(BotBodyState body, BotActorView? enemy, long now)
    {
        if (now - body.Infiltration.BoxStartedMilliseconds >= BotInfiltrationUtils.BoxMilliseconds
            || now < body.Tactics.ThreatUntilMilliseconds)
        {
            return false;
        }

        if (enemy is null)
        {
            return now - body.Tactics.LastSeenMilliseconds < BotInfiltrationUtils.BoxLostMilliseconds;
        }

        // A player's look alone does not find a bot that is in the box already.
        var distance = BotEngagementUtils.Distance(body, enemy);
        return distance > BotInfiltrationUtils.GrabReach
            && !(enemy.IsBot && enemy.TargetSlot == body.SessionSlot)
            && !enemy.IsKnockedOut
            && (distance > BotInfiltrationUtils.SneakDistance || BotInfiltrationUtils.IsFacedBy(body, enemy));
    }

    /// <summary>Kills a knocked-out enemy with the knife, walking up to it first.</summary>
    private BotAdvance? Finish(
        BotParticipant bot,
        BotBodyState body,
        int map,
        int rule,
        BotActorView target,
        float distance,
        long now)
    {
        var state = body.Infiltration;
        body.Weapon = WeaponIdentifier.Knife;
        if (distance > BotWeaponUseUtils.BladeStandoff || !BotInfiltrationUtils.IsOnFloorOf(body, target))
        {
            if (Approach(bot, body, map, rule, target, BotInfiltrationUtils.ApproachStandoff, now) is { } approach)
            {
                return approach;
            }

            // No way leads to it. It is down already, so there is nothing more to do to it.
            StandStill(body);
            return new BotAdvance(body, false, null);
        }

        StandStill(body);
        body.TargetSlot = target.SessionSlot;
        body.Yaw = BotEngagementUtils.Bearing(body, target);
        AimAt(body, target);
        if (now < state.NextStabMilliseconds || now < body.Tactics.ReactionUntilMilliseconds)
        {
            return new BotAdvance(body, false, null);
        }

        state.NextStabMilliseconds = now + BotInfiltrationUtils.StabPauseMilliseconds;
        body.ShotThisBeat = true;
        body.StruckThisBeat = true;
        body.LastShotMilliseconds = now;
        if (target.IsBot)
        {
            if (Bodies().FirstOrDefault(other => other.SessionSlot == target.SessionSlot) is not { IsDead: false } victim)
            {
                return new BotAdvance(body, false, null);
            }

            ApplyBotShot(body, victim, BotWeaponKind.LethalKnife, BotBodyState.MaximumVitals, headshot: false, now);
        }

        var shot = BotShotUtils.Build(
            body, target, BotBodyState.MaximumVitals, (byte)WeaponIdentifier.Knife, headshot: false) with
        {
            Kind = BotWeaponKind.LethalKnife,
            Landed = true,
        };
        return new BotAdvance(body, true, shot);
    }

    /// <summary>Walks up to an enemy at a run, with no weapon raised.</summary>
    /// <returns>The tick, or null when no way leads there.</returns>
    private BotAdvance? Approach(
        BotParticipant bot,
        BotBodyState body,
        int map,
        int rule,
        BotActorView target,
        float standoff,
        long now)
    {
        var destination = BotEngagementUtils.Standoff(body, target, standoff);
        StandStill(body, keepsRoute: true);
        locomotion.PlanRoute(bot, body, map, rule, destination, now);
        if (IsRouteSpent(body, destination) && BotEngagementUtils.Distance(body, target) > standoff * 2f)
        {
            return null;
        }

        locomotion.Step(body, map, now);
        if (!body.Moving && body.Hop is null)
        {
            body.Yaw = BotEngagementUtils.Bearing(body, target);
        }

        return new BotAdvance(body, false, null);
    }

    private static void StandStill(BotBodyState body, bool keepsRoute = false)
    {
        body.Moving = false;
        body.TargetSlot = BotBodyState.NoTarget;
        body.ShotThisBeat = false;
        body.BurstRemaining = 0;
        body.WasFiring = false;
        if (!keepsRoute)
        {
            body.ClearRoute();
        }
    }
}
