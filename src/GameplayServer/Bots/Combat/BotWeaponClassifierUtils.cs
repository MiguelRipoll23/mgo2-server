using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The class and the lethality of a weapon, as far as the documents state them.
/// </summary>
/// <remarks>
/// <para>
/// <b>Few ids are classified and everything else is unknown.</b> The per-id category
/// bitmask lives in the ELF's master table, which is not in this repository; what the documents do state is the table's category values
/// (<c>docs/WEAPONS.md</c>) and three anchored weapons — the AK102 as an assault
/// rifle and the RUGER as the Mark 2 tranquiliser pistol, both verified on the
/// live UI, and the MOSIN N as the sniper rifle that fires tranq darts. The
/// knife's row is the table's own <c>ST KNIFE</c>, which the non-lethal flag
/// names. The handguns are the stage scripts' secondary group, the two shotguns the
/// weapons those scripts load shells into, and the other sniper rifles are known by name;
/// they are here because a bot pulls their trigger once a round, unlike an automatic's.
/// </para>
/// <para>
/// When the table is read — it is at vaddr <c>0x1035834</c>, stride <c>0x2c</c>,
/// 141 rows — this switch is what the read replaces, and nothing else in the bot
/// system moves.
/// </para>
/// </remarks>
public static class BotWeaponClassifierUtils
{
    /// <summary>
    /// The class of a weapon, or <see cref="BotWeaponCategory.Unknown"/>.
    /// </summary>
    /// <param name="identifier">The weapon's id.</param>
    /// <returns>The class the documents state.</returns>
    public static BotWeaponCategory CategoryOf(WeaponIdentifier identifier) => identifier switch
    {
        WeaponIdentifier.Knife => BotWeaponCategory.Melee,
        WeaponIdentifier.Mk2
            or WeaponIdentifier.Operator
            or WeaponIdentifier.Mk23
            or WeaponIdentifier.GSR
            or WeaponIdentifier.DesertEagle
            or WeaponIdentifier.DEagleL
            or WeaponIdentifier.Thor => BotWeaponCategory.Handgun,
        WeaponIdentifier.M870Custom or WeaponIdentifier.Saiga12 => BotWeaponCategory.Shotgun,
        WeaponIdentifier.AK102 or WeaponIdentifier.AN94 => BotWeaponCategory.AssaultRifle,
        WeaponIdentifier.MosinNagant
            or WeaponIdentifier.SVD
            or WeaponIdentifier.DSR1
            or WeaponIdentifier.M14EBR
            or WeaponIdentifier.M82A2 => BotWeaponCategory.SniperRifle,
        WeaponIdentifier.RPG7 => BotWeaponCategory.Launcher,
        WeaponIdentifier.Shield => BotWeaponCategory.Shield,
        WeaponIdentifier.Doll => BotWeaponCategory.SupportEquipment,
        WeaponIdentifier.None or WeaponIdentifier.Unreported => BotWeaponCategory.Unknown,
        _ => BotWeaponCategory.Unknown,
    };

    /// <summary>
    /// Whether a weapon is non-lethal, or <c>null</c> when the table's flag has
    /// not been read for it.
    /// </summary>
    /// <param name="identifier">The weapon's id.</param>
    /// <returns>The flag the table states, or <c>null</c>.</returns>
    public static bool? NonLethalOf(WeaponIdentifier identifier) => identifier switch
    {
        WeaponIdentifier.Knife
            or WeaponIdentifier.MosinNagant
            or WeaponIdentifier.SleepingGasMine
            or WeaponIdentifier.SleepingGasSatchel => true,
        _ => null,
    };

    /// <summary>
    /// Every id whose class is stated by a document, which is the set a role's
    /// preference can resolve against today.
    /// </summary>
    public static IReadOnlyList<WeaponIdentifier> Classified { get; } =
    [
        WeaponIdentifier.Knife,
        WeaponIdentifier.Mk2,
        WeaponIdentifier.AK102,
        WeaponIdentifier.MosinNagant,
    ];
}
