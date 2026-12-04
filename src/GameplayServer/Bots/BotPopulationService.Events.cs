using Mgo2Server.GameplayServer.Rooms;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>The sides of a room hosting an event match.</summary>
public sealed partial class BotPopulationService
{
    /// <summary>The side a bot holds, given the event match the room hosts.</summary>
    /// <remarks>
    /// <para>
    /// <b>An event room fills its whole table, as a Free Battle room does.</b> The
    /// client's only limit on a room is the cap the settings record states
    /// (<c>P2P_EnforceRoomMaxPlayers</c>, <c>0x271ef0</c>, reads it from field
    /// <c>0x45</c> of operation-state block 0 and refuses an entry once the room's
    /// count reaches it); nothing there narrows an event room. So the population is
    /// the room's capacity less its players, and the human team is filled with bots
    /// as well as the opposing one.
    /// </para>
    /// <para>
    /// <b>The bot team's own members keep their team's side.</b> They are the
    /// characters <c>0x43F0</c> names on the opposing roster, so seating one of them
    /// beside the players would put a name the pairing lists against them on their
    /// side. Every other bot is balanced the Free Battle way, by the bots each side
    /// already holds, which with one player on side 1 seats eight bots on side 0 and
    /// seven beside the player.
    /// </para>
    /// </remarks>
    /// <param name="lineup">The event match the room hosts, if any.</param>
    /// <param name="characterIdentifier">The bot's character.</param>
    /// <param name="balanced">The side the Free Battle balance chose for it.</param>
    /// <returns>The side the bot holds.</returns>
    private static short? EventSideFor(EventRoomLineup? lineup, int characterIdentifier, short? balanced) =>
        lineup?.SideOf(characterIdentifier) ?? balanced;

    /// <summary>The character each bot plays as, by roster key.</summary>
    /// <returns>Each bot's character, keyed by the roster key it is filed under.</returns>
    private Dictionary<string, int> BotCharacters() =>
        roster.Snapshot()
            .Where(member => member.IsBot)
            .GroupBy(member => member.RemoteAddress)
            .ToDictionary(group => group.Key, group => group.First().CharacterId);
}
