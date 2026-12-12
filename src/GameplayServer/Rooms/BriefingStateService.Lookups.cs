using Mgo2Server.GameplayServer.MatchRecords;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// The briefing's per-player lookups: who has reported, and what.
/// </summary>
public sealed partial class BriefingStateService
{
    /// <summary>Whether a player has reported the map it loaded.</summary>
    /// <param name="characterId">Character of the player.</param>
    /// <returns><c>true</c> when the player has a report recorded.</returns>
    public bool HasJoined(int characterId)
    {
        lock (gate)
        {
            return syncedTableRequests.ContainsKey(characterId);
        }
    }

    /// <summary>
    /// The byte a player reported, which is the byte the round's payload record
    /// echoes back to it.
    /// </summary>
    /// <param name="characterId">Character of the player.</param>
    /// <param name="value">The byte the player reported.</param>
    /// <returns><c>true</c> when the player has a state recorded.</returns>
    public bool TryGetReported(int characterId, out byte value)
    {
        lock (gate)
        {
            if (syncedTableRequests.TryGetValue(characterId, out var state))
            {
                value = state.Value;
                return true;
            }
        }

        value = MatchStartBodiesUtils.DefaultSyncedTableRequestValue;
        return false;
    }

    /// <summary>
    /// Whether a player's ready record says it is ready.
    /// </summary>
    /// <remarks>
    /// <b>A state this server has not measured is not a ready, and the player it
    /// belongs to is not counted as one.</b> The captures hold one state and one
    /// transition — the ready — so the gate reading any other value as a ready
    /// would open a round on a byte nothing measured, and reading it as a wait is
    /// the safe end of that: the room's briefing still ends on its own deadline
    /// (<see cref="MatchRecords.MatchStartRunService"/>).
    /// </remarks>
    /// <param name="ready">The player's ready record.</param>
    /// <returns><c>true</c> when the record reports the ready state.</returns>
    private static bool IsReady(BriefingReady ready) =>
        ready.State == MatchRecords.BriefingReadyBodiesUtils.ReadyState;

    /// <summary>
    /// Whether an endpoint has readied: a ready record filed under it whose state
    /// is the ready.
    /// </summary>
    /// <param name="characterId">Character of the player.</param>
    /// <returns><c>true</c> when the player has readied.</returns>
    private bool HasReadied(int characterId) =>
        readies.TryGetValue(characterId, out var ready) && IsReady(ready);

    /// <summary>
    /// The roster slot a report's endpoint fills, or <c>null</c> when the roster
    /// has no entry for it.
    /// </summary>
    /// <param name="characterId">Character of the player that reported.</param>
    /// <returns>The slot, or <c>null</c>.</returns>
    private sbyte? FindRosterIndex(int characterId)
    {
        var member = roster.Snapshot().FirstOrDefault(member => !member.IsBot && member.CharacterId == characterId);
        if (member is not null)
        {
            return member.RosterIndex;
        }

        // A report from an endpoint the roster never registered is still
        // counted: the client is in the room's channel, and dropping its state
        // would leave the room waiting on a player that has already answered.
        logger.LogWarning(
            "Map-loaded state from character {CharacterId} has no roster entry; it is counted but its slot is "
            + "unknown",
            characterId);
        return null;
    }
}
