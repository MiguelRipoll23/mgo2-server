using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The position record an actor carries: the living state word with its three
/// coordinates and heading, or the thirty-two bytes of a corpse.
/// </summary>
/// <remarks>
/// Split out of <see cref="BotActorRecordUtils"/> so neither file exceeds the
/// repository's size limit. The bytes are the working capture's own; what the
/// words mean is <see cref="ActorPoseUtils"/>'s subject.
/// </remarks>
public static class BotPositionBodiesUtils
{
    /// <summary>
    /// The flags byte of a corpse's record: a fixing point and a heading come before the
    /// coordinates.
    /// </summary>
    private const byte CorpseFlags = 0x0b;

    /// <summary>
    /// Offset of the way a body last moved against its heading with the weapon ready. A
    /// player keeps writing it after stopping.
    /// </summary>
    private const int DirectionOffset = 2;

    /// <summary>
    /// The position body: the state word, then <c>x</c>, height and
    /// <c>z</c> at a tenth of a unit, then the heading.
    /// </summary>
    /// <remarks>
    /// The state words are the capture's: <c>21 00</c> on a bot standing at its
    /// spawn, <c>41 81</c> on one running. The three coordinates are the
    /// stage's at a tenth, which is how the recorded host writes a bot from
    /// <c>-23750</c> as <c>-2375</c>.
    /// </remarks>
    /// <param name="body">The bot's body.</param>
    /// <returns>
    /// The sixteen-byte body, which a cut throat's corpse keeps, or any other corpse's
    /// thirty-two.
    /// </returns>
    public static byte[] Build(BotBodyState body)
    {
        ArgumentNullException.ThrowIfNull(body);

        if (body.IsDead && body.CutMotion is null)
        {
            return BuildDown(body, DownMarker(body));
        }

        var pose = PoseOf(body);
        var position = new byte[BotActorRecordUtils.PositionBodyLength
            + (body.Infiltration.HeldSlotOnWire is null ? BotObjectiveBodiesUtils.ExtraBytesOf(pose.Motion) : 1)];
        ActorPoseUtils.Write(position, pose);
        position[DirectionOffset] = body.ReadyDirection;
        if (body.Infiltration.HeldSlotOnWire is { } heldSlot)
        {
            position[^1] = heldSlot;
        }

        WriteCoordinates(position, body, pose.Motion);
        return position;
    }

