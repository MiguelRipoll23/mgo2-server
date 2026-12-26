using Mgo2Server.GameplayServer.Combat;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// How a bot aims and fires at the enemy it holds: split from the tick so each
/// file stays inside the repository's size limit.
/// </summary>
public sealed partial class BotSimulationService
{
    /// <summary>
    /// Share of the misses a bot fires at a bot that pass close enough to its head
    /// to put it down into a crouch.
    /// </summary>
    private const double HighMissShare = 0.35;

    /// <summary>
    /// Aims at the enemy a bot holds and, when its reaction and its trigger allow,
    /// fires a round that lands if the gun is on it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A new enemy is not shot on the beat it is seen.</b> A real player opens
    /// fire 0.9 to 3 s after its target comes into continuous line of sight, and the
    /// bot waits as long (<see cref="BotMarksmanshipUtils.ReactionMilliseconds"/>);
    /// its aim closes in the longer it holds it, so a player who breaks
    /// line of sight and comes back is met by a fresh, wide aim.
    /// </para>
    /// <para>
    /// <b>A round that misses is still a round.</b> The beat writes the trigger and
    /// the magazine spends it, with the gun drawn wide of the enemy; only a round that
    /// lands writes a damage record. A
    /// miss at a bot can pass by its head, and that bot takes cover in a crouch
    /// (<see cref="NoteNearHead"/>).
    /// </para>
    /// </remarks>
    /// <param name="body">The bot's body.</param>
    /// <param name="profile">The bot's difficulty.</param>
    /// <param name="target">The enemy it holds.</param>
    /// <param name="canShoot">Whether the room lets it fire this beat.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>Whether it holds its trigger, and the hit it landed.</returns>
    private (bool Firing, BotShot? Shot) Engage(
        BotBodyState body,
        BotDifficultyProfile profile,
        BotActorView target,
        bool canShoot,
        long now)
    {
        var tactics = body.Tactics;
        body.TargetSlot = target.SessionSlot;
        Track(tactics, profile, target, now);

        var settle = BotMarksmanshipUtils.Settle(now - tactics.OnTargetSinceMilliseconds);
        var spread = BotSkillUtils.AimSpread(profile, target, BotMarksmanshipUtils.AimSpread(settle));
        var distance = BotEngagementUtils.Distance(body, target);

        // A blade reaches or it does not; a bullet or a dart lands when the line of fire
        // crosses the body, which a surer aim does more often (BotAimJitterUtils).
        var weaponKind = BotWeaponUseUtils.KindOf(body.Weapon);
        var lands = true;
        if (weaponKind is BotWeaponKind.StunKnife or BotWeaponKind.LethalKnife)
        {
            AimAt(body, target);
        }
        else
        {
            var error = tactics.AimError ??= BotAimJitterUtils.Draw();
            var chance = BotSkillUtils.HitChance(
                profile,
                target,
                BotMarksmanshipUtils.HitChance(
                    distance,
                    settle,
                    body.Moving,
                    tactics.Crouched,
                    tactics.TargetSpeed,
                    target.Posture));
            var side = BotAimJitterUtils.SideInHalfWidths(error.Side, chance);
            lands = MathF.Abs(side) <= 1f;
            AimAt(
                body,
                target,
                BotAimJitterUtils.SideOffset(side, target.Posture, distance),
                BotAimJitterUtils.UpOffset(error.Up, spread, distance));
        }

        // The trigger, not the hit: it is held once the reaction has passed and
        // the enemy is in reach, and the rounds land where the gun points.
        // Every round writes its own `0x46` fire beat below; a beat with no round
        // behind it would spend the magazine on a shot nobody fired.
        var firing = canShoot && distance <= BotWeaponUseUtils.ReachOf(body.Weapon) && now >= tactics.ReactionUntilMilliseconds;

        if (!canShoot || !BotBurstUtils.Ready(body, firing, now))
        {
            return (firing, null);
        }

        body.ShotThisBeat = true;
        body.LastShotMilliseconds = now;

        // The gun moves on from the next beat, so this round's beat shows where it went.
        tactics.AimError = BotAimJitterUtils.Next(tactics.AimError ?? BotAimJitterUtils.Draw());
        var victim = target.IsBot
            ? Bodies().FirstOrDefault(other => other.SessionSlot == target.SessionSlot)
            : null;
        if (!lands)
        {
            if (victim is not null && Random.Shared.NextDouble() < HighMissShare)
            {
                NoteNearHead(victim, body.SessionSlot, now);
            }

            return (firing, null);
        }

        // Raiden's blade stops the round on his guard: it is fired and hurts nobody. A
        // player's round stops on the plates its own client draws; this one is the host's.
        if (target.IsGuarding && CharacterBladeUtils.Stops(weaponKind, BotEngagementUtils.Bearing(body, target), target.Yaw))
        {
            return (firing, null);
        }

        // The weapon's kind decides the record and the effect: a bullet or a dart
        // can be a headshot, while a blade writes its own subtype.
        var headshot = BotWeaponUseUtils.CanHeadshot(weaponKind)
            && Random.Shared.NextDouble() < BotSkillUtils.HeadshotChance(
                profile,
                target,
                BotMarksmanshipUtils.HeadshotChance(settle, tactics.TargetSpeed))
            && !(target.ShrugsOffHeadshots && Random.Shared.NextDouble() < 0.5);
        var damage = BotWeaponUseUtils.DamageOf(body.Weapon, headshot);

        // A blow a body can take, or a shot at one already down. The second is not a
        // hit and is not written as one: the reference's records all name a living
        // actor, and one written on a zero slot revives the body on the client, which
        // then shoots an actor this host drops every bullet on (`BotShot.Landed`).
        var landed = !target.IsBot || victim is { IsDead: false };
        if (landed && victim is not null)
        {
            ApplyBotShot(body, victim, weaponKind, damage, headshot, now);
            NoteThreat(victim, body.SessionSlot, now);
        }

        body.StruckThisBeat = landed;
        var shot = BotShotUtils.Build(body, target, damage, (byte)body.Weapon, headshot) with
        {
            Kind = weaponKind,
            Landed = landed,
        };
        return (firing, shot);
    }

