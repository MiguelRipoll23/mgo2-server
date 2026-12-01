using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// A magazine a client set on the floor: where it lies and which slots it has
/// already caught.
/// </summary>
/// <param name="X">Stage <c>x</c>, in stage units.</param>
/// <param name="Z">Stage <c>z</c>, in stage units.</param>
/// <param name="PlacerSlot">Slot of the client that set it down.</param>
public sealed record PlacedMagazine(float X, float Z, byte PlacerSlot)
{
    /// <summary>Slots this magazine has caught; it never catches the same one twice.</summary>
    public HashSet<byte> CaughtSlots { get; } = [];
}

/// <summary>
/// The magazine trap: a client sets a magazine on the floor, and an actor that
/// comes near it is drawn to it, crouches over it and gets up again twelve
/// seconds later, whichever side it is on.
/// </summary>
/// <remarks>
/// <para>
/// <b>Measured on <c>.pcapngs/actions/magazine-to-teammate.pcapng</c>.</b> The
/// client (slot 5) carries the magazine as its weapon pair <c>00 45 00 00 03</c>,
/// and each one it sets down is the pair's last byte falling by one — <c>03</c> to
/// <c>02</c> at t+24.47, to <c>01</c> at t+27.07, to <c>00</c> at t+38.20 — on the
/// same seventeen-byte <c>c1 08 … 00</c> / <c>01 09 … 00</c> set-down pose the SG
/// mine capture writes. No damage record and no other record names the victim: the
/// victim's host decides the catch.
/// </para>
/// <para>
/// <b>The victim's host answers 0.2 s later.</b> Slot 3, a teammate standing still,
/// writes <c>41 30</c> at t+24.68 and slot 2 at t+27.28, each turned to a point
/// about 66 tenths in front of the placer on the placer's heading — slot 3 on
/// <c>0x0e14</c>, slot 2 on <c>0x4f57</c>, both matching that point to a degree.
/// The body does not move and keeps its weapon pair and <c>00 ff 00</c> state.
/// Both catches run the same course: <c>41 30</c> 3.17 s, <c>a1 30</c> to 11.18 s,
/// <c>e1 30</c> to 12.18 s, then <c>21 00</c>.
/// </para>
/// <para>
/// <b>A magazine stays and catches again, but not the same actor.</b> Slot 3, up at
/// t+36.86 and stepping to 109 tenths of the second magazine, is caught by it at
/// t+37.16 and turns to face it (<c>0x911f</c>); slot 2, up at t+39.46 at 52 tenths
/// of that same magazine, and slot 3 at 48 tenths of the first, are not caught
/// again. Standing at 131 tenths, slot 3 was not caught. The reach is therefore
/// taken as 120 tenths.
/// </para>
/// </remarks>
public static class MagazineTrapUtils
{
    /// <summary>The magazine's item id in the weapon pair: <c>0x45</c>.</summary>
    public const byte MagazineWeapon = 0x45;

    /// <summary>
    /// How far in front of the placer the magazine lies, in stage units: 66 tenths
    /// in both of the capture's catches.
    /// </summary>
    public const float PlacementDistance = 660f;

    /// <summary>How near an actor has to come to be caught, in stage units.</summary>
    public const float Reach = 1200f;

    /// <summary>How long a catch lasts, in milliseconds.</summary>
    public const int TrapMilliseconds = 12_180;

    /// <summary>The catch's course: <c>41 30</c>, then <c>a1 30</c>, then <c>e1 30</c>.</summary>
    private static readonly (int From, byte Head, byte Pose)[] Course =
    [
        (0, 0x41, (byte)ActorAnimation.MagazineTrap),
        (3_170, 0xa1, (byte)ActorAnimation.MagazineTrap),
        (11_180, 0xe1, (byte)ActorAnimation.MagazineTrap),
    ];

    /// <summary>
    /// The magazine count a client's weapon pair carries, when the pair is the
    /// magazine's.
    /// </summary>
    /// <param name="pair">The five-byte weapon pair.</param>
    /// <returns>The count, or <c>null</c> when the pair carries another weapon.</returns>
    public static byte? MagazineCountOf(ReadOnlySpan<byte> pair) =>
        pair.Length == WeaponPairUtils.BodyLength && pair[WeaponPairUtils.WeaponIndex] == MagazineWeapon
            ? pair[WeaponPairUtils.AmmoIndex]
            : null;

    /// <summary>Where a magazine set down from a position lies.</summary>
    /// <param name="placer">The placer's position, at a tenth of a unit.</param>
    /// <returns>The magazine's stage <c>x</c> and <c>z</c>.</returns>
    public static (float X, float Z) PlacementOf(PlayerPosition placer)
    {
        ArgumentNullException.ThrowIfNull(placer);

        var angle = (ushort)placer.Heading / 65536f * 2f * MathF.PI;
        return (
            (placer.X * 10f) + (MathF.Sin(angle) * PlacementDistance),
            (placer.Z * 10f) + (MathF.Cos(angle) * PlacementDistance));
    }

    /// <summary>Whether a body is near enough to a magazine to be caught by it.</summary>
    /// <param name="body">The body.</param>
    /// <param name="magazine">The magazine.</param>
    /// <returns><c>true</c> within <see cref="Reach"/>.</returns>
    public static bool InReach(BotBodyState body, PlacedMagazine magazine)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(magazine);

        var deltaX = magazine.X - body.X;
        var deltaZ = magazine.Z - body.Z;
        return (deltaX * deltaX) + (deltaZ * deltaZ) <= Reach * Reach;
    }

    /// <summary>The caught body's pose at a time into the catch.</summary>
    /// <param name="elapsed">Milliseconds since the catch.</param>
    /// <returns>The two pose bytes, or <c>null</c> once the body is up.</returns>
    public static (byte Head, byte Pose)? PoseAt(long elapsed)
    {
        if (elapsed < 0 || elapsed >= TrapMilliseconds)
        {
            return null;
        }

        var step = Course.Last(entry => entry.From <= elapsed);
        return (step.Head, step.Pose);
    }
}
