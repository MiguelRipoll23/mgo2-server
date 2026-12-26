using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Types;
using static Mgo2Server.Shared.Types.WeaponIdentifier;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>The weapons the game's weapon menu offers an ordinary soldier.</summary>
/// <param name="Primary">The primary family.</param>
/// <param name="Secondary">The secondary family.</param>
/// <param name="Support">The support family: grenades and traps.</param>
/// <param name="IsStunOnly">Whether the side sneaks, whose own weapons are the stun ones.</param>
public sealed record WeaponMenu(
    IReadOnlyList<WeaponIdentifier> Primary,
    IReadOnlyList<WeaponIdentifier> Secondary,
    IReadOnlyList<WeaponIdentifier> Support,
    bool IsStunOnly);

/// <summary>
/// The weapon menu of each rule, as the stages' scripts build it with
/// <c>Gcl_WpMng_SetWeaponList</c> (MGO2.ELF <c>0xB25840</c>).
/// </summary>
/// <remarks>
/// <para>
/// A Drebin Points round offers the complete set and any other round the limited one. Team
/// Sneaking has a list per side: without Drebin Points its sneaking side has no primary
/// weapon and the Mk. 2 alone. Interval offers the complete set whatever the option.
/// </para>
/// <para>
/// The lists of the unique characters, Snake's included, are left out: no bot plays one.
/// So is the PMM, which the client takes off everyone but one of them.
/// The room's own restrictions are taken off these lists by the client, and so by the
/// reader of them here
/// (<see cref="Mgo2Server.Shared.Domain.GameplayServers.WeaponRestrictionUtils.IsLocked"/>).
/// </para>
/// </remarks>
public static class WeaponMenuUtils
{
    private static readonly WeaponMenu Limited = new(
        [DEagleL, AN94, Doll, Vz83, P90, AK102, M4Custom, SVD, MosinNagant, M870Custom, Shield],
        [Thor, GSR, Mk2],
        [Grenade, StunGrenade, SmokeGrenade, ChaffGrenade, Claymore, Book],
        IsStunOnly: false);

    private static readonly WeaponMenu Complete = new(
        [
            DEagleL, AN94, Doll, M82A2, Vz83, P90, MP5SD2, Patriot, AK102, M4Custom, Mk17, XM8, G3A3, SVD,
            MosinNagant, M14EBR, VSS, DSR1, M870Custom, Saiga12, M60E4, Shield, RPG7,
        ],
        [Thor, GSR, Mk2, Operator, G18C, Mk23, DesertEagle],
        [
            Grenade, WPGrenade, StunGrenade, ChaffGrenade, SmokeGrenade, SmokeGrenadeRed, SmokeGrenadeGreen,
            SmokeGrenadeYellow, EmpGrenade, Claymore, SleepingGasMine, C4, SleepingGasSatchel, Book,
        ],
        IsStunOnly: false);

    private static readonly WeaponMenu LimitedSneakers = new(
        [],
        [Mk2],
        [StunGrenade, SmokeGrenade, ChaffGrenade, EmpGrenade, Book],
        IsStunOnly: true);

    private static readonly WeaponMenu CompleteSneakers = new(
        [Doll, M870Custom, Saiga12, MosinNagant, VSS, Shield],
        [Mk2],
        [
            StunGrenade, ChaffGrenade, SmokeGrenade, SmokeGrenadeRed, SmokeGrenadeGreen, SmokeGrenadeYellow, SmokeGP,
            EmpGrenade, SleepingGasMine, SleepingGasSatchel, Book,
        ],
        IsStunOnly: true);

    private static readonly WeaponMenu LimitedDefenders = new(
        [DEagleL, AN94, Vz83, P90, AK102, M4Custom, SVD],
        [Thor, GSR],
        [Grenade],
        IsStunOnly: false);

    private static readonly WeaponMenu CompleteDefenders = new(
        [
            Doll, DEagleL, AN94, Vz83, MP5SD2, P90, AK102, M4Custom, G3A3, XM8, M870Custom, Saiga12, SVD,
            M14EBR, DSR1, M82A2, RPG7,
        ],
        [Thor, GSR, Operator, Mk23, G18C, DesertEagle],
        [Grenade, WPGrenade, Claymore, C4],
        IsStunOnly: false);

    /// <summary>The menu of a soldier of a round.</summary>
    /// <param name="rule">The round's rule.</param>
    /// <param name="options">The round's options.</param>
    /// <param name="isAttacker">Whether the soldier's side attacks, which in Team Sneaking sneaks.</param>
    /// <returns>The menu, before the room's restrictions.</returns>
    public static WeaponMenu For(int rule, RoundOption options, bool isAttacker)
    {
        var isComplete = options.HasFlag(RoundOption.DrebinPoints) || rule == MatchRuleUtils.Interval;
        if (rule != MatchRuleUtils.TeamSneaking)
        {
            return isComplete ? Complete : Limited;
        }

        return isAttacker
            ? isComplete ? CompleteSneakers : LimitedSneakers
            : isComplete ? CompleteDefenders : LimitedDefenders;
    }
}
