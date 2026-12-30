using Mgo2Server.GameplayServer.Combat;
using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The damage half of the bot simulation: what a blow takes off a bot, what a
/// stun does instead, and the death the room owes a kill-feed record for.
/// </summary>
/// <remarks>
/// Split out of <c>BotSimulationService.cs</c> to keep both files inside the
/// repository's size limit; the tick that aims and fires is there.
/// </remarks>
public sealed partial class BotSimulationService
{
    /// <summary>
    /// Takes a hit a client wrote against a bot.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A hit is applied whether or not the room can name the shooter.</b> The
    /// blow's health is the victim's business; only the credit needs a name. A host
    /// that dropped the whole record when its roster had no entry for the reporting
    /// endpoint left the bot at full health through every ordinary shot, so the only
    /// hit that ever put a body down was the one whose damage word is the whole bar
    /// — the headshot — which is exactly the report this fixes.
    /// </para>
    /// <para>
    /// <b>A stun takes stamina and no health.</b> The record's points are the part of
    /// the victim's stun bar the blow spends; a word decoded as health instead killed
    /// the actor it had just been told was knocked out, and announced a kill for a
    /// stun. The same holds for a CQC impact, a sleeping device's blast and the short
    /// stun stab. The bar is given back when the stun ends.
    /// </para>
    /// </remarks>
    /// <param name="hit">The hit as decoded.</param>
    /// <param name="shooterSlot">
    /// Slot the kill is credited to, or <c>null</c> when the roster names no peer for
    /// the record. A death nobody is named for is counted and not credited.
    /// </param>
    /// <returns><c>true</c> when the hit named one of the room's bots.</returns>
    public bool NoteIncomingDamage(DamageHit hit, byte? shooterSlot)
    {
        ArgumentNullException.ThrowIfNull(hit);

        if (Bodies().FirstOrDefault(candidate => candidate.SessionSlot == hit.VictimSlot) is not { } body)
        {
            return false;
        }

        var now = GameClockUtils.NowMilliseconds;

        // A body whose death is already on its way takes nothing more: to the
        // client that killed it, it is down (`BotSimulationService.PendingDeaths`).
        if (body.DeathPending)
        {
            return true;
        }

        // The blow that kills waits for its echo, with the body as it was: the
        // reference writes the victim alive until then, and its echo is the
        // headshot the client draws (`BotSimulationService.PendingDeaths`).
        if (!hit.IsKnockout && Wound(body, hit.Damage, hit.TakesWholeBar).Fatal)
        {
            HoldDeath(body, ActorKillUtils.CreditSlot(shooterSlot), hit.IsHeadshot, now, hit.IsLockOn);
            return true;
        }

        // A blow at the head the body survives puts it into a crouch, and any blow
        // turns it on the player who landed it (`BotSimulationService.Crouch`).
        NoteImpact(body, hit, shooterSlot, now);
        if (hit.IsKnockout)
        {
            // **The knock-out family is not one behaviour.** A tranquilliser sleeps
            // an emptied bar, a sleeping device sleeps it for its measured 26 s, and
            // CQC or a knife leaves the stun pose while stamina refills. Reading a
            // dart as a death is what drew a body at health 250 as a corpse.
            var sleeps = hit.SleepsWhenEmpty;
            var stunPose = hit.ShowsStunPose;
            var deviceSleep = hit.IsSleepingDevice;
            Stun(body, hit.Damage, now, sleeps, stunPose, deviceSleep, fromHold: hit.Kind == DamageKind.Cqc);
            return true;
        }

        // Slot zero is this host's own seat, which is not a player of the round: a
        // hit credited to it would put the kill on server-99999's row.
        var killer = ActorKillUtils.CreditSlot(shooterSlot);
        ApplyDamage(body, hit.Damage, killer, hit.TakesWholeBar, hit.IsHeadshot, now, hit.IsLockOn);
        return true;
    }

