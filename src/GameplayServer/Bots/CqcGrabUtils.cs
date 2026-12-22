using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// A client's CQC grab as its own position record states it: the grabber's
/// stance, animation and place, and the slot it holds.
/// </summary>
/// <param name="HeldSlot">Slot the grab names in its trailing byte.</param>
/// <param name="Head">The grabber's head byte, which carries its stance.</param>
/// <param name="Animation">
/// The grabber's pose byte without the armed bit: <c>1F</c>, <c>21</c>, <c>23</c>
/// are odd, so the acting bit is part of the value and is not masked off.
/// </param>
/// <param name="X">Grabber's stage <c>x</c> at a tenth of a unit.</param>
/// <param name="Y">Grabber's height at a tenth of a unit: the floor it stands on.</param>
/// <param name="Z">Grabber's stage <c>z</c> at a tenth of a unit.</param>
/// <param name="Heading">Grabber's heading.</param>
public sealed record CqcGrab(
    byte HeldSlot,
    byte Head,
    byte Animation,
    short X,
    short Y,
    short Z,
    ushort Heading)
{
    /// <summary>The grabber's stance, from the head byte.</summary>
    public ActorStance Stance => (ActorStance)(Head >> ActorPoseUtils.StanceShift);
}

/// <summary>
/// Reads a client's CQC grab out of its position record, and states the pose the
/// held actor answers it with.
/// </summary>
/// <remarks>
/// <para>
/// <b>The grab is a seventeen-byte position record, and the victim's host has to
/// answer it.</b> <c>.pcapngs/actions/cqc.pcapng</c>: the console in slot 2 writes
/// its ordinary sixteen-byte position with one byte more — the held slot —
/// <c>a1 1f 00 00 00 00 b9 04 59 00 41 05 93 70 00 00 01</c> at t+61.42, and its
/// state stays <c>00 ff 00</c> throughout. About 180 ms later the host writes the
/// victim (slot 1) as <c>41 37</c> on the grabber's own heading <c>0x7093</c>,
/// about 43 tenths in front of it, and drops the victim's state to
/// <c>00 ff 00</c>. A trailing <c>ff</c> is the release. A host that never
/// answers leaves the grabber's client with a grab that does not settle.
/// </para>
/// <para>
/// The grabber's animation picks the answer, over the capture's seven grabs:
/// <c>1F</c>/<c>20</c> grab and hold → <c>41 37</c>; <c>21</c> choke →
/// <c>E1 35</c>/<c>01 35</c> while the victim's stamina falls <c>0x18</c> a beat
/// to zero, then <c>81 1A</c>; <c>23</c>/<c>24</c> from a knocked-down head →
/// <c>21 36</c>/<c>E1 36</c> with the same drain on <c>24</c>; <c>23</c> from a
/// prone head → the thrown <c>21 33</c>, turned about; <c>2A</c>/<c>2B</c> a drag
/// of a stunned body → <c>01 3A</c>/<c>41 3A</c>, turned about.
/// </para>
/// </remarks>
public static class CqcGrabUtils
{
    /// <summary>Length of the position record that carries a grab.</summary>
    public const int GrabBodyLength = 17;

    /// <summary>
    /// How far in front of the grabber the held body stands, in stage units:
    /// 43 tenths in every one of the capture's grabs.
    /// </summary>
    public const float HoldDistance = 430f;

    /// <summary>
    /// How far in front of the grabber a body stands while it is held for a front
    /// hold, before the choke closes in: 61 to 62 tenths in the working host's
    /// <c>c1 23</c> and <c>a1 23</c> holds (<c>cqc-hold-emulator</c>, <c>cqc</c>).
    /// </summary>
    public const float FrontHoldDistance = 610f;

    /// <summary>
    /// How far round from the grabber's heading the choked body stands: 30 degrees
    /// in all 67 of the working host's <c>35</c> beats, <c>e1 35</c> and <c>01 35</c>.
    /// </summary>
    private const float ChokeBearingDegrees = 30f;

