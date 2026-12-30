namespace Mgo2Server.GameplayServer.Gameplay;

/// <summary>Sorts motions by what they do to a body.</summary>
public static class ActorMotionUtils
{
    /// <summary>
    /// How high a body playing a motion is off the floor. A motion without a name, and
    /// one that ends on the feet, counts as standing.
    /// </summary>
    /// <param name="motion">The motion.</param>
    /// <returns>The posture.</returns>
    public static ActorPosture PostureOf(ActorMotion motion) => motion switch
    {
        ActorMotion.Crouch or ActorMotion.CrouchWalk or ActorMotion.AimCrouchWalk
            or ActorMotion.CrawlToCrouchWalk or ActorMotion.ProneToCrouch
            or ActorMotion.HeavyFireCrouched
            or ActorMotion.PlaceItemStart or ActorMotion.PlaceItem or ActorMotion.PlaceItemEnd
            or ActorMotion.CoverEnterCrouched or ActorMotion.CoverCrouched
            or ActorMotion.CoverCrouchedHold or ActorMotion.CoverLeaveCrouched
            or ActorMotion.FlinchCrouched or ActorMotion.StunHitCrouched
            or ActorMotion.CqcCrouchedReach or ActorMotion.CqcCrouchedThrow
            or ActorMotion.CqcCrouchedCatchFront or ActorMotion.CqcCrouchedCatchBehind
            or ActorMotion.CqcCrouchedHold or ActorMotion.CqcCrouchedRelease
            or ActorMotion.CqcCrouchedChoke or ActorMotion.CqcCrouchedChokePause
            or ActorMotion.CqcCrouchedFinish or ActorMotion.CqcCrouchedElectricKnife
            or ActorMotion.BoxStill or ActorMotion.BoxMove or ActorMotion.BoxStop
            or ActorMotion.MagazineRead or ActorMotion.MagazineReadSecond
            or ActorMotion.CrouchedCaughtFront or ActorMotion.CrouchedCaughtBehind
            or ActorMotion.CrouchedHeld or ActorMotion.CrouchedReleased
            or ActorMotion.CrouchedChoked or ActorMotion.CrouchedChokedPause
            or ActorMotion.CrouchedFinishedInHold or ActorMotion.CrouchedElectrocutedInHold
            or (>= ActorMotion.OutageStaggerCrouched and <= ActorMotion.OutageStaggerCrouchedSecond + 1)
            => ActorPosture.Crouched,
        ActorMotion.Prone or ActorMotion.ProneHold or ActorMotion.CrouchToProne
            or ActorMotion.Crawl or ActorMotion.ForwardRollEndProne
            or ActorMotion.BackToProne or ActorMotion.BlastProne
            or ActorMotion.FlinchProne
            or ActorMotion.OutageStaggerProne or ActorMotion.OutageStaggerProne + 1
            or ActorKnockOutMotionUtils.StunFallProne or ActorKnockOutMotionUtils.FallAsleepProne
            or ActorKnockOutMotionUtils.StunHitProne
            => ActorPosture.Prone,
        ActorMotion.ProneRollOntoBack or ActorMotion.RollOntoBack or ActorMotion.LieOnBack
            or ActorMotion.BackCrawlStart or ActorMotion.BackCrawl
            or ActorMotion.BlastOnBack or ActorMotion.FlinchOnBack
            or ActorMotion.ThrowLanding or ActorMotion.KnockedOverDown or ActorMotion.Dead
            or ActorMotion.StunThrown or ActorMotion.StunnedProne or ActorMotion.StunnedOnBack
            or ActorMotion.StunRecoverProne or ActorMotion.StunRecoverOnBack
            or ActorMotion.Asleep or ActorMotion.WakeUp
            or ActorMotion.OutageStaggerOnBack or ActorMotion.OutageStaggerOnBack + 1
            or ActorKnockOutMotionUtils.FallAsleepOnBack or ActorKnockOutMotionUtils.StunHitOnBack
            => ActorPosture.Lying,
        _ => ActorPosture.Standing,
    };

    /// <summary>
    /// Whether a living body playing a motion is out of the fight: stunned, asleep,
    /// carried off in either state, or with its hands up.
    /// </summary>
    /// <remarks>
    /// These are the motions whose code in the client raises the state bits
    /// <c>0xa1</c> (stunned), <c>0xa2</c> (asleep) and <c>0x94</c> (hands up), the ones
    /// <c>TeamSneaking_TickAndJudge</c> (ELF <c>0x76B6B8</c>) leaves out of a side's
    /// count. Coming round (<see cref="ActorMotion.StunRecoverProne"/>,
    /// <see cref="ActorMotion.WakeUp"/>) raises none of them, so that body counts again.
    /// </remarks>
    /// <param name="motion">The motion.</param>
    /// <returns><c>true</c> while the body cannot fight.</returns>
    public static bool IsOutOfAction(ActorMotion motion) =>
        IsKnockedOut(motion) || motion is ActorMotion.HandsUp or ActorMotion.HandsUpLow;

    /// <summary>
    /// Whether a living body playing a motion is stunned, asleep or knocked over: the state
    /// bits <c>0xa1</c>, <c>0xa2</c> and <c>0x1e</c>, during which a knock-out still pays its
    /// attacker an assist (<c>Assist_Tick</c>, ELF <c>0x75D860</c>).
    /// </summary>
    /// <param name="motion">The motion.</param>
    /// <returns><c>true</c> while the body is down.</returns>
    public static bool IsDown(ActorMotion motion) =>
        IsKnockedOut(motion)
        || motion is ActorMotion.KnockedOver or ActorMotion.KnockedOverSecond or ActorMotion.KnockedOverSecond + 1;

    /// <summary>Stunned, asleep and carried, each a run of motions some of which have no name.</summary>
    private static bool IsKnockedOut(ActorMotion motion) => (int)motion is
        (>= 0x0d3 and <= 0x0d8) or (>= 0x0dc and <= 0x0e1) or (>= 0x1cd and <= 0x1d3);
}
