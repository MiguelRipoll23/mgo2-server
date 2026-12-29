using System.Collections.Concurrent;
using Mgo2Server.GameplayServer.Bots;
using Mgo2Server.GameplayServer.Match;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// Reads the room's own lobby-slot assignments: which slot of the 24-entry
/// player table each player of the room holds, and which side it is on.
/// </summary>
/// <remarks>
/// <para>
/// <b>The two halves come from the two places that own them.</b> The slot is the
/// host's own allocation, kept in the roster because the host is what handed it
/// out (<see cref="RoomRosterService.Snapshot"/>), and the side is a row the
/// client reported to the lobby and the lobby stored, so it is read through the
/// games domain's own service rather than out of its table
/// (<see cref="GameService.GetPlayerTeamsAsync"/>). Neither is this server's to
/// derive: a host that numbered the players itself would name slots the clients
/// were not given, and a host that picked sides would put players on teams the
/// lobby shows them as not being on.
/// </para>
/// <para>
/// The read is per publication and not cached. The pair is written when a round
/// opens and again on every confirmation the client sends, and a room whose
/// players changed sides in between is a room whose next pair should say so; a
/// cached read would keep telling a client the teams of the briefing before.
/// </para>
/// </remarks>
/// <param name="roster">The room's roster, which holds every player's slot.</param>
/// <param name="match">This host's own room, whose rows name the sides.</param>
/// <param name="roomSides">The room's sides and event lineup, kept in memory.</param>
/// <param name="bots">The bots' sides.</param>
/// <param name="matchSettings">The room's rotation, which names the round's rule.</param>
/// <param name="roundState">The round being played, whose rule it is.</param>
/// <param name="uniqueHolders">The players who play each team's unique character.</param>
/// <param name="sneaking">Sneaking's rule, which seats the Snake and Mk. II on the third side.</param>
/// <param name="lateJoiners">The players waiting for the next round, who are named on no slot.</param>
/// <param name="placement">Says whether the teams are still held.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class LobbySlotService(
    RoomRosterService roster,
    MatchService match,
    RoomSideCacheService roomSides,
    BotSideService bots,
    Match.MatchSettingsService matchSettings,
    MatchRecords.MatchRoundStateService roundState,
    UniqueCharacterHolderService uniqueHolders,
    Rules.SneakingRuleService sneaking,
    LateJoinerService lateJoiners,
    TeamPlacementService placement,
    ILogger<LobbySlotService> logger)
{
    /// <summary>The value a team-change vote gives for the spectators.</summary>
    public const byte SpectatorTeam = 0xfe;

    private readonly ConcurrentDictionary<int, short?> votedSides = new();

    /// <summary>
    /// Puts a player on the side a passed team-change vote gave it, ahead of the lobby's rows,
    /// for as long as the player stays in the room.
    /// </summary>
    /// <remarks>
    /// Every client applies the vote itself (<c>Vote_End</c>, <c>0x777F10</c>), so the tables
    /// this host publishes afterwards must agree with it. <see cref="SpectatorTeam"/> leaves
    /// the slot taken, on no side and watching. An event room's lineup still decides its sides.
    /// </remarks>
    /// <param name="characterIdentifier">The player's character.</param>
    /// <param name="team">The vote's value: <c>0</c>–<c>2</c> a side, <see cref="SpectatorTeam"/> none.</param>
    public void NoteVotedTeam(int characterIdentifier, byte team)
    {
        short? side = RoomSideUtils.IsSide(team) ? team : null;

        // Kept as null for the spectators, which ReadAsync marks as such.
        votedSides[characterIdentifier] = side;
        logger.LogInformation(
            "Character {CharacterIdentifier} moved to side {Side} by a team-change vote",
            characterIdentifier,
            side?.ToString() ?? "none");
    }

    /// <summary>
    /// The room's players, each with the slot it holds and the side it is on.
    /// </summary>
    /// <param name="cancellationToken">Token that cancels the read of the sides.</param>
    /// <returns>
    /// One entry per player in the round, in no order the caller depends on, or an
    /// empty list while this host has published no room. A player waiting for the next
    /// round is left out (<see cref="LateJoinerService"/>).
    /// </returns>
    public async Task<List<LobbyTeamSlot>> ReadAsync(CancellationToken cancellationToken = default)
    {
        var members = roster.Snapshot();
        var matchIdentifier = match.MatchIdentifier;
        if (matchIdentifier == 0)
        {
            logger.LogWarning(
                "This host has published no room yet, so the lobby-slot arrays can name no player of it");
            return [];
        }

        // The rows are read in the background (RoomSideCacheService): this waits only
        // for the room's very first read.
        var known = await roomSides.ReadAsync(cancellationToken);
        var teams = known.Teams;

        // An event room's sides are its pairing's, whatever the rows hold: the
        // lobby balances a joiner and the client's own team change lands there too,
        // and neither is the side the event host seats it on (EventRoomService).
        var lineup = known.Lineup;
        var slots = new List<LobbyTeamSlot>(members.Count);
        var unknown = 0;

        // A vote's side lasts while its player is in the room.
        foreach (var character in votedSides.Keys)
        {
            if (members.All(member => member.CharacterId != character))
            {
                votedSides.TryRemove(character, out _);
            }
        }

        // Bots are named by the population service with the side it resolved for
        // them; their roster rows hold no team, because a bot has no row there. A
        // player waiting for the next round holds no slot of this one: a slot with a
        // side, or with the no-side mark the client balances, would put it in the map.
        // A player still loading holds none yet either, which is the briefing's WAIT row.
        var players = members
            .Where(member => !member.IsBot
                && member.Placement != TeamPlacement.Loading
                && !lateJoiners.IsWaiting(member))
            .ToList();
        foreach (var member in players)
        {
            var lineupSide = lineup?.SideOf(member.CharacterId);
            var isSpectator = lineupSide is null
                && votedSides.TryGetValue(member.CharacterId, out var votedSide)
                && votedSide is null;
            var team = lineupSide
                ?? (votedSides.TryGetValue(member.CharacterId, out var voted)
                    ? voted
                    : teams.TryGetValue(member.CharacterId, out var stored) ? stored : (short?)null);
            if (member.Placement == TeamPlacement.Waiting)
            {
                // The teams are held until every player has asked for one.
                slots.Add(new LobbyTeamSlot(member.SessionSlot, null));
                continue;
            }

            if (!RoomSideUtils.IsSide(team))
            {
                // A side the match does not have — including the 0xFE the client
                // reports for itself before a lobby puts it on one — and a player
                // the room's rows do not hold at all: the slot is still the
                // player's and the pair marks it taken. The orange side is one of
                // the match's sides and is not this case.
                team = null;
                unknown++;
            }

            slots.Add(new LobbyTeamSlot(member.SessionSlot, team) { IsSpectator = isSpectator });
        }

        slots.AddRange(bots.TeamSlots);

        // The host gives each team's holder the team's unique character first, and
        // Sneaking's check runs after it (P2P_HostPlacePlayer, 0x7A3728): one player
        // is Snake, on raw side 2 with role 0, and at twelve players another is Mk. II
        // with role 1, in every table built from this read (Rules.SneakingRuleService).
        HashSet<byte> playerSlots = [.. players.Select(member => member.SessionSlot)];
        var generation = matchSettings.SettingsGeneration;
        var pair = UniqueCharacterAssignmentUtils.Assign(
            matchSettings.FindPublished()?.Rotation,
            matchSettings.CurrentRotationIndex,
            matchSettings.UniqueCharacters,
            generation,
            matchSettings.UniqueCharacterPicks);
        var rule = roundState.RoundSettings?.Rule ?? matchSettings.CurrentRule;
        // The unique characters go to players of a team, so they are chosen once the teams
        // are out: chosen before, they would go to nobody for the whole round.
        if (!placement.IsHeld)
        {
            slots = uniqueHolders.Apply(
                slots,
                playerSlots,
                pair,
                generation,
                matchSettings.UniqueCharacters && MatchRuleUtils.AllowsUniqueCharacters(rule));
        }
        slots = sneaking.Apply(
            slots,
            rule == MatchRuleUtils.Sneaking,
            placement.IsHeld ? [] : playerSlots,
            roundState.IsOpen ? roundState.RoundNumber : null);

        logger.LogDebug(
            "Match {GameIdentifier}: the lobby-slot arrays name {PlayerCount} player(s) in slot(s) {Slots}; "
            + "{UnknownCount} of them the room's rows put on no side",
            matchIdentifier,
            slots.Count,
            string.Join(", ", slots.Select(slot => slot.Slot)),
            unknown);
        return slots;
    }
}