    /// <summary>
    /// How long a step of the grabber's lasts before the held body's pose follows,
    /// in milliseconds: the working host writes the old pose for two or three beats.
    /// </summary>
    public const int PoseLagMilliseconds = 90;

    /// <summary>Stamina a choke takes off the held body on each of the grabber's beats.</summary>
    public const int ChokeStaminaPerBeat = 0x18;

    /// <summary>
    /// Stamina a throw to the ground takes, once: <c>stun-by-throwing-to-ground</c>
    /// slot 5 falls <c>fa</c> to <c>1f</c> on the first throw at t+52.62, and the
    /// second, before it has refilled, empties the bar and leaves <c>c1 1a</c>.
    /// </summary>
    public const int ThrowStamina = 219;

    /// <summary>
    /// How long after a throw picks the body up it hits the floor and the stamina
    /// is spent, in milliseconds: 0.70 s and 0.69 s in the throw capture.
    /// </summary>
    public const int ThrowImpactMilliseconds = 700;

    /// <summary>
    /// How far behind the grabber a thrown body lands, in stage units: about five
    /// units in that capture, on the grabber's own heading.
    /// </summary>
    public const float LandingDistance = 500f;

    /// <summary>
    /// The thrown body's landing after the release, in milliseconds from it, as the
    /// capture writes it twice: the thrown <c>21 33</c> for 0.7 s, then
    /// <c>81 03</c>, <c>01 04</c>, <c>81 01</c>, <c>01 01</c>, <c>61 81</c> and
    /// <c>c1 81</c>, standing again 2.25 s after the release.
    /// </summary>
    private static readonly (int From, byte Head, byte Pose)[] Landing =
    [
        (0, 0x21, 0x33),
        (700, 0x81, 0x03),
        (820, 0x01, 0x04),
        (1300, 0x81, 0x01),
        (1500, 0x01, 0x01),
        (1950, 0x61, 0x81),
        (2100, 0xc1, 0x81),
    ];

    /// <summary>How long the landing lasts from the release, in milliseconds.</summary>
    public const int LandingMilliseconds = 2250;

    private const byte GrabAnimation = 0x1f;
    private const byte HoldAnimation = 0x20;
    private const byte ChokeAnimation = 0x21;
    private const byte FrontHoldAnimation = 0x23;
    private const byte FrontChokeAnimation = 0x24;
    private const byte StrikeAnimation = 0x25;
    private const byte DragAnimation = 0x2a;
    private const byte DragWalkAnimation = 0x2b;
    private const byte ThrownAnimation = 0x33;

    /// <summary>
    /// Reads the grab a position body carries.
    /// </summary>
    /// <param name="body">A client's position body.</param>
    /// <returns>
    /// The grab, a grab with <see cref="BotBodyState.NoTarget"/> as its slot for a
    /// release, or <c>null</c> when the body is not a grab.
    /// </returns>
    public static CqcGrab? Read(ReadOnlySpan<byte> body)
    {
        if (body.Length != GrabBodyLength)
        {
            return null;
        }

        var slot = body[16];
        if (slot != BotBodyState.NoTarget && slot is 0 or >= 24)
        {
            return null;
        }

        return new CqcGrab(
            slot,
            body[0],
            (byte)(body[1] & ~ActorPoseUtils.RunningBit),
            ReadInt16(body, 6),
            ReadInt16(body, 8),
            ReadInt16(body, 10),
            (ushort)ReadInt16(body, 12));
    }

    /// <summary>
    /// Whether the grab is a throw to the ground: a grab or front hold from the
    /// prone head <c>81</c> — <c>81 1f</c> and <c>81 23</c> in both captures.
    /// </summary>
    /// <param name="grab">The grab.</param>
    /// <returns><c>true</c> for a throw.</returns>
    public static bool Throws(CqcGrab grab) =>
        grab.Stance is ActorStance.Prone
            && grab.Animation is GrabAnimation or FrontHoldAnimation;

