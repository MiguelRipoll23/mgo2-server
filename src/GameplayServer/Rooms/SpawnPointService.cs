using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rules;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// Says where a member's spawn entry puts it: on its side's spawn, or on one of its own
/// points when it is Sneaking's Snake or Mk. II.
/// </summary>
/// <remarks>
/// Every peer is written the room's entries in an answer of its own, and they must name
/// one place for one player, so a member keeps the point it drew for the whole round.
/// </remarks>
/// <param name="matchSettings">The room's settings: its map, and whether the sides are swapped.</param>
/// <param name="roundState">The round being played.</param>
public sealed class SpawnPointService(MatchSettingsService matchSettings, MatchRoundStateService roundState)
{
    /// <summary>The point a member enters the map at in this round.</summary>
    /// <param name="member">The member, which keeps the point it draws.</param>
    /// <param name="seat">Its slot as the round's rule placed it, or <c>null</c>.</param>
    /// <returns>The point.</returns>
    public MapEntryPoint PointFor(RosterMember member, LobbyTeamSlot? seat)
    {
        ArgumentNullException.ThrowIfNull(member);

        var map = roundState.RoundSettings?.Map ?? matchSettings.Map;
        if (!SneakingRuleService.IsSneaker(seat))
        {
            return MapSpawnUtils
                .For(map, matchSettings.ActiveSidesSwapped)
                .EntryOf(RoomPlayerEntryBodiesUtils.TeamByteOf(seat?.Team));
        }

        var round = roundState.RoundNumber;
        if (member.SneakingSpawn is not { } drawn || drawn.Round != round)
        {
            drawn = (round, Random.Shared.Next(SneakingSpawnUtils.PointsPerRole));
            member.SneakingSpawn = drawn;
        }

        return SneakingSpawnUtils.PointOf(map, SneakingRuleService.IsMarkTwo(seat), drawn.Pick);
    }
}
