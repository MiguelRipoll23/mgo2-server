using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Picks the flinch and fall a knocked-out bot plays before it lies down, by the stance
/// it held when the blow landed.
/// </summary>
/// <remarks>
/// <b>Measured in captures</b>, the span from a body's first record of a motion to its
/// last (one record a beat, about 33 ms):
/// <list type="bullet">
/// <item>A knife stun falls as <c>0x0D3</c> for 1.97 s, after a <c>0x0F0</c> flinch of 0.34 s
/// on a crouched victim, and lies as <c>0x0D7</c> (<c>stun-by-knife.pcapng</c>, slot 1).</item>
/// <item>A CQC hold or impact falls as <c>0x0D4</c> for 1.96 to 1.99 s, then lies as
/// <c>0x0D7</c> (<c>stun-by-hitting-and-kicking.pcapng</c>, <c>cqc.pcapng</c>).</item>
/// <item>A sleep falls as <c>0x0DC</c> for 3.07 s standing (<c>sleep-by-sgmines.pcapng</c>) and
/// <c>0x0DD</c> for 3.06 to 3.10 s crouched (<c>pcapng1.pcapng</c>, <c>different-explosives</c>).</item>
/// <item>A throw lands as <c>0x0D6</c> for 0.82 s, then lies as <c>0x0D8</c>; the throw
/// bypasses the fall (<c>stun-by-throwing-to-ground.pcapng</c>).</item>
/// </list>
/// <b>Read from the client, not measured</b>: the prone and lying variants. A prone body
/// flinches <c>0xF1</c> and falls <c>0xD5</c>, or sleeps as <c>0xDE</c>; a lying body
/// flinches <c>0xF2</c> and sleeps as <c>0xDF</c>. Their durations reuse the standing
/// ones until a capture measures them. A lying stun has no fall: it lies as <c>0xD6</c>.
/// </remarks>
public static class BotKnockOutMotionUtils
{
    /// <summary>How long a stun's flinch plays before the fall, in milliseconds.</summary>
    public const int FlinchMilliseconds = 340;

    /// <summary>How long a stun's fall plays before the body lies down, in milliseconds.</summary>
    public const int StunFallMilliseconds = 1970;

    /// <summary>How long a sleep's fall plays before the body lies asleep, in milliseconds.</summary>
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
