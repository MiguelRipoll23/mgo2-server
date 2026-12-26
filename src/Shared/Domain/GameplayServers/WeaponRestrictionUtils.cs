using Mgo2Server.Shared.Types;

namespace Mgo2Server.Shared.Domain.GameplayServers;

/// <summary>
/// The room's weapon restrictions: every weapon and attachment the room can lock, by
/// mgo2pc.com's key, name and group, and the sixteen-byte field the room states them in.
/// </summary>
/// <remarks>
/// <para>
/// <b>mgo2pc.com is the source of truth for the list.</b> Its room settings carry 52
/// entries in five groups, Primary, Secondary, Support, Custom (attachments) and Items,
/// in this order, and store a room's locks as their keys; this table uses the same keys,
/// names and groups so a setting reads the same on both.
/// </para>
/// <para>
/// The field is host settings <c>0xd5</c>–<c>0xe4</c>. Bit <c>0x01</c> of its first
/// byte turns Weapon Restrictions on, and each entry has a lock bit of its own
/// (<c>docs/PROTOCOL.md</c>, "Weapon restrictions"). The nineteen base-game bits were
/// confirmed one weapon at a time on the live client (<c>docs/OBSERVED.md</c>); the rest
/// are Nomad's table.
/// </para>
/// </remarks>
public static class WeaponRestrictionUtils
{
    /// <summary>Length of the field.</summary>
    public const int FieldLength = 16;

    /// <summary>The bit of the first byte that turns the restrictions on.</summary>
    private const byte EnableBit = 0x01;

    private static readonly WeaponRestriction[] Weapons =
    [
        // Primary
        new("knife", "Knife", WeaponRestrictionGroup.Primary, 0x00, 0x02),
        new("mp5", "MP5SD2", WeaponRestrictionGroup.Primary, 0x02, 0x04),
        new("p90", "P90", WeaponRestrictionGroup.Primary, 0x02, 0x10),
        new("patriot", "Patriot", WeaponRestrictionGroup.Primary, 0x02, 0x40),
        new("vz", "Vz.83", WeaponRestrictionGroup.Primary, 0x02, 0x80),
        new("m4", "M4 Custom", WeaponRestrictionGroup.Primary, 0x03, 0x01),
        new("ak", "AK102", WeaponRestrictionGroup.Primary, 0x03, 0x02),
        new("g3a3", "G3A3", WeaponRestrictionGroup.Primary, 0x03, 0x04),
        new("mk17", "Mk.17", WeaponRestrictionGroup.Primary, 0x03, 0x40),
        new("xm8", "XM8", WeaponRestrictionGroup.Primary, 0x03, 0x80),
        new("m60", "M60E4", WeaponRestrictionGroup.Primary, 0x04, 0x08),
        new("m870", "M870 Custom", WeaponRestrictionGroup.Primary, 0x04, 0x20),
        new("saiga", "Saiga-12", WeaponRestrictionGroup.Primary, 0x04, 0x40),
        new("vss", "VSS", WeaponRestrictionGroup.Primary, 0x04, 0x80),
        new("dsr", "DSR-1", WeaponRestrictionGroup.Primary, 0x05, 0x02),
        new("m14", "M14EBR", WeaponRestrictionGroup.Primary, 0x05, 0x04),
        new("mosin", "Mosin-Nagant", WeaponRestrictionGroup.Primary, 0x05, 0x08),
        new("svd", "SVD", WeaponRestrictionGroup.Primary, 0x05, 0x10),
        new("rpg", "RPG-7", WeaponRestrictionGroup.Primary, 0x06, 0x04),
        new("shield", "Shield", WeaponRestrictionGroup.Primary, 0x09, 0x02),
        // Secondary
        new("mk2", "Mk.2", WeaponRestrictionGroup.Secondary, 0x00, 0x04),
        new("operator", "Operator", WeaponRestrictionGroup.Secondary, 0x00, 0x08),
        new("mk23", "Mk.23", WeaponRestrictionGroup.Secondary, 0x00, 0x10),
        new("gsr", "GSR", WeaponRestrictionGroup.Secondary, 0x00, 0x80),
        new("de", "Desert Eagle", WeaponRestrictionGroup.Secondary, 0x01, 0x01),
        new("g18", "G18C", WeaponRestrictionGroup.Secondary, 0x01, 0x80),
        // Support
        new("grenade", "Grenade", WeaponRestrictionGroup.Support, 0x06, 0x10),
        new("wp", "WP grenade", WeaponRestrictionGroup.Support, 0x06, 0x20),
        new("stun", "Stun grenade", WeaponRestrictionGroup.Support, 0x06, 0x40),
        new("chaff", "Chaff grenade", WeaponRestrictionGroup.Support, 0x06, 0x80),
        new("smoke", "Smoke grenade", WeaponRestrictionGroup.Support, 0x07, 0x01),
        new("smoke_r", "Smoke grenade (red)", WeaponRestrictionGroup.Support, 0x07, 0x02),
        new("smoke_g", "Smoke grenade (green)", WeaponRestrictionGroup.Support, 0x07, 0x04),
        new("smoke_y", "Smoke grenade (yellow)", WeaponRestrictionGroup.Support, 0x07, 0x08),
        new("eloc", "E-Locator", WeaponRestrictionGroup.Support, 0x07, 0x80),
        new("claymore", "Claymore", WeaponRestrictionGroup.Support, 0x08, 0x01),
        new("sgmine", "Sleeping gas mine", WeaponRestrictionGroup.Support, 0x08, 0x02),
        new("c4", "C4", WeaponRestrictionGroup.Support, 0x08, 0x04),
        new("sgsatchel", "Sleeping gas satchel", WeaponRestrictionGroup.Support, 0x08, 0x08),
        new("magazine", "Empty magazine", WeaponRestrictionGroup.Support, 0x08, 0x20),
        // Custom
        new("suppressor", "Suppressors", WeaponRestrictionGroup.Custom, 0x09, 0x20),
        new("gp30", "GP30", WeaponRestrictionGroup.Custom, 0x09, 0x10),
        new("xm320", "XM320", WeaponRestrictionGroup.Custom, 0x09, 0x08),
        new("masterkey", "Masterkey", WeaponRestrictionGroup.Custom, 0x09, 0x04),
        new("scope", "Scopes", WeaponRestrictionGroup.Custom, 0x0b, 0x10),
        new("sight", "Dot sights", WeaponRestrictionGroup.Custom, 0x0b, 0x20),
        new("laser", "Laser sights", WeaponRestrictionGroup.Custom, 0x0c, 0x01),
        new("lighthg", "Flashlight (handgun)", WeaponRestrictionGroup.Custom, 0x0c, 0x02),
        new("lightlg", "Flashlight (rifle)", WeaponRestrictionGroup.Custom, 0x0b, 0x80),
        new("grip", "Foregrip", WeaponRestrictionGroup.Custom, 0x0c, 0x04),
        // Items
        new("envg", "ENVG", WeaponRestrictionGroup.Items, 0x0e, 0x40),
        new("drum", "Drum can", WeaponRestrictionGroup.Items, 0x0d, 0x04),
    ];

