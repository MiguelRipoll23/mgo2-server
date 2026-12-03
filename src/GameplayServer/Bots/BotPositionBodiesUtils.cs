using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The position record an actor carries: the living head with its three
/// coordinates and heading, or the thirty-two bytes of a corpse.
/// </summary>
/// <remarks>
/// Split out of <see cref="BotActorRecordUtils"/> so neither file exceeds the
/// repository's size limit. The bytes are the working capture's own; what the
/// heads mean is that file's subject.
/// </remarks>
public static class BotPositionBodiesUtils
{
    /// <summary>
    /// The head byte a corpse opens with: <c>0x22</c>, the lying frame the
    /// working capture's deaths carry.
    /// </summary>
    private const byte CorpseHead = 0x22;

    /// <summary>
    /// The animation byte behind the corpse's head: <c>0x1A</c>, the stun
    /// animation the down body reuses.
    /// </summary>
    private const byte CorpseAnimation = (byte)ActorAnimation.Stun;

    /// <summary>The frame byte between the animation and the counter at +4.</summary>
    private const byte CorpseFrame = 0x00;

    /// <summary>The fourth header byte, fixed at <c>0x0B</c> across the captures.</summary>
    private const byte CorpseMarker = 0x0b;


    /// <summary>
    /// The position body: the walking or standing head, then <c>x</c>, height and
    /// <c>z</c> at a tenth of a unit, then the heading.
    /// </summary>
    /// <remarks>
    /// The heads are the capture's: <c>21 00 00 00</c> on a bot standing at its
    /// spawn, <c>41 81 00 00</c> on one walking. The three coordinates are the
    /// stage's at a tenth, which is how the recorded host writes a bot from
    /// <c>-23750</c> as <c>-2375</c>.
    /// </remarks>
    /// <param name="body">The bot's body.</param>
    /// <returns>The sixteen-byte body, or a corpse's thirty-two.</returns>
    public static byte[] Build(BotBodyState body)
    {
        ArgumentNullException.ThrowIfNull(body);

        if (body.IsDead)
        {
            return BuildDown(body, DownMarker(body));
        }

        // A sleeping body is not a corpse: the sleep captures write the sixteen-byte
        // lying pose for the whole of the sleep and never the thirty-two-byte body a
        // death carries.
        if (body.Sleeping)
        {
            return BuildLying(body);
        }

        // A body a client's grab holds is written in the pose the grab calls for —
        // held, choked, knocked out in the hold or dragged (`CqcGrabUtils`) — which
        // is the half of the grab the victim's host owes the grabber.
        if (body.HeldHead != 0)
        {
            var held = new byte[BotActorRecordUtils.PositionBodyLength];
            held[0] = body.HeldHead;
            held[1] = body.HeldPose;
            WriteCoordinates(held, body);
            return held;
        }

        // A CQC or knife knock-out draws the stun animation, not the sleep's lying
        // form and not the ordinary hit reaction.
        if (body.StunAnimation)
        {
            return BuildStunned(body);
        }

        // The head is the stance the capture writes for the same body: 0x21 at
        // ease, 0x41 ready, 0xC1 the hit reaction — and the second byte's 0x81 says
        // the body is moving at its full gait; a body that stands writes 0x00 there
        // (`ActorPose`).
        // **A body that is not moving writes `21 00`, even while it aims and fires.**
        // The console reads that head to choose its CQC: every hold in the CQC
        // captures (`a1 1f`, `a1 23`, `c1 23`) is on a victim writing `21 00` — the
        // `cqc.pcapng` host firing `46`/`47` at its grabber included — and every
        // throw (`81 1f`, `81 23`) on one writing `41 00` or `41 81`, even at a
        // standstill (`stun-by-throwing-to-ground` t+52.62, t+60.92). A bot that
        // wrote the walking head for as long as it held an enemy could only be
        // thrown.
        // A crouched body is `41 00` (`switching-standing-crouching-prone`): the
        // walking head with no gait, so only a body that is going somewhere writes `81`.
        var stance = StanceOf(body);
        var moving = stance is not ActorStance.Standing && !IsCrouchedStill(body);
        var position = new byte[BotActorRecordUtils.PositionBodyLength];
        position[0] = ActorPoseUtils.HeadOf(stance);
        position[1] = ActorPoseUtils.FlagsOf(running: moving, moving: moving);
        WriteCoordinates(position, body);
        return position;
    }

