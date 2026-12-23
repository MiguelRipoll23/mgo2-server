using Mgo2Server.GameplayServer.Combat;
using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The throat cut: a grabber's <see cref="ActorMotion.CqcFinish"/>, or its crouched form
/// <see cref="ActorMotion.CqcCrouchedFinish"/>, on the actor it holds, which kills and
/// spends no stamina.
/// </summary>
/// <remarks>
/// <para>
/// <b>Measured on <c>pcapng3</c>, slot 8 on slot 16.</b> The grabber writes
/// <c>41 21</c> from t+41.39. The victim keeps its hold's motion for a beat, writes
/// <c>01 35</c> and, from 0.32 s, <c>41 35</c>. At 1.07 s its health reads zero with
/// its stamina untouched, its position turns to <c>42 35</c> and the damage record
/// <c>10 04 08 7d 01 …</c> goes out under its slot; the feed <c>09 08 10</c> follows
/// 0.1 s later. The corpse keeps <c>42 35</c>.
/// </para>
/// <para>
/// <b>The crouched cut is read from the client.</b> The victim plays <c>0x1b9</c> in place
/// of <c>0x1aa</c> (<c>PlayerCaptured_Update</c>, <c>0x85EFC0</c>). It dies at frame 120 of
/// it (<c>0x871918</c>), where the standing victim dies at frame 265 (<c>0x869970</c>).
/// Frames run at 300 a second times the grabber's CQC speed, 1.2 in that capture. A
/// grabber of type 6 or 9, which look like unique character numbers, waits for frame 300
/// of the crouched cut there; that kill comes early here.
/// </para>
/// </remarks>
public static class ThroatCutUtils
{
    /// <summary>When the victim goes from choked to the cut's own motion, in milliseconds from the cut's start.</summary>
    public const int FinishedPoseMilliseconds = 320;

    /// <summary>When the blow reaches the room, in milliseconds from the cut's start.</summary>
    private const int BlowMilliseconds = 1_070;

    /// <summary>The same for the crouched cut: 120 frames at 360 a second into the victim's motion.</summary>
    private const int CrouchedBlowMilliseconds = FinishedPoseMilliseconds + 330;

    /// <summary>Weapon the blow's record names: <c>01</c>.</summary>
    public const byte Weapon = 0x01;

    /// <summary>Second flag byte of the blow's record.</summary>
    private const byte Marker = 0x04;

    /// <summary>Shift from the damage word to its points.</summary>
    private const int DamageShift = 7;

    /// <summary>Whether a grab cuts the held actor's throat, standing or crouched.</summary>
    /// <param name="grab">The grab.</param>
    /// <returns><c>true</c> for a cut.</returns>
    public static bool Cuts(CqcGrab grab)
    {
        ArgumentNullException.ThrowIfNull(grab);

        return grab.Motion is ActorMotion.CqcFinish or ActorMotion.CqcCrouchedFinish;
    }

    /// <summary>Whether a held body's motion is a cut throat's, which its corpse keeps.</summary>
    /// <param name="motion">The motion.</param>
    /// <returns><c>true</c> for either cut's.</returns>
    public static bool IsCutMotion(ActorMotion motion) =>
        motion is ActorMotion.FinishedInHold or ActorMotion.CrouchedFinishedInHold;

    /// <summary>The motion the victim answers the cut with.</summary>
    /// <param name="cut">The grabber's motion.</param>
    /// <param name="sinceStart">Milliseconds since the cut began.</param>
    /// <param name="previous">The motion the body was held in a beat ago, if any.</param>
    /// <returns>The motion.</returns>
    public static ActorMotion VictimMotionAt(ActorMotion cut, long sinceStart, ActorMotion? previous)
    {
        var crouched = cut is ActorMotion.CqcCrouchedFinish;
        return sinceStart switch
        {
            < CqcGrabUtils.PoseLagMilliseconds =>
                previous ?? (crouched ? ActorMotion.CrouchedHeld : ActorMotion.Held),
            < FinishedPoseMilliseconds => crouched ? ActorMotion.CrouchedChoked : ActorMotion.Choked,
            _ => crouched ? ActorMotion.CrouchedFinishedInHold : ActorMotion.FinishedInHold,
        };
    }

    /// <summary>
    /// Whether a grab is a cut whose blow is due. The blow is taken early by the time its
    /// record waits, like every echo.
    /// </summary>
    /// <param name="grab">The grab.</param>
    /// <param name="sinceStart">Milliseconds since the grabber took up its motion.</param>
    /// <returns><c>true</c> when the held body dies of it.</returns>
    public static bool Lands(CqcGrab grab, long sinceStart)
    {
        if (!Cuts(grab))
        {
            return false;
        }

        var blow = grab.Motion is ActorMotion.CqcCrouchedFinish ? CrouchedBlowMilliseconds : BlowMilliseconds;
        return sinceStart >= blow - BotActorPublishService.EchoDelayMilliseconds;
    }

    /// <summary>Builds the blow's eleven-byte damage body.</summary>
    /// <param name="grab">The grab, whose place stands for the point of impact.</param>
    /// <param name="killerSlot">Slot of the grabber.</param>
    /// <returns>The body.</returns>
    public static byte[] BuildDamageBody(CqcGrab grab, byte killerSlot)
    {
        ArgumentNullException.ThrowIfNull(grab);

        var body = new byte[DamageRecordUtils.ShortBodyLength];
        body[0] = DamageRecordUtils.CriticalKnifeSubtype;
        body[1] = Marker;
        BotActorRecordUtils.WriteUInt16(
            body, 2, (ushort)((BotBodyState.MaximumVitals << DamageShift) | killerSlot));
        body[4] = Weapon;
        BotActorRecordUtils.WriteInt16(body, 5, grab.X);
        BotActorRecordUtils.WriteInt16(body, 7, grab.Y);
        BotActorRecordUtils.WriteInt16(body, 9, grab.Z);
        return body;
    }
}
