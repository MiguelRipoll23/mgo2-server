using Mgo2Server.GameplayServer.Gameplay;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The magazine half of the bot simulation: the magazines clients set on the
/// floor, and the bots of either side they catch.
/// </summary>
/// <remarks>
/// Split out of <c>BotSimulationService.cs</c> to keep it inside the repository's
/// size limit. What the trap looks like on the wire is <see cref="MagazineTrapUtils"/>.
/// </remarks>
public sealed partial class BotSimulationService
{
    private readonly List<PlacedMagazine> magazines = [];
    private readonly Dictionary<byte, byte> magazineCounts = [];

    /// <summary>
    /// Reads a client's weapon pair, and sets a magazine on the floor when the
    /// magazine count it carries has fallen by one.
    /// </summary>
    /// <remarks>
    /// The count is the only thing a placement changes on the wire, so the host has
    /// to remember the last one. A count that rises — a pickup, a resupply, the next
    /// round — is only remembered.
    /// </remarks>
    /// <param name="placerSlot">Slot of the client that wrote the pair.</param>
    /// <param name="pair">The five-byte weapon pair.</param>
    /// <param name="placer">Where the client last said it stands, if it has.</param>
    /// <returns><c>true</c> when a magazine was set down.</returns>
    public bool NoteWeaponPair(byte placerSlot, ReadOnlySpan<byte> pair, PlayerPosition? placer)
    {
        if (MagazineTrapUtils.MagazineCountOf(pair) is not { } count)
        {
            return false;
        }

        var placed = magazineCounts.TryGetValue(placerSlot, out var previous) && count == previous - 1;
        magazineCounts[placerSlot] = count;
        if (!placed || placer is null)
        {
            return false;
        }

        var (x, z) = MagazineTrapUtils.PlacementOf(placer);
        magazines.Add(new PlacedMagazine(x, z, placerSlot));
        logger.LogDebug(
            "Slot {PlacerSlot} set a magazine down at {X:F0},{Z:F0}; {Left} left, {Placed} on the floor",
            placerSlot,
            x,
            z,
            count,
            magazines.Count);
        return true;
    }

    /// <summary>
    /// Plays a magazine's catch on a bot: a bot that comes within reach of one that
    /// has not caught it yet turns to it and stays in the catch's pose until it is
    /// up again.
    /// </summary>
    /// <remarks>
    /// A bot a client holds is not caught: the hold writes its own pose, and a body
    /// written in two poses at once is drawn in neither.
    /// </remarks>
    /// <param name="body">The body.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> while the body is caught and takes no other action.</returns>
    private bool AdvanceMagazineTrap(BotBodyState body, long now)
    {
        if (body.MagazineTrapStartedMilliseconds == 0 && !TryCatch(body, now))
        {
            return false;
        }

        if (MagazineTrapUtils.PoseAt(now - body.MagazineTrapStartedMilliseconds) is not { } pose)
        {
            EndMagazineTrap(body);
            return false;
        }

        body.HeldPose = pose;
        body.Moving = false;
        body.TargetSlot = BotBodyState.NoTarget;
        body.ShotThisBeat = false;
        body.BurstRemaining = 0;
        return true;
    }

    /// <summary>Catches a body in the first magazine within reach that has not caught it.</summary>
    /// <param name="body">The body.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> when a magazine caught it.</returns>
    private bool TryCatch(BotBodyState body, long now)
    {
        if (body.HeldUntilMilliseconds > now)
        {
            return false;
        }

        PlacedMagazine? magazine;
        magazine = magazines.FirstOrDefault(candidate =>
            !candidate.CaughtSlots.Contains(body.SessionSlot) && MagazineTrapUtils.InReach(body, candidate));
        if (magazine is null)
        {
            return false;
        }

        magazine.CaughtSlots.Add(body.SessionSlot);

        body.MagazineTrapStartedMilliseconds = now;
        body.Yaw = BotLocomotionService.YawTowards(magazine.X - body.X, magazine.Z - body.Z);
        logger.LogDebug(
            "Bot in slot {BotSlot} was caught by the magazine slot {PlacerSlot} set down at {X:F0},{Z:F0}",
            body.SessionSlot,
            magazine.PlacerSlot,
            magazine.X,
            magazine.Z);
        return true;
    }

    /// <summary>
    /// Lets a body out of a magazine's catch: it is up, struck, knocked out, held or
    /// dead, any of which writes its own pose instead.
    /// </summary>
    /// <param name="body">The body.</param>
    private static void EndMagazineTrap(BotBodyState body)
    {
        if (body.MagazineTrapStartedMilliseconds == 0)
        {
            return;
        }

        body.MagazineTrapStartedMilliseconds = 0;
        body.HeldPose = null;
    }

    /// <summary>Puts a bot's magazine on the floor.</summary>
    /// <param name="x">Stage <c>x</c>.</param>
    /// <param name="z">Stage <c>z</c>.</param>
    /// <param name="placerSlot">Slot of the bot.</param>
    /// <param name="mates">Slots of its side's bots, which know of it and are not caught.</param>
    /// <returns>The magazine.</returns>
    public PlacedMagazine PlaceMagazine(float x, float z, byte placerSlot, IEnumerable<byte> mates)
    {
        ArgumentNullException.ThrowIfNull(mates);
        var magazine = new PlacedMagazine(x, z, placerSlot);
        magazine.CaughtSlots.Add(placerSlot);
        magazine.CaughtSlots.UnionWith(mates);
        magazines.Add(magazine);
        return magazine;
    }

    /// <summary>Takes a magazine off the floor.</summary>
    /// <param name="magazine">The magazine.</param>
    public void TakeMagazine(PlacedMagazine magazine) => magazines.Remove(magazine);

    /// <summary>Picks every magazine up, because a round is opening.</summary>
    private void ClearMagazines()
    {
        magazines.Clear();
    }
}
