using Mgo2Server.GameplayServer.Rooms;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// What a slot changing hands does to the score: whoever takes it starts from nothing.
/// </summary>
/// <remarks>
/// <para>
/// <b>The counters belong to the player and not to the slot.</b> The client's host
/// keeps the hash of the name each slot was last held under
/// (<c>Supervisor_TickPlayerSlots</c>, <c>0x776A00</c>), forgets it when the player
/// leaves, and clears the slot's counters when a player takes it under another
/// (<c>Player_ResetSlotCounters</c>, <c>0x27C648</c>): kills, deaths, score, rounds won
/// and the baseline its round report is counted from. A player who leaves and comes
/// back finds the hash forgotten, so it starts from nothing too.
/// </para>
/// <para>
/// <b>What the side has lost and won stays.</b> That host counts a side's tickets and
/// its rounds won in the room's own block (<c>+0x5A</c>…<c>+0x60</c>) and not in the
/// players', so neither moves when a player leaves (<see cref="departedCounts"/>,
/// <see cref="TeamRoundWins"/>).
/// </para>
/// </remarks>
public sealed partial class MatchScoreService
{
    /// <summary>The member each slot's counters belong to.</summary>
    private readonly Dictionary<byte, RosterMember> occupants = [];

    /// <summary>
    /// Kills and deaths each side counted this round through players whose slot
    /// somebody else has taken since.
    /// </summary>
    private readonly Dictionary<short, (int Kills, int Deaths, bool KillsKnown)> departedCounts = [];

    /// <summary>Whether a slot changed hands and the room has not been told its zeros.</summary>
    public bool SeatResetPending { get; private set; }

    /// <summary>
    /// Notes who holds a slot, and starts its counters over when that is somebody new.
    /// </summary>
    /// <remarks>
    /// A member registered again under the entry it already holds is the same player,
    /// so its counters stand.
    /// </remarks>
    /// <param name="member">The member the roster has just filed.</param>
    public void SeatPlayer(RosterMember member)
    {
        ArgumentNullException.ThrowIfNull(member);

        var slot = member.SessionSlot;
        if (occupants.TryGetValue(slot, out var holder) && ReferenceEquals(holder, member))
        {
            return;
        }

        occupants[slot] = member;
        pending.Remove(slot);
        var hadRounds = roundWins.Remove(slot);
        if (!rows.TryGetValue(slot, out var left))
        {
            return;
        }

        if (left.Side is { } side)
        {
            var (kills, deaths, known) = departedCounts.GetValueOrDefault(side);
            var round = RoundCounts(slot, left);
            departedCounts[side] = (kills + round.Kills, deaths + round.Deaths, known || left.KillsKnown);
        }

        rows.Remove(slot);
        roundStarts.Remove(slot);
        reportedBaselines.Remove(slot);

        // The streak's zeros ride with the counters', which is what marks a record of
        // zeros as a reset (MatchScoreboardFramesUtils.IsRoundReset).
        QueueRestored(slot, left, new Row());
        if (hadRounds)
        {
            Queue(slot, MatchScoreboardFramesUtils.RoundsWonBit, 0);
        }

        Queue(slot, MatchScoreboardFramesUtils.LastResultBit, 0);
        Queue(slot, MatchScoreboardFramesUtils.StreakBit, 0);
        SeatResetPending = true;
        logger.LogInformation(
            "Slot {Slot} is held by another player, so its {Kills} kill(s), {Deaths} death(s) and score "
            + "{Score} start over",
            slot,
            left.Kills,
            left.Deaths,
            left.Score);
    }

    /// <summary>What a slot's player has counted since the round opened.</summary>
    private (int Kills, int Deaths) RoundCounts(byte slot, Row row)
    {
        var start = roundStarts.GetValueOrDefault(slot);
        return (
            Math.Max(0, row.Kills - (start?.Kills ?? 0)),
            Math.Max(0, row.Deaths - (start?.Deaths ?? 0)));
    }
}
