using Mgo2Server.GameplayServer.Combat;
using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The knock-out half of the actor writer: whether a slot is in the stun or sleep
/// a knock-out record left, for a player and a bot alike.
/// </summary>
/// <remarks>
/// It is split from <c>BotActorPublishService.Players.cs</c> for the size rule.
/// The state it reads is already kept there and in <c>BotSimulationService</c>;
/// this is the one question both halves answer the same way. The throat cut's record,
/// the hold that ends in a death instead, is written here too.
/// </remarks>
public sealed partial class BotActorPublishService
{
    /// <summary>
    /// Whether a slot is knocked out rather than merely down: a player in the
    /// stun or sleep the knock-out records set, or a bot whose stamina bar is
    /// empty and whose body has not got up yet.
    /// </summary>
    /// <remarks>
    /// <b>A corpse is not knocked out.</b> The two are the different halves of a
    /// down: the health record puts a body at zero and the stun family spends its
    /// stamina, and the Sneaking dog-tag hold is the second one. A caller that
    /// treated either as the other would count a hold on a dead body.
    /// </remarks>
    /// <param name="slot">Slot to test.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> when the slot is in a knock-out.</returns>
    public bool IsActorKnockedOut(byte slot, long now)
    {
        if (IsPlayerStunned(slot, now))
        {
            return true;
        }

        var map = roundState.RoundSettings?.Map ?? matchSettings.Map;
        return bots.Bots.Any(bot =>
            bot.SessionSlot == slot
            && simulation.BodyOf(bot, map) is { } body
            && (body.Sleeping || body.StunnedUntilMilliseconds > now));
    }

    /// <summary>The stamina a player or a bot holds.</summary>
    /// <param name="slot">The actor's slot.</param>
    /// <returns>The stamina, zero for a bar a blow has just emptied.</returns>
    public short ActorStaminaOf(byte slot)
    {
        var map = roundState.RoundSettings?.Map ?? matchSettings.Map;
        return bots.Bots.FirstOrDefault(bot => bot.SessionSlot == slot) is { } bot
            ? simulation.BodyOf(bot, map)?.Stamina ?? ActorStaminaUtils.MaximumStamina
            : StaminaOf(slot);
    }

    /// <summary>Scores a knock-out one of the room's bots landed with a weapon.</summary>
    /// <param name="attacker">The bot's slot.</param>
    /// <param name="victim">The victim's slot.</param>
    /// <param name="headshot">Whether the blow hit the head.</param>
    private void NoteBotKnockout(byte attacker, byte victim, bool headshot)
    {
        if (score.NoteKnockout(attacker, victim, headshot))
        {
            rules.NoteKnockout(attacker, victim, headshot);
            NoteScoreChanged();
        }
    }

    /// <summary>
    /// Queues the damage record of a cut throat. The grabber's client leaves it to the
    /// victim's host, which is this one for a bot (<see cref="ThroatCutUtils"/>).
    /// </summary>
    /// <param name="grab">The grab that cut it.</param>
    /// <param name="killerSlot">Slot of the grabber.</param>
    public void NoteThroatCut(CqcGrab grab, byte killerSlot)
    {
        ArgumentNullException.ThrowIfNull(grab);

        NoteDamageEcho(
            BotActorRecordUtils.DamageIdentifierOf(roundState.Generation, grab.HeldSlot),
            ThroatCutUtils.BuildDamageBody(grab, killerSlot),
            DamageKind.CriticalMelee);
    }
}
