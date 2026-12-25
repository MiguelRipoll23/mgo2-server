using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.Match;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Reads a client's firing beat: whether a state record is a shot, where its ray
/// met the stage, and where the shooter's eye was.
/// </summary>
/// <remarks>
/// <para>
/// The state record is class <c>0x01</c>, nine bytes with an aim point: the
/// action, the target slot, a firing byte and the aim point as three signed words
/// at a tenth of a unit (<c>docs/protocol/ACTOR_POSE_AND_ACTION.md</c>).
/// </para>
/// <para>
/// <b>A client's shot is read by its action alone.</b> On the 1 076 firing beats
/// of <c>shooting-and-reloading</c> and
/// <c>switching-standing-crouching-prone-while-aiming-and-shooting</c> the client
/// writes the fire <c>06</c> and its kick <c>07</c>, with the held aim <c>04</c> between,
/// without the <c>0x40</c> acting bit, with the target byte <c>ff</c> and the
/// firing byte at zero — the bits a host bot's record carries are not a client's.
/// Its aim point is where the shot's ray met the stage, at the height of an eye
/// 79 tenths over the shooter's written standing height (the same eye the
/// reference's pitch states, <see cref="BotShotUtils"/>).
/// </para>
/// </remarks>
public static class BotIncomingFireUtils
{
    /// <summary>Length of the state body that carries an aim point.</summary>
    private const int AimedBodyLength = 9;

    /// <summary>Height of a client's eye over its written position, standing or walking.</summary>
    private const float StandingEye = 790f;

    /// <summary>Height of a client's eye over its written position, crouched, prone or crawling.</summary>
    private const float LoweredEye = 500f;

    /// <summary>Where a firing beat's ray met the stage, in stage units, or <c>null</c> when it is not one.</summary>
    /// <param name="body">The state body a client wrote.</param>
    /// <param name="origin">Origin of the stage, which the aim point is written from.</param>
    /// <returns>The aim point.</returns>
    public static BotPosition? AimOf(ReadOnlySpan<byte> body, StageOrigin origin)
    {
        if (body.Length != AimedBodyLength
            || ActorActionUtils.Of(body[0]) is not (ActorAction.Fire or ActorAction.FireBeat))
        {
            return null;
        }

        return new BotPosition(
            Tenths(body, 3) + origin.X,
            Tenths(body, 5) + origin.Y,
            Tenths(body, 7) + origin.Z);
    }

    /// <summary>The eye a client shoots from, from its own last position record.</summary>
    /// <param name="position">The client's position record.</param>
    /// <returns>The eye, in stage units.</returns>
    public static BotPosition EyeOf(PlayerPosition position)
    {
        ArgumentNullException.ThrowIfNull(position);

        var eye = ActorMotionUtils.PostureOf(position.Motion) is ActorPosture.Standing ? StandingEye : LoweredEye;
        return new BotPosition(position.X * 10f, (position.Y * 10f) + eye, position.Z * 10f);
    }

    private static float Tenths(ReadOnlySpan<byte> body, int offset) =>
        (short)(body[offset] | (body[offset + 1] << 8)) * 10f;
}
