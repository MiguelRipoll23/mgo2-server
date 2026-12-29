using Mgo2Server.GameplayServer.Combat;
using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The player half of the knock-out family: a stun, a CQC impact or a sleeping
/// device takes a player's stamina and not their health.
/// </summary>
/// <remarks>
/// <b>The client draws its own fall; the host keeps the state that says who is
/// down and for how long.</b> A bot's stun lives on <see cref="BotBodyState"/> and
/// stops its aim and trigger; a player has no simulated body, so the same interval
/// is kept here by slot. Reading a stun as health damage is what put the victim
/// down as if it had been shot, which is the stun that did not work.
/// </remarks>
public sealed partial class BotActorPublishService
{
    /// <summary>When each player's knock-out ends, in monotonic milliseconds.</summary>
    private readonly Dictionary<byte, long> humanStunnedUntil = [];

    /// <summary>Slot that knocked each stunned player out, or zero when nobody is named.</summary>
    private readonly Dictionary<byte, byte> humanStunnedBy = [];

    /// <summary>Stamina each player holds after a knock-out, by slot.</summary>
    private readonly Dictionary<byte, short> humanStamina = [];

    /// <summary>When each player's stamina was last ticked, in monotonic milliseconds.</summary>
    private readonly Dictionary<byte, long> humanStaminaTickedAt = [];

    /// <summary>Fractional stamina recovery carried between ticks, out of <see cref="ActorStaminaUtils.CreditPerPoint"/>.</summary>
    private readonly Dictionary<byte, long> humanStaminaCredit = [];

    /// <summary>When each recovering player's vitals may be written again.</summary>
    private readonly Dictionary<byte, long> humanStaminaDue = [];

    /// <summary>When each sleeping player stands up, in monotonic milliseconds.</summary>
    private readonly Dictionary<byte, long> humanSleepUntil = [];

    /// <summary>
    /// Knocks a player out without taking health, and reports whether the record
    /// named a living player.
    /// </summary>
    /// <param name="hit">The knock-out blow, whose subtype decides sleep or stun.</param>
    /// <param name="shooterSlot">Slot the blow is credited to, or <c>null</c> for nobody.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> when a living player holds the slot.</returns>
    public bool StunPlayer(DamageHit hit, byte? shooterSlot, long now)
    {
        var slot = hit.VictimSlot;
        if (HumanMember(slot) is null)
        {
            return false;
        }

        var downMilliseconds = 0;
        if (humanHealth.TryGetValue(slot, out var held) && held <= 0)
        {
            return false;
        }

        var health = humanHealth.GetValueOrDefault(slot, ActorHealthUtils.MaximumHealth);
        var stamina = SpendPlayerStamina(slot, hit.Damage, now);

        // The blow that empties the bar decides what the player is; the shared
        // rule keeps the last such blow's choice for a player and a bot alike.
        // A tranquilliser sleeps until stamina refills, CQC/knife holds the
        // stun pose for the same time, and a device keeps its measured sleep.
        var pace = PlayerPaceOf(slot);
        if (pace == StaminaPace.Practice)
        {
            // Practice knocks nobody out, and the bar's own beat writes what is left.
            return true;
        }

        var emptied = stamina == 0;
        var stunMilliseconds = emptied && hit.ShowsStunPose
            ? KnockOutMillisecondsOf(slot, stamina, sleeping: false)
            : ActorStunUtils.StunMilliseconds;
        var sleepMilliseconds = hit.IsSleepingDevice
            ? ActorStaminaRecoveryUtils.DeviceSleepMilliseconds(KnockOutMillisecondsOf(slot, stamina, sleeping: true), pace)
            : KnockOutMillisecondsOf(slot, stamina, sleeping: true);
        var stun = ActorStunUtils.Apply(
            stamina,
            humanSleepUntil.GetValueOrDefault(slot) > now,
            hit.SleepsWhenEmpty,
            now,
            humanStunnedUntil.GetValueOrDefault(slot),
            humanSleepUntil.GetValueOrDefault(slot),
            stunMilliseconds,
            sleepMilliseconds);
        downMilliseconds = (int)Math.Max(0, stun.StunnedUntilMilliseconds - now);
        if (stun.Sleeping)
        {
            humanSleepUntil[slot] = stun.SleepUntilMilliseconds;
        }
        else
        {
            humanSleepUntil.Remove(slot);
        }

        if (emptied)
        {
            humanKnockedOut.Add(slot);
        }

        humanStunnedUntil[slot] = stun.StunnedUntilMilliseconds;
        humanStunnedBy[slot] = ActorKillUtils.CreditSlot(shooterSlot);

        // The stun bar is stamina, and the damage word is the part of it the
        // blow spends. The reference's body hit (0x41) spends 36 of 250 and its
        // head hit (0x42) spends the whole bar; a vitals record that always
        // wrote 250 is the bar this report says never moved.
        QueueVitals(
            new UdpMessage(
                PlayerVitalsFramesUtils.IdentifierFor(roundState.Generation, slot),
                3,
                BotActorRecordUtils.VitalsAttributeClass,
                [(byte)health, (byte)stamina]),
            now);

        logger.LogDebug(
            "The player in slot {VictimSlot} was knocked out with {Kind} by slot {ShooterSlot} and gets up in {StunMilliseconds} ms",
            slot,
            hit.Kind,
            shooterSlot,
            downMilliseconds);
        return true;
    }

