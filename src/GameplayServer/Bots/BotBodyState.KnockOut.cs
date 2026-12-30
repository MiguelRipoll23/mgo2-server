using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The knock-out half of a bot's body: the stance it was in when the blow landed, and
/// how long it still plays the fall out of that stance before it lies down.
/// </summary>
/// <remarks>
/// Split from <see cref="BotBodyState"/> to keep that file inside the repository's size
/// limit. A stunned or sleeping body falls from the motion that matches the posture it
/// held (<see cref="BotKnockOutMotionUtils"/>).
/// </remarks>
public sealed partial class BotBodyState
{
    /// <summary>
    /// The posture the body held when the current knock-out began. A standing body falls
    /// from its feet, a crouched one from its crouch.
    /// </summary>
    public ActorPosture KnockOutStance { get; set; } = ActorPosture.Standing;

    /// <summary>
    /// When the fall out of <see cref="KnockOutStance"/> ends and the body is drawn lying,
    /// in monotonic milliseconds.
    /// </summary>
    public long KnockOutFallUntilMilliseconds { get; set; }

    /// <summary>
    /// When the stab's flinch out of <see cref="KnockOutStance"/> ends and the fall begins,
    /// in monotonic milliseconds.
    /// </summary>
    public long KnockOutHitUntilMilliseconds { get; set; }

    /// <summary>
    /// Whether the current stun came from a CQC hold or impact, which falls as
    /// <c>0x0D4</c>; a knife or stun dart falls as <c>0x0D3</c>.
    /// </summary>
    public bool KnockOutFromHold { get; set; }
}
