using Mgo2Server.GameplayServer.Bots;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Combat;

/// <summary>
/// The blades only a unique character carries, and what Raiden's stops while he guards.
/// </summary>
/// <remarks>
/// <para>
/// The ids are the ELF weapon table's rows, whose strings are not the names the game
/// shows: row 48 is Raiden's HF BLADE, row 29 Vamp's TANTO and row 36 the knife he throws.
/// </para>
/// <para>
/// <b>The guard is three plates of the shield's material.</b> The client's guard state
/// (<c>0x3B4BD8</c>) sets one straight ahead of Raiden and one 45 degrees to either side,
/// and moves them with him on every tick, so a round from in front stops on them. **[I]**
/// each plate is taken to cover the 45 degrees around its own heading.
/// </para>
/// </remarks>
public static class CharacterBladeUtils
{
    /// <summary>Raiden's blade.</summary>
    public const WeaponIdentifier RaidenBlade = WeaponIdentifier.Stinger;

    /// <summary>Vamp's blade.</summary>
    public const WeaponIdentifier VampBlade = WeaponIdentifier.Tane;

    /// <summary>The knife Vamp throws.</summary>
    public const WeaponIdentifier VampThrowingKnife = WeaponIdentifier.Sbs;

    /// <summary>How far to either side of straight ahead the guard covers: 67.5 degrees of a 65 536 turn.</summary>
    private const int GuardHalfArc = 0x3000;

    /// <summary>Whether a weapon is a unique character's blade.</summary>
    /// <param name="weapon">The weapon id a damage record or a weapon pair carries.</param>
    /// <returns><c>true</c> for Raiden's blade or either of Vamp's.</returns>
    public static bool IsCharacterBlade(byte weapon) =>
        (WeaponIdentifier)weapon is RaidenBlade or VampBlade or VampThrowingKnife;

    /// <summary>Whether a blade guard stops a shot: a bullet or a dart from in front, and not a blast or a blade.</summary>
    /// <param name="kind">What the shot is.</param>
    /// <param name="shotHeading">The heading the shot travels on, from its shooter.</param>
    /// <param name="guardYaw">Which way the guarding actor faces.</param>
    /// <returns><c>true</c> when it stops on the guard.</returns>
    public static bool Stops(BotWeaponKind kind, ushort shotHeading, ushort guardYaw)
    {
        var offCentre = (short)(ushort)((shotHeading ^ 0x8000) - guardYaw);
        return kind is BotWeaponKind.Firearm or BotWeaponKind.StunDart && Math.Abs((int)offCentre) <= GuardHalfArc;
    }
}
