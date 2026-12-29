using Mgo2Server.GameplayServer.Bots;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Combat;

/// <summary>
/// The damage record of Liquid Ocelot's GOP, which takes no health and no stamina: it
/// takes the victim's SOP down.
/// </summary>
/// <remarks>
/// <b>[V]</b> The GOP has no entry in the client's damage table (<c>WeaponDamage_GetBase</c>,
/// ELF <c>0xD3A3B8</c>), so its hit on an enemy leaves with no points and flags <c>0x01</c>,
/// or <c>0x41</c> when the attack is of the sleeping family (<c>PlayerHealth_TickHits</c>,
/// ELF <c>0x825C98</c>). Flag <c>0x20</c> marks its other attack, which starts the friendly
/// fire penalty on the victim instead (<c>PlayerHealth_ReactToDamage</c>, ELF
/// <c>0x8278E8</c>).
/// </remarks>
public static class OutageRecordUtils
{
    /// <summary>Flag of the GOP's attack that is not an outage.</summary>
    private const byte PenaltyFlag = 0x20;

    /// <summary>Reads the slot whose SOP a class-<c>0x00</c> record takes down.</summary>
    /// <param name="identifier">Identifier the record arrived under, which names the victim's slot.</param>
    /// <param name="body">The record's body.</param>
    /// <returns>The slot, or <c>null</c> for any other record.</returns>
    public static byte? VictimOf(ushort identifier, ReadOnlySpan<byte> body) =>
        body.Length == DamageRecordUtils.ShortBodyLength
            && body[4] == (byte)WeaponIdentifier.Doll
            && (body[0] & PenaltyFlag) == 0
            ? BotActorRecordUtils.SlotOfDamageIdentifier(identifier)
            : null;
}