    /// <summary>
    /// The records one bot's stun weapon writes on a player: its hit, while
    /// <see cref="StunPlayer"/> queues the vitals that show the stun bar move.
    /// </summary>
    /// <param name="shot">The landed hit.</param>
    /// <param name="killerSlot">The bot that fired.</param>
    /// <param name="generation">Identifier set of the round being played.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The damage record, or none when the player is already down.</returns>
    private IReadOnlyList<UdpMessage> PlayerStun(
        BotShot shot,
        byte killerSlot,
        MatchRecordGenerationUtils generation,
        long now)
    {
        var subtype = shot.Kind is BotWeaponKind.StunDart
            ? (shot.Headshot
                ? DamageRecordUtils.HeadStunSubtype
                : DamageRecordUtils.BodyStunSubtype)
            : DamageRecordUtils.MeleeSubtype;
        var kind = shot.Kind is BotWeaponKind.StunDart
            ? (shot.Headshot ? DamageKind.TranquilliserHead : DamageKind.TranquilliserBody)
            : DamageKind.StunStab;
        var hit = new DamageHit(
            shot.VictimSlot,
            kind,
            shot.Damage,
            shot.Weapon,
            killerSlot,
            subtype);
        var staminaBefore = StaminaOf(shot.VictimSlot);
        if (!StunPlayer(hit, killerSlot, now))
        {
            return [];
        }

        if (staminaBefore > 0 && StaminaOf(shot.VictimSlot) == 0)
        {
            NoteBotKnockout(killerSlot, shot.VictimSlot, hit.Zone == HitZone.Head);
        }

        return
        [
            ShotRecord(shot, killerSlot, generation),
        ];
    }

    /// <summary>
    /// Whether a player is still in the knock-out a blow put them in.
    /// </summary>
    /// <param name="slot">Player to test.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> when the stun has not run out.</returns>
    public bool IsPlayerStunned(byte slot, long now)
    {
        return humanStunnedUntil.TryGetValue(slot, out var until) && until > now;
    }

    /// <summary>Forgets what this host's hits did to every player: a round opens with everyone whole.</summary>
    private void ResetPlayerBodies()
    {
        humanHealth.Clear();
        humanHealthRefill.Clear();
        humanRespawn.Clear();
        humanStunnedUntil.Clear();
        humanStunnedBy.Clear();
        foreach (var slot in humanStamina.Keys.ToList())
        {
            KeepStamina(slot, ActorStaminaUtils.MaximumStamina);
        }

        humanStamina.Clear();
        humanKnockedOut.Clear();
        humanMashLevel.Clear();
        playerHolds.Clear();
        humanStaminaTickedAt.Clear();
        humanStaminaTakenAt.Clear();
        humanStaminaCredit.Clear();
        humanStaminaDue.Clear();
        humanSleepUntil.Clear();
    }

    /// <summary>Ends a player's knock-out, because the player died or stood up.</summary>
    /// <param name="slot">Player whose state is cleared.</param>
    private void ClearPlayerStun(byte slot)
    {
        humanStunnedUntil.Remove(slot);
        humanStunnedBy.Remove(slot);
        ForgetPlayerStamina(slot);
        humanKnockedOut.Remove(slot);
        humanMashLevel.Remove(slot);
        humanSleepUntil.Remove(slot);
    }
}
