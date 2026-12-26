using Mgo2Server.GameplayServer.Rules;
using Mgo2Server.Shared.Domain.GameplayServers;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Which of the weapons open to a bot it carries: one of its own profile's, and nothing
/// where none of them is open.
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
/// field its own locks.
/// </para>
/// <para>
/// <b>Every weapon a bot can use belongs to one profile, and no profile borrows another's.</b>
/// Four profiles kill and share out the guns and the RPG-7. The infiltrator stuns, and so
/// does everybody on a side that sneaks. A bot whose profile has nothing open goes unarmed.
/// The shield, the doll and the grenades are in no profile: a bot has no use for them.
/// </para>
/// <para>
/// <b>AN94, D. EAGLE L and M82A2 are on the menus but in no profile.</b> The game's files
/// hold no model for them, and a client shown one in a player's hands crashes
/// (<c>docs/WEAPONS.md</c>, "Weapons with no model").
/// </para>
/// <para>
/// <b>The THOR has no lock of its own</b> (<see cref="WeaponRestrictionUtils.IsLockable"/>).
/// No bot carries it in a room that locks weapons, since such a room has no way to say it
/// does not want it.
/// </para>
/// </remarks>
public static class BotWeaponLoadoutUtils
{
    private static readonly WeaponIdentifier[] AssaultWeapons =
    [
        WeaponIdentifier.M4Custom,
        WeaponIdentifier.AK102,
        WeaponIdentifier.G3A3,
        WeaponIdentifier.Mk17,
        WeaponIdentifier.XM8,
    ];

    private static readonly WeaponIdentifier[] SupportWeapons =
    [
        WeaponIdentifier.M60E4,
        WeaponIdentifier.M870Custom,
        WeaponIdentifier.Saiga12,
        WeaponIdentifier.RPG7,
    ];

    private static readonly WeaponIdentifier[] SniperWeapons =
    [
        WeaponIdentifier.SVD,
        WeaponIdentifier.M14EBR,
        WeaponIdentifier.DSR1,
        WeaponIdentifier.VSS,
    ];

    private static readonly WeaponIdentifier[] ReconWeapons =
    [
        WeaponIdentifier.P90,
        WeaponIdentifier.MP5SD2,
        WeaponIdentifier.Vz83,
        WeaponIdentifier.Patriot,
        WeaponIdentifier.Operator,
        WeaponIdentifier.Mk23,
        WeaponIdentifier.GSR,
        WeaponIdentifier.DesertEagle,
        WeaponIdentifier.G18C,
        WeaponIdentifier.Thor,
    ];

    /// <summary>
    /// The stun weapons: all a sneaking side fights with, and an infiltrator's, one of each
    /// family, which changes to the next each life.
    /// </summary>
    private static readonly WeaponIdentifier[] StunWeapons =
        [WeaponIdentifier.Mk2, WeaponIdentifier.MosinNagant, WeaponIdentifier.Knife];

    /// <summary>An infiltrator's traps, none of which kills; it changes to the next each life.</summary>
    private static readonly WeaponIdentifier[] Traps =
        [WeaponIdentifier.SleepingGasMine, WeaponIdentifier.Book, WeaponIdentifier.SleepingGasSatchel];

    /// <summary>A role's own weapons, which are all it ever carries on a side that does not sneak.</summary>
    /// <param name="role">The role.</param>
    /// <returns>The weapons.</returns>
    public static IReadOnlyList<WeaponIdentifier> WeaponsFor(BotRole role) => role switch
    {
        BotRole.Assault => AssaultWeapons,
        BotRole.Support => SupportWeapons,
        BotRole.Sniper => SniperWeapons,
        BotRole.Recon => ReconWeapons,
        _ => StunWeapons,
    };

    /// <summary>Chooses what a bot carries for a life, from what the round and the room leave open.</summary>
    /// <param name="role">The bot's role.</param>
    /// <param name="menu">The menu its side has in the round.</param>
    /// <param name="restrictions">The room's restriction field.</param>
    /// <param name="life">Which life of the bot this is, which an infiltrator's change of weapon and trap counts.</param>
    /// <returns>The loadout; its weapon is <see cref="WeaponIdentifier.None"/> where none of its role's is open.</returns>
    public static BotLoadout Choose(BotRole role, WeaponMenu menu, byte[]? restrictions, int life)
    {
        ArgumentNullException.ThrowIfNull(menu);

        // The stun knife is on no menu: every soldier has it unless the room locks it.
        var carried = menu.Primary.Concat(menu.Secondary).Concat(menu.Support).Append(WeaponIdentifier.Knife).ToList();
        var offered = carried.Where(weapon => !WeaponRestrictionUtils.IsLocked(restrictions, weapon)).ToHashSet();
        var carriesKnife = offered.Contains(WeaponIdentifier.Knife);
        if (role == BotRole.Infiltrator)
        {
            // Never a lethal gun: with every stun weapon locked it has its CQC and its traps.
            return new(TurnOf(StunWeapons, offered, life), TurnOf(Traps, offered, life), carriesKnife);
        }

        // A room that locks weapons cannot lock the THOR, so nobody can say it is not wanted.
        if (offered.Count < carried.Count)
        {
            offered.RemoveWhere(weapon => !WeaponRestrictionUtils.IsLockable(weapon));
        }

        var open = (menu.IsStunOnly ? StunWeapons : WeaponsFor(role)).Where(offered.Contains).ToList();
        var weapon = open.Count == 0 ? WeaponIdentifier.None : open[Random.Shared.Next(open.Count)];
        return new(weapon, WeaponIdentifier.None, carriesKnife);
    }

    private static WeaponIdentifier TurnOf(IEnumerable<WeaponIdentifier> weapons, HashSet<WeaponIdentifier> offered, int life)
    {
        var open = weapons.Where(offered.Contains).ToList();
        return open.Count == 0 ? WeaponIdentifier.None : open[life % open.Count];
    }
}