    /// <summary>
    /// Puts a bot's aim point on an enemy's body, or off it by where its aim strays.
    /// </summary>
    /// <remarks>
    /// The point is beside the body and not where the hit lands short of it
    /// (<see cref="BotShotUtils.ImpactPoint"/>): the client draws the gun from the
    /// shoulder through this point, so a nearer one crosses the line to the enemy.
    /// Real players' points lie within a few tenths of the body they hit.
    /// </remarks>
    /// <param name="body">The aiming body.</param>
    /// <param name="target">The enemy.</param>
    /// <param name="side">How far across the line of fire the point lies, in units.</param>
    /// <param name="up">How far above the enemy's chest it lies, in units.</param>
    private static void AimAt(BotBodyState body, BotActorView target, float side = 0f, float up = 0f)
    {
        var deltaX = target.X - body.X;
        var deltaZ = target.Z - body.Z;
        var distance = MathF.Max(1f, MathF.Sqrt((deltaX * deltaX) + (deltaZ * deltaZ)));
        body.AimX = target.X + (deltaZ / distance * side);
        body.AimY = target.Y + BotShotUtils.ImpactHeightOf(target.Posture, false) + up;
        body.AimZ = target.Z - (deltaX / distance * side);
    }

    /// <summary>
    /// Keeps a reloading or recovering bot turned to the enemy it was fighting for as
    /// long as it sees it, so its next round does not start from a stale heading.
    /// </summary>
    /// <param name="body">The bot's body.</param>
    /// <param name="map">The round's map.</param>
    /// <param name="actors">Every actor in the room.</param>
    private void FaceHeldEnemy(BotBodyState body, int map, IReadOnlyList<BotActorView> actors)
    {
        var enemy = actors.FirstOrDefault(actor => actor.SessionSlot == body.Tactics.AcquiredSlot);
        var eye = new BotPosition(body.X, body.Y + BotShotUtils.EyeHeightOf(body), body.Z);
        if (enemy is null || !Sees(map, eye, enemy))
        {
            return;
        }

        AimAt(body, enemy);
        body.Yaw = BotEngagementUtils.Bearing(body, enemy);
    }
}
