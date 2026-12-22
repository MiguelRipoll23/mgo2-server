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
    /// fires a round that lands on a chance.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A new enemy is not shot on the beat it is seen.</b> A real player opens
    /// fire 0.9 to 3 s after its target comes into continuous line of sight, and the
    /// bot waits as long (<see cref="BotMarksmanshipUtils.ReactionMilliseconds"/>);
    /// its aim point wanders less the longer it holds it, so a player who breaks
    /// line of sight and comes back is met by a fresh, wide aim.
    /// </para>
    /// <para>
    /// <b>A round that misses is still a round.</b> The beat writes the trigger and
    /// the magazine spends it; only a round that lands writes a damage record. A
    /// miss at a bot can pass by its head, and that bot takes cover in a crouch
    /// (<see cref="NoteNearHead"/>).
    /// </para>
    /// </remarks>
    /// <param name="body">The bot's body.</param>
    /// <param name="target">The enemy it holds.</param>
    /// <param name="canShoot">Whether the room lets it fire this beat.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>Whether it holds its trigger, and the hit it landed.</returns>
    private (bool Firing, BotShot? Shot) Engage(BotBodyState body, BotActorView target, bool canShoot, long now)
    {
        var tactics = body.Tactics;
        body.TargetSlot = target.SessionSlot;
        Track(tactics, target, now);

        var settle = BotMarksmanshipUtils.Settle(now - tactics.OnTargetSinceMilliseconds);
        var spread = BotMarksmanshipUtils.AimSpread(settle);
        var distance = BotEngagementUtils.Distance(body, target);

        // The state record names the point the hit lands on (BotShotUtils), and the
        // point wanders less as the aim settles (BotAimJitterUtils).
        var (impactX, impactZ) = BotShotUtils.ImpactPoint(body.X, body.Z, target.X, target.Z);
        body.AimX = impactX + (BotAimJitterUtils.Horizontal() * spread);
        body.AimY = target.Y + BotShotUtils.ImpactHeightOf(target.Posture, false) + (BotAimJitterUtils.Vertical() * spread);
        body.AimZ = impactZ + (BotAimJitterUtils.Horizontal() * spread);

        // The trigger, not the hit: it is held once the reaction has passed and
        // the enemy is in reach, and the rounds land on a chance below.
        // Every round writes its own `0x47` fire beat below; a beat with no round
        // behind it would spend the magazine on a shot nobody fired.
        var firing = canShoot && distance <= ShotRange && now >= tactics.ReactionUntilMilliseconds;

        if (!canShoot || !BotBurstUtils.Ready(body, firing, now))
        {
            return (firing, null);
        }

        // Every round of a burst rides its own fire beat, which is what the
        // recorded `0x47` records beside a run of hits are.
        body.ShotThisBeat = true;
        var weaponKind = BotWeaponUseUtils.KindOf(body.Weapon);
        var victim = target.IsBot
            ? Bodies().FirstOrDefault(other => other.SessionSlot == target.SessionSlot)
            : null;

        // A blade reaches or it does not; a bullet or a dart lands on a chance.
        var lands = weaponKind is BotWeaponKind.StunKnife or BotWeaponKind.LethalKnife
            || Random.Shared.NextDouble() < BotMarksmanshipUtils.HitChance(
                distance,
                settle,
                body.Moving,
                tactics.Crouched,
                tactics.TargetSpeed,
                target.Posture);
        if (!lands)
        {
            if (victim is not null && Random.Shared.NextDouble() < HighMissShare)
            {
                NoteNearHead(victim, body.SessionSlot, now);
            }

            return (firing, null);
        }

        // The weapon's kind decides the record and the effect: a bullet or a dart
        // can be a headshot, while a blade writes its own subtype.
        var headshot = BotWeaponUseUtils.CanHeadshot(weaponKind)
            && Random.Shared.NextDouble() < BotMarksmanshipUtils.HeadshotChance(settle, tactics.TargetSpeed);
        var damage = BotWeaponUseUtils.DamageOf(weaponKind, headshot);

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

        var shot = BotShotUtils.Build(body, target, damage, (byte)body.Weapon, headshot) with
        {
            Kind = weaponKind,
            Landed = landed,
        };
        return (firing, shot);
    }
}
