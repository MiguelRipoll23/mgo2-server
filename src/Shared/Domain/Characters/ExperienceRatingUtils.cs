namespace Mgo2Server.Shared.Domain.Characters;

/// <summary>One player of a finished round, as the rating pass ranks it.</summary>
/// <param name="Slot">Slot the player holds in the room.</param>
/// <param name="Experience">Experience it ended the round on.</param>
/// <param name="Score">Score it made in the round, the win's points included.</param>
public readonly record struct RatedPlayer(byte Slot, int Experience, int Score);

/// <summary>
/// The experience a round moves, computed as the client's own host does
/// (<c>Rating_HostRoundRatingPass</c>, ELF <c>0x75EE70</c>).
/// </summary>
/// <remarks>
/// Every pair of players with different scores is a duel the higher score wins. The winner's
/// gain falls with the levels it stands above the loser and with its own experience past
/// level 15; the loser is charged by its own level's share of the same stake. Checked against
/// the second round of <c>round-set-when-joined</c>, whose thirteen written changes it
/// reproduces to the point.
/// </remarks>
public static class ExperienceRatingUtils
{
    /// <summary>Points at stake in one duel, before the room's size divides them.</summary>
    private const float Stake = 50f;

    /// <summary>Level above which the odds are steeper and the winner's gain tapers.</summary>
    private const int VeteranLevel = 14;

    /// <summary>
    /// Level a player that has reached it cannot fall below; one that has not loses nothing.
    /// </summary>
    private const int ProtectedLevel = 3;

    /// <summary>
    /// What a player of each level is spared of a defeat, in thousandths: the list the stage
    /// scripts pass to the native <c>0xD2D701</c> (<c>Gcl_Rating_SetDefeatShares</c>).
    /// </summary>
    private static readonly int[] SparedThousandths =
    [
        1000, 1000, 1000, 300, 300, 300, 300, 300, 300, 300, 300, 300,
        250, 200, 150, 100, 50, 0, 0, 0, 0, 0, 0,
    ];

    /// <summary>Computes what the round leaves each player with.</summary>
    /// <param name="players">The round's players.</param>
    /// <returns>Each slot's new experience; empty when nobody had an opponent.</returns>
    public static IReadOnlyDictionary<byte, int> Rate(IReadOnlyList<RatedPlayer> players)
    {
        ArgumentNullException.ThrowIfNull(players);

        var rated = new Dictionary<byte, int>();
        if (players.Count < 2)
        {
            return rated;
        }

        var changes = new float[players.Count];
        for (var winner = 0; winner < players.Count; winner++)
        {
            for (var loser = 0; loser < players.Count; loser++)
            {
                if (players[winner].Score <= players[loser].Score)
                {
                    continue;
                }

                var loserLevel = LevelUtils.CalculateLevel(players[loser].Experience);
                var stake = StakeOf(LevelUtils.CalculateLevel(players[winner].Experience), loserLevel);
                changes[winner] += stake * (1f - TaperOf(players[winner].Experience));
                changes[loser] -= stake * (1f - SparedThousandths[loserLevel] / 1000f);
            }
        }

        for (var index = 0; index < players.Count; index++)
        {
            var change = changes[index] / (players.Count - 1);
            var rounded = (int)(change < 0f ? change - 0.5f : change + 0.5f);
            rated[players[index].Slot] = Apply(players[index].Experience, rounded);
        }

        return rated;
    }

    private static float StakeOf(int winnerLevel, int loserLevel)
    {
        var divisor = 2f;
        var growth = 1.5f;
        if (winnerLevel > VeteranLevel)
        {
            divisor = loserLevel > VeteranLevel ? 3f : 2f;
            growth = 1f / divisor + 1f;
        }

        return Stake / (divisor * MathF.Pow(growth, winnerLevel - loserLevel - 1) + 1f);
    }

    private static float TaperOf(int experience)
    {
        var start = LevelUtils.ExperienceAtLevel(VeteranLevel + 1);
        var end = LevelUtils.ExperienceAtLevel(LevelUtils.MaximumLevel);
        return Math.Clamp((float)(experience - start) / (end - start) * 0.5f, 0f, 0.5f);
    }

    private static int Apply(int experience, int change)
    {
        var moved = Math.Clamp(experience + change, 0, CharacterService.MaximumExperience);
        var floor = LevelUtils.ExperienceAtLevel(ProtectedLevel);
        if (moved >= experience)
        {
            return moved;
        }

        return experience < floor ? experience : Math.Max(moved, floor);
    }
}
