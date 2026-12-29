using Mgo2Server.GameplayServer.MatchRecords;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>How far the host has got with putting a player on a team.</summary>
public enum TeamPlacement
{
    /// <summary>
    /// The player is still loading and has not asked to be placed. Its seat is written as
    /// vacant, which is the row that reads <c>WAIT &gt;&gt;</c> on the briefing screen.
    /// </summary>
    Loading = 0,

    /// <summary>The player asked to be placed while the teams are held: it is on no side yet.</summary>
    Waiting = 1,

    /// <summary>The player is on its team.</summary>
    Placed = 2,
}

/// <summary>
/// Holds the teams of a briefing until every player in the room has asked to be placed.
/// </summary>
/// <remarks>
/// <para>
/// This is a wait for the players and not a fixed delay. The client's own host does it in
/// <c>Match_HostTickBriefing</c> (<c>0x782518</c>): it holds the teams as the briefing starts,
/// waits until every player's placement request (<c>83</c>) has been handled or 80 seconds
/// have gone, and then balances the players on no side. The unique characters are given out
/// after the teams, and the briefing's count does not move before that.
/// </para>
/// <para>
/// The recorded dedicated hosts show the same: <c>bomb-rule</c> writes the joiner's seat as
/// vacant for 4.8 seconds, until its <c>83</c>, and only then with a side. A player who joins
/// once the teams are out is placed by its own request, and a player already on a team keeps
/// it through the next briefing.
/// </para>
/// </remarks>
/// <param name="roster">The room's players.</param>
/// <param name="lateJoiners">The players who wait for the next round.</param>
/// <param name="ticks">The room's clock.</param>
/// <param name="logger">Logger the release is reported to.</param>
public sealed class TeamPlacementService(
    RoomRosterService roster,
    LateJoinerService lateJoiners,
    GameTickService ticks,
    ILogger<TeamPlacementService> logger)
{
    /// <summary>
    /// Longest the teams are held once a player is in the room (<c>0x782518</c>, 240 000 ticks).
    /// </summary>
    public const int LongestHoldMilliseconds = 80_000;

    private double? heldSince;

    /// <summary>Whether the teams are being held.</summary>
    public bool IsHeld { get; private set; }

    /// <summary>Whether a player in the room is on a team already.</summary>
    public bool HasPlacedPlayers =>
        roster.Snapshot().Any(member => !member.IsBot && member.Placement == TeamPlacement.Placed);

    /// <summary>Counts the holds, so a watcher can tell its own from a later one.</summary>
    public int HoldNumber { get; private set; }

    /// <summary>Holds the teams, because a briefing begins.</summary>
    public void Hold()
    {
        IsHeld = true;
        heldSince = null;
        HoldNumber++;
        TryRelease();
    }

    /// <summary>Takes a player's request to be placed.</summary>
    /// <param name="member">The player.</param>
    /// <returns><c>true</c> when this is the player's first request.</returns>
    public bool NoteRequest(RosterMember member)
    {
        ArgumentNullException.ThrowIfNull(member);
        if (member.Placement != TeamPlacement.Loading)
        {
            return false;
        }

        member.Placement = IsHeld ? TeamPlacement.Waiting : TeamPlacement.Placed;
        return true;
    }

    /// <summary>
    /// Gives the teams out if every player has asked to be placed or the hold has lasted its
    /// longest. An empty room keeps them held for its first player.
    /// </summary>
    /// <param name="isRoundOpening">Whether a round opens now, which no team can wait behind.</param>
    /// <returns><c>true</c> when this call gave them out.</returns>
    public bool TryRelease(bool isRoundOpening = false)
    {
        if (!IsHeld)
        {
            return false;
        }

        var players = roster.Snapshot().Where(member => !member.IsBot && !lateJoiners.IsWaiting(member)).ToList();
        if (players.Count == 0 && !isRoundOpening)
        {
            heldSince = null;
            return false;
        }

        heldSince ??= ticks.ElapsedMilliseconds;
        var loading = players.Count(member => member.Placement == TeamPlacement.Loading);
        var held = ticks.ElapsedMilliseconds - heldSince.Value;
        if (!isRoundOpening && loading > 0 && held < LongestHoldMilliseconds)
        {
            return false;
        }

        IsHeld = false;
        foreach (var member in players.Where(member => member.Placement == TeamPlacement.Waiting))
        {
            member.Placement = TeamPlacement.Placed;
        }

        logger.LogInformation(
            "The teams of {PlayerCount} player(s) are given out after {Held:F0} ms; {Loading} player(s) are still loading",
            players.Count,
            held,
            loading);
        return true;
    }
}
