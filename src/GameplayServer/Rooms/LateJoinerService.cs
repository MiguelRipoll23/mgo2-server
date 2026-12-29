using Mgo2Server.GameplayServer.MatchRecords;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// The players who joined too late for the round being played, who wait for the next one.
/// </summary>
/// <remarks>
/// <para>
/// <b>The client waits when it has no team and the room is past
/// <see cref="RoomState.RoundStart"/>.</b> <c>PlayerLifecycle_TickWaitPlacement</c>
/// (<c>0x75AC20</c>) then shows "ROUND SET (PLEASE WAIT)" (message <c>0x160026</c>) and
/// keeps the player out of the map; with a team it would spawn, and in an earlier state it
/// asks for a team. So a waiting player keeps its seat in the room but is named on no slot
/// of the lobby-slot arrays (<c>ff</c>/<c>7f</c>) and is written no spawn entry. The
/// reference does the same with slot <c>0x13</c> of <c>round-set-when-joined</c>, and gives
/// it a side with the arrays of the next round.
/// </para>
/// <para>
/// The wait belongs to the round the player joined in, so it ends by itself when the next
/// round opens or the next briefing begins, and with the player's seat when they leave.
/// </para>
/// </remarks>
/// <param name="roster">The room's roster, whose members carry the round they joined late in.</param>
/// <param name="roundState">The round being played.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class LateJoinerService(
    RoomRosterService roster,
    MatchRoundStateService roundState,
    ILogger<LateJoinerService> logger)
{
    /// <summary>
    /// Whether a player who takes a seat now is too late for the round. It is asked before
    /// the player is registered: a profile sent again is a player already seated.
    /// </summary>
    /// <param name="remoteAddress">Endpoint the player's profile arrived from.</param>
    /// <returns><c>true</c> when the player must wait for the next round.</returns>
    public bool JoinsLate(string remoteAddress) =>
        roster.Find(remoteAddress) is null
        && roundState.State(roster.IsSolo) >= RoomState.RoundSet;

    /// <summary>Makes a player wait for the round after the one being played.</summary>
    /// <param name="member">The player who has just taken a seat.</param>
    public void Hold(RosterMember member)
    {
        ArgumentNullException.ThrowIfNull(member);
        member.LateForRound = roundState.RoundNumber;
        logger.LogInformation(
            "Character {CharacterId} joined when round {RoundNumber} was already set, so they wait for the next round",
            member.CharacterId,
            roundState.RoundNumber);
    }

    /// <summary>Whether a player is waiting for the next round.</summary>
    /// <param name="member">The player.</param>
    /// <returns><c>true</c> while the round they were late for, or its screens, still run.</returns>
    public bool IsWaiting(RosterMember member)
    {
        ArgumentNullException.ThrowIfNull(member);
        return member.LateForRound == roundState.RoundNumber
            && (roundState.IsOpen || roundState.IsRoundEnding || roundState.IsStageEnding);
    }

    /// <summary>
    /// Whether the room holds one player who is in the round. The round clock is held for
    /// that player, but not for one who only waits for the round to end.
    /// </summary>
    public bool HoldsClock => roster.IsSolo && !roster.Snapshot().Any(IsWaiting);
}
