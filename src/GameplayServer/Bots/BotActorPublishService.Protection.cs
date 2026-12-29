using Mgo2Server.GameplayServer.Combat;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The spawn protection half of the actor writer: which blows on a player or a bot the
/// host refuses because it has only just come into play.
/// </summary>
public sealed partial class BotActorPublishService
{
    /// <summary>
    /// Whether a client's hit lands on a player or a bot that is still protected, and so is
    /// neither applied nor echoed.
    /// </summary>
    /// <remarks>
    /// <c>Player_ReadDamageRecord</c> (<c>0x810800</c>) leaves before it applies or
    /// sends the record on, unless the record's flags carry <c>0x0400</c>. A corpse is
    /// left to the echo's own rule, which still answers a blast.
    /// </remarks>
    /// <param name="hit">The hit as decoded.</param>
    /// <returns><c>true</c> when the hit is refused.</returns>
    public bool RefusesHit(DamageHit hit)
    {
        ArgumentNullException.ThrowIfNull(hit);
        return !hit.IgnoresProtection
            && !IsVictimDown(hit.VictimSlot)
            && IsPlayerProtected(hit.VictimSlot, GameClockUtils.NowMilliseconds);
    }

    /// <summary>Whether a CQC grab names an actor that is still protected, and so holds nobody.</summary>
    /// <param name="slot">Slot the grab names.</param>
    /// <returns><c>true</c> when the grab is refused.</returns>
    public bool RefusesGrab(byte slot) => IsPlayerProtected(slot, GameClockUtils.NowMilliseconds);

    /// <summary>Whether a GOP's hit names an actor that is still protected, and so takes no SOP down.</summary>
    /// <param name="slot">Slot the hit names.</param>
    /// <returns><c>true</c> when the hit is refused.</returns>
    public bool RefusesOutage(byte slot) => IsPlayerProtected(slot, GameClockUtils.NowMilliseconds);

    /// <summary>Whether the player holding a slot is still protected.</summary>
    /// <param name="slot">Slot to test.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> for a protected player or bot.</returns>
    private bool IsPlayerProtected(byte slot, long now) =>
        CharacterOf(slot) is { } character && spawnProtection.IsProtected(character, now);

    /// <summary>
    /// Follows a bot's protection through the records this beat writes for it, as a
    /// player's is followed through the ones its client writes.
    /// </summary>
    /// <remarks>
    /// The state record leaves on a change and at intervals, so a shot can go out on a
    /// beat that writes none. Firing is out of an aim, which is what ends it.
    /// </remarks>
    /// <param name="slot">The bot's slot.</param>
    /// <param name="block">The bot's records of this beat.</param>
    /// <param name="fired">Whether the bot fired on this beat.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    private void NoteBotProtection(byte slot, IEnumerable<UdpMessage> block, bool fired, long now)
    {
        if (CharacterOf(slot) is not { } character)
        {
            return;
        }

        foreach (var record in block)
        {
            switch (record.Flags)
            {
                case BotActorRecordUtils.PositionAttributeClass:
                    spawnProtection.NotePosition(character, record.Body, now);
                    break;
                case BotActorRecordUtils.StateAttributeClass:
                    spawnProtection.NoteState(character, record.Body);
                    break;
            }
        }

        if (fired)
        {
            spawnProtection.NoteState(character, [(byte)Gameplay.ActorAction.RaiseWeapon]);
        }
    }

    /// <summary>The character holding a slot, a player's or a bot's.</summary>
    /// <param name="slot">Slot to name.</param>
    private int? CharacterOf(byte slot) =>
        roster.Snapshot().FirstOrDefault(member => member.SessionSlot == slot)?.CharacterId;
}
