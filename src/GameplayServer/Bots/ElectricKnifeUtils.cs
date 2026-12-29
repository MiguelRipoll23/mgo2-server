using Mgo2Server.GameplayServer.Combat;
using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Liquid Ocelot's electric knife: what he does in a hold where another player cuts the
/// throat. It stuns and takes no health.
/// </summary>
/// <remarks>
/// Read from the client; no capture has it. Role 4 takes this state where the others take
/// the cut (<c>0x4792C0</c>, <c>0x476A90</c>): the grabber plays <c>0x2c0</c>, or
/// <c>0x2c1</c> crouched (<c>0x8C06A0</c>, <c>0x8C0AA0</c>), and the victim <c>0x1c0</c> or
/// <c>0x1c1</c> (<c>0x86F038</c>, <c>0x86E5D0</c>). The current runs from frame 100, taking
/// stamina as a choke does, and frame 550 takes the whole bar. Frames run at 300 a second
/// times the grabber's CQC speed.
/// <para>
/// <b>The record does not say whom the knife is held to.</b> Every other motion of a hold
/// ends its position record in the held slot. The client leaves these two at the plain
/// sixteen bytes (<c>Player_SendPositionRecord</c>, <c>0x811AB0</c>), so the victim is
/// whoever the same grabber held a beat ago.
/// </para>
/// </remarks>
public static class ElectricKnifeUtils
{
    private const int CurrentFrame = 100;
    private const int StunFrame = 550;
    private const int FramesPerSecond = 300;

    /// <summary>Whether a grab holds the knife's current to the held actor.</summary>
    /// <param name="grab">The grab.</param>
    /// <returns><c>true</c> for either form.</returns>
    public static bool Shocks(CqcGrab grab)
    {
        ArgumentNullException.ThrowIfNull(grab);

        return grab.Motion is ActorMotion.CqcElectricKnife or ActorMotion.CqcCrouchedElectricKnife;
    }

    /// <summary>Whether a position body is the knife's, which carries no held slot.</summary>
    /// <param name="body">A client's position body.</param>
    /// <returns><c>true</c> for either form.</returns>
    public static bool IsKnife(ReadOnlySpan<byte> body) =>
        body.Length == PlayerPosition.BodyLength
        && ActorPoseUtils.Decode(body) is { Motion: ActorMotion.CqcElectricKnife or ActorMotion.CqcCrouchedElectricKnife };

    /// <summary>Reads the knife's position body as a grab on the actor its grabber holds.</summary>
    /// <param name="body">The body, which <see cref="IsKnife"/> accepts.</param>
    /// <param name="heldSlot">Slot of the actor held.</param>
    /// <returns>The grab.</returns>
    public static CqcGrab? Read(ReadOnlySpan<byte> body, byte heldSlot) => CqcGrabUtils.Read([.. body, heldSlot]);

    /// <summary>The motion the victim answers with.</summary>
    /// <param name="knife">The grabber's motion.</param>
    /// <returns>The motion.</returns>
    public static ActorMotion VictimMotionOf(ActorMotion knife) =>
        knife is ActorMotion.CqcCrouchedElectricKnife
            ? ActorMotion.CrouchedElectrocutedInHold
            : ActorMotion.ElectrocutedInHold;

    /// <summary>Whether the current runs, which takes stamina at the choke's rate.</summary>
    /// <param name="sinceStart">Milliseconds since the grabber took up the motion.</param>
    /// <param name="strength">The grabber's strength.</param>
    /// <returns><c>true</c> while it does.</returns>
    public static bool IsCurrentOn(long sinceStart, CqcStrength strength) =>
        FrameAt(sinceStart, strength) >= CurrentFrame;

    /// <summary>Whether the victim is stunned, whatever stamina it held.</summary>
    /// <param name="sinceStart">Milliseconds since the grabber took up the motion.</param>
    /// <param name="strength">The grabber's strength.</param>
    /// <returns><c>true</c> once it is.</returns>
    public static bool Stuns(long sinceStart, CqcStrength strength) =>
        FrameAt(sinceStart, strength) >= StunFrame;

    private static long FrameAt(long sinceStart, CqcStrength strength)
    {
        ArgumentNullException.ThrowIfNull(strength);

        return sinceStart * FramesPerSecond * strength.SpeedTenths / 10_000;
    }
}
