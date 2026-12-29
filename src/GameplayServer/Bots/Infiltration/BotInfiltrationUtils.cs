using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The figures and the course of an infiltrator's moves.
/// </summary>
/// <remarks>
/// The hold's course is a real host's own, measured on <c>cqc.pcapng</c> at t+61.18 and
/// t+227.58: the reach <c>21 1f</c> names nobody, then <c>a1 1f</c>, <c>c1 1f</c>,
/// <c>61 20</c> and the choke <c>a1 21</c> each end in the held slot, and <c>a1 20</c> ends
/// in <c>ff</c> to let go. Distances and waits are design figures.
/// </remarks>
public static class BotInfiltrationUtils
{
    /// <summary>Traps of one kind an infiltrator sets down in a life.</summary>
    public const int TrapsPerLife = 3;

    /// <summary>From how near a bot sits in its box in plain sight.</summary>
    public const float BoxGivenAwayDistance = 2_500f;

    /// <summary>From how far an infiltrator walks up behind an enemy rather than shoot it.</summary>
    public const float SneakDistance = 6_000f;

    /// <summary>From how near it runs at an enemy to take hold of it.</summary>
    public const float ChargeDistance = 2_500f;

    /// <summary>From how near it reaches for an enemy.</summary>
    public const float GrabReach = 1_000f;

    /// <summary>How far an enemy may have got by the time the reach closes.</summary>
    public const float CatchReach = 1_400f;

    /// <summary>How near it walks up to an enemy.</summary>
    public const float ApproachStandoff = 700f;

    /// <summary>The largest difference in height between two actors on one floor.</summary>
    public const float FloorTolerance = 600f;

    /// <summary>How long the reach lasts before it catches.</summary>
    public const int ReachMilliseconds = 240;

    /// <summary>How long a player's client has to answer a hold before the bot lets go.</summary>
    public const int AnswerMilliseconds = 1_100;

    /// <summary>How long the choke takes to empty a full bar, at the measured rate a beat.</summary>
    public const int ChokeMilliseconds = 360;

    /// <summary>When the blow of a cut falls, from its start.</summary>
    public const int CutMilliseconds = 1_070;

    /// <summary>How long the hold stands once it has done its work.</summary>
    public const int LandedMilliseconds = 400;

    /// <summary>How long the letting go is written.</summary>
    public const int ReleaseMilliseconds = 100;

    /// <summary>The wait between two reaches.</summary>
    public const int GrabPauseMilliseconds = 4_000;

    /// <summary>The wait between two stabs.</summary>
    public const int StabPauseMilliseconds = 1_200;

    /// <summary>The longest it sits in the box.</summary>
    public const int BoxMilliseconds = 8_000;

    /// <summary>The wait before it hides again.</summary>
    public const int BoxPauseMilliseconds = 15_000;

    /// <summary>How long it stays hidden once the enemy is out of sight.</summary>
    public const int BoxLostMilliseconds = 1_500;

    /// <summary>How far apart it sets its traps.</summary>
    public const float TrapSpacing = 3_000f;

    /// <summary>When a trap leaves the hand, from bending down.</summary>
    public const int TrapSetMilliseconds = 430;

    /// <summary>How long setting a trap takes.</summary>
    public const int TrapMilliseconds = 1_200;

    private const int TrapRiseMilliseconds = 900;
    private const int CatchEndMilliseconds = 600;
    private const int HoldMilliseconds = 2_000;
    private const int WorkMilliseconds = 2_100;
    private const float SeenHalfAngle = 12f;
    private const float FacingHalfAngle = 70f;

