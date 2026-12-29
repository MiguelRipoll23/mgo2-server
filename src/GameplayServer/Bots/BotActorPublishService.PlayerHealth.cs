using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The players' health under a rule that kills nobody (<see cref="StaminaPace.Practice"/>):
/// it fills by itself, and the vitals record shows it climb.
/// </summary>
public sealed partial class BotActorPublishService
{
    private readonly Dictionary<byte, HealthRefill> humanHealthRefill = [];

    /// <summary>What a blow leaves of a player's health, which practice never lets run out.</summary>
    private ActorHealthUtils.Change WoundPlayer(byte slot, short held, int damage, bool takesWholeBar, long now)
    {
        if (PlayerPaceOf(slot) != StaminaPace.Practice)
        {
            return ActorHealthUtils.Apply(held, damage, takesWholeBar);
        }

        if (!humanHealthRefill.TryGetValue(slot, out var refill))
        {
            refill = humanHealthRefill[slot] = new HealthRefill();
        }

        refill.NoteWound(now);
        return ActorHealthUtils.Apply(held, damage, takesWholeBar, canDie: false);
    }

    /// <summary>Refills every wounded player's health and writes each bar that moved.</summary>
    /// <param name="generation">Identifier set of the round being played.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>One vitals record per player whose health changed.</returns>
    private List<UdpMessage> RecoverPlayerHealth(MatchRecordGenerationUtils generation, long now)
    {
        var records = new List<UdpMessage>();
        foreach (var (slot, refill) in humanHealthRefill.ToList())
        {
            var held = humanHealth.GetValueOrDefault(slot, ActorHealthUtils.MaximumHealth);
            var health = refill.Advance(held, now);
            if (health >= ActorHealthUtils.MaximumHealth)
            {
                humanHealthRefill.Remove(slot);
            }

            if (health == held)
            {
                continue;
            }

            humanHealth[slot] = health;
            if (HumanCharacter(slot) is { } character)
            {
                vitals.NoteHealthRefill(character, health);
            }

            records.Add(new UdpMessage(
                PlayerVitalsFramesUtils.IdentifierFor(generation, slot),
                3,
                BotActorRecordUtils.VitalsAttributeClass,
                [(byte)health, (byte)StaminaOf(slot)]));
        }

        return records;
    }
}
