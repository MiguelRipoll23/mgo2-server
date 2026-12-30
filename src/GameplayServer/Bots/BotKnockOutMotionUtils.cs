using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Picks the flinch and fall a knocked-out bot plays before it lies down, by the stance
/// it held when the blow landed.
/// </summary>
/// <remarks>
/// <b>The flinch is a frame count in the client.</b> The standing and crouched stab states
/// (<c>FUN_003C4B10</c> and <c>FUN_003C4720</c> in <c>MGO2.ELF</c>) wait for frame 100 of
/// the motion before they fall. The client runs its frames at 300 a second, which is 333 ms.
/// <b>The falls have no frame count in the ELF.</b> A fall ends when the animation's own
/// data ends, so their lengths are the observed ones, not read from the binary. The
/// handler <c>FUN_003C9238</c> counts a per-body step up to 1500 with no fixed rate.
/// A thrown body keeps its throw's landing and does not fall. The prone and lying variants
/// come from the client's stance branch; their lengths reuse the standing ones.
/// </remarks>
public static class BotKnockOutMotionUtils
{
    /// <summary>How long a stab's flinch plays before the fall, in milliseconds: frame 100 at 300 frames a second.</summary>
    public const int FlinchMilliseconds = 333;

    /// <summary>How long a stun's fall plays before the body lies down, in milliseconds. Observed; the ELF has no frame count for it.</summary>
    public const int StunFallMilliseconds = 1970;

    /// <summary>How long a sleep's fall plays before the body lies asleep, in milliseconds. Observed; the ELF has no frame count for it.</summary>
    public const int SleepFallMilliseconds = 3070;

    /// <summary>
    /// The posture a body holds right now, from the motion its position record would write.
    /// </summary>
    /// <param name="body">The body to read.</param>
    /// <returns>The stance.</returns>
    public static ActorPosture StanceOf(BotBodyState body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return ActorMotionUtils.PostureOf(BotPositionBodiesUtils.PoseOf(body).Motion);
    }

    /// <summary>
    /// The motion a knocked-out body is still playing, or <c>null</c> once it has landed, or
    /// when the knock-out has no flinch or fall left to play.
    /// </summary>
    /// <remarks>
    /// A thrown body is left to its throw's landing (<see cref="BotPositionBodiesUtils"/>):
    /// the throw sets <see cref="BotBodyState.ThrownDown"/> after the stun that it causes.
    /// </remarks>
    /// <param name="body">The body to read.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The flinch or fall's motion, or <c>null</c>.</returns>
    public static ActorMotion? FallingMotionOf(BotBodyState body, long now)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (now >= body.KnockOutFallUntilMilliseconds || body.ThrownDown)
        {
            return null;
        }

        var stance = body.KnockOutStance;
        if (body.Sleeping)
        {
            return stance switch
            {
                ActorPosture.Standing => ActorMotion.FallAsleep,
                ActorPosture.Crouched => ActorMotion.FallAsleepCrouched,
                ActorPosture.Prone => ActorKnockOutMotionUtils.FallAsleepProne,
                _ => ActorKnockOutMotionUtils.FallAsleepOnBack,
            };
        }

        if (!body.StunAnimation)
        {
            return null;
        }

        if (now < body.KnockOutHitUntilMilliseconds)
        {
            return stance switch
            {
                ActorPosture.Standing => ActorMotion.StunHit,
                ActorPosture.Crouched => ActorMotion.StunHitCrouched,
                ActorPosture.Prone => ActorKnockOutMotionUtils.StunHitProne,
                _ => ActorKnockOutMotionUtils.StunHitOnBack,
            };
        }

        return stance switch
        {
            ActorPosture.Standing or ActorPosture.Crouched
                => body.KnockOutFromHold ? ActorMotion.StunFallFromHold : ActorMotion.StunFall,
            ActorPosture.Prone => ActorKnockOutMotionUtils.StunFallProne,
            _ => null,
        };
    }
}
