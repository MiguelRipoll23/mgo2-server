namespace Mgo2Server.Shared.Domain.GameplayServers;

/// <summary>The group mgo2pc.com files a lockable entry under, as the game's tabs do.</summary>
public enum WeaponRestrictionGroup
{
    /// <summary>Primary weapons.</summary>
    Primary,

    /// <summary>Secondary weapons: the handguns.</summary>
    Secondary,

    /// <summary>Support weapons: grenades, traps and the magazine.</summary>
    Support,

    /// <summary>Custom parts: the attachments.</summary>
    Custom,

    /// <summary>Items.</summary>
    Items,
}

/// <summary>One weapon, attachment or item the room can lock.</summary>
/// <param name="Key">mgo2pc.com's key, which a setting names it by.</param>
/// <param name="Name">mgo2pc.com's name for it.</param>
/// <param name="Group">The group it is listed under.</param>
/// <param name="Offset">Byte of the field, counted from host settings <c>0xd5</c>.</param>
/// <param name="Bit">Its lock bit in that byte.</param>
public sealed record WeaponRestriction(string Key, string Name, WeaponRestrictionGroup Group, int Offset, byte Bit);
