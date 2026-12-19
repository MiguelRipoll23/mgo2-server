using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>The run's stage records and the counter values the run takes for them.</summary>
public static partial class MatchStartRunFramesUtils
{
    /// <summary>
    /// Values the run's own <c>0x1001</c>-family records take from the roster
    /// exchange's counter, in send order: the two lobby-slot arrays, the round's
    /// areas and objective points behind them, the
    /// roster close that ends the tail and the pair the run writes again behind its
    /// payload.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The values are consecutive because one counter hands them out:
    /// `briefing-then-solo-game`'s round numbers its family <c>19</c>…<c>21</c>.
    /// </para>
    /// <para>
    /// <b>The values are not fixed, because the stage's records are not.</b> The run
    /// carries every area the round's rule raises (<see cref="Match.StageAreaUtils"/>)
    /// and every objective point it places, and its roster close sits behind them:
    /// Capture's two team areas and two points put it where the capture does, Base's
    /// two home areas and three bases, with no point, one further on. The count is
    /// therefore the two arrays, the stage's records, and the three behind them
    /// (<see cref="StageRecordOrdinalOffset"/>).
    /// </para>
    /// </remarks>
    /// <param name="stageRecordCount">Areas and objective points the round's rule raises.</param>
    /// <returns>Values the run takes from the roster exchange's counter.</returns>
    public static int RosterOrdinalCount(int stageRecordCount) =>
        StageRecordOrdinalOffset + stageRecordCount + 3;

    /// <summary>
    /// Ordinal the run's first stage record takes: the two lobby-slot arrays come
    /// before it.
    /// </summary>
    public const int StageRecordOrdinalOffset = 2;

    /// <summary>
    /// Values a fresh room's briefing run takes from the roster exchange's counter:
    /// the two arrays, the round's areas and objective points and the roster
    /// close. It is two fewer than <see cref="RosterOrdinalCount"/> because the run
    /// carries no payload and so no second array pair, which is what puts the
    /// reference's roster close on <c>0d</c> (`briefing-then-solo-game` t+9.780,
    /// whose two points are Blood Bath's Capture pair).
    /// </summary>
    /// <param name="stageRecordCount">Areas and objective points the round's rule raises.</param>
    /// <returns>Values the briefing's run takes from the roster exchange's counter.</returns>
    public static int BriefingRosterOrdinalCount(int stageRecordCount) =>
        StageRecordOrdinalOffset + stageRecordCount + 1;

    /// <summary>
    /// The run's stage records in send order: the areas raised ahead of the points,
    /// the points, and the areas raised behind them.
    /// </summary>
    private static List<MatchRecordFramesUtils.RecordMessage> StageRecords(
        Match.CustomPointSet customPoints,
        Match.StageAreaSet areas,
        IReadOnlyList<byte> runOrdinals)
    {
        var kindCounts = new Dictionary<RoomRecordKind, int>();
        var pointsOrdinal = StageRecordOrdinalOffset + areas.BeforePoints.Count;
        return
        [
            .. StageAreaRecordBodiesUtils.Build(areas.BeforePoints, runOrdinals, StageRecordOrdinalOffset, kindCounts),
            .. CustomPointRunRecordsUtils.Build(customPoints, runOrdinals, pointsOrdinal),
            .. StageAreaRecordBodiesUtils.Build(
                areas.AfterPoints,
                runOrdinals,
                pointsOrdinal + customPoints.Count,
                kindCounts),
        ];
    }
}
