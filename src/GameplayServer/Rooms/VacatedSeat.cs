namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// The seat a bot gave up while the room's clients were still holding it.
/// </summary>
/// <param name="SessionSlot">The key the bot held in the room's player table.</param>
/// <param name="SpawnIndex">
/// The index the bot's spawn entry holds in the round's run: its place among the
/// room's members when the round's entries were written.
/// </param>
/// <param name="IsMarkTwo">Whether the spawn entry is Metal Gear Mk. II's, which has a record kind of its own.</param>
public sealed record VacatedSeat(byte SessionSlot, byte SpawnIndex, bool IsMarkTwo = false);
