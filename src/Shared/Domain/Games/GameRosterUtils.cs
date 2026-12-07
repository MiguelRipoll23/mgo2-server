namespace Mgo2Server.Shared.Domain.Games;

/// <summary>
/// What a room reports as the players in it, excluding a dedicated host's seat.
/// <para>
/// A dedicated host's roster row is its host seat. It is not a player, so it is left
/// out of the count and an empty dedicated room is listed as "0/16", not "1/16".
/// </para>
/// <para>
/// The rule is about the host, not the room's name: a gameplay server publishes its
/// room under the name it was configured with, so a name is a display name and
/// cannot say whether the host plays. Which hosts play is the dedicated flag the
/// server writes on its host's settings row, and the caller reads it.
/// </para>
/// <para>
/// This is the count only. A room's player-list reply keeps the host's entry
/// whatever the room is, because the joining client reads the host character id
/// out of that list and gates the host's peer-to-peer handshake on it.
/// </para>
/// </summary>
public static class GameRosterUtils
{
    /// <summary>Roster slots a dedicated host's own room leaves to its participants.</summary>
    public const int DedicatedHostRosterSlots = 1;

    /// <summary>
    /// How many players a room reports, without a dedicated host's own seat.
    /// </summary>
    /// <param name="hostIsDedicated">Whether the room's host plays or only hosts.</param>
    /// <param name="rosterCount">Rows in the room's roster.</param>
    /// <returns>The number of players in the room.</returns>
    public static int ReportedParticipants(bool hostIsDedicated, int rosterCount) =>
        hostIsDedicated ? Math.Max(0, rosterCount - DedicatedHostRosterSlots) : rosterCount;
}
