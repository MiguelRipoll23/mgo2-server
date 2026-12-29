using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Combat;

/// <summary>
/// Reads an actor's CQC strength from its skills and the unique character it plays.
/// </summary>
/// <remarks>
/// The table is the client's own (ELF <c>0xFDCDA4</c>), by the level of the CQC skill, with
/// CQC EX in a row of its own. The victim's host reads it on every tick of a choke
/// (<c>PlayerCaptured_TickChokeStamina</c>, <c>0x85D2C8</c>) and once for a throw
/// (<c>PlayerCaptured_ApplyThrowStamina</c>, <c>0x85D4C8</c>). Every hold in the captures is
/// one of CQC EX: a choke takes 24 a beat and a throw 219.
/// </remarks>
public static class CqcStrengthUtils
{
    private const byte SnakeRole = 0;

    /// <summary>Role of Liquid Ocelot among the unique characters.</summary>
    public const byte LiquidOcelotRole = 4;

    private static readonly CqcStrength[] ByLevel =
    [
        new(0, 31, 10),
        new(180, 62, 11),
        new(360, 125, 12),
        new(720, 187, 13),
    ];

    /// <summary>The strength of CQC EX, which the bots hold with.</summary>
    public static CqcStrength Extended { get; } = new(2880, 219, 14);

    /// <summary>The strength of an actor.</summary>
    /// <param name="cqcLevel">Level of its CQC skill, zero without it.</param>
    /// <param name="hasCqcExtended">Whether it has CQC EX.</param>
    /// <param name="role">The unique character it plays, or <c>null</c>.</param>
    /// <returns>The strength. A throw of Snake's or Liquid Ocelot's takes the whole bar.</returns>
    public static CqcStrength Of(int cqcLevel, bool hasCqcExtended, byte? role)
    {
        var strength = hasCqcExtended ? Extended : ByLevel[Math.Clamp(cqcLevel, 0, ByLevel.Length - 1)];
        return role is SnakeRole or LiquidOcelotRole
            ? strength with { ThrowPoints = ActorStaminaUtils.MaximumStamina }
            : strength;
    }
}
