using Mgo2Server.GameplayServer.Rooms;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The room's sides, as the round's scoreboard and its ticket limit need them:
/// one total per side over the players the room itself places on it.
/// </summary>
/// <remarks>
/// It is split from <c>MatchScoreService.cs</c> for the size rule, and because the
/// two answer different questions: the main file is each player's own numbers and
/// the deltas they queue, and this is what those numbers add up to across a side —
/// which is what a clock-ended round and a side's ticket count are read from
/// (<see cref="TeamLimits"/>, <see cref="TeamScores"/>).
/// </remarks>
public sealed partial class MatchScoreService
{
    /// <summary>
    /// The round's two team totals, from the slots the room itself assigns to
    /// each side: what each player has counted since the round opened.
    /// </summary>
    /// <remarks>
    /// A player the room's rows put on no side counts for neither team, which is
    /// the same reading the lobby-slot pair writes: it marks the slot taken and
    /// names no side, so a score summed over a team the player is not on would
    /// put its numbers on a side the client does not show it as being on. A player
    /// who has left still counts for the side it played on: a side's tickets do not
    /// come back when the player who spent them goes (<see cref="SeatPlayer"/>).
    /// </remarks>
    /// <param name="slots">The room's players, by slot and side.</param>
    /// <returns>One entry per side the room holds players on.</returns>
    public IReadOnlyList<TeamScore> TeamScores(IReadOnlyList<LobbyTeamSlot> slots)
    {
        ArgumentNullException.ThrowIfNull(slots);

        var totals = new Dictionary<short, (int Kills, int Deaths, bool KillsKnown)>();
        foreach (var slot in slots.Where(slot => slot.Team is 0 or 1))
        {
            var team = slot.Team!.Value;
            totals.TryAdd(team, departedCounts.GetValueOrDefault(team));
            if (rows.TryGetValue(slot.Slot, out var row))
            {
                Add(team, slot.Slot, row);
            }
        }

        // A seat nobody has taken yet keeps its row, under the side it was played on.
        foreach (var (slot, row) in rows.Where(entry => slots.All(held => held.Slot != entry.Key)))
        {
            if (row.Side is { } side && totals.ContainsKey(side))
            {
                Add(side, slot, row);
            }
        }

        return
        [
            .. totals.OrderBy(entry => entry.Key)
                .Select(entry => new TeamScore(
                    entry.Key,
                    entry.Value.Kills,
                    entry.Value.Deaths,
                    entry.Value.KillsKnown)),
        ];

        void Add(short team, byte slot, Row row)
        {
            var (kills, deaths, known) = totals[team];
            var round = RoundCounts(slot, row);
            totals[team] = (kills + round.Kills, deaths + round.Deaths, known || row.KillsKnown);
        }
    }

    /// <summary>
    /// The game's score as it stands: each side's total, and the side of the player
    /// with the highest score of all.
    /// </summary>
    /// <remarks>
    /// These are the numbers the client's host breaks a level game on
    /// (<c>Match_HostTickDecideMatchResult</c>, <c>0x783400</c>). Players level at the
    /// top are read in slot order and the first keeps the place, as in
    /// <c>Match_FindTopScoringSlot</c> (<c>0x7484B0</c>). A room where nobody has scored
    /// has no top player: slot 0 is this host's own seat, which would hold the place
    /// there and plays on neither side.
    /// </remarks>
    /// <param name="slots">The room's players, by slot and side.</param>
    /// <returns>Both sides' totals and the top player.</returns>
    public GameStanding Standing(IReadOnlyList<LobbyTeamSlot> slots)
    {
        ArgumentNullException.ThrowIfNull(slots);

        var players = slots
            .Select(slot => (slot.Slot, slot.Team, Score: rows.GetValueOrDefault(slot.Slot)?.Score ?? 0))
            .ToList();
        var top = players
            .Where(player => player.Score > 0)
            .OrderByDescending(player => player.Score)
            .ThenBy(player => player.Slot)
            .FirstOrDefault();
        return new GameStanding(
            players.Where(player => player.Team == 0).Sum(player => player.Score),
            players.Where(player => player.Team == 1).Sum(player => player.Score),
            top.Team,
            (byte)top.Slot);
    }

    /// <summary>The game's score, as a game level on rounds is decided on it.</summary>
    /// <param name="FirstTeam">Total score of team 0's players.</param>
    /// <param name="SecondTeam">Total score of team 1's players.</param>
    /// <param name="TopPlayerTeam">Side of the highest-scoring player, or <c>null</c> for none.</param>
    /// <param name="TopPlayerSlot">Slot of that player.</param>
    public sealed record GameStanding(int FirstTeam, int SecondTeam, short? TopPlayerTeam, byte TopPlayerSlot);

    /// <summary>The rule of the round playing, or of the last one played.</summary>
    public int? PlayedRule => roundState.RoundSettings?.Rule ?? lastRule;
}
