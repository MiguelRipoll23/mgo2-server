namespace Mgo2Server.Shared.Domain.Games;

/// <summary>
/// How a dedicated host's own seat counts in a room's size and population.
/// </summary>
/// <remarks>
/// <para>
/// <b>Both numbers count the host.</b> A dedicated host's seat is in the room's stored
/// size, in the room list and in the room details, so a room for sixteen players is
/// stated as seventeen. The client takes the seat off again: the room list does it for
/// both numbers when the entry's dedicated bit is set, and the Game Settings screen
/// does it for the maximum when the details' dedicated byte is set (<c>0x9B75C4</c>).
/// The recorded dedicated rooms state 17 with the bit set and count their host.
/// Stating sixteen is what made the Game Settings screen show fifteen.
/// </para>
/// <para>
/// The rule is about the host, not the room's name: a name is a display name and
/// cannot say whether the host plays. Which hosts play is the dedicated flag the
/// server writes on its host's settings row, and the caller reads it.
/// </para>
/// </remarks>
public static class GameRosterUtils
{
    /// <summary>Most players a room seats, a dedicated host's own seat not among them.</summary>
    public const int MaximumPlayers = 16;

    /// <summary>Seats a dedicated host takes in its own room.</summary>
    public const int DedicatedHostSeats = 1;

    /// <summary>Most seats a room states: every player and a dedicated host.</summary>
    public const int MaximumSeats = MaximumPlayers + DedicatedHostSeats;

    /// <summary>The seats a dedicated host's room states for a number of players.</summary>
    /// <param name="players">Players the room is configured for.</param>
    public static int SeatsOfDedicatedRoom(int players) =>
        Math.Clamp(players, 1, MaximumPlayers) + DedicatedHostSeats;

    /// <summary>A stored room size held to what the room list and details state.</summary>
    /// <param name="seats">Seats the room's row states.</param>
    public static int StatedSeats(int seats) => Math.Clamp(seats, 0, MaximumSeats);

    /// <summary>
    /// How many occupants a room states. A dedicated host is always one of them, so
    /// the client never takes a seat off an empty room.
    /// </summary>
    /// <param name="hostIsDedicated">Whether the room's host plays or only hosts.</param>
    /// <param name="rosterCount">Rows in the room's roster.</param>
    public static int StatedOccupants(bool hostIsDedicated, int rosterCount) =>
        hostIsDedicated ? Math.Max(DedicatedHostSeats, rosterCount) : rosterCount;
}