    /// <summary>Every entry the room can lock, in mgo2pc.com's order.</summary>
    public static IReadOnlyList<WeaponRestriction> All { get; } = Weapons;

    /// <summary>The keys of every entry the room can lock, in mgo2pc.com's order.</summary>
    public static IReadOnlyList<string> Keys { get; } = [.. Weapons.Select(weapon => weapon.Key)];

    /// <summary>
    /// The field a setting states: all zero when no weapon is locked, otherwise the
    /// enable bit and every named weapon's lock bit. A key that names no weapon is
    /// skipped.
    /// </summary>
    /// <param name="text">The setting, a comma list of keys.</param>
    /// <returns>The sixteen bytes.</returns>
    public static byte[] FieldOf(string? text)
    {
        var field = new byte[FieldLength];
        var locked = Parse(text);
        if (locked.Count == 0)
        {
            return field;
        }

        field[0] |= EnableBit;
        foreach (var weapon in Weapons.Where(weapon => locked.Contains(weapon.Key)))
        {
            field[weapon.Offset] |= weapon.Bit;
        }

        return field;
    }

    /// <summary>
    /// Whether a field locks a weapon, as the client tests it (<c>Weapon_IsLockedByRoom</c>):
    /// the enable bit is set and so is the bit the weapon's own id counts to.
    /// </summary>
    /// <param name="field">The field, or <c>null</c> for a room that locks nothing.</param>
    /// <param name="weapon">The weapon.</param>
    /// <returns><c>true</c> when nobody may carry it.</returns>
    public static bool IsLocked(byte[]? field, WeaponIdentifier weapon)
    {
        var index = (int)weapon / 8;
        return weapon != WeaponIdentifier.None
            && field is not null
            && index < field.Length
            && (field[0] & EnableBit) != 0
            && (field[index] & (1 << ((int)weapon % 8))) != 0;
    }

    /// <summary>Whether a room can lock a weapon at all: the client has no setting for a few of them.</summary>
    /// <param name="weapon">The weapon.</param>
    /// <returns><c>true</c> when an entry's bit is the weapon's own.</returns>
    public static bool IsLockable(WeaponIdentifier weapon) =>
        Weapons.Any(entry => entry.Offset == (int)weapon / 8 && entry.Bit == 1 << ((int)weapon % 8));

    /// <summary>The keys a setting names that are entries, lower case, once each.</summary>
    /// <param name="text">The setting.</param>
    /// <returns>The keys.</returns>
    private static HashSet<string> Parse(string? text) =>
        [
            .. (text ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(key => key.ToLowerInvariant())
                .Where(key => Keys.Contains(key)),
        ];
}
