using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Match;

/// <summary>A position in a stage's own world units, truncated toward zero.</summary>
/// <param name="X">East–west.</param>
/// <param name="Y">Height.</param>
/// <param name="Z">North–south.</param>
public readonly record struct StagePosition(int X, int Y, int Z);

/// <summary>
/// One area a round's rule raises on its stage: a team area (kind <c>0x02</c>) or a
/// Base/Bomb area (kind <c>0x01</c>), as the host's run writes it.
/// </summary>
/// <param name="Kind">The record kind: <see cref="RoomRecordKind.TeamArea"/> or <see cref="RoomRecordKind.BaseArea"/>.</param>
/// <param name="Index">
/// The payload's own index: a team area's side, or a base's number from nought.
/// </param>
/// <param name="Outline">
/// The outline byte: <c>2</c> a team area that is a centre alone, <c>3</c> a four-point
/// outline, and <c>1</c> a Bomb area whose four points the client does not draw.
/// </param>
/// <param name="Centre">The area's prop, as the client packs it (tens, toward zero).</param>
/// <param name="Points">The outline's points; empty for a centre alone.</param>
public sealed record StageArea(
    RoomRecordKind Kind,
    byte Index,
    byte Outline,
    StagePosition Centre,
    IReadOnlyList<StagePosition> Points);

/// <summary>
/// A round's areas, split around its objective points the way the stage's script
/// raises them: Bomb places its bomb first and its areas after, every other rule
/// raises its areas first.
/// </summary>
/// <param name="BeforePoints">Areas written ahead of the round's objective points.</param>
/// <param name="AfterPoints">Areas written behind them.</param>
public sealed record StageAreaSet(IReadOnlyList<StageArea> BeforePoints, IReadOnlyList<StageArea> AfterPoints)
{
    /// <summary>A round that raises no area.</summary>
    public static StageAreaSet None { get; } = new([], []);

    /// <summary>Every area of the set.</summary>
    public int Count => BeforePoints.Count + AfterPoints.Count;
}

/// <summary>
/// One stage's area props, flattened to x, y, z triples, as
/// <see cref="StageAreaTableUtils"/> holds them.
/// </summary>
/// <param name="TeamPoints">
/// Ten props, in order: <c>PRP_TDM_SUPBASE_A/B</c>, <c>PRP_CAP_SUPBASE_A/B</c>,
/// <c>PRP_BOMB_SUPBASE_A/B</c>, <c>PRP_CT_SUPBASE_A/B</c>, <c>PRP_DM_SUPBASE</c> and
/// <c>PRP_SCAP_SUPBASE</c>.
/// </param>
/// <param name="HomeAreas">
/// Base's two home areas: <c>PRP_HOMEBASE_A</c> and its four
/// <c>PRP_RES_HOMEBASE_A01</c>…<c>04</c>, then the same for B.
/// </param>
/// <param name="Bases">
/// Base's five bases: <c>PRP_BASE0N</c> and its four <c>PRP_RES_BASE0N_01</c>…<c>04</c>.
/// </param>
/// <param name="BombAreas">Bomb's <c>PRP_BOMB_AREA01</c> and <c>02</c>.</param>
public sealed record StageAreaPlacements(int[] TeamPoints, int[] HomeAreas, int[] Bases, int[] BombAreas)
{
    /// <summary>Props of one area: its centre and its four outline points.</summary>
    private const int AreaProps = 5;

    /// <summary>The <paramref name="index"/>th prop of a flattened list, or none when the stage lacks it.</summary>
    /// <param name="values">The flattened triples.</param>
    /// <param name="index">The prop's position in the list.</param>
    /// <returns>The prop's position.</returns>
    public static StagePosition? At(int[] values, int index)
    {
        var x = values[index * 3];
        return x == StageAreaTableUtils.Missing
            ? null
            : new StagePosition(x, values[(index * 3) + 1], values[(index * 3) + 2]);
    }

    /// <summary>The centre and outline of the <paramref name="area"/>th area of a flattened list.</summary>
    /// <param name="values">The flattened areas, five props each.</param>
    /// <param name="area">The area's position in the list.</param>
    /// <returns>The centre and its four points, or none when the stage lacks the centre.</returns>
    public static (StagePosition Centre, StagePosition[] Points)? AreaAt(int[] values, int area)
    {
        if (At(values, area * AreaProps) is not { } centre)
        {
            return null;
        }

        var points = Enumerable.Range(1, AreaProps - 1)
            .Select(point => At(values, (area * AreaProps) + point) ?? centre)
            .ToArray();
        return (centre, points);
    }
}
