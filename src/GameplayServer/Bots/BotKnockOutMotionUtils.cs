using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Picks the flinch and fall a knocked-out bot plays before it lies down, by the stance
/// it held when the blow landed.
/// </summary>
/// <remarks>
/// <b>The flinch is a frame count in the client.</b> The standing and crouched stab states
/// (<c>FUN_003C4B10</c> and <c>FUN_003C4720</c> in <c>MGO2.ELF</c>) wait for frame 100 of
/// the motion before they fall. The client runs its frames at 300 a second, which is ten
/// server ticks at 30 a second (333 ms).
/// <b>The falls have no frame count in the ELF.</b> A fall ends when the animation's own
/// data ends, so their tick counts are the observed ones, not read from the binary.
/// A thrown body keeps its throw's landing and does not fall. The prone and lying variants
/// come from the client's stance branch; their lengths reuse the standing ones.
/// </remarks>
public static class BotKnockOutMotionUtils
{
    /// <summary>How many server ticks a stab's flinch plays: frame 100 at 300 frames a second.</summary>
    public const int FlinchTicks = 10;

    /// <summary>How many server ticks a stun's fall plays before the body lies down.</summary>
    public const int StunFallTicks = 60;

    /// <summary>How many server ticks a sleep's fall plays before the body lies asleep.</summary>
    public const int SleepFallTicks = 93;

    /// <summary>The server's reference rate for these durations: 30 ticks a second, one position record a beat.</summary>
    public const int TicksPerSecond = 30;

    /// <summary>Converts a count of 30-a-second server ticks into milliseconds of game time.</summary>
    /// <param name="ticks">Server ticks at <see cref="TicksPerSecond"/>.</param>
    /// <returns>The length in milliseconds.</returns>
    public static long MillisecondsOf(int ticks) => ticks * 1000L / TicksPerSecond;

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
