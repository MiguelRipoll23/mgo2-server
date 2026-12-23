using Mgo2Server.GameplayServer.Combat;
using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The throat cut: a grabber's <see cref="ActorMotion.CqcFinish"/> on the actor it
/// holds, which kills and spends no stamina.
/// </summary>
/// <remarks>
/// <b>Measured on <c>pcapng3</c>, slot 8 on slot 16.</b> The grabber writes
/// <c>41 21</c> from t+41.39. The victim keeps its hold's motion for a beat, writes
/// <c>01 35</c> and, from 0.32 s, <c>41 35</c>. At 1.07 s its health reads zero with
/// its stamina untouched, its position turns to <c>42 35</c> and the damage record
/// <c>10 04 08 7d 01 …</c> goes out under its slot; the feed <c>09 08 10</c> follows
/// 0.1 s later. The corpse keeps <c>42 35</c>.
/// </remarks>
public static class ThroatCutUtils
{
    /// <summary>When the victim goes from choked to the cut's own motion, in milliseconds from the cut's start.</summary>
    public const int FinishedPoseMilliseconds = 320;

    /// <summary>When the blow reaches the room, in milliseconds from the cut's start.</summary>
    public const int BlowMilliseconds = 1_070;

    /// <summary>
    /// When the blow is taken, so that its record, which waits like every echo, goes out
    /// at <see cref="BlowMilliseconds"/>.
    /// </summary>
    public const int BlowTakenMilliseconds = BlowMilliseconds - BotActorPublishService.EchoDelayMilliseconds;

    /// <summary>Weapon the blow's record names: <c>01</c>.</summary>
    public const byte Weapon = 0x01;

    /// <summary>Second flag byte of the blow's record.</summary>
    private const byte Marker = 0x04;

    /// <summary>Shift from the damage word to its points.</summary>
    private const int DamageShift = 7;

    /// <summary>The motion the victim answers the cut with.</summary>
    /// <param name="sinceStart">Milliseconds since the cut began.</param>
    /// <param name="previous">The motion the body was held in a beat ago, if any.</param>
    /// <returns>The motion.</returns>
    public static ActorMotion VictimMotionAt(long sinceStart, ActorMotion? previous) => sinceStart switch
    {
        < CqcGrabUtils.PoseLagMilliseconds => previous ?? ActorMotion.Held,
        < FinishedPoseMilliseconds => ActorMotion.Choked,
        _ => ActorMotion.FinishedInHold,
    };

    /// <summary>Whether a grab is a cut whose blow is due.</summary>
    /// <param name="grab">The grab.</param>
    /// <param name="sinceStart">Milliseconds since the grabber took up its motion.</param>
    /// <returns><c>true</c> when the held body dies of it.</returns>
    public static bool Lands(CqcGrab grab, long sinceStart)
    {
        ArgumentNullException.ThrowIfNull(grab);

        return grab.Motion is ActorMotion.CqcFinish && sinceStart >= BlowTakenMilliseconds;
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
