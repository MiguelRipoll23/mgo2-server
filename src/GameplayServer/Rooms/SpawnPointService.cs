using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rules;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// Says where a player enters the map: on one of the points its side starts the rule on, or
/// on one of its own when it is Sneaking's Snake or Mk. II.
/// </summary>
/// <remarks>
/// <para>
/// Every peer is written the room's entries in an answer of its own, and they must name
/// one place for one player, so a slot keeps the point it was dealt for the whole round. A
/// bot's body asks here too, so it stands where its entry says.
/// </para>
/// <para>
/// The points are dealt as <c>SpawnPoints_ChooseInitial</c> (ELF <c>0x759F18</c>) deals them:
/// each side's in the stage's order, one per player, and the free-for-all rules' in an order
/// shuffled each round. A player's respawn is its own client's choice
/// (<c>PlayerLifecycle_TickRespawn</c>, <c>0x75A970</c>); only a bot's is this host's.
/// </para>
/// </remarks>
/// <param name="matchSettings">The room's settings: its map, and whether the sides are swapped.</param>
/// <param name="roundState">The round being played.</param>
public sealed class SpawnPointService(MatchSettingsService matchSettings, MatchRoundStateService roundState)
{
    /// <summary>The place of each slot in its side's points, for the round in <see cref="dealtFor"/>.</summary>
    private readonly Dictionary<(byte Side, byte Slot), int> dealt = [];

    private (int Round, int Map, int Rule, bool SidesSwapped)? dealtFor;
    private int[] shuffled = [];

    /// <summary>Takes every point back, because a round is opening.</summary>
    public void BeginRound()
    {
        dealtFor = null;
    }

    /// <summary>The point a member enters the map at in this round.</summary>
    /// <param name="member">The member, which keeps the point it draws.</param>
    /// <param name="seat">Its slot as the round's rule placed it, or <c>null</c>.</param>
    /// <returns>The point.</returns>
    public MapEntryPoint PointFor(RosterMember member, LobbyTeamSlot? seat)
    {
        ArgumentNullException.ThrowIfNull(member);

        if (!SneakingRuleService.IsSneaker(seat))
        {
            return InitialPointOf(member.SessionSlot, RoomPlayerEntryBodiesUtils.TeamByteOf(seat?.Team));
        }

        var markers = MapSpawnUtils.SneakingMarkersOf(Map, SneakingRuleService.IsMarkTwo(seat));
        var round = roundState.RoundNumber;
        if (member.SneakingSpawn is not { } drawn || drawn.Round != round)
        {
            drawn = (round, Random.Shared.Next(markers.Count));
            member.SneakingSpawn = drawn;
        }

        return markers[drawn.Pick].ToEntryPoint();
    }

    /// <summary>The point a slot starts this round on.</summary>
    /// <param name="slot">Key in the room's 24-entry player table.</param>
    /// <param name="team">Raw team byte, where <c>1</c> is the second team and anything else the first.</param>
    /// <returns>The point, the same one for the whole round.</returns>
    public MapEntryPoint InitialPointOf(byte slot, byte team)
    {
        var round = (roundState.RoundNumber, Map, Rule, matchSettings.ActiveSidesSwapped);
        var markers = MapSpawnUtils.InitialMarkersOf(round.Map, round.Rule, team, round.ActiveSidesSwapped);
        var isShared = MapSpawnUtils.IsShared(round.Rule);
        if (dealtFor != round)
        {
            dealtFor = round;
            dealt.Clear();
            shuffled = [.. Enumerable.Range(0, markers.Count)];
            Random.Shared.Shuffle(shuffled);
        }

        // One deal for both sides where they share the points, so no two players meet on one.
        var side = (byte)(!isShared && team == 1 ? 1 : 0);
        if (!dealt.TryGetValue((side, slot), out var place))
        {
            place = dealt.Keys.Count(key => key.Side == side);
            dealt[(side, slot)] = place;
        }

        place %= markers.Count;
        return markers[isShared ? shuffled[place] : place].ToEntryPoint();
    }

    /// <summary>A point for a bot to come back on after a death, drawn at random.</summary>
    /// <param name="team">Raw team byte, where <c>1</c> is the second team and anything else the first.</param>
    /// <returns>The point.</returns>
    public MapEntryPoint DrawRespawnPoint(byte team)
    {
        var markers = MapSpawnUtils.RespawnMarkersOf(Map, Rule, team, matchSettings.ActiveSidesSwapped);
        return markers[Random.Shared.Next(markers.Count)].ToEntryPoint();
    }

    private int Map => roundState.RoundSettings?.Map ?? matchSettings.Map;

    private int Rule => roundState.RoundSettings?.Rule ?? matchSettings.CurrentRule;
}