    /// <summary>The landing's pose at a time after the release.</summary>
    /// <param name="elapsed">Milliseconds since the release.</param>
    /// <returns>The two pose bytes, or <c>null</c> once the body is up.</returns>
    public static (byte Head, byte Pose)? LandingPoseAt(long elapsed)
    {
        if (elapsed < 0 || elapsed >= LandingMilliseconds)
        {
            return null;
        }

        var step = Landing.Last(entry => entry.From <= elapsed);
        return (step.Head, step.Pose);
    }

    /// <summary>Whether the grab is a choke, which drains the held body's stamina.</summary>
    /// <param name="grab">The grab.</param>
    /// <returns><c>true</c> for the choke and the front choke.</returns>
    public static bool Chokes(CqcGrab grab) =>
        grab.Animation is ChokeAnimation or FrontChokeAnimation;

    /// <summary>
    /// The head and pose bytes the held body answers a grab with, and whether it
    /// faces away from the grabber's heading.
    /// </summary>
    /// <remarks>
    /// Read off the working host's <c>cqc-hold-emulator.pcapng</c> and <c>cqc.pcapng</c>:
    /// a front hold from <c>c1 23</c> is <c>21 36</c> and from <c>a1 23</c> it is
    /// <c>01 36</c> turned about; the front choke <c>24</c> is <c>41 36</c> for a beat or
    /// three, then <c>e1 36</c> while the grabber's head stays <c>e1</c> and <c>81 36</c>
    /// once it is <c>01</c>; <c>25</c> is <c>01 37</c>; and <c>61 20</c> is <c>e1 35</c>
    /// after its lag.
    /// </remarks>
    /// <param name="grab">The grab.</param>
    /// <param name="stunned">Whether the held body is knocked out.</param>
    /// <param name="sinceStep">Milliseconds since the grabber last changed head or animation.</param>
    /// <param name="previousHead">The pose the body was held in a beat ago, or <c>0</c>.</param>
    /// <param name="previousPose">The pose byte that goes with it.</param>
    /// <returns>The two pose bytes, and whether the heading is turned about.</returns>
    public static (byte Head, byte Pose, bool TurnedAbout) VictimPoseOf(
        CqcGrab grab,
        bool stunned,
        long sinceStep = long.MaxValue,
        byte previousHead = 0,
        byte previousPose = 0)
    {
        ArgumentNullException.ThrowIfNull(grab);

        if (grab.Animation is DragAnimation)
        {
            return (0x01, (byte)ActorAnimation.CqcThrow, true);
        }

        if (grab.Animation is DragWalkAnimation)
        {
            return (0x41, (byte)ActorAnimation.CqcThrow, true);
        }

        if (Throws(grab))
        {
            return stunned
                ? ((byte)0xc1, (byte)ActorAnimation.Stun, true)
                : ((byte)0x21, ThrownAnimation, true);
        }

        if (stunned)
        {
            return (0x81, (byte)ActorAnimation.Stun, false);
        }

        var lagging = sinceStep < PoseLagMilliseconds;
        const byte chokeHold = (byte)ActorAnimation.ChokeHold;
        switch (grab.Animation)
        {
            case ChokeAnimation:
                return (0x01, (byte)ActorAnimation.Choke, false);
            case FrontChokeAnimation:
                if (lagging)
                {
                    return ((byte)0x41, chokeHold, false);
                }

                return (grab.Head == 0x01 ? (byte)0x81 : (byte)0xe1, chokeHold, false);
            case FrontHoldAnimation:
                if (grab.Head == 0xe1)
                {
                    // The grabber's head rises to `e1` as the choke starts: the held
                    // body keeps the pose it had until the choke's own `41 36`.
                    return previousPose == chokeHold && previousHead != 0
                        ? (previousHead, chokeHold, previousHead == 0x01)
                        : ((byte)0x41, chokeHold, false);
                }

                return grab.Head == 0xa1
                    ? ((byte)0x01, chokeHold, true)
                    : ((byte)0x21, chokeHold, false);
            case StrikeAnimation:
                return ((byte)0x01, (byte)ActorAnimation.CqcHold, false);
            case HoldAnimation when grab.Head == 0x61:
                return lagging
                    ? ((byte)0x41, (byte)ActorAnimation.CqcHold, false)
                    : ((byte)0xe1, (byte)ActorAnimation.Choke, false);
            default:
                return (0x41, (byte)ActorAnimation.CqcHold, false);
        }
    }

