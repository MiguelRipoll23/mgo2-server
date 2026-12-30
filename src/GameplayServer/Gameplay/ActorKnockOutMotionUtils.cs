namespace Mgo2Server.GameplayServer.Gameplay;

/// <summary>
/// The knock-out motions the client chooses by a body's stance and that the
/// <see cref="ActorMotion"/> enum does not name: the stomach and back variants of the
/// stun and sleep falls, and the flinches from a stab on the floor.
/// </summary>
/// <remarks>
/// Read from the client's <c>PlayerHealth_ReactToDamage</c> (ELF <c>0x8278E8</c>): the
/// stun family keys on the stance word at body <c>+0x1320</c>, one through three for a
/// crouch, a prone and a lying body, and the sleep family the same way. No capture plays
/// the prone and lying falls or the prone and lying flinches, so their durations are
/// estimates (see <see cref="Bots.BotKnockOutMotionUtils"/>).
/// </remarks>
public static class ActorKnockOutMotionUtils
{
    /// <summary>Falling stunned on the stomach, from a prone stance: <c>0xD5</c>.</summary>
    public const ActorMotion StunFallProne = (ActorMotion)0x0D5;

    /// <summary>Falling asleep prone: <c>0xDE</c>.</summary>
    public const ActorMotion FallAsleepProne = (ActorMotion)0x0DE;

    /// <summary>Falling asleep on the back, from a lying body: <c>0xDF</c>.</summary>
    public const ActorMotion FallAsleepOnBack = (ActorMotion)0x0DF;

    /// <summary>Hit by a stunning stab, prone: <c>0xF1</c>.</summary>
    public const ActorMotion StunHitProne = (ActorMotion)0x0F1;

    /// <summary>Hit by a stunning stab, lying: <c>0xF2</c>.</summary>
    public const ActorMotion StunHitOnBack = (ActorMotion)0x0F2;
}
