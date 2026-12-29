using Mgo2Server.GameplayServer.Combat;
using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// What a player's CQC hold does to another player.
/// </summary>
/// <remarks>
/// <b>Both clients play the hold and neither applies it.</b> The victim's client runs the
/// captured body, but its choke, throw, cut and electric knife only touch the bars when it
/// is the host (<c>P2P_IsHost</c> in <c>PlayerCaptured_TickChokeStamina</c>, ELF
/// <c>0x85D2C8</c>). Here that is this server.
/// </remarks>
public sealed partial class BotActorPublishService
{
    private sealed class PlayerHold(byte holder)
    {
        public byte Holder { get; } = holder;

        public CqcHoldDrain Drain { get; } = new();

        public bool IsAnswered { get; set; }

        public long SeenMilliseconds { get; set; }
    }

    private readonly Dictionary<byte, PlayerHold> playerHolds = [];

    /// <summary>How hard a player's CQC is, by its skills and the character it plays.</summary>
    /// <param name="slot">The player's slot.</param>
    /// <returns>The strength.</returns>
    public CqcStrength CqcStrengthOf(byte slot) => CqcStrengthUtils.Of(
        skillLevels.LevelOf(slot, SkillIdentifier.Cqc),
        skillLevels.LevelOf(slot, SkillIdentifier.CqcEx) > 0,
        RoleOf(slot));

    /// <summary>Whether a player and not a bot holds a slot.</summary>
    /// <param name="slot">The slot.</param>
    /// <returns><c>true</c> when a player does.</returns>
    public bool IsPlayer(byte slot) => HumanMember(slot) is not null;

    /// <summary>
    /// Applies one record of a player's hold to the player in it. Nothing is taken until the
    /// victim's own record has shown it held.
    /// </summary>
    /// <param name="grab">The grab, which names the victim.</param>
    /// <param name="holder">Slot of the grabber.</param>
    /// <param name="strength">The grabber's strength.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>What came of it.</returns>
    public BotGrabOutcome GrabPlayer(CqcGrab grab, byte holder, CqcStrength strength, long now)
    {
        ArgumentNullException.ThrowIfNull(grab);
        var victim = grab.HeldSlot;
        if (HumanCharacter(victim) is not { } character || IsVictimDown(victim))
        {
            playerHolds.Remove(victim);
            return BotGrabOutcome.None;
        }

        if (!playerHolds.TryGetValue(victim, out var hold)
            || hold.Holder != holder
            || now - hold.SeenMilliseconds > BotSimulationService.HeldMilliseconds)
        {
            hold = playerHolds[victim] = new PlayerHold(holder);
        }

        hold.SeenMilliseconds = now;
        hold.IsAnswered |= positions.TryGet(character, out var position)
            && BotInfiltrationUtils.IsCaptured(position.Motion);
        var points = hold.Drain.Take(grab, strength, now);
        if (!hold.IsAnswered)
        {
            return BotGrabOutcome.Held;
        }

        if (hold.Drain.Cuts(grab, now))
        {
            CutPlayerHeld(grab, holder, now);
            return BotGrabOutcome.ThroatCut;
        }

        if (points == 0 || humanKnockedOut.Contains(victim))
        {
            return BotGrabOutcome.Held;
        }

        if (points < StaminaOf(victim) || PlayerPaceOf(victim) == StaminaPace.Practice)
        {
            // The bar's own beat writes it, as it does while it climbs.
            SpendPlayerStamina(victim, points, now);
            return BotGrabOutcome.Held;
        }

        return StunPlayer(
            new DamageHit(
                victim,
                DamageKind.Cqc,
                ActorStaminaUtils.MaximumStamina,
                (byte)WeaponIdentifier.Cqc,
                holder,
                DamageRecordUtils.CqcSubtype),
            holder,
            now)
            ? BotGrabOutcome.KnockedOut
            : BotGrabOutcome.None;
    }

    /// <summary>The player another player holds, or <c>null</c>.</summary>
    /// <param name="holder">Slot of the player that holds.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The held player's slot.</returns>
    public byte? PlayerHeldBy(byte holder, long now)
    {
        foreach (var (victim, hold) in playerHolds)
        {
            if (hold.Holder == holder && now - hold.SeenMilliseconds <= BotSimulationService.HeldMilliseconds)
            {
                return victim;
            }
        }

        return null;
    }

    /// <summary>Lets go of every player a player holds.</summary>
    /// <param name="holder">Slot of the player that released.</param>
    public void ReleasePlayersHeldBy(byte holder)
    {
        foreach (var victim in playerHolds.Where(entry => entry.Value.Holder == holder).Select(entry => entry.Key).ToList())
        {
            playerHolds.Remove(victim);
        }
    }

    /// <summary>Empties the health of a player whose throat a player cut. The record goes first: a corpse gets none.</summary>
    private void CutPlayerHeld(CqcGrab grab, byte holder, long now)
    {
        var victim = grab.HeldSlot;
        NoteThroatCut(grab, holder);
        var stamina = StaminaOf(victim);
        TakePlayerHealth(
            victim, BotBodyState.MaximumVitals, takesWholeBar: true, holder, headshot: false, now, out var health);
        QueueVitals(
            new UdpMessage(
                PlayerVitalsFramesUtils.IdentifierFor(roundState.Generation, victim),
                3,
                BotActorRecordUtils.VitalsAttributeClass,
                [(byte)health, (byte)stamina]),
            now);
    }
}
