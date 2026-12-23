using Mgo2Server.Shared.Domain.Games;

namespace Mgo2Server.Shared.Domain.Characters;

/// <summary>One detail counter added up over a character's reports of one rule.</summary>
/// <param name="Rule">Rule the rounds were played under.</param>
/// <param name="Index">The counter's place in the report.</param>
/// <param name="Sum">What the reports add up to.</param>
/// <param name="Best">The greatest of them.</param>
/// <param name="Rounds">Reports whose host counted it.</param>
/// <param name="Seconds">Seconds those reports lasted.</param>
/// <param name="SecondsWhenSet">Seconds of the reports where it is not zero.</param>
public sealed record DetailCounterTotal(
    int Rule,
    int Index,
    long Sum,
    long Best,
    int Rounds,
    long Seconds,
    long SecondsWhenSet);

/// <summary>
/// The detail counters of a character's round reports. A rate is taken over the rounds whose
/// host counted the counter, so a round that says nothing about it weighs nothing.
/// </summary>
/// <param name="totals">The totals, one for each rule and counter.</param>
public sealed class CharacterDetailCounters(IReadOnlyCollection<DetailCounterTotal> totals)
{
    /// <summary>A character whose reports carry no detail counters.</summary>
    public static readonly CharacterDetailCounters Empty = new([]);

    private readonly ILookup<int, DetailCounterTotal> byCounter = totals.ToLookup(total => total.Index);

    /// <summary>The counter's figure: the best of a streak, the sum of anything else.</summary>
    /// <param name="counter">Counter to read.</param>
    public long ValueOf(RoundDetailCounter counter) => RoundDetailCounterUtils.IsBest(counter)
        ? byCounter[(int)counter].Select(total => total.Best).DefaultIfEmpty().Max()
        : byCounter[(int)counter].Sum(total => total.Sum);

    /// <summary>Rounds whose host counted a counter.</summary>
    /// <param name="counter">Counter to read.</param>
    /// <param name="rule">Rule to count, or <c>null</c> for every rule.</param>
    public int RoundsOf(RoundDetailCounter counter, int? rule = null) => byCounter[(int)counter]
        .Where(total => rule is null || total.Rule == rule)
        .Sum(total => total.Rounds);

    /// <summary>The counter per round, over the rounds that counted it.</summary>
    /// <param name="counter">Counter to read.</param>
    /// <param name="rule">Rule to read, or <c>null</c> for every rule.</param>
    /// <returns>The rate, zero when no round counted it.</returns>
    public double PerRound(RoundDetailCounter counter, int? rule = null)
    {
        var rounds = RoundsOf(counter, rule);
        return rounds == 0
            ? 0
            : (double)byCounter[(int)counter].Where(total => rule is null || total.Rule == rule).Sum(total => total.Sum)
                / rounds;
    }

    /// <summary>A counter of seconds as a share of the time played.</summary>
    /// <param name="counter">Counter to read.</param>
    /// <returns>The share, zero when no round counted it.</returns>
    public double ShareOfTime(RoundDetailCounter counter)
    {
        var seconds = byCounter[(int)counter].Sum(total => total.Seconds);
        return seconds == 0 ? 0 : (double)ValueOf(counter) / seconds;
    }

    /// <summary>Seconds of the rounds where a counter is not zero.</summary>
    /// <param name="counter">Counter to read.</param>
    public long SecondsWhenSet(RoundDetailCounter counter) =>
        byCounter[(int)counter].Sum(total => total.SecondsWhenSet);
}
