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
/// </remarks>
public static class BodySearchUtils
{
    /// <summary>Milliseconds into the search that it takes the victim's tag.</summary>
    public const int KeyframeMilliseconds = 330;

    /// <summary>Whether a partner motion wakes or searches rather than holds.</summary>
    /// <param name="partner">The partner motion.</param>
    /// <returns><c>true</c> for the waking motions.</returns>
    public static bool IsWakeOrSearch(CqcGrab partner) =>
        partner.Motion is ActorMotion.WakeTeamMateStart or ActorMotion.WakeTeamMate or ActorMotion.WakeTeamMateEnd;

    /// <summary>Whether a partner motion is the part of the search that takes the tag.</summary>
    /// <param name="partner">The partner motion.</param>
    /// <returns><c>true</c> for the middle part.</returns>
    public static bool IsSearching(CqcGrab partner) => partner.Motion == ActorMotion.WakeTeamMate;

    /// <summary>Whether a partner motion puts a carried body down, which Snake's victims also drop on.</summary>
    /// <param name="partner">The partner motion.</param>
    /// <returns><c>true</c> for putting it down.</returns>
    public static bool IsPuttingDown(CqcGrab partner) => partner.Motion == ActorMotion.CarryPutDown;
}
