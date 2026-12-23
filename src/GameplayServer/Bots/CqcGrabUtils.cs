using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// A client's CQC grab as its own position record states it: the grabber's
/// motion and place, and the slot it holds.
/// </summary>
/// <param name="HeldSlot">Slot the grab names in its trailing byte.</param>
/// <param name="Motion">The grabber's motion.</param>
/// <param name="X">Grabber's stage <c>x</c> at a tenth of a unit.</param>
/// <param name="Y">Grabber's height at a tenth of a unit: the floor it stands on.</param>
/// <param name="Z">Grabber's stage <c>z</c> at a tenth of a unit.</param>
/// <param name="Heading">Grabber's heading.</param>
public sealed record CqcGrab(
    byte HeldSlot,
    ActorMotion Motion,
    short X,
    short Y,
    short Z,
    ushort Heading);

/// <summary>
/// Reads a client's CQC grab out of its position record, and states the motion the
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
/// The grabber's motion picks the answer, over the capture's seven grabs: a catch or a
/// pull is answered <see cref="ActorMotion.Caught"/>, a choke
/// <see cref="ActorMotion.Choked"/> while the victim's stamina falls <c>0x18</c> a beat to
/// zero and then <see cref="ActorMotion.StunFallFromHold"/>, a throw
/// <see cref="ActorMotion.Thrown"/> turned about, a carry the matching carried motion
/// turned about, and the crouched forms of each the crouched answers.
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
    private static readonly (int From, ActorPose Pose)[] Landing =
    [
        (0, new(ActorMotion.Thrown)),
        (700, new(ActorMotion.ThrowLanding)),
        (820, new(ActorMotion.BackToProne)),
        (1300, new(ActorMotion.Crawl)),
        (1500, new(ActorMotion.CrawlToCrouchWalk)),
        (1950, new(ActorMotion.CrouchWalk, Running: true)),
        (2100, new(ActorMotion.AimWalk, Running: true)),
    ];

    /// <summary>How long the landing lasts from the release, in milliseconds.</summary>
    public const int LandingMilliseconds = 2250;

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
        if (body.Length != GrabBodyLength || ActorPoseUtils.Decode(body) is not { } pose)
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
            pose.Motion,
            ReadInt16(body, 6),
            ReadInt16(body, 8),
            ReadInt16(body, 10),
            (ushort)ReadInt16(body, 12));
    }

    /// <summary>Whether the grab is a throw to the ground, standing or crouched.</summary>
    /// <param name="grab">The grab.</param>
    /// <returns><c>true</c> for a throw.</returns>
    public static bool Throws(CqcGrab grab) =>
        grab.Motion is ActorMotion.CqcThrow or ActorMotion.CqcCrouchedThrow;

    /// <summary>The landing's pose at a time after the release.</summary>
    /// <param name="elapsed">Milliseconds since the release.</param>
    /// <returns>The pose, or <c>null</c> once the body is up.</returns>
    public static ActorPose? LandingPoseAt(long elapsed)
    {
        if (elapsed < 0 || elapsed >= LandingMilliseconds)
        {
            return null;
        }

        return Landing.Last(entry => entry.From <= elapsed).Pose;
    }

    /// <summary>Whether the grab is a choke, which drains the held body's stamina.</summary>
    /// <param name="grab">The grab.</param>
    /// <returns>
    /// <c>true</c> for the chokes and the crouched release. The throat cut spends no
    /// stamina: it kills (<see cref="ThroatCutUtils"/>).
    /// </returns>
    public static bool Chokes(CqcGrab grab) =>
        grab.Motion is ActorMotion.CqcChoke or ActorMotion.CqcChokePause
            or ActorMotion.CqcCrouchedChoke or ActorMotion.CqcCrouchedRelease;

    /// <summary>
    /// The motion the held body answers a grab with, and whether it faces away from the
    /// grabber's heading.
    /// </summary>
    /// <remarks>
    /// Read off the working host's <c>cqc-hold-emulator.pcapng</c> and <c>cqc.pcapng</c>.
    /// A crouched choke is answered <see cref="ActorMotion.CrouchedHeld"/> for a beat or
    /// three before the choked motion, and a standing hold keeps
    /// <see cref="ActorMotion.Caught"/> for the same lag.
    /// </remarks>
    /// <param name="grab">The grab.</param>
    /// <param name="stunned">Whether the held body is knocked out.</param>
    /// <param name="sinceStep">Milliseconds since the grabber last changed its motion.</param>
    /// <param name="previous">The motion the body was held in a beat ago, if any.</param>
    /// <returns>The motion, and whether the heading is turned about.</returns>
    public static (ActorMotion Motion, bool TurnedAbout) VictimMotionOf(
        CqcGrab grab,
        bool stunned,
        long sinceStep = long.MaxValue,
        ActorMotion? previous = null)
    {
        ArgumentNullException.ThrowIfNull(grab);

        if (grab.Motion is ActorMotion.CarryLift)
        {
            return (ActorMotion.CarriedLift, true);
        }

        if (grab.Motion is ActorMotion.CarryHold or ActorMotion.CarryMove or ActorMotion.CarryPutDown)
        {
            return (ActorMotion.CarriedMove, true);
        }

        if (Throws(grab))
        {
            return (stunned ? ActorMotion.StunThrown : ActorMotion.Thrown, true);
        }

        if (stunned)
        {
            return (ActorMotion.StunFallFromHold, false);
        }

        var lagging = sinceStep < PoseLagMilliseconds;
        return grab.Motion switch
        {
            ActorMotion.CqcChoke or ActorMotion.CqcChokePause => (ActorMotion.Choked, false),
            ActorMotion.CqcFinish or ActorMotion.CqcCrouchedFinish
                => (ThroatCutUtils.VictimMotionAt(grab.Motion, sinceStep, previous), false),
            ActorMotion.CqcCrouchedChoke or ActorMotion.CqcCrouchedRelease when lagging
                => (ActorMotion.CrouchedHeld, false),
            ActorMotion.CqcCrouchedRelease => (ActorMotion.CrouchedReleased, false),
            ActorMotion.CqcCrouchedChoke => (ActorMotion.CrouchedChoked, false),
            // The body keeps the motion it was caught in until the choke's own.
            ActorMotion.CqcCrouchedHold when previous is { } kept && IsCrouchedHeld(kept)
                => (kept, kept is ActorMotion.CrouchedCaughtFront),
            ActorMotion.CqcCrouchedHold => (ActorMotion.CrouchedHeld, false),
            ActorMotion.CqcCrouchedCatchFront => (ActorMotion.CrouchedCaughtFront, true),
            ActorMotion.CqcCrouchedCatchBehind or ActorMotion.CqcCrouchedReach
                => (ActorMotion.CrouchedCaughtBehind, false),
            ActorMotion.CqcCrouchedChokePause => (ActorMotion.CrouchedChokedPause, false),
            ActorMotion.CqcHold when !lagging => (ActorMotion.Held, false),
            _ => (ActorMotion.Caught, false),
        };
    }

    /// <summary>Whether a held body's motion belongs to a crouched hold.</summary>
    /// <param name="motion">The motion.</param>
    /// <returns><c>true</c> when it does.</returns>
    private static bool IsCrouchedHeld(ActorMotion motion) =>
        motion is ActorMotion.CrouchedCaughtFront or ActorMotion.CrouchedCaughtBehind
            or ActorMotion.CrouchedHeld or ActorMotion.CrouchedReleased or ActorMotion.CrouchedChoked;

    /// <summary>
    /// Places a held body where the grab holds it: in front of the grabber, on the
    /// grabber's heading or turned about from it.
    /// </summary>
    /// <param name="body">The held body.</param>
    /// <param name="grab">The grab.</param>
    /// <param name="turnedAbout">Whether the body faces away from the grabber's heading.</param>
    /// <param name="motion">The motion the body answers with, which sets its distance and bearing.</param>
    public static void Place(BotBodyState body, CqcGrab grab, bool turnedAbout, ActorMotion motion)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(grab);

        // **The held body stands on the grabber's floor.** A bot keeps its spawn's
        // height wherever it walks, so a hold taken on higher ground put it nearly
        // three units under its grabber (a live run at 18:45: the grabber at 128,
        // the bot at 100), and the console waited in its hold for a body
        // that never came into place. Every capture's victim sits on its grabber's
        // floor, 11 to 20 tenths above the grabber's own height — the body's centre
        // the record writes (`BotPositionBodiesUtils`).
        // **The distance and bearing follow the motion** (`cqc-hold-emulator`): a crouched
        // hold stands 61 tenths off until the choke pulls it to 43, and a body held or
        // choked standing is 30 degrees round from the grabber's heading, as is one whose
        // throat is cut.
        var distance = IsCrouchedHeld(motion)
            && grab.Motion is ActorMotion.CqcCrouchedReach or ActorMotion.CqcCrouchedCatchFront
                or ActorMotion.CqcCrouchedCatchBehind or ActorMotion.CqcCrouchedHold
            ? FrontHoldDistance
            : HoldDistance;
        var bearing = motion is ActorMotion.Held or ActorMotion.Choked or ActorMotion.FinishedInHold
            ? ChokeBearingDegrees
            : 0f;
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
