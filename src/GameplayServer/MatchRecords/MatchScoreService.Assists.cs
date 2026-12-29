using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.Rooms;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The counters that need more than one blow: assists, team mates woken, and what a player has to show for a
/// round it saw the end of.
/// </summary>
public sealed partial class MatchScoreService
{
    /// <summary>Counts an assist (<c>Supervisor_CreditKillAssists</c>, ELF <c>0x75D6A0</c>).</summary>
    /// <param name="slot">Slot of the player who helped.</param>
    public void NoteAssist(byte slot)
    {
        if (slot == 0 || IsPractice)
        {
            return;
        }

        var row = RowOf(slot);
        row.Assists++;
        Queue(slot, MatchScoreboardFramesUtils.AssistsBit, row.Assists);
        QueueScore(slot, row);
    }

    /// <summary>
    /// Counts a team mate woken after an enemy's knock-out (<c>Supervisor_HostScoreWake</c>,
    /// ELF <c>0x74B670</c>).
    /// </summary>
    /// <param name="slot">Slot of the player who woke it.</param>
    /// <returns><c>true</c> when it was counted.</returns>
    public bool NoteWake(byte slot)
    {
        if (slot == 0 || IsPractice)
        {
            return false;
        }

        var row = RowOf(slot);
        row.Wakes++;
        Queue(slot, MatchScoreboardFramesUtils.WakesBit, row.Wakes);
        QueueScore(slot, row);
        return true;
    }

    /// <summary>
    /// Counts a round for everyone who played it to its end, and a flawless one for those who
    /// did not die in it (<c>Match_HostCommitRoundResult</c>, ELF <c>0x7A8248</c>).
    /// </summary>
    /// <remarks>
    /// <b>The losing side's survivors count too.</b> In <c>spawnpoints-maps</c> the first round's
    /// end steps bits <c>19</c> and <c>55</c> for players who get no bit <c>20</c>.
    /// </remarks>
    /// <param name="slots">The room's players.</param>
    public void NoteRoundPlayed(IReadOnlyList<LobbyTeamSlot> slots)
    {
        ArgumentNullException.ThrowIfNull(slots);
        if (PlayedRule is not { } rule || MatchRuleUtils.IsPractice(rule))
        {
            return;
        }

        foreach (var slot in slots
            .Where(player => player.Slot > 0 && (player.Team is not null || MatchRuleUtils.IsFreeForAll(rule)))
            .Select(player => player.Slot))
        {
            var row = RowOf(slot);
            row.RoundsPlayed++;
            Queue(slot, MatchScoreboardFramesUtils.RoundsPlayedBit, row.RoundsPlayed);

            var flawless = RoundCounts(slot, row).Deaths == 0;
            row.Survivals = flawless && rule == MatchRuleUtils.TeamDeathmatch ? row.Survivals + 1 : 0;
            if (flawless)
            {
                row.FlawlessRounds++;
                Queue(slot, MatchScoreboardFramesUtils.FlawlessRoundsBit, row.FlawlessRounds);
            }

            if (row.Survivals > row.BestSurvivals)
            {
                row.BestSurvivals = row.Survivals;
                Queue(slot, MatchScoreboardFramesUtils.SurvivalsBit, row.BestSurvivals);
            }
        }
    }
}
