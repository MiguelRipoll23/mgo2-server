using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The side score every result screen states: the rounds each player's team has
/// won in the game now playing.
/// </summary>
/// <remarks>
/// It is split from <c>MatchScoreService.cs</c> for the size rule, and because it
/// counts a side's rounds rather than a player's own actions. Both are the game's:
/// see <c>MatchScoreService.Rounds.cs</c> for what starts them over.
/// </remarks>
public sealed partial class MatchScoreService
{
    /// <summary>
    /// Rounds each slot's side has won in the game now playing. It is apart from
    /// <see cref="rows"/> because it starts over as soon as the game's last round is
    /// awarded, and the score stands until the next game opens.
    /// </summary>
    private readonly Dictionary<byte, int> roundWins = [];

    /// <summary>
    /// Rounds each side has won in the game now playing. It is the side's own count, as
    /// the client's host keeps it, so it stands when the players who won them leave.
    /// </summary>
    private readonly Dictionary<short, int> teamRoundWins = [];

    /// <summary>The rounds each side has won in the game now playing, by raw team.</summary>
    public IReadOnlyDictionary<short, int> TeamRoundWins => teamRoundWins;

    /// <summary>
    /// Awards the round to the players of the side that won it, and queues the
    /// scoreboard change.
    /// </summary>
    /// <remarks>
    /// <b>The counter is the game's, and it steps a whole side at once.</b> It is
    /// the scoreboard's <see cref="MatchScoreboardFramesUtils.RoundsWonBit"/>, which
    /// the replay console names "rounds won (whole team at once, +5)" and the corpus
    /// reads against <c>state[2]</c> over 28 round ends in 16 replays: the code for a
    /// side stepped exactly that side's players 14 of 14 and 10 of 10, and nobody
    /// stepped on the two draws and the two no-result rounds
    /// (<c>.gametools/replay-console/app.js</c>). It is the number the result screens
    /// put at the top — a side's <c>02</c> against the other's <c>00</c> — so a
    /// round that names no side credits nobody.
    /// </remarks>
    /// <param name="team">Raw team that won the round.</param>
    /// <param name="slots">Slots of the players on the winning side.</param>
    /// <returns>How many players were credited.</returns>
    public int NoteRoundWin(short team, IReadOnlyCollection<byte> slots)
    {
        ArgumentNullException.ThrowIfNull(slots);

        teamRoundWins[team] = teamRoundWins.GetValueOrDefault(team) + 1;

        foreach (var slot in slots)
        {
            var wins = roundWins.TryGetValue(slot, out var stored) ? stored + 1 : 1;
            roundWins[slot] = wins;
            Queue(slot, MatchScoreboardFramesUtils.RoundsWonBit, wins);

            // Column 5 of the rule's row: a round win pays its 5 at the
            // moment the round is awarded, which is the score change the
            // captured card shows on the result beat (match 72518).
            var row = RowOf(slot);
            row.TeamWins++;
            QueueScore(slot, row);
            logger.LogDebug(
                "Player in slot {Slot} has now won {Wins} round(s) of the game",
                slot,
                wins);
        }

        return slots.Count;
    }

    /// <summary>
    /// Starts the rounds-won counters over, which is what a decided game does: the
    /// score its result screen states is that game's and not the process's.
    /// </summary>
    /// <remarks>
    /// It is called once the game's last round has been awarded and published, so
    /// the final number reaches the screen before the next game starts from zero.
    /// A room that empties clears it too — the match no player is left in is over.
    /// </remarks>
    public void ResetRoundWins()
    {
        if (teamRoundWins.Count == 0)
        {
            return;
        }

        logger.LogInformation(
            "The game is over; the rounds-won counters of {PlayerCount} player(s) start over",
            roundWins.Count);
        ClearRoundWins();
    }

    private void ClearRoundWins()
    {
        roundWins.Clear();
        teamRoundWins.Clear();
    }
}
