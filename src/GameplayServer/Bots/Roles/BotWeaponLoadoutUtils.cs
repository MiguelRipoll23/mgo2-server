using Mgo2Server.GameplayServer.Rules;
using Mgo2Server.Shared.Domain.GameplayServers;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Which of the weapons open to a bot it carries: its role's own when the round offers
/// one, and otherwise another the round does offer.
/// </summary>
/// <remarks>
/// <para>
/// <b>The ids are the ELF's weapon master table</b> (<see cref="WeaponIdentifier"/>,
/// <c>docs/WEAPONS.md</c>), which is the table the client loads a carried weapon's
/// model from. The replay console's item table is not interchangeable: the two
/// agree for firearms but not for the knives — its <c>AK KNIFE</c> is item <c>89</c>
/// and weapon <c>96</c>, and item <c>89</c> is the attachment row <c>LIGHT</c>. A bot
/// announced with item ids therefore asked the client for a weapon model that is
/// not a weapon, which is the null model header that crashed it.
/// </para>
/// <para>
/// <b>A weapon outside the round's menu is never carried.</b> The menu states the rule's,
/// the side's and the Drebin Points' limits (<see cref="WeaponMenuUtils"/>) and the room's
/// field its own locks. A bot with nothing left takes the stun knife every player has, and
/// goes unarmed where the room locks that too.
/// </para>
/// <para>
/// <b>Some of the menu's weapons are left to players</b> (<see cref="Usable"/>): a bot
/// fires bullets, Mk. 2 darts and blades, so the shield, the doll, the RPG-7
/// and base buster are out. So are AN94, D. EAGLE L and THOR, which no room restriction
/// can lock. The MOSIN-NAGANT is an infiltrator's alone.
/// </para>
/// </remarks>
public static class BotWeaponLoadoutUtils
{
    private static readonly WeaponIdentifier[] Rifles =
    [
        WeaponIdentifier.M4Custom,
        WeaponIdentifier.AK102,
        WeaponIdentifier.G3A3,
        WeaponIdentifier.Mk17,
        WeaponIdentifier.XM8,
    ];

    private static readonly WeaponIdentifier[] SubmachineGuns =
    [
        WeaponIdentifier.P90,
        WeaponIdentifier.MP5SD2,
        WeaponIdentifier.Vz83,
        WeaponIdentifier.Patriot,
    ];

    private static readonly WeaponIdentifier[] SniperRifles =
    [
        WeaponIdentifier.SVD,
        WeaponIdentifier.M14EBR,
        WeaponIdentifier.DSR1,
        WeaponIdentifier.VSS,
    ];

    private static readonly WeaponIdentifier[] Handguns =
    [
        WeaponIdentifier.Operator,
        WeaponIdentifier.Mk23,
        WeaponIdentifier.GSR,
        WeaponIdentifier.DesertEagle,
        WeaponIdentifier.G18C,
    ];

    private static readonly WeaponIdentifier[] Shotguns = [WeaponIdentifier.M870Custom, WeaponIdentifier.Saiga12];

    /// <summary>An infiltrator's stun weapons, one of each family; it changes to the next each life.</summary>
    private static readonly WeaponIdentifier[] StunWeapons =
        [WeaponIdentifier.Mk2, WeaponIdentifier.MosinNagant, WeaponIdentifier.Knife];

    /// <summary>An infiltrator's traps, none of which kills; it changes to the next each life.</summary>
    private static readonly WeaponIdentifier[] Traps =
        [WeaponIdentifier.SleepingGasMine, WeaponIdentifier.Book, WeaponIdentifier.SleepingGasSatchel];