    /// <summary>
    /// The stance a bot's body holds: the knocked-down form while it reacts to a
    /// blow, lying while it sleeps, crouched while it keeps its head down, the
    /// walking form while it moves, and standing otherwise — aiming or not.
    /// </summary>
    /// <param name="body">The body to read.</param>
    /// <returns>The stance its position record writes.</returns>
    public static ActorStance StanceOf(BotBodyState body)
    {
        ArgumentNullException.ThrowIfNull(body);

        if (body.HitReacting)
        {
            return ActorStance.KnockedDown;
        }

        if (body.Sleeping)
        {
            return ActorStance.Lying;
        }

        // A bot keeps its head down after a near miss (`BotTacticsState.Crouched`);
        // it does not walk while it does, so the crouch is never a crouch-walk.
        // **The crouch is `41 00`, not `61 00`.** The stance cycle of
        // `switching-standing-crouching-prone` is `21 00` standing, `41 00`
        // crouched (1.3 s, still, at standing height), `A1 00` going down (0.8 s,
        // 80 tenths to 40), `61 00` flat on the floor, then `C1 00` or `E1 00`
        // getting up (1.1–1.2 s). A bot that wrote `61 00` to take cover was drawn
        // lying down.
        if (IsCrouchedStill(body))
        {
            return ActorStance.Ready;
        }

        return body.Moving
            ? ActorStance.Ready
            : ActorStance.Standing;
    }

    /// <summary>Whether a bot is keeping its head down where it stands.</summary>
    /// <param name="body">The body to read.</param>
    /// <returns><c>true</c> when its record writes the crouched <c>41 00</c>.</returns>
    private static bool IsCrouchedStill(BotBodyState body) =>
        body.Tactics.Crouched && !body.Moving && !body.HitReacting && !body.Sleeping;

    /// <summary>
    /// The sixteen-byte stunned body a CQC or knife knock-out writes.
    /// </summary>
    /// <remarks>
    /// <b>Measured over the stun captures.</b> The knocked-down head carries the
    /// stun animation <c>0x1A</c>, the client's stars, without the armed or acting
    /// bits: <c>C1 1A</c>. It is not the sleep's <c>01 1C</c> and not the ordinary
    /// hit reaction's <c>C1 81</c>.
    /// </remarks>
    /// <param name="body">The stunned body.</param>
    /// <returns>The sixteen-byte body.</returns>
    private static byte[] BuildStunned(BotBodyState body)
    {
        // A body a throw knocked out lies on the floor as `01 1B` for the whole
        // knock-out (`stun-by-throwing-to-ground` t+60.07), not the stun's `C1 1A`.
        var stunned = new byte[BotActorRecordUtils.PositionBodyLength];
        stunned[0] = body.ThrownDown
            ? ActorPoseUtils.HeadOf(ActorStance.Lying)
            : ActorPoseUtils.HeadOf(ActorStance.KnockedDown);
        stunned[1] = ActorPoseUtils.FlagsOf(
            running: false,
            moving: false,
            animation: body.ThrownDown ? ActorAnimation.GroundThrow : ActorAnimation.Stun);
        WriteCoordinates(stunned, body);
        return stunned;
    }

    /// <summary>
    /// The sixteen-byte lying body a sleeping bot writes.
    /// </summary>
    /// <remarks>
    /// <b>Measured on <c>.pcapngs/actions/sleep-by-sgmines.pcapng</c>.</b> A body
    /// the <c>0x40</c> non-lethal blast puts to sleep writes <c>01 1C</c> and its
    /// position for the whole of the sleep, with health still at 250; the
    /// thirty-two-byte <c>22 1A</c> body the same capture writes on the corpse of a
    /// slot that was shot is a death and not a sleep.
    /// </remarks>
    /// <param name="body">The sleeping body.</param>
    /// <returns>The sixteen-byte body.</returns>
    private static byte[] BuildLying(BotBodyState body)
    {
        var lying = new byte[BotActorRecordUtils.PositionBodyLength];
        lying[0] = ActorPoseUtils.HeadOf(ActorStance.Lying);
        lying[1] = ActorPoseUtils.FlagsOf(
            running: false,
            moving: false,
            animation: ActorAnimation.Sleep);
        WriteCoordinates(lying, body);
        return lying;
    }

