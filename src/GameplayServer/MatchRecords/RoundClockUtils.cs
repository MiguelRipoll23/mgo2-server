using Mgo2Server.GameplayServer.Match;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The round's clock: how long the round's own setting says it runs, and how much
/// of it is left.
/// </summary>
/// <remarks>
/// <para>
/// The unit and the arithmetic live here rather than in the round's state, because
/// two writers need the same numbers: the opener writes the whole clock into the
/// round's opening run and waits the same length out, and the beat writes what is
/// left of it on every frame. A second reading of
/// <see cref="MatchRecordBodiesUtils.ClockUnitMilliseconds"/> in the beat is how a
/// clock comes to be written in units the round was not opened in.
/// </para>
/// <para>
/// Nothing here is a countdown the caller moves: the remaining time is computed
/// from when the round opened, so a reader that reads twice sees the difference
/// and a writer that misses a frame does not lose ticks.
/// </para>
/// </remarks>
public static class RoundClockUtils
{
    /// <summary>Wait between Liquid Ocelot's scene starting and the clock filling again.</summary>
    public const int RefillDelayMilliseconds = 13_833;

    /// <summary>How long the clock takes to fill.</summary>
    public const int RefillMilliseconds = 2_000;

    private const int RefilledUnits = 60_000 / MatchRecordBodiesUtils.ClockUnitMilliseconds;

    /// <summary>
    /// What is left of a clock that was filled again after it ran out
    /// (<see cref="MatchRoundStateService.RefillClock"/>).
    /// </summary>
    /// <param name="refillsAtMilliseconds">When it starts to fill, in Unix milliseconds.</param>
    /// <param name="nowMilliseconds">The moment to read it at, in Unix milliseconds.</param>
    /// <returns>Units of the round clock still to run.</returns>
    public static int RefilledRemainingUnits(long refillsAtMilliseconds, long nowMilliseconds)
    {
        var filling = nowMilliseconds - refillsAtMilliseconds;
        if (filling < RefillMilliseconds)
        {
            return (int)(Math.Max(0, filling) * RefilledUnits / RefillMilliseconds);
        }

        var spent = (filling - RefillMilliseconds) / MatchRecordBodiesUtils.ClockUnitMilliseconds;
        return (int)Math.Max(0, RefilledUnits - spent);
    }

    /// <summary>
    /// How long a round runs, in milliseconds, from the time its rule states.
    /// </summary>
    /// <param name="round">The round the room's rotation names.</param>
    /// <returns>The round's length in milliseconds.</returns>
    public static int TimeLimitMilliseconds(MatchRotationEntry round)
    {
        ArgumentNullException.ThrowIfNull(round);
        return round.TimeLimitUnits * MatchRecordBodiesUtils.ClockUnitMilliseconds;
    }

    /// <summary>
    /// How much of a round's clock is left at a moment, in the stream's own
    /// 125 ms units, never below zero.
    /// </summary>
    /// <param name="round">The round the room's rotation names.</param>
    /// <param name="clockStartsAtMilliseconds">
    /// When the round's clock started counting, in Unix milliseconds. At a round
    /// opened after its briefing this is the moment it opened; at one a report
    /// opened inside a briefing it is that briefing's own end
    /// (<see cref="MatchRoundStateService.RemainingUnits"/>).
    /// </param>
    /// <param name="nowMilliseconds">The moment to read it at, in Unix milliseconds.</param>
    /// <returns>Units of the round clock still to run.</returns>
    public static int RemainingUnits(
        MatchRotationEntry round,
        long clockStartsAtMilliseconds,
        long nowMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(round);

        var spent = (int)((nowMilliseconds - clockStartsAtMilliseconds)
            / MatchRecordBodiesUtils.ClockUnitMilliseconds);

        // A round's end is the opener's to write and not the clock's: a value that
        // ran below zero would be a round this room left some time ago.
        return Math.Max(round.TimeLimitUnits - spent, 0);
    }
}
