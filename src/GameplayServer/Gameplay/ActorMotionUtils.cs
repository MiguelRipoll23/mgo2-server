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
            or ActorMotion.CqcCrouchedFinish
            or ActorMotion.BoxStill or ActorMotion.BoxMove or ActorMotion.BoxStop
            or ActorMotion.MagazineRead
            or ActorMotion.CrouchedCaughtFront or ActorMotion.CrouchedCaughtBehind
            or ActorMotion.CrouchedHeld or ActorMotion.CrouchedReleased
            or ActorMotion.CrouchedChoked or ActorMotion.CrouchedChokedPause
            or ActorMotion.CrouchedFinishedInHold
            => ActorPosture.Crouched,
        ActorMotion.Prone or ActorMotion.ProneHold or ActorMotion.CrouchToProne
            or ActorMotion.Crawl or ActorMotion.ForwardRollEndProne
            or ActorMotion.BackToProne or ActorMotion.BlastProne
            or ActorMotion.FlinchProne
            => ActorPosture.Prone,
        ActorMotion.ProneRollOntoBack or ActorMotion.RollOntoBack or ActorMotion.LieOnBack
            or ActorMotion.BackCrawlStart or ActorMotion.BackCrawl
            or ActorMotion.BlastOnBack or ActorMotion.FlinchOnBack
            or ActorMotion.ThrowLanding or ActorMotion.KnockedOverDown or ActorMotion.Dead
            or ActorMotion.StunThrown or ActorMotion.StunnedProne or ActorMotion.StunnedOnBack
            or ActorMotion.StunRecoverProne or ActorMotion.StunRecoverOnBack
            or ActorMotion.Asleep or ActorMotion.WakeUp
            => ActorPosture.Lying,
        _ => ActorPosture.Standing,
    };
}