    /// <summary>The pose a sixteen-byte position record writes.</summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><b>Asleep, <c>01 1C</c>.</b> A sleeping body is not a corpse: the sleep
    /// captures write the sixteen-byte form for the whole of the sleep.</item>
    /// <item><b>Held.</b> A body a client's grab holds plays the motion the grab calls for
    /// (<see cref="CqcGrabUtils"/>), the half of the grab the victim's host owes the
    /// grabber.</item>
    /// <item><b>Stunned, <c>C1 1A</c></b> for a CQC or knife knock-out, and
    /// <c>01 1B</c> for the whole of a knock-out by a throw
    /// (<c>stun-by-throwing-to-ground</c> t+60.07).</item>
    /// <item><b>Staggering</b> while its SOP is down (<see cref="BotOutageState"/>).</item>
    /// <item><b>Crouched, <c>41 00</c>.</b> A bot keeps its head down after a near miss
    /// (<c>BotTacticsState.Crouched</c>) and does not walk while it does. <c>61 00</c> is
    /// flat on the stomach: a bot that wrote it to take cover was drawn lying down.</item>
    /// <item><b>Walking with an enemy held, <c>C1 81</c></b>: the weapon-ready walk
    /// (<see cref="BotWeaponReadyUtils"/>).</item>
    /// <item><b>Running, <c>41 81</c>, with no enemy, or standing, <c>21 00</c>, even while
    /// it aims and fires.</b> The console reads the motion to choose its CQC: every hold in the CQC
    /// captures is on a victim that stands, and every throw on one that crouches or
    /// runs. A bot that wrote the run for as long as it held an enemy could only be
    /// thrown.</item>
    /// </list>
    /// </remarks>
    /// <param name="body">The body to read.</param>
    /// <returns>The pose.</returns>
    public static ActorPose PoseOf(BotBodyState body)
    {
        ArgumentNullException.ThrowIfNull(body);

        // A cut throat leaves the sixteen-byte body, dead in the cut's motion: `42 35`,
        // or `22 37` crouched.
        if (body.CutMotion is { } cut)
        {
            return new(cut, Life: ActorLifeState.Dead);
        }

        // A knocked-out body first plays its fall out of the stance it held.
        if (BotKnockOutMotionUtils.FallingMotionOf(body, GameClockUtils.NowMilliseconds) is { } fall)
        {
            return new(fall);
        }

        if (body.Sleeping)
        {
            return new(ActorMotion.Asleep);
        }

        if (body.HeldPose is { } held)
        {
            return held;
        }

        if (body.Infiltration.Motion is { } infiltration)
        {
            return new(infiltration);
        }

        if (body.StunAnimation)
        {
            // A throw lies on its back; a knock-out that fell lies on its stomach
            // (`stun-by-knife`, `cqc`); a stun that began lying keeps the client's `C1 1A`.
            return new(body.ThrownDown ? ActorMotion.StunnedOnBack
                : body.KnockOutStance == ActorPosture.Lying ? ActorMotion.StunThrown
                : ActorMotion.StunnedProne);
        }

        if (body.Tactics.Outage.Motion is { } stagger)
        {
            return new(stagger);
        }

        if (BotObjectiveBodiesUtils.MotionOf(body, GameClockUtils.NowMilliseconds) is { } action)
        {
            return new(action);
        }

        if (BotWeaponReadyUtils.IsWalkingReady(body))
        {
            return new(ActorMotion.AimWalk, Running: true);
        }

        if (body.Moving)
        {
            return new(ActorMotion.Run, Running: true);
        }

        return new(body.Tactics.Crouched ? ActorMotion.Crouch : ActorMotion.Stand);
    }

    /// <summary>Writes a living body's three coordinates and heading.</summary>
    /// <param name="position">Body to write into.</param>
    /// <param name="body">The body they belong to.</param>
    /// <param name="motion">The motion the body plays.</param>
    /// <remarks>
    /// <b>The height is the body's centre, not its feet.</b> The working server's
    /// bots stand at <c>100</c> where the console, on the same floor, writes its own
    /// <c>80</c> — in <c>cqc</c>, <c>stun-by-throwing-to-ground</c> and
    /// <c>shooting-and-reloading</c> alike — and lie at <c>60</c>: the stun, the
    /// ground throw and its landing. The console resolves a CQC grab against that
    /// body; every hold it made was on a bot written this way, and a bot written at
    /// the floor's own <c>80</c> was only ever thrown.
    /// <para>
    /// <b>A weapon-ready walk is written ahead of the body</b>
    /// (<see cref="BotWeaponReadyUtils.LeadDistance"/>).
    /// </para>
    /// </remarks>
    private static void WriteCoordinates(byte[] position, BotBodyState body, ActorMotion motion)
    {
        var centre = BotActorRecordUtils.ToTenths(body.Y)
            + (IsOnFloor(motion) ? -BodyCentreTenths : BodyCentreTenths);
        var (leadX, leadZ) = motion == ActorMotion.AimWalk ? BotWeaponReadyUtils.LeadOf(body) : (0f, 0f);
        BotActorRecordUtils.WriteInt16(position, 6, BotActorRecordUtils.ToTenths(body.X + leadX));
        BotActorRecordUtils.WriteInt16(position, 8, (short)centre);
        BotActorRecordUtils.WriteInt16(position, 10, BotActorRecordUtils.ToTenths(body.Z + leadZ));
        BotActorRecordUtils.WriteInt16(position, 12, (short)body.Yaw);
    }

    /// <summary>How far a body's centre is above the floor standing, or below it lying, in tenths.</summary>
    private const int BodyCentreTenths = 20;

