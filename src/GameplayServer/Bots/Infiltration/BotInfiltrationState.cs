using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// What an infiltrator keeps between ticks: its loadout and traps, the cardboard box, and
/// the CQC hold it has on somebody.
/// </summary>
public sealed class BotInfiltrationState
{
    /// <summary>
    /// Which life the bot is on, which picks its stun weapon and its kind of trap. Each bot
    /// starts at its own, so a team of them does not carry the same.
    /// </summary>
    public int Life { get; set; } = Random.Shared.Next(6);

    /// <summary>What it carries in this life.</summary>
    public BotLoadout Loadout { get; private set; } = new(WeaponIdentifier.None, WeaponIdentifier.None, false);

    /// <summary>Traps left to set down in this life.</summary>
    public int TrapsLeft { get; set; }

    /// <summary>When the next trap may be set down, zero before the first was planned.</summary>
    public long NextTrapMilliseconds { get; set; }

    /// <summary>When it bent down to set a trap, zero while it sets none.</summary>
    public long TrapStartedMilliseconds { get; set; }

    /// <summary>Whether the trap it bent down for lies on the floor.</summary>
    public bool TrapLies { get; set; }

    /// <summary>Where its latest trap goes.</summary>
    public BotPosition? TrapPosition { get; set; }

    /// <summary>Whether it is setting a trap down.</summary>
    public bool IsPlacingTrap => TrapStartedMilliseconds != 0;

    /// <summary>When it got into the box, zero outside it.</summary>
    public long BoxStartedMilliseconds { get; set; }

    /// <summary>When it may get into the box again.</summary>
    public long NextBoxMilliseconds { get; set; }

    /// <summary>Whether it sits in the box.</summary>
    public bool WearsBox => BoxStartedMilliseconds != 0;

    /// <summary>Slot it reaches for or holds, or <see cref="BotBodyState.NoTarget"/>.</summary>
    public byte GrabbedSlot { get; set; } = BotBodyState.NoTarget;

    /// <summary>When it reached out.</summary>
    public long GrabStartedMilliseconds { get; set; }

    /// <summary>Whether the hold ends in a cut throat rather than a choke.</summary>
    public bool GrabCuts { get; set; }

    /// <summary>Whether the reach caught its victim.</summary>
    public bool GrabCaught { get; set; }

    /// <summary>When the hold did its work, zero before.</summary>
    public long GrabLandedMilliseconds { get; set; }

    /// <summary>Until when the letting go is written.</summary>
    public long GrabReleaseUntilMilliseconds { get; set; }

    /// <summary>When it may reach for somebody again.</summary>
    public long NextGrabMilliseconds { get; set; }

    /// <summary>When it may stab again.</summary>
    public long NextStabMilliseconds { get; set; }

    /// <summary>What its body plays, or null for the ordinary poses.</summary>
    public ActorMotion? Motion { get; set; }

    /// <summary>The held slot its position record ends in, or null for a record without one.</summary>
    public byte? HeldSlotOnWire { get; set; }

    /// <summary>Opens a life with what it carries.</summary>
    /// <param name="loadout">The loadout.</param>
    public void Begin(BotLoadout loadout)
    {
        ArgumentNullException.ThrowIfNull(loadout);
        Loadout = loadout;
        TrapsLeft = loadout.Trap == WeaponIdentifier.None ? 0 : BotInfiltrationUtils.TrapsPerLife;
        NextTrapMilliseconds = 0;
        TrapPosition = null;
        NextBoxMilliseconds = 0;
        NextGrabMilliseconds = 0;
        NextStabMilliseconds = 0;
        Stop();
    }

    /// <summary>Drops whatever it is in the middle of.</summary>
    public void Stop()
    {
        TrapStartedMilliseconds = 0;
        TrapLies = false;
        BoxStartedMilliseconds = 0;
        GrabbedSlot = BotBodyState.NoTarget;
        GrabStartedMilliseconds = 0;
        GrabCuts = false;
        GrabCaught = false;
        GrabLandedMilliseconds = 0;
        GrabReleaseUntilMilliseconds = 0;
        Motion = null;
        HeldSlotOnWire = null;
    }
}