    /// <summary>What the holder's body plays.</summary>
    /// <param name="elapsed">Milliseconds since it reached out.</param>
    /// <param name="cuts">Whether the hold ends in a cut throat.</param>
    /// <returns>The motion.</returns>
    public static ActorMotion GrabMotionAt(long elapsed, bool cuts) => elapsed switch
    {
        < ReachMilliseconds => ActorMotion.CqcReach,
        < CatchEndMilliseconds => ActorMotion.CqcCatch,
        < HoldMilliseconds => ActorMotion.CqcPull,
        < WorkMilliseconds => ActorMotion.CqcHold,
        _ => cuts ? ActorMotion.CqcFinish : ActorMotion.CqcChoke,
    };

    /// <summary>
    /// What came of a hold on a player, whose bar the choke takes as a whole: a bar half
    /// taken would read as a stun (<see cref="ActorStunUtils.Apply"/>).
    /// </summary>
    /// <param name="elapsed">Milliseconds since the bot reached out.</param>
    /// <param name="cuts">Whether the hold ends in a cut throat.</param>
    /// <returns>The outcome.</returns>
    public static BotGrabOutcome PlayerOutcomeAt(long elapsed, bool cuts)
    {
        var worked = elapsed - WorkMilliseconds;
        return cuts
            ? worked >= CutMilliseconds ? BotGrabOutcome.ThroatCut : BotGrabOutcome.Held
            : worked >= ChokeMilliseconds ? BotGrabOutcome.KnockedOut : BotGrabOutcome.Held;
    }

    /// <summary>Whether a player's own record says it is held, which only its client decides.</summary>
    /// <param name="motion">The motion it reports.</param>
    /// <returns><c>true</c> for a held or knocked-out body.</returns>
    public static bool IsCaptured(ActorMotion motion) =>
        motion is >= ActorMotion.Thrown and <= ActorMotion.CrouchedElectrocutedInHold;

    /// <summary>What a body setting a trap down plays.</summary>
    /// <param name="elapsed">Milliseconds since it bent down.</param>
    /// <returns>The motion.</returns>
    public static ActorMotion TrapMotionAt(long elapsed) => elapsed switch
    {
        < TrapSetMilliseconds => ActorMotion.PlaceItemStart,
        < TrapRiseMilliseconds => ActorMotion.PlaceItem,
        _ => ActorMotion.PlaceItemEnd,
    };

    /// <summary>
    /// Whether an enemy has made the bot out. A bot says so by its target. **[I]** a
    /// player's screen is not known here, so one looking straight at the bot counts.
    /// </summary>
    /// <param name="body">The bot.</param>
    /// <param name="enemy">The enemy.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> when it is seen.</returns>
    public static bool IsSeenBy(BotBodyState body, BotActorView enemy, long now)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(enemy);
        return (now < body.Tactics.ThreatUntilMilliseconds && body.Tactics.ThreatSlot == enemy.SessionSlot)
            || (enemy.IsBot ? enemy.TargetSlot == body.SessionSlot : AngleTo(enemy, body) <= SeenHalfAngle);
    }

    /// <summary>Whether an enemy faces the bot, and so may come to see it.</summary>
    /// <param name="body">The bot.</param>
    /// <param name="enemy">The enemy.</param>
    /// <returns><c>true</c> when it does.</returns>
    public static bool IsFacedBy(BotBodyState body, BotActorView enemy) => AngleTo(enemy, body) <= FacingHalfAngle;

    /// <summary>Whether an actor stands on the bot's floor.</summary>
    /// <param name="body">The bot.</param>
    /// <param name="actor">The actor.</param>
    /// <returns><c>true</c> when it does.</returns>
    public static bool IsOnFloorOf(BotBodyState body, BotActorView actor)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(actor);
        return MathF.Abs(actor.Y - body.Y - BotPositionBodiesUtils.WireHeightOffset) <= FloorTolerance;
    }

    private static float AngleTo(BotActorView actor, BotBodyState body)
    {
        var bearing = BotLocomotionService.YawTowards(body.X - actor.X, body.Z - actor.Z);
        var relative = ((bearing - actor.Yaw + 0x18000) % 0x10000) - 0x8000;
        return MathF.Abs(relative * 360f / 65536f);
    }
}