    /// <summary>The weapons a bot knows how to use.</summary>
    private static readonly HashSet<WeaponIdentifier> Usable =
    [
        WeaponIdentifier.Mk2,
        WeaponIdentifier.Operator,
        WeaponIdentifier.Mk23,
        WeaponIdentifier.GSR,
        WeaponIdentifier.DesertEagle,
        WeaponIdentifier.G18C,
        WeaponIdentifier.MP5SD2,
        WeaponIdentifier.P90,
        WeaponIdentifier.Patriot,
        WeaponIdentifier.Vz83,
        WeaponIdentifier.M4Custom,
        WeaponIdentifier.AK102,
        WeaponIdentifier.G3A3,
        WeaponIdentifier.Mk17,
        WeaponIdentifier.XM8,
        WeaponIdentifier.M60E4,
        WeaponIdentifier.M870Custom,
        WeaponIdentifier.Saiga12,
        WeaponIdentifier.VSS,
        WeaponIdentifier.DSR1,
        WeaponIdentifier.M14EBR,
        WeaponIdentifier.SVD,
    ];

    /// <summary>A role's own weapons, the family it asks for first in front.</summary>
    /// <param name="role">The role.</param>
    /// <returns>The families, in the order the role falls back through them.</returns>
    public static IReadOnlyList<IReadOnlyList<WeaponIdentifier>> WeaponsFor(BotRole role) => role switch
    {
        BotRole.Assault => [Rifles, SubmachineGuns],
        BotRole.Support => [[WeaponIdentifier.M60E4], Shotguns, Rifles],
        BotRole.Sniper => [SniperRifles, Rifles],
        BotRole.Recon => [SubmachineGuns, Handguns],
        _ => [StunWeapons],
    };

    /// <summary>Chooses what a bot carries for a life, from what the round and the room leave open.</summary>
    /// <param name="role">The bot's role.</param>
    /// <param name="menu">The menu its side has in the round.</param>
    /// <param name="restrictions">The room's restriction field.</param>
    /// <param name="life">Which life of the bot this is, which an infiltrator's change of weapon and trap counts.</param>
    /// <returns>The loadout; its weapon is <see cref="WeaponIdentifier.None"/> where nothing is open.</returns>
    public static BotLoadout Choose(BotRole role, WeaponMenu menu, byte[]? restrictions, int life)
    {
        ArgumentNullException.ThrowIfNull(menu);

        // The stun knife is on no menu: every soldier has it unless the room locks it.
        bool IsOpen(WeaponIdentifier weapon) => !WeaponRestrictionUtils.IsLocked(restrictions, weapon);
        var carriesKnife = IsOpen(WeaponIdentifier.Knife);
        var offered = menu.Primary.Concat(menu.Secondary).Concat(menu.Support).Where(IsOpen).ToHashSet();
        if (carriesKnife)
        {
            offered.Add(WeaponIdentifier.Knife);
        }

        if (role == BotRole.Infiltrator)
        {
            // Never a lethal gun: with every stun weapon locked it has its CQC and its traps.
            return new(TurnOf(StunWeapons, offered, life), TurnOf(Traps, offered, life), carriesKnife);
        }

        var primary = menu.Primary.Where(weapon => Usable.Contains(weapon) && offered.Contains(weapon)).ToList();
        var secondary = menu.Secondary.Where(weapon => Usable.Contains(weapon) && offered.Contains(weapon)).ToList();
        List<WeaponIdentifier> knife = carriesKnife ? [WeaponIdentifier.Knife] : [];

        // A sneaking side stuns: it takes a lethal weapon only where nothing else is open.
        IEnumerable<IReadOnlyList<WeaponIdentifier>> order = menu.IsStunOnly
            ? [secondary, knife, primary]
            : [.. WeaponsFor(role).Select(family => family.Where(offered.Contains).ToList()), primary, secondary, knife];
        var weapon = order.FirstOrDefault(weapons => weapons.Count > 0) is { } open
            ? open[Random.Shared.Next(open.Count)]
            : WeaponIdentifier.None;
        return new(weapon, WeaponIdentifier.None, carriesKnife);
    }

    private static WeaponIdentifier TurnOf(IEnumerable<WeaponIdentifier> weapons, HashSet<WeaponIdentifier> offered, int life)
    {
        var open = weapons.Where(offered.Contains).ToList();
        return open.Count == 0 ? WeaponIdentifier.None : open[life % open.Count];
    }
}
