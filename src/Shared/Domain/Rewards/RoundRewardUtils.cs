namespace Mgo2Server.Shared.Domain.Rewards;

/// <summary>What a finished round pays, in reward points.</summary>
/// <remarks>
/// The formula is fitted to the three payments the captures of the working server hold, not
/// read from it: a defeat with a score of 0 paid 15, a victory with 5 paid 39 and a victory
/// with 60 paid 105 (<c>round-set-when-joined</c>, <c>race-grabbing-items-and-objetives</c>).
/// What a defeat with a score above zero pays is therefore an assumption.
/// </remarks>
public static class RoundRewardUtils
{
    /// <summary>Paid to everyone who saw the round end.</summary>
    private const int ParticipationReward = 15;

    /// <summary>Added to the score of the winning side before its bonus.</summary>
    private const int VictoryReward = 15;

    /// <summary>The winning side's bonus is a fifth of what the round is worth.</summary>
    private const int VictoryBonusDivisor = 5;

    /// <summary>Reward points a player earns for a finished round.</summary>
    /// <param name="score">Score the player made in the round; a negative one counts as zero.</param>
    /// <param name="won">Whether the player's side won the round.</param>
    public static int Calculate(int score, bool won)
    {
        var earned = Math.Clamp(score, 0, short.MaxValue);
        if (!won)
        {
            return ParticipationReward + earned;
        }

        earned += VictoryReward;
        return ParticipationReward + earned + earned / VictoryBonusDivisor;
    }
}
