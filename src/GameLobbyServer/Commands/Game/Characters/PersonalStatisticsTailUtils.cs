using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Domain.Games;

namespace Mgo2Server.GameLobbyServer.Commands.Game.Characters;

/// <summary>Which statistic each slot of the personal-stats tail (0x4107) carries.</summary>
/// <remarks>
/// The 1.36 parser (<c>0xF0A5B4</c>) files slots 1 to 63 in order, 64 and 65 at words 74 and
/// 75, 66 to 76 at 63 to 73, and 77 to 82 at 76 to 81. The round report keeps its counters at
/// the same words, which is what pairs a slot with a counter.
/// </remarks>
public static class PersonalStatisticsTailUtils
{
    /// <summary>Slots 1 to 35 carry the report's first counters, in its order.</summary>
    private const int LastOrderedSlot = 35;

    /// <summary>Slots 49 to 63 carry the counters from the team mates woken on, in order.</summary>
    private const int FirstSneakingSlot = 49;

    private const int LastSneakingSlot = 63;

    /// <summary>From the weapon tallies. Slot 65 after it has no reader and stays zero.</summary>
    private const int KnifeKillsSlot = 64;

    /// <summary>Slots 66 to 78 carry the counters from the Sneaking hold-ups on, in order.</summary>
    private const int FirstExpansionSlot = 66;

    private const int LastExpansionSlot = 78;

    /// <summary>The screen's label is the time as Snake, where the report counts the rounds.</summary>
    private const int SecondsAsSnakeSlot = 72;

    private const int WithdrawalsSlot = 79;

    /// <summary>The figure of a slot.</summary>
    /// <param name="statistics">Statistics of the record's period, when there are any.</param>
    /// <param name="slot">One-based slot.</param>
    /// <returns>The figure, zero for a slot no statistic feeds.</returns>
    public static long ValueOf(CharacterStatistics? statistics, int slot)
    {
        if (statistics is null)
        {
            return 0;
        }

        return slot switch
        {
            >= 1 and <= LastOrderedSlot => Counter(slot - 1),
            >= FirstSneakingSlot and <= LastSneakingSlot =>
                Counter((int)RoundDetailCounter.TeamMatesWoken + slot - FirstSneakingSlot),
            KnifeKillsSlot => statistics.KnifeKills,
            SecondsAsSnakeSlot => statistics.Details.SecondsWhenSet(RoundDetailCounter.RoundsAsSnake),
            >= FirstExpansionSlot and <= LastExpansionSlot =>
                Counter((int)RoundDetailCounter.SneakingHoldUps + slot - FirstExpansionSlot),
            WithdrawalsSlot => statistics.Withdrawals,
            _ => 0,
        };

        long Counter(int index) => statistics.Details.ValueOf((RoundDetailCounter)index);
    }
}
