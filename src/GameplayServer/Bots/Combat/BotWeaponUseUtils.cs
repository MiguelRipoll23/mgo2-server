using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// How a bot's carried weapon is used: an ordinary firearm, a tranquilliser, a
/// stun knife, a lethal blade, or a rocket launcher.
/// </summary>
/// <remarks>
/// <b>The id is the ELF weapon table's.</b> A sneaking side carries
/// <see cref="WeaponIdentifier.Mk2"/>, the Mk.2, and a bot with nothing else open
/// <see cref="WeaponIdentifier.Knife"/>, the ST KNIFE. The two knife ids use the recorded <c>0x91</c> record; the
/// tranquilliser uses the recorded <c>0x41</c>/<c>0x42</c> pair. The item table's
/// ids are not used here: its knife rows do not name the models the client loads. The
/// points of the weapons no capture shows are the game's own table's
/// (<c>WeaponDamage_GetBase</c>, ELF <c>0xd3a3b8</c>), a quarter of its thousandths.
/// </remarks>
public static class BotWeaponUseUtils
{
    /// <summary>
    /// Stamina a Mk. 2 dart in the body spends: 245 of the game's 1000
    /// (<c>WeaponDamage_GetBase</c>, ELF <c>0xd3a3b8</c>), <c>41 00 b5 1e 02</c> in <c>pcapng3</c>.
    /// </summary>
    public const int Mk2BodyPoints = 61;

    /// <summary>
    /// Stamina a MOSIN-NAGANT dart in the body spends: 800 of the game's 1000, and
    /// <c>41 01 0e 64 2b</c> five times in <c>pcapng1</c>.
    /// </summary>
    public const int MosinNagantBodyPoints = 200;

    /// <summary>Health a D. EAGLE L's body hit takes: 350 of the game's 1000.</summary>
    private const int DesertEagleLongPoints = 87;

    /// <summary>Health a THOR's body hit takes: 800 of the game's 1000.</summary>
    private const int ThorPoints = 200;

    /// <summary>How far a blade reaches, in stage units.</summary>
    public const float BladeReach = 1500f;

    /// <summary>How near a bot with a blade walks up to its enemy, in stage units.</summary>
    public const float BladeStandoff = 900f;

    /// <summary>What a carried weapon does when it lands.</summary>
    /// <param name="weapon">The weapon id the bot carries.</param>
    /// <returns>The kind of blow its hit writes.</returns>
    public static BotWeaponKind KindOf(WeaponIdentifier weapon) => weapon switch
    {
        WeaponIdentifier.Knife => BotWeaponKind.StunKnife,
        WeaponIdentifier.Mk2 or WeaponIdentifier.MosinNagant => BotWeaponKind.StunDart,
        WeaponIdentifier.AkKnife => BotWeaponKind.LethalKnife,
        WeaponIdentifier.RPG7 => BotWeaponKind.Launcher,
        _ => BotWeaponKind.Firearm,
    };

    /// <summary>
    /// Rounds a weapon is loaded with: the game's weapon table for the two dart guns
    /// (<c>pcapng1</c>'s MOSIN-NAGANT starts each magazine at five), the one rocket of a
    /// launcher, and a rifle's measured figure for the rest.
    /// </summary>
    /// <param name="weapon">The weapon id the bot carries.</param>
    /// <returns>The rounds.</returns>
    public static int MagazineOf(WeaponIdentifier weapon) => weapon switch
    {
        WeaponIdentifier.Mk2 => 10,
        WeaponIdentifier.MosinNagant => 5,
        WeaponIdentifier.RPG7 => 1,
        _ => BotBurstUtils.MagazineRounds,
    };

    /// <summary>Whether a weapon is a blade, which spends no round and needs reach.</summary>
    /// <param name="weapon">The weapon id the bot carries.</param>
    /// <returns><c>true</c> for either knife.</returns>
    public static bool IsBlade(WeaponIdentifier weapon) =>
        KindOf(weapon) is BotWeaponKind.StunKnife or BotWeaponKind.LethalKnife;

    /// <summary>
    /// How far a bot uses its weapon from, in stage units. **[I]** a blade's is about an
    /// arm and a step; no capture measures it.
    /// </summary>
    /// <param name="weapon">The weapon id the bot carries.</param>
    /// <returns>The distance, zero for a bot with no weapon.</returns>
    public static float ReachOf(WeaponIdentifier weapon) => weapon is WeaponIdentifier.None
        ? 0f
        : IsBlade(weapon) ? BladeReach : BotSimulationService.ShotRange;

    /// <summary>Whether a hit of this kind can be a headshot.</summary>
    /// <param name="kind">The blow.</param>
    /// <returns><c>true</c> for a firearm or a tranquilliser.</returns>
    public static bool CanHeadshot(BotWeaponKind kind) =>
        kind is BotWeaponKind.Firearm or BotWeaponKind.StunDart;

    /// <summary>Whether an emptied stun bar sleeps the victim.</summary>
    /// <param name="kind">The blow.</param>
    /// <returns><c>true</c> for a tranquilliser.</returns>
    public static bool Sleeps(BotWeaponKind kind) => kind is BotWeaponKind.StunDart;

    /// <summary>Whether an emptied stun bar shows the stun pose.</summary>
    /// <param name="kind">The blow.</param>
    /// <returns><c>true</c> for a knife.</returns>
    public static bool ShowsStunPose(BotWeaponKind kind) => kind is BotWeaponKind.StunKnife;

    /// <summary>The health or stamina points a blow carries.</summary>
    /// <param name="weapon">The weapon.</param>
    /// <param name="headshot">Whether it is a headshot, which takes the whole bar.</param>
    /// <returns>The points the damage word carries.</returns>
    public static int DamageOf(WeaponIdentifier weapon, bool headshot) => KindOf(weapon) switch
    {
        BotWeaponKind.StunDart => headshot
            ? BotBodyState.MaximumVitals
            : weapon == WeaponIdentifier.MosinNagant ? MosinNagantBodyPoints : Mk2BodyPoints,
        BotWeaponKind.StunKnife or BotWeaponKind.LethalKnife or BotWeaponKind.Launcher => BotBodyState.MaximumVitals,
        _ when headshot => BotBodyState.MaximumVitals,
        _ => weapon switch
        {
            // Twice a whole bar in the game's table.
            WeaponIdentifier.M82A2 => BotBodyState.MaximumVitals,
            WeaponIdentifier.Thor => ThorPoints,
            WeaponIdentifier.DEagleL => DesertEagleLongPoints,
            _ => BotShotUtils.RollDamage(),
        },
    };
}
