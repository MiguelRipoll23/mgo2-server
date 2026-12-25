using Mgo2Server.Shared.Domain.Events;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// The sides an event match's two teams hold in this host's room, when the room is
/// hosting one.
/// </summary>
/// <param name="MatchIdentifier">The event match the room is hosting.</param>
/// <param name="Sides">Every member of either team, by character, with its side.</param>
/// <param name="BotSide">The side of the team the matchmaker formed of bots, if any.</param>
/// <param name="BotCount">The members of that team; the room fills the rest of its table with bots of its own.</param>
/// <param name="HasOnlyHumanLeaders">Whether both teams are led by a player, which leaves the room without bots.</param>
public sealed record EventRoomLineup(
    int MatchIdentifier,
    IReadOnlyDictionary<int, short> Sides,
    short? BotSide,
    int BotCount,
    bool HasOnlyHumanLeaders)
{
    /// <summary>The side a character's event team holds, or null for a character of neither team.</summary>
    /// <param name="characterIdentifier">Character to look up.</param>
    /// <returns>The side, or null.</returns>
    public short? SideOf(int characterIdentifier) =>
        Sides.TryGetValue(characterIdentifier, out var side) ? side : null;
}

/// <summary>
/// Reads the event match a room is hosting and the sides its teams hold.
/// </summary>
/// <remarks>
/// <para>
/// <b>An event room's sides are the pairing's, not the room's.</b> The host of a
/// Survival or Tournament room seats every player by the two eight-entry rosters of
/// <c>0x43F0</c>: in the 1.36 client, <c>P2P_AddChannelEntry</c> (<c>0x26F290</c>)
/// reads them only when the session's kind word at <c>+0xBCC</c> carries both bit
/// 0 (this client is the host) and bit 9 (an event lobby, subtypes 3 to 6), and sets
/// the entry's team byte through <c>PlayerEntry_SetTeamByte</c> (<c>0x275050</c>):
/// a member of the first roster is side 0, of the second side 1, and anybody else
/// keeps <c>0xFF</c>. This host is that host, so it places each team on a side of
/// its own and seats nobody the pairing did not name.
/// </para>
/// <para>
/// A team the matchmaker formed of bots (<see cref="EventBotTeamService"/>) is
/// <c>BOT-01</c> onwards, the same characters this host's population seats, so
/// those bots hold that team's side; the bots that fill the rest of the room are
/// balanced across both sides. A bot team is the only team a bot leads, so a match
/// with none is one between two players' teams and its room seats no bot at all.
/// </para>
/// <para>
/// A found lineup is cached for a few seconds: the population pass and every
/// lobby-slot publication ask, and a match's teams do not change while it is
/// assigned.
/// </para>
/// </remarks>
/// <param name="matches">The events domain's matches.</param>
/// <param name="teams">The events domain's teams and their rosters.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class EventRoomService(
    EventMatchService matches,
    EventTeamService teams,
    ILogger<EventRoomService> logger)
{
    private const long CacheMilliseconds = 3_000;

    private int cachedGameIdentifier;
    private EventRoomLineup? cachedLineup;
    private long cachedAt = long.MinValue;
    private int hostedMatchIdentifier;

    /// <summary>The event match the room has hosted since it was last emptied, or zero.</summary>
    public int HostedMatchIdentifier => hostedMatchIdentifier;

    /// <summary>
    /// Takes the event match the room has hosted since it was last emptied, and forgets
    /// it: zero when the room hosted none.
    /// </summary>
    /// <remarks>
    /// It is what tells an emptied room that it was emptied by a match ending rather
    /// than by a lone visitor leaving, and it outlives the match's own row: a match
    /// decided from this host's result gives the room back before the
    /// last of them has left (<see cref="EventRoomReleaseService"/>).
    /// </remarks>
    /// <returns>The match, or zero.</returns>
    public int TakeHostedMatch()
    {
        var match = hostedMatchIdentifier;
        hostedMatchIdentifier = 0;
        return match;
    }

    /// <summary>The lineup of the event match a room is hosting, or null for a room hosting none.</summary>
    /// <param name="gameIdentifier">The room.</param>
    /// <param name="cancellationToken">Token that cancels the reads.</param>
    /// <returns>The lineup, or null.</returns>
    public async Task<EventRoomLineup?> FindAsync(int gameIdentifier, CancellationToken cancellationToken)
    {
        if (gameIdentifier == 0)
        {
            return null;
        }

        var now = GameClockUtils.NowMilliseconds;
        // Only a found match is kept: a room is assigned its match seconds before
        // the first player arrives, and a cached miss would fill it the Free
        // Battle way for that player.
        if (cachedLineup is not null
            && cachedGameIdentifier == gameIdentifier
            && now - cachedAt < CacheMilliseconds)
        {
            return cachedLineup;
        }

        var lineup = await ReadAsync(gameIdentifier, cancellationToken);
        if (lineup is not null)
        {
            hostedMatchIdentifier = lineup.MatchIdentifier;
        }

        var changed = cachedLineup?.MatchIdentifier != lineup?.MatchIdentifier
            || cachedGameIdentifier != gameIdentifier;
        cachedGameIdentifier = gameIdentifier;
        cachedLineup = lineup;
        cachedAt = now;
        if (changed && lineup is not null)
        {
            logger.LogInformation(
                "Room {GameIdentifier} hosts event match {MatchIdentifier}: {MemberCount} member(s) "
                + "seated by team, {BotCount} of them the bot team's on side {BotSide}",
                gameIdentifier,
                lineup.MatchIdentifier,
                lineup.Sides.Count,
                lineup.BotCount,
                lineup.BotSide?.ToString() ?? "none");
        }

        return lineup;
    }

    private async Task<EventRoomLineup?> ReadAsync(int gameIdentifier, CancellationToken cancellationToken)
    {
        var match = await matches.FindActiveByGameAsync(gameIdentifier, cancellationToken);
        if (match is null)
        {
            return null;
        }

        var first = await teams.FindAsync(match.FirstTeamIdentifier, cancellationToken);
        var second = await teams.FindAsync(match.SecondTeamIdentifier, cancellationToken);
        var sides = new Dictionary<int, short>();
        short? botSide = null;
        var botCount = 0;

        // The client host seats a member of the first roster on side 0 and of the
        // second on side 1, whichever of them is the bot team (P2P_AddChannelEntry,
        // 0x26F290: +0x2C..+0x48 give 0, +0x64..+0x80 give 1).
        foreach (var (team, side) in new[] { (first, (short)0), (second, (short)1) })
        {
            if (team is null)
            {
                continue;
            }

            var members = team.Members
                .Where(member => member.CharacterIdentifier > 0)
                .Select(member => member.CharacterIdentifier)
                .ToList();
            foreach (var characterIdentifier in members)
            {
                sides.TryAdd(characterIdentifier, side);
            }

            if (IsBotTeam(team))
            {
                botSide = side;
                botCount = members.Count;
            }
        }

        var hasOnlyHumanLeaders = first is not null && second is not null && botSide is null;
        return new EventRoomLineup(match.Identifier, sides, botSide, botCount, hasOnlyHumanLeaders);
    }

    private static bool IsBotTeam(Shared.Persistence.Entities.EventTeam? team) =>
        team is not null
        && team.Name.StartsWith(EventBotTeamService.TeamNamePrefix, StringComparison.OrdinalIgnoreCase);
}
