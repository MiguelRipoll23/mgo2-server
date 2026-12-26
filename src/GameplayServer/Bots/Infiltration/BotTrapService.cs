using System.Numerics;
using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.Rules;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>One pulse of a bot's sleeping gas on one actor.</summary>
/// <param name="VictimSlot">Slot it reaches.</param>
/// <param name="VictimIsBot">Whether a bot holds that slot.</param>
/// <param name="OwnerSlot">Slot of the bot that set the trap.</param>
/// <param name="Trap">The trap.</param>
/// <param name="Points">Stamina it takes.</param>
/// <param name="Position">Where the trap went off.</param>
/// <param name="IsLast">Whether it empties a full bar, which knocks the victim out.</param>
public sealed record BotGasPulse(
    byte VictimSlot,
    bool VictimIsBot,
    byte OwnerSlot,
    WeaponIdentifier Trap,
    int Points,
    BotPosition Position,
    bool IsLast);

/// <summary>
/// The traps the bots set down: when an enemy sets one off, and what it does.
/// </summary>
/// <remarks>
/// <para>
/// The side that owns a trap decides when it goes off (<c>MineTrap_TickAndPublishRemoval</c>,
/// ELF <c>0x7dae48</c>) and deals its damage, and a bot's side is this host. The distances
/// are the game's own, in stage units.
/// </para>
/// <para>
/// <b>A mine</b> goes off for a body that touches the 1500-unit ball around it in clear
/// sight of it, unless that body crawls or lies (<c>MineTrap_OnContact</c>, <c>0x7c6c00</c>). Its
/// gas fills 3000 units for 3 s, at full strength up to half of that and half as strong at
/// the edge (<c>GasBlast_OnHit</c>, <c>0x7d75e0</c>). <b>A satchel</b> has no trigger of its own:
/// whoever set it sets it off (<c>ExplosiveTrap_Update</c>, <c>0x7d35c8</c>), and its gas grows
/// from 1000 to 2500 units and stays for 8 s. When a bot does so is a design choice.
/// </para>
/// <para>
/// The pulses are measured: the mine's on <c>sleep-by-sgmines.pcapng</c>, the satchel's on
/// <c>different-explosives-mines-grenades-on-me.pcapng</c> at t+82.8. An empty magazine is
/// read by the client of the player it catches, and is taken away once it is read, as a real
/// host does twelve seconds on. A trap is cleared a few seconds after its owner's death
/// (<c>MineTrap_RemoveAllOfOwner</c>, <c>0x7db8a0</c>).
/// </para>
/// </remarks>
/// <param name="rules">The round's rule, whose devices the traps are.</param>
/// <param name="simulation">The bots' bodies, which a magazine catches.</param>
/// <param name="destinations">Says what stands between a trap and an actor.</param>
public sealed class BotTrapService(
    RuleEngineService rules,
    BotSimulationService simulation,
    BotMovementDestinationService destinations)
{
    private const float MineTriggerRadius = 1_500f;
    private const float SatchelTriggerRadius = 2_000f;
    private const float FullStrengthShare = 0.5f;
    private const int OwnerDownMilliseconds = 3_000;
    private const int ReadMilliseconds = 12_400;

    private static readonly GasFigures Mine = new([187, 176, 165], 330, 200, 3_000, 3_000f, 3_000f, 0);
    private static readonly GasFigures Satchel = new([73, 126, 158, 177], 30, 235, 8_000, 1_000f, 2_500f, 1_000);

    private readonly List<ArmedTrap> traps = [];

    /// <summary>Forgets every trap, because a round opens or ends.</summary>
    public void Reset() => traps.Clear();

    /// <summary>Sets a bot's trap down.</summary>
    /// <param name="owner">Slot of the bot.</param>
    /// <param name="side">Its side, or null in a rule without sides.</param>
    /// <param name="placement">The trap and its place.</param>
    /// <param name="mates">Slots of the bots on its side, which walk round its magazines.</param>
    /// <returns>A task that ends once the rule holds the trap.</returns>
    public async Task SetDownAsync(byte owner, short? side, BotTrapPlacement placement, IEnumerable<byte> mates)
    {
        ArgumentNullException.ThrowIfNull(placement);
        var at = placement.Position;
        var objectId = await rules.SetDownTrapAsync(
            owner, (WorldObjectItem)(byte)placement.Trap, new RuleStagePoint((int)at.X, (int)at.Y, (int)at.Z));
        if (objectId is not { } identifier)
        {
            return;
        }

        var magazine = placement.Trap == WeaponIdentifier.Book
            ? simulation.PlaceMagazine(at.X, at.Z, owner, mates)
            : null;
        traps.Add(new ArmedTrap(identifier, owner, side, placement, magazine));
    }

    /// <summary>One beat of the traps.</summary>
    /// <param name="actors">The living actors.</param>
    /// <param name="map">The round's map.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The gas that reaches somebody on this beat.</returns>
    public async Task<IReadOnlyList<BotGasPulse>> AdvanceAsync(IReadOnlyList<BotActorView> actors, int map, long now)
    {
        ArgumentNullException.ThrowIfNull(actors);
        if (traps.Count == 0)
        {
            return [];
        }

        var lying = await rules.LyingDevicesAsync();
        var pulses = new List<BotGasPulse>();
        foreach (var trap in traps.ToList())
        {
            if (trap.WentOffMilliseconds != 0)
            {
                Blast(trap, actors, map, now, pulses);
            }
            else if (!lying.Contains(trap.ObjectId))
            {
                // A client took it away or destroyed it.
                Forget(trap);
            }
            else if (IsOwnerGone(trap, actors, now))
            {
                Forget(trap);
                await rules.EndTrapAsync(trap.ObjectId, WorldObjectRemovalReason.TakenAway);
            }
            else if (trap.Magazine is { } magazine)
            {
                await AdvanceMagazineAsync(trap, magazine, actors, now);
            }
            else if (IsSetOff(trap, actors, map))
            {
                trap.WentOffMilliseconds = now;
                await rules.EndTrapAsync(trap.ObjectId, WorldObjectRemovalReason.WentOff);
            }
        }

        return pulses;
    }

    private async Task AdvanceMagazineAsync(
        ArmedTrap trap, PlacedMagazine magazine, IReadOnlyList<BotActorView> actors, long now)
    {
        if (trap.ReadMilliseconds == 0)
        {
            if (actors.Any(actor =>
                    actor.Motion is ActorMotion.MagazineNotice or ActorMotion.MagazineNoticeSecond or ActorMotion.MagazineRead
                    && DistanceTo(trap, actor) <= MagazineTrapUtils.Reach))
            {
                trap.ReadMilliseconds = now;
                simulation.TakeMagazine(magazine);
            }
        }
        else if (now - trap.ReadMilliseconds >= ReadMilliseconds)
        {
            Forget(trap);
            await rules.EndTrapAsync(trap.ObjectId, WorldObjectRemovalReason.TakenAway);
        }
    }

    /// <summary>Whether a trap's owner has been down long enough for its traps to be cleared.</summary>
    private static bool IsOwnerGone(ArmedTrap trap, IReadOnlyList<BotActorView> actors, long now)
    {
        if (actors.Any(actor => actor.SessionSlot == trap.Owner))
        {
            trap.OwnerDownSinceMilliseconds = 0;
            return false;
        }

        if (trap.OwnerDownSinceMilliseconds == 0)
        {
            trap.OwnerDownSinceMilliseconds = now;
        }

        return trap.ReadMilliseconds == 0 && now - trap.OwnerDownSinceMilliseconds >= OwnerDownMilliseconds;
    }

    private bool IsSetOff(ArmedTrap trap, IReadOnlyList<BotActorView> actors, int map)
    {
        if (trap.Placement.Trap != WeaponIdentifier.SleepingGasSatchel)
        {
            return actors.Any(actor =>
                actor.Posture is ActorPosture.Standing or ActorPosture.Crouched
                && IsReached(trap, actor, MineTriggerRadius, map));
        }

        // Its owner presses the trigger: awake, with its hands free and out of the gas itself.
        return actors.FirstOrDefault(actor => actor.SessionSlot == trap.Owner) is { IsKnockedOut: false } owner
            && !BotInfiltrationUtils.IsCaptured(owner.Motion)
            && DistanceTo(trap, owner) > Satchel.Radius
            && actors.Any(actor => !actor.IsKnockedOut && IsReached(trap, actor, SatchelTriggerRadius, map));
    }

    /// <summary>
    /// The gas of a trap that went off: each actor in it is drugged pulse by pulse from the
    /// moment it breathes it, until its bar is empty.
    /// </summary>
    private void Blast(ArmedTrap trap, IReadOnlyList<BotActorView> actors, int map, long now, List<BotGasPulse> pulses)
    {
        var gas = trap.Placement.Trap == WeaponIdentifier.SleepingGasSatchel ? Satchel : Mine;
        var elapsed = now - trap.WentOffMilliseconds - gas.DelayMilliseconds;
        if (elapsed < 0)
        {
            return;
        }

        if (elapsed >= gas.LifeMilliseconds)
        {
            Forget(trap);
            return;
        }

        var radius = gas.RadiusAt(elapsed);
        foreach (var actor in actors)
        {
            var dose = trap.Doses.GetValueOrDefault(actor.SessionSlot);
            if (now < dose.NextMilliseconds
                || dose.Points >= BotBodyState.MaximumVitals
                || dose.Pulses == gas.Points.Length
                || !IsReached(trap, actor, radius, map))
            {
                continue;
            }

            var points = (int)(gas.Points[dose.Pulses] * StrengthAt(DistanceTo(trap, actor), gas.Radius));
            var total = dose.Points + points;
            trap.Doses[actor.SessionSlot] = new Dose(dose.Pulses + 1, total, now + gas.PulseMilliseconds);
            pulses.Add(new BotGasPulse(
                actor.SessionSlot,
                actor.IsBot,
                trap.Owner,
                trap.Placement.Trap,
                points,
                trap.Placement.Position,
                IsLast: total >= BotBodyState.MaximumVitals));
        }
    }

    private static float StrengthAt(float distance, float radius)
    {
        var full = radius * FullStrengthShare;
        return distance <= full ? 1f : 1f - (0.5f * Math.Min(1f, (distance - full) / full));
    }

    private void Forget(ArmedTrap trap)
    {
        traps.Remove(trap);
        if (trap.Magazine is { } magazine)
        {
            simulation.TakeMagazine(magazine);
        }
    }

    private bool IsReached(ArmedTrap trap, BotActorView actor, float radius, int map)
    {
        if (actor.IsProtected || actor.SessionSlot == trap.Owner || (trap.Side is { } side && actor.Side == side)
            || DistanceTo(trap, actor) > radius)
        {
            return false;
        }

        var at = trap.Placement.Position;
        return destinations.CanSee(
            map,
            at with { Y = at.Y + BotPathfindingService.BodyAboveFloor },
            new BotPosition(actor.X, actor.Y - BotPositionBodiesUtils.WireHeightOffset, actor.Z));
    }

    /// <summary>From the middle of an actor's body to where that body would be, stood on the trap.</summary>
    private static float DistanceTo(ArmedTrap trap, BotActorView actor)
    {
        var at = trap.Placement.Position;
        var stands = at.Y + BotPathfindingService.BodyAboveFloor + BotPositionBodiesUtils.WireHeightOffset;
        return new Vector3(actor.X - at.X, actor.Y - stands, actor.Z - at.Z).Length();
    }

    /// <summary>What a gas does, from the moment its trap is removed.</summary>
    private sealed record GasFigures(
        int[] Points,
        int DelayMilliseconds,
        int PulseMilliseconds,
        int LifeMilliseconds,
        float StartRadius,
        float Radius,
        int GrowthMilliseconds)
    {
        public float RadiusAt(long elapsed) => elapsed >= GrowthMilliseconds
            ? Radius
            : StartRadius + ((Radius - StartRadius) * elapsed / GrowthMilliseconds);
    }

    /// <summary>What one actor has breathed of a gas.</summary>
    private readonly record struct Dose(int Pulses, int Points, long NextMilliseconds);

    private sealed class ArmedTrap(
        ushort objectId,
        byte owner,
        short? side,
        BotTrapPlacement placement,
        PlacedMagazine? magazine)
    {
        public ushort ObjectId => objectId;

        public byte Owner => owner;

        public short? Side => side;

        public BotTrapPlacement Placement => placement;

        public PlacedMagazine? Magazine => magazine;

        public long WentOffMilliseconds { get; set; }

        public long ReadMilliseconds { get; set; }

        public long OwnerDownSinceMilliseconds { get; set; }

        public Dictionary<byte, Dose> Doses { get; } = [];
    }
}
