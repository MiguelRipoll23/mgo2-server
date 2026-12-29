using Mgo2Server.GameplayServer.Match;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// When a playing round is "set": from then on a player who joins waits for the next round.
/// </summary>
/// <remarks>
/// The client's host moves the room from <see cref="Rooms.RoomState.RoundStart"/> to
/// <see cref="Rooms.RoomState.RoundSet"/> once the seconds left are at most the round's limit
/// less the rule object's <c>+8</c> (<c>Match_HostTickDecideMatchResult</c>, <c>0x783400</c>).
/// The rule base leaves 60 there (<c>Rule_ConstructBase</c>, <c>0x773EE8</c>) and each rule's
/// clock start may replace it: <c>limit - 90</c>, <c>0</c>, or a value no limit reaches.
/// The captures agree: 210 s into a 300 s Team Deathmatch or Base round, 60 s into a 240 s
/// Team Sneaking round, and never in Race.
/// </remarks>
public static class RoundSetUtils
{
    /// <summary>
    /// How long a round plays before it can be set: the host waits this long in front of
    /// <see cref="Rooms.RoomState.RoundStart"/> (rule <c>+4</c>, 24 000 ticks), and only a
    /// room in that state can be set.
    /// </summary>
    public const int StartWaitMilliseconds = 8_000;

    /// <summary>
    /// How long a room of one player waits before it states
    /// <see cref="Rooms.RoomState.RoundStartSolo"/>. The recorded solo rooms take 15.0 s
    /// (<c>briefing-then-solo-game</c>, t+146.0 to t+161.0) where every other takes 8.0 s.
    /// </summary>
    public const int SoloStartWaitMilliseconds = 15_000;

    private const int SecondsLeftWhenSet = 90;

    private const int SecondsPlayedWhenSet = 60;

    private const int UnitsPerSecond = 1_000 / MatchRecordBodiesUtils.ClockUnitMilliseconds;

    /// <summary>
    /// How long after a round opens it starts: the opening transfers, then the start wait,
    /// which counts from the <see cref="Rooms.RoomState.Transition"/> written behind them.
    /// </summary>
    /// <param name="solo">Whether the room holds one player and no bots.</param>
    public static int StartDelayMilliseconds(bool solo) =>
        MatchScreenTimingsUtils.RoundOpenTransfersGapMilliseconds
        + MatchScreenTimingsUtils.RoundOpenReleaseGapMilliseconds
        + (solo ? SoloStartWaitMilliseconds : StartWaitMilliseconds);

    /// <summary>Whether the round is set with this much of its time left.</summary>
    /// <param name="round">The round being played.</param>
    /// <param name="remainingUnits">Clock units it has left.</param>
    /// <returns><c>true</c> when a player who joins now must wait for the next round.</returns>
    public static bool IsSet(MatchRotationEntry round, int remainingUnits)
    {
        ArgumentNullException.ThrowIfNull(round);
        var limit = round.TimeLimitUnits / UnitsPerSecond;
        int? threshold = round.Rule switch
        {
            MatchRuleUtils.Deathmatch
                or MatchRuleUtils.TeamDeathmatch
                or MatchRuleUtils.Base
                or MatchRuleUtils.Sneaking => SecondsLeftWhenSet,
            MatchRuleUtils.StealthDeathmatch => limit,
            MatchRuleUtils.Bomb
                or MatchRuleUtils.Capture
                or MatchRuleUtils.SneakingCapture
                or MatchRuleUtils.Race
                or MatchRuleUtils.Interval => null,
            _ => limit - SecondsPlayedWhenSet,
        };
        return threshold is { } seconds
            && (remainingUnits + UnitsPerSecond - 1) / UnitsPerSecond <= seconds;
    }
}
