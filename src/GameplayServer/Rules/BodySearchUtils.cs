using Mgo2Server.GameplayServer.Bots;
using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Reads out of a player's partner motions the moments the game's host raises its body-search
/// event for.
/// </summary>
/// <remarks>
/// A position record of seventeen bytes names the partner of the motion it carries. Waking and
/// searching are one motion, <c>0x50</c> to <c>0x52</c>: over a team mate it wakes, over an
/// enemy it searches. The event comes at the keyframe of its middle part
/// (MGO2.ELF 0x878DE0), 0.33 s in by <c>pcapng3</c> t+39.27 and t+39.60.
/// <para>
/// Snake also shakes down an enemy who has surrendered. There the tag falls when the button is
/// pressed at one mark of the motion (0x4664D0, 0x465190), and the press is never sent: this
/// host takes the mark itself for it, so the tag does not depend on the player's timing.
/// </para>
/// </remarks>
public static class BodySearchUtils
{
    /// <summary>Milliseconds into the search that it takes the victim's tag.</summary>
    private const int KeyframeMilliseconds = 330;

    /// <summary>Milliseconds into <see cref="ActorMotion.ShakeDown"/> of the tag's mark.</summary>
    private const int ShakeDownMilliseconds = 1_125;

    /// <summary>Milliseconds into <see cref="ActorMotion.ShakeDownReverse"/> of the tag's mark.</summary>
    private const int ShakeDownReverseMilliseconds = 150;

    /// <summary>How long a partner motion plays before it takes the victim's tag.</summary>
    /// <param name="partner">The partner motion.</param>
    /// <param name="isSnake">Whether Snake plays it, who alone shakes enemies down.</param>
    /// <returns>The milliseconds, or <c>null</c> when it takes none.</returns>
    public static int? TagMillisecondsOf(CqcGrab partner, bool isSnake) => partner.Motion switch
    {
        ActorMotion.WakeTeamMate => KeyframeMilliseconds,
        ActorMotion.ShakeDown when isSnake => ShakeDownMilliseconds,
        ActorMotion.ShakeDownReverse when isSnake => ShakeDownReverseMilliseconds,
        _ => null,
    };

    /// <summary>Whether a partner motion wakes or searches rather than holds.</summary>
    /// <param name="partner">The partner motion.</param>
    /// <returns><c>true</c> for the waking motions.</returns>
    public static bool IsWakeOrSearch(CqcGrab partner) =>
        partner.Motion is ActorMotion.WakeTeamMateStart or ActorMotion.WakeTeamMate or ActorMotion.WakeTeamMateEnd;

    /// <summary>Whether a partner motion puts a carried body down, which Snake's victims also drop on.</summary>
    /// <param name="partner">The partner motion.</param>
    /// <returns><c>true</c> for putting it down.</returns>
    public static bool IsPuttingDown(CqcGrab partner) => partner.Motion == ActorMotion.CarryPutDown;
}