    /// <summary>
    /// How far over a body's simulated height its position record puts it standing,
    /// in stage units: the height every actor view is read at, a player's included.
    /// </summary>
    public const float WireHeightOffset = BodyCentreTenths * 10f;

    /// <summary>
    /// Whether a motion a bot plays lies on the floor: stunned, asleep, or landing from a
    /// throw. A body that falls stunned out of a hold is still at its holder's height.
    /// </summary>
    /// <param name="motion">The motion.</param>
    /// <returns><c>true</c> when the body is written below the floor's height.</returns>
    private static bool IsOnFloor(ActorMotion motion) =>
        motion is ActorMotion.StunThrown or ActorMotion.StunnedOnBack or ActorMotion.StunnedProne
            or ActorMotion.Asleep or ActorMotion.ThrowLanding or ActorMotion.BackToProne or ActorMotion.Crawl;

    /// <summary>
    /// The thirty-two-byte body a corpse writes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The floats are <c>z</c>, height and <c>x</c> — not <c>x</c>, <c>y</c>,
    /// <c>z</c>.</b> The capture's death of slot 7 writes <c>22 1a 00 0b 01 00 00 00</c>,
    /// then <c>22161</c>, <c>3265</c>, <c>-8946</c> for a body at <c>x -8950, y 3260,
    /// z 22160</c>, the heading, and the living body's four words again.
    /// </para>
    /// <para>
    /// <b>The state word is <see cref="ActorMotion.Dead"/>.</b>
    /// <c>working-server-log.pcapng</c> writes <c>22 1a</c>, and <c>21 1a</c> on the first
    /// beat, on bodies whose vitals read zero. <c>A1 18</c> on the same thirty-two bytes is
    /// <see cref="ActorMotion.BlastThrown"/>, a body that can still be alive.
    /// </para>
    /// </remarks>
    /// <param name="body">The lying body.</param>
    /// <param name="marker">The word at <c>+4</c>.</param>
    /// <returns>The thirty-two-byte body.</returns>
    private static byte[] BuildDown(BotBodyState body, ushort marker)
    {
        var corpse = new byte[BotActorRecordUtils.CorpsePositionBodyLength];
        ActorPoseUtils.Write(corpse, new(ActorMotion.Dead, Life: ActorLifeState.Dead));
        corpse[3] = CorpseFlags;
        BotActorRecordUtils.WriteUInt16(corpse, 4, marker);
        BotActorRecordUtils.WriteFloat(corpse, 8, body.Z);
        BotActorRecordUtils.WriteFloat(corpse, 12, body.Y);
        BotActorRecordUtils.WriteFloat(corpse, 16, body.X);
        BotActorRecordUtils.WriteInt16(corpse, 20, (short)body.Yaw);
        BotActorRecordUtils.WriteInt16(corpse, 22, BotActorRecordUtils.ToTenths(body.X));
        BotActorRecordUtils.WriteInt16(corpse, 24, BotActorRecordUtils.ToTenths(body.Y));
        BotActorRecordUtils.WriteInt16(corpse, 26, BotActorRecordUtils.ToTenths(body.Z));
        BotActorRecordUtils.WriteInt16(corpse, 28, (short)body.Yaw);
        return corpse;
    }

    /// <summary>
    /// The counter at <c>+4</c> a lying body carries: <c>1</c> the first time a slot
    /// goes down, then <c>3, 5 …</c> — two a down, a death and a knock-out alike.
    /// </summary>
    /// <remarks>
    /// <b>Measured on <c>.pcapngs/actions/actions.pcapng</c>.</b> Slot 16's corpse at
    /// t+43.29 is <c>1</c>; its two sleeps at t+511.95 and t+547.92 are <c>9</c> and
    /// <c>11</c>, health 250 on both. Counted from deaths alone, each sleep repeated
    /// the word its last death left.
    /// </remarks>
    /// <param name="body">The body that is down.</param>
    /// <returns>The marker word.</returns>
    private static ushort DownMarker(BotBodyState body) =>
        (ushort)Math.Max(1, (body.Downs * 2) - 1);
}
