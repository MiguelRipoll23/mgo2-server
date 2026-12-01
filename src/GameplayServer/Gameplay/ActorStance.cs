namespace Mgo2Server.GameplayServer.Gameplay;

/// <summary>
/// The stance an actor's position record states in the three bits above its
/// active bit.
/// </summary>
/// <remarks>
/// <para>
/// <b>Measured over <c>.pcapngs/actions/</c>, where every one of the seven
/// values appears.</b> The head byte is <c>stance &lt;&lt; 5</c> with bit zero
/// set on a body in play: <c>0x21</c> at ease, <c>0x41</c> ready,
/// <c>0x61</c> crouching, <c>0x81</c> prone, <c>0xA1</c> lowering, <c>0xC1</c>
/// knocked down, <c>0xE1</c> recovering and <c>0x01</c> lying. A spawn
/// placement writes <c>0x20</c>, which is <see cref="Standing"/> with that bit
/// clear.
/// </para>
/// <para>
/// <b>The head is the posture and not the movement.</b> Whether a body is going
/// anywhere is the pose byte's (<see cref="ActorPose"/>): every head is written
/// still and moving alike, <c>41 00</c> standing for 1.3 s in
/// <c>switching-standing-crouching-prone</c> t+44.96 with the coordinates not
/// moving at all. That capture's stance cycle is the measurement for the
/// lowered heads: its height falls from 80 to 40 tenths during <c>0xA1</c>,
/// stays at 40 through <c>0x61</c> and <c>0x81</c>, and climbs back to 80 on
/// <c>0xE1</c> (t+46.29 → 50.39).
/// </para>
/// <para>
/// The thirty-two-byte down body keeps the same head and pose byte at <c>+0</c>
/// and <c>+1</c>, then carries a frame byte and <c>0x0B</c> before the counter at
/// <c>+4</c>. Deaths write <c>22 1A</c> or <c>21 1A</c> with vitals at zero; a
/// living knock-out writes <c>A1 18</c> with health intact. It is written by
/// <c>BotPositionBodiesUtils.BuildDown</c>; only its first two bytes are a pose,
/// which <see cref="ActorPoseUtils.Decode"/> already reads.
/// </para>
/// </remarks>
public enum ActorStance : byte
{
    /// <summary>
    /// On the floor with no power of its own: the knife stun, the sleep device
    /// and the beat before a body gets up all write <c>0x01</c>.
    /// </summary>
    Lying,

    /// <summary>On its feet and at ease: <c>0x21</c>.</summary>
    Standing,

    /// <summary>
    /// On its feet and ready: <c>0x41</c>. A body walks and runs on this head
    /// (<c>41 81</c>), and stands on it too (<c>41 00</c>) — a client writes it
    /// before it lowers itself and a host bot while it holds a position. The head
    /// a CQC grab is resolved against: a body on <c>0x41</c> is thrown and one on
    /// <c>0x21</c> is held.
    /// </summary>
    Ready,

    /// <summary>Squatting: <c>0x61</c>.</summary>
    Crouching,

    /// <summary>
    /// Flat on its front but moving or aiming: <c>0x81</c>. The forward roll
    /// writes <c>81 81</c> for nine records and comes up on <c>21 01</c>; the
    /// cardboard box is worn on the lowering head instead.
    /// </summary>
    Prone,

    /// <summary>
    /// Lowering itself to the floor, at crouching height: <c>0xA1</c>. The stance
    /// cycle writes it for about 0.75 s as the body goes down, its height falling
    /// 40 tenths; the cardboard box is worn on it, moving at walking speed
    /// (<c>a1 a8</c>).
    /// </summary>
    Lowering,

    /// <summary>
    /// Put down by a blow: <c>0xC1</c>, the capture's <c>c1 81</c> head. It
    /// lasts as long as the hit reaction or the stun behind it. The evasive
    /// back-step and side flip write it too — <c>c1 01</c> for one beat, then
    /// <c>c1 81</c> for about 1.4 s — so the stance alone does not say a body was
    /// hit; the damage record does.
    /// </summary>
    KnockedDown,

    /// <summary>Getting back up: <c>0xE1</c>.</summary>
    Recovering,
}