    /// <summary>Writes a living body's three coordinates and heading.</summary>
    /// <param name="position">Body to write into.</param>
    /// <param name="body">The body they belong to.</param>
    /// <remarks>
    /// <b>The height is the body's centre, not its feet.</b> The working server's
    /// bots stand at <c>100</c> where the console, on the same floor, writes its own
    /// <c>80</c> — in <c>cqc</c>, <c>stun-by-throwing-to-ground</c> and
    /// <c>shooting-and-reloading</c> alike — and lie at <c>60</c>: the stun, the
    /// ground throw and its landing. The console resolves a CQC grab against that
    /// body; every hold it made was on a bot written this way, and a bot written at
    /// the floor's own <c>80</c> was only ever thrown.
    /// </remarks>
    private static void WriteCoordinates(byte[] position, BotBodyState body)
    {
        var lying = IsLyingPose(position[0], position[1]);
        var centre = BotActorRecordUtils.ToTenths(body.Y) + (lying ? -BodyCentreTenths : BodyCentreTenths);

        // A body flat on the floor (`61`) is written 40 tenths lower: a client's own
        // record puts its standing, crouched and walking body 80 tenths over the
        // floor and its prone one 40 (`switching-standing-crouching-prone`, 713 such
        // records on Blood Bath against the extracted floor, median exactly 400
        // stage units).
        if (position[0] == ActorPoseUtils.HeadOf(ActorStance.Crouching))
        {
            centre -= CrouchDropTenths;
        }
        BotActorRecordUtils.WriteInt16(position, 6, BotActorRecordUtils.ToTenths(body.X));
        BotActorRecordUtils.WriteInt16(position, 8, (short)centre);
        BotActorRecordUtils.WriteInt16(position, 10, BotActorRecordUtils.ToTenths(body.Z));
        BotActorRecordUtils.WriteInt16(position, 12, (short)body.Yaw);
    }

    /// <summary>How far a body's centre is above the floor standing, or below it lying, in tenths.</summary>
    private const int BodyCentreTenths = 20;

    /// <summary>How much lower a prone body is written than a standing one, in tenths.</summary>
    private const int CrouchDropTenths = 40;

    /// <summary>
    /// How far over a body's simulated height its position record puts it standing,
    /// in stage units: the height every actor view is read at, a player's included.
    /// </summary>
    public const float WireHeightOffset = BodyCentreTenths * 10f;

    /// <summary>
    /// Whether a pose lies on the floor: the stun <c>1A</c> and the ground throw's
    /// <c>1B</c> off the hold's prone head, the sleep <c>1C</c>, and the landing
    /// <c>81 03</c>, <c>01 04</c>, <c>81 01</c>.
    /// </summary>
    /// <param name="head">The head byte.</param>
    /// <param name="pose">The pose byte.</param>
    /// <returns><c>true</c> when the body is written below the floor's height.</returns>
    private static bool IsLyingPose(byte head, byte pose) =>
        (pose, head) switch
        {
            (0x1a, not 0x81) => true,
            (0x1b or 0x1c, _) => true,
            (0x03 or 0x04, _) => true,
            (0x01, 0x81) => true,
            _ => false,
        };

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
    /// <b>The first two bytes repeat the head-and-pose pair.</b>
    /// <c>working-server-log.pcapng</c> writes <c>22 1a</c> and <c>21 1a</c> on
    /// bodies whose vitals read zero, and <c>A1 18</c> on bodies whose health is
    /// still 81 to 196 — the living knock-out, not a death. This writer emits the
    /// <c>22 1a 00 0b</c> form, one of the measured death headers.
    /// </para>
    /// </remarks>
    /// <param name="body">The lying body.</param>
    /// <param name="marker">The word at <c>+4</c>.</param>
    /// <returns>The thirty-two-byte body.</returns>
    private static byte[] BuildDown(BotBodyState body, ushort marker)
    {
        var corpse = new byte[BotActorRecordUtils.CorpsePositionBodyLength];
        corpse[0] = CorpseHead;
        corpse[1] = CorpseAnimation;
        corpse[2] = CorpseFrame;
        corpse[3] = CorpseMarker;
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
