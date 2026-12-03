using Mgo2Server.GameplayServer.Rooms;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>The population of a room hosting an event match.</summary>
public sealed partial class BotPopulationService
{
    /// <summary>The bots a room hosting an event match holds.</summary>
    /// <remarks>
    /// <b>An event room's bots are its bot team and nobody else.</b> The event host
    /// seats only the two teams <c>0x43F0</c> names, and anybody outside them keeps
    /// the no-team byte (<see cref="EventRoomService"/>), so a room that filled its
    /// table the Free Battle way put fifteen players into a Survival briefing whose
    /// pairing names seven, on sides the pairing does not hold (live Survival join,
    /// 2026-12-03 22:34:47). The bot team is <c>BOT-01</c> onwards, and the
    /// population hands names out from the lowest free number, so seating its size
    /// seats its members. A pairing of two human teams holds no bots at all.
    /// </remarks>
    /// <param name="lineup">The event match the room hosts.</param>
    /// <param name="humans">Players in the room, and those on their way in.</param>
    /// <returns>The bots the room may hold.</returns>
    private int EventTargetFor(EventRoomLineup lineup, int humans)
    {
        if (lineup.BotSide is null || humans == 0)
        {
            return 0;
        }

        return Math.Max(0, Math.Min(lineup.BotCount, Capacity - humans));
    }
}