    /// <summary>
    /// Applies one bot's landed hit by the kind its weapon makes it.
    /// </summary>
    /// <param name="shooter">The bot that fired.</param>
    /// <param name="victim">The bot the hit landed on.</param>
    /// <param name="kind">Whether the hit stuns, sleeps or takes health.</param>
    /// <param name="damage">Health or stamina points it carries.</param>
    /// <param name="headshot">Whether a firearm or dart hit the head.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    private void ApplyBotShot(
        BotBodyState shooter,
        BotBodyState victim,
        BotWeaponKind kind,
        int damage,
        bool headshot,
        long now)
    {
        // A player's killing blow on this body is already on its way.
        if (victim.DeathPending)
        {
            return;
        }

        if (kind is BotWeaponKind.StunDart or BotWeaponKind.StunKnife)
        {
            var staminaBefore = victim.Stamina;
            Stun(
                victim,
                damage,
                now,
                BotWeaponUseUtils.Sleeps(kind),
                BotWeaponUseUtils.ShowsStunPose(kind),
                deviceSleep: false);
            if (staminaBefore > 0 && victim.Stamina == 0)
            {
                knockouts.Enqueue(new BotKill(shooter.SessionSlot, victim.SessionSlot, headshot));
            }

            return;
        }

        ApplyDamage(
            victim,
            damage,
            shooter.SessionSlot,
            kind is BotWeaponKind.LethalKnife || headshot,
            headshot,
            now);
    }

    /// <summary>
    /// Knocks a bot out: it keeps its feet where the blow put it, holds no target
    /// and pulls no trigger until the stun runs out, and its health does not move.
    /// </summary>
    /// <param name="body">The body the blow landed on.</param>
    /// <param name="points">Stamina points the blow spends.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <param name="sleeps">
    /// Whether this blow's family sleeps the body when it empties the bar: the
    /// `0x40` device and the tranquilliser do, CQC and the knife do not.
    /// </param>
    /// <param name="stunPose">
    /// Whether an emptied bar draws the <c>C1 1A</c> stun animation rather than
    /// lying asleep.
    /// </param>
    /// <param name="deviceSleep">
    /// Whether the sleep is the device's measured 26 s rather than the time the
    /// tranquilliser's stamina takes to refill.
    /// </param>
    /// <param name="fromHold">Whether the blow is a CQC hold or impact, which falls as <c>0x0D4</c>.</param>
    public void Stun(
        BotBodyState body,
        int points,
        long now,
        bool sleeps,
        bool stunPose,
        bool deviceSleep,
        bool fromHold = false)
    {
        ArgumentNullException.ThrowIfNull(body);

        if (body.IsDead)
        {
            return;
        }

        // A blow wakes a body out of a magazine's catch: the stun's pose is the one drawn.
        EndMagazineTrap(body);
        var emptied = TakeStamina(body, points, now);
        if (body.StaminaPace == StaminaPace.Practice)
        {
            BotLocomotionService.NoteHit(body, now);
            return;
        }

        // A body that was up when the blow landed falls out of its stance first. A body
        // already down keeps the stance it fell from.
        if (!body.Sleeping && !body.StunAnimation)
        {
            body.KnockOutStance = BotKnockOutMotionUtils.StanceOf(body);
            body.KnockOutFromHold = fromHold;
            // A sleep and a CQC hold have no flinch; a knife stab flinches, then falls.
            var flinch = sleeps || fromHold ? 0 : BotKnockOutMotionUtils.MillisecondsOf(BotKnockOutMotionUtils.FlinchTicks);
            body.KnockOutHitUntilMilliseconds = now + flinch;
            body.KnockOutFallUntilMilliseconds = body.KnockOutHitUntilMilliseconds
                + BotKnockOutMotionUtils.MillisecondsOf(sleeps ? BotKnockOutMotionUtils.SleepFallTicks : BotKnockOutMotionUtils.StunFallTicks);
        }

        // The blow that empties the bar decides what the body is; the shared rule
        // keeps the last such blow's choice for a bot and a player alike. A
        // tranquilliser sleeps until its bar is full; CQC and the knife hold the
        // stun animation for the same recovery time.
        var stunMilliseconds = emptied && stunPose
            ? KnockOutMilliseconds(body, sleeping: false)
            : ActorStunUtils.StunMilliseconds;
        var sleepMilliseconds = KnockOutMilliseconds(body, sleeping: true);
        if (deviceSleep)
        {
            sleepMilliseconds = ActorStaminaRecoveryUtils.DeviceSleepMilliseconds(sleepMilliseconds, body.StaminaPace);
        }

        var stun = ActorStunUtils.Apply(
            body.Stamina,
            body.Sleeping,
            sleeps,
            now,
            body.StunnedUntilMilliseconds,
            body.SleepUntilMilliseconds,
            stunMilliseconds,
            sleepMilliseconds);
        if (stun.Sleeping && !body.Sleeping)
        {
            body.Downs++;
        }

        body.Sleeping = stun.Sleeping;
        body.StunnedUntilMilliseconds = stun.StunnedUntilMilliseconds;
        body.SleepUntilMilliseconds = stun.SleepUntilMilliseconds;
        body.StunAnimation = emptied && stunPose && !stun.Sleeping;

        // The knock-out lands now, before the hit beat's actor block is built.
        body.Moving = false;
        body.TargetSlot = BotBodyState.NoTarget;
        body.ShotThisBeat = false;

        BotLocomotionService.NoteHit(body, now);

        // A stun takes the body up for as long as it lasts, rather than the two
        // hundred milliseconds a wound does.
        body.BurstRemaining = 0;
        body.HitReacting = true;
        body.HitReactUntilMilliseconds = body.StunnedUntilMilliseconds;
        if (stun.Sleeping)
        {
            body.HitReacting = false;
            body.HitReactUntilMilliseconds = 0;
        }
        logger.LogDebug(
            "Bot in slot {BotSlot} was stunned with {Stamina} stamina and gets up in {StunMilliseconds} ms",
            body.SessionSlot,
            body.Stamina,
            body.StunnedUntilMilliseconds - now);
    }

    /// <summary>Ends a stun, leaving whatever stamina came back.</summary>
    /// <param name="body">The body whose stun has expired.</param>
    public void EndStun(BotBodyState body)
    {
        body.StunnedUntilMilliseconds = 0;
        body.StunAnimation = false;
        body.ThrownDown = false;
        body.NextVitalsMilliseconds = 0;
    }

    /// <summary>
    /// How long a corpse keeps naming the slot that put it down, in milliseconds.
    /// </summary>
    /// <remarks>
    /// The feed rides the death's own beat (`FeedDelayMilliseconds` is zero), and
    /// the working host names the killer across the whole second around it: its
    /// victim slot 13 writes <c>44 0b 01 …</c> from t+152.78 until the
    /// <c>09 0b 0d</c> feed at t+153.85. One second spans that with room for a
    /// dropped beat, and is short enough that the body stands again long before its
    /// <see cref="RespawnMilliseconds"/> respawn.
    /// </remarks>
    public const int KillerNamedMilliseconds = 1_000;

    /// <summary>
    /// Records a death the room owes a kill-feed record for, which is what a hit on
    /// a player leaves behind when the health it takes is the last of it.
    /// </summary>
    /// <param name="killerSlot">Slot the kill is credited to, or zero for nobody.</param>
    /// <param name="victimSlot">Slot that went down.</param>
    /// <param name="headshot">Whether the blow that ended it was a headshot.</param>
    /// <param name="lockOn">Whether the blow that ended it was landed with lock-on.</param>
    public void NoteKill(byte killerSlot, byte victimSlot, bool headshot = false, bool lockOn = false) =>
        kills.Enqueue(new BotKill(killerSlot, victimSlot, headshot, lockOn));

    /// <summary>
    /// Takes the deaths the room owes a kill-feed record for, oldest first.
    /// </summary>
    /// <returns>One entry per player that went down since the last call.</returns>
    public IReadOnlyList<BotKill> DrainKills()
    {
        var taken = new List<BotKill>();
        while (kills.Count > 0)
        {
            taken.Add(kills.Dequeue());
        }

        return taken;
    }

    /// <summary>Takes the knock-outs one bot has landed on another, oldest first.</summary>
    /// <returns>The knock-outs, in the form of <see cref="BotKill"/>.</returns>
    public IReadOnlyList<BotKill> DrainKnockouts()
    {
        BotKill[] taken = [.. knockouts];
        knockouts.Clear();
        return taken;
    }

    /// <summary>
    /// Takes health off a bot, and puts it down when it runs out.
    /// </summary>
    /// <param name="body">The body the hit landed on.</param>
    /// <param name="damage">Health points it takes.</param>
    /// <param name="killerSlot">Slot the death is credited to, or zero for nobody.</param>
    /// <param name="takesWholeBar">Whether the blow ends the body whatever it held.</param>
    /// <param name="headshot">Whether the blow is a headshot.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <param name="lockOn">Whether the blow was landed with lock-on.</param>
    /// <returns><c>true</c> when the hit was the last of the body's health.</returns>
    private bool ApplyDamage(
        BotBodyState body,
        int damage,
        byte killerSlot,
        bool takesWholeBar,
        bool headshot,
        long now,
        bool lockOn = false)
    {
        if (body.IsDead)
        {
            return false;
        }

        // A wound or a death is drawn in its own pose, not the magazine's catch.
        EndMagazineTrap(body);
        var change = Wound(body, damage, takesWholeBar);
        body.HealthRefill.NoteWound(now);
        body.Health = change.Health;
        if (!change.Fatal)
        {
            BotLocomotionService.NoteHit(body, now);
            return false;
        }

        // A body that dies in someone's grab is nobody's held actor any more: its
        // corpse record must not keep the hold's aim form, which names no target.
        body.HeldUntilMilliseconds = 0;
        body.HeldBySlot = BotBodyState.NoTarget;

        kills.Enqueue(new BotKill(killerSlot, body.SessionSlot, headshot, lockOn));
        body.Downs++;
        body.RespawnMilliseconds = now + RespawnMilliseconds;
        body.StunnedUntilMilliseconds = 0;

        // The body turns on the actor that put it down, so the record it writes
        // next still names shooter and victim of each other (BotDeathUtils).
        BotDeathUtils.NoteDeath(body, killerSlot, Bodies());

        // The shooter keeps naming the body it put down for as long as the victim
        // does: every `09 <killer> <victim>` in the working capture lands with the
        // killer's state still on the victim, and a killer that re-targets within
        // the feed's delay leaves the client no record naming both actors.
        if (Bodies().FirstOrDefault(other => other.SessionSlot == killerSlot) is { } shooter)
        {
            shooter.KillAimSlot = body.SessionSlot;
            shooter.KillAimUntilMilliseconds = now + KillerNamedMilliseconds;
            shooter.TargetSlot = body.SessionSlot;
            shooter.AimX = body.X;
            shooter.AimY = body.Y + BotLocomotionService.AimHeight;
            shooter.AimZ = body.Z;
        }
        logger.LogDebug(
            "Bot in slot {BotSlot} went down",
            body.SessionSlot);
        return true;
    }

    /// <summary>Every body the simulation holds.</summary>
    /// <returns>The bodies, which is how a hit by slot is placed on a bot.</returns>
    private IReadOnlyList<BotBodyState> Bodies() => locomotion.Bodies;
}