    /// <summary>
    /// Places a held body where the grab holds it: in front of the grabber, on the
    /// grabber's heading or turned about from it.
    /// </summary>
    /// <param name="body">The held body.</param>
    /// <param name="grab">The grab.</param>
    /// <param name="turnedAbout">Whether the body faces away from the grabber's heading.</param>
    /// <param name="pose">The pose byte the body is written in, which sets its distance and bearing.</param>
    public static void Place(BotBodyState body, CqcGrab grab, bool turnedAbout, byte pose = 0)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(grab);

        // **The held body stands on the grabber's floor.** A bot keeps its spawn's
        // height wherever it walks, so a hold taken on higher ground put it nearly
        // three units under its grabber (a live run at 18:45: the grabber at 128,
        // the bot at 100), and the console waited at the choke's `61 20` for a body
        // that never came into place. Every capture's victim sits on its grabber's
        // floor, 11 to 20 tenths above the grabber's own height — the body's centre
        // the record writes (`BotPositionBodiesUtils`).
        // **The distance and bearing follow the pose** (`cqc-hold-emulator`): a front
        // hold `36` stands 61 tenths off until the choke pulls it to 43, and the choke's
        // `35` beats stand 30 degrees round from the grabber's heading.
        var distance = pose == (byte)ActorAnimation.ChokeHold && grab.Animation is FrontHoldAnimation
            ? FrontHoldDistance
            : HoldDistance;
        var bearing = pose == (byte)ActorAnimation.Choke ? ChokeBearingDegrees : 0f;
        var angle = (grab.Heading / 65536f * 2f * MathF.PI) + (bearing * MathF.PI / 180f);
        body.Y = grab.Y * 10f;
        body.X = (grab.X * 10f) + (MathF.Sin(angle) * distance);
        body.Z = (grab.Z * 10f) + (MathF.Cos(angle) * distance);
        body.Yaw = (ushort)(turnedAbout ? grab.Heading ^ 0x8000 : grab.Heading);

        // The route it was on started somewhere else.
        body.ClearRoute();
    }

    /// <summary>
    /// Where a thrown body lands: behind the grabber's place when it threw, on the
    /// grabber's heading.
    /// </summary>
    /// <param name="grab">The throw.</param>
    /// <returns>The landing's stage <c>x</c>, <c>z</c> and heading.</returns>
    public static (float X, float Z, ushort Yaw) LandingOf(CqcGrab grab)
    {
        ArgumentNullException.ThrowIfNull(grab);

        var angle = grab.Heading / 65536f * 2f * MathF.PI;
        return (
            (grab.X * 10f) - (MathF.Sin(angle) * LandingDistance),
            (grab.Z * 10f) - (MathF.Cos(angle) * LandingDistance),
            grab.Heading);
    }

    /// <summary>Reads one signed sixteen-bit value little-endian.</summary>
    /// <param name="body">Body to read.</param>
    /// <param name="offset">Offset of the low byte.</param>
    /// <returns>The value.</returns>
    private static short ReadInt16(ReadOnlySpan<byte> body, int offset) =>
        (short)(body[offset] | (body[offset + 1] << 8));
}
