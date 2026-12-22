namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The ground a bot can stand on, as a grid of columns with one or more floor
/// levels in each, and the links between neighbouring levels a body can step
/// across.
/// </summary>
/// <remarks>
/// <para>
/// <b>It is extracted from the stage's own movement collision.</b>
/// <c>tools/stage-navigation</c> rasterises the triangles the GEOM flags as
/// colliding with players (<c>0x10</c>) into columns of <see cref="CellSize"/>;
/// a floor level is a surface facing up with room above it for a standing body,
/// and a link joins two levels of neighbouring columns a body can step between.
/// Only that summary is shipped — no triangle of the stage is.
/// </para>
/// <para>
/// <b>The arrays are dense by column and packed by node.</b> Column <c>c</c>
/// holds nodes <c>ColumnStart[c]</c> to <c>ColumnStart[c + 1] - 1</c>; a
/// node's link word holds, per direction, the neighbour column's local node
/// index in four bits, with <see cref="NoLink"/> for none.
/// </para>
/// </remarks>
public sealed class BotWalkGrid
{
    /// <summary>The four-bit link value that names no neighbour.</summary>
    public const int NoLink = 0xF;

    /// <summary>Most floor levels one column can hold, so a local index fits four bits.</summary>
    public const int MaximumLevels = 15;

    /// <summary>Node flag: a level at the edge of the walkable ground, next to a wall or a drop.</summary>
    public const byte EdgeFlag = 0x01;

    /// <summary>
    /// Node flag: a level inside a door or a crate the stage places, which a body passes
    /// when the door opens or the rule leaves the crate out.
    /// </summary>
    public const byte PlacedFlag = 0x02;

    /// <summary>Node flag: a level a hop leaves (<see cref="Hops"/>).</summary>
    public const byte HopFlag = 0x04;

    /// <summary>Column offsets of the eight link directions, counter-clockwise from +X.</summary>
    public static readonly (int X, int Z)[] Directions =
    [
        (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1),
    ];

    /// <summary>Creates a grid from its arrays.</summary>
    /// <param name="cellSize">Width of a column, in stage units.</param>
    /// <param name="originX">Stage <c>x</c> of the grid's first column edge.</param>
    /// <param name="originZ">Stage <c>z</c> of the grid's first column edge.</param>
    /// <param name="width">Columns along <c>x</c>.</param>
    /// <param name="depth">Columns along <c>z</c>.</param>
    /// <param name="columnStart">First node of each column, plus the end.</param>
    /// <param name="heights">Floor height of each node, in stage units.</param>
    /// <param name="links">Link word of each node.</param>
    /// <param name="flags">Flags of each node.</param>
    /// <param name="hops">The ways between levels no step joins.</param>
    public BotWalkGrid(
        float cellSize,
        float originX,
        float originZ,
        int width,
        int depth,
        int[] columnStart,
        float[] heights,
        uint[] links,
        byte[] flags,
        IEnumerable<BotWalkHop>? hops = null)
    {
        if (columnStart.Length != (width * depth) + 1
            || heights.Length != columnStart[^1]
            || links.Length != heights.Length
            || flags.Length != heights.Length)
        {
            throw new InvalidDataException("A walk grid's arrays do not agree on its size.");
        }

        CellSize = cellSize;
        OriginX = originX;
        OriginZ = originZ;
        Width = width;
        Depth = depth;
        ColumnStart = columnStart;
        Heights = heights;
        Links = links;
        Flags = flags;
        this.hops = [.. (hops ?? []).OrderBy(hop => hop.From)];
        foreach (var hop in this.hops)
        {
            if (hop.From < 0 || hop.To < 0 || hop.From >= heights.Length || hop.To >= heights.Length)
            {
                throw new InvalidDataException("A hop of a walk grid leaves or lands on no level of it.");
            }

            flags[hop.From] |= HopFlag;
        }

        nodeColumns = new int[heights.Length];
        for (var column = 0; column < width * depth; column++)
        {
            for (var node = columnStart[column]; node < columnStart[column + 1]; node++)
            {
                nodeColumns[node] = column;
            }
        }
    }

    private readonly int[] nodeColumns;

    private BotGroundReach? ground;

    /// <summary>Which of the grid's levels a body can reach from which.</summary>
    public BotGroundReach Ground => ground ??= new BotGroundReach(this);

    /// <summary>The ways between levels no step joins, in the order of the level they leave.</summary>
    public IReadOnlyList<BotWalkHop> Hops => hops;

    private readonly BotWalkHop[] hops;

    /// <summary>
    /// Where a node's hops start in <see cref="Hops"/>, or the end of the list when it has none.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns>The index of its first hop; the rest follow it.</returns>
    public int FirstHop(int node)
    {
        if ((Flags[node] & HopFlag) == 0)
        {
            return hops.Length;
        }

        var low = 0;
        var high = hops.Length;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (hops[middle].From < node)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    /// <summary>Width of a column, in stage units.</summary>
    public float CellSize { get; }

    /// <summary>Stage <c>x</c> of the first column's edge.</summary>
    public float OriginX { get; }

    /// <summary>Stage <c>z</c> of the first column's edge.</summary>
    public float OriginZ { get; }

    /// <summary>Columns along <c>x</c>.</summary>
    public int Width { get; }

    /// <summary>Columns along <c>z</c>.</summary>
    public int Depth { get; }

    /// <summary>First node of each column, plus the end.</summary>
    public int[] ColumnStart { get; }

    /// <summary>Floor height of each node, in stage units.</summary>
    public float[] Heights { get; }

    /// <summary>Link word of each node.</summary>
    public uint[] Links { get; }

    /// <summary>Flags of each node.</summary>
    public byte[] Flags { get; }

    /// <summary>How many floor levels the grid holds.</summary>
    public int NodeCount => Heights.Length;

    /// <summary>The column a node belongs to.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The column index.</returns>
    public int ColumnOf(int node) => nodeColumns[node];

    /// <summary>The column a stage point falls in, or -1 when it is off the grid.</summary>
    /// <param name="x">Stage <c>x</c>.</param>
    /// <param name="z">Stage <c>z</c>.</param>
    /// <returns>The column index.</returns>
    public int ColumnAt(float x, float z)
    {
        var column = (int)MathF.Floor((x - OriginX) / CellSize);
        var row = (int)MathF.Floor((z - OriginZ) / CellSize);
        return column < 0 || row < 0 || column >= Width || row >= Depth ? -1 : (row * Width) + column;
    }

    /// <summary>The stage point at the centre of a node's column, on its floor.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The point.</returns>
    public BotPosition PositionOf(int node)
    {
        var column = ColumnOf(node);
        return new BotPosition(
            OriginX + (((column % Width) + 0.5f) * CellSize),
            Heights[node],
            OriginZ + (((column / Width) + 0.5f) * CellSize));
    }

    /// <summary>The node a link leads to, or -1 when the direction has none.</summary>
    /// <param name="node">The node the link leaves.</param>
    /// <param name="column">The node's column.</param>
    /// <param name="direction">Index into <see cref="Directions"/>.</param>
    /// <returns>The neighbour node.</returns>
    public int Neighbour(int node, int column, int direction)
    {
        var local = (int)((Links[node] >> (direction * 4)) & 0xF);
        if (local == NoLink)
        {
            return -1;
        }

        var (offsetX, offsetZ) = Directions[direction];
        var target = column + offsetX + (offsetZ * Width);
        return ColumnStart[target] + local;
    }

    /// <summary>
    /// The floor level in a column nearest a height, or -1 when the column holds none.
    /// </summary>
    /// <param name="column">The column.</param>
    /// <param name="floorHeight">The floor height wanted.</param>
    /// <returns>The node.</returns>
    public int LevelNear(int column, float floorHeight)
    {
        if (column < 0)
        {
            return -1;
        }

        var best = -1;
        var bestDistance = float.MaxValue;
        for (var node = ColumnStart[column]; node < ColumnStart[column + 1]; node++)
        {
            var distance = MathF.Abs(Heights[node] - floorHeight);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = node;
            }
        }

        return best;
    }
}

/// <summary>
/// What stops a bullet, as solid vertical spans per column, so a bot can tell
/// whether it sees an actor before it fires at it.
/// </summary>
/// <remarks>
/// <b>It is extracted from the stage's bullet collision</b> (<c>0x40</c>): each
/// triangle is clipped to the columns it crosses and the height it covers there is
/// merged into that column's spans. A line of sight is clear when no column it
/// crosses has a span over the heights the line passes at.
/// </remarks>
/// <param name="CellSize">Width of a column, in stage units.</param>
/// <param name="OriginX">Stage <c>x</c> of the first column's edge.</param>
/// <param name="OriginZ">Stage <c>z</c> of the first column's edge.</param>
/// <param name="Width">Columns along <c>x</c>.</param>
/// <param name="Depth">Columns along <c>z</c>.</param>
/// <param name="ColumnStart">First span of each column, plus the end.</param>
/// <param name="Bottoms">Lowest height of each span.</param>
/// <param name="Tops">Highest height of each span.</param>
public sealed record BotSightGrid(
    float CellSize,
    float OriginX,
    float OriginZ,
    int Width,
    int Depth,
    int[] ColumnStart,
    float[] Bottoms,
    float[] Tops);

/// <summary>
/// One stage's bot navigation data: its box, its placements, the ground a bot can
/// walk and what stops a bullet.
/// </summary>
/// <param name="Stage">Stage name, such as <c>n007a</c>.</param>
/// <param name="Bounds">The box the stage states for itself.</param>
/// <param name="Spawns">The stage's placements by mode family.</param>
/// <param name="Walk">The walkable ground.</param>
/// <param name="Sight">The bullet-stopping geometry.</param>
public sealed record BotNavigationMap(
    string Stage,
    StageBounds Bounds,
    IReadOnlyList<StageSpawnSet> Spawns,
    BotWalkGrid Walk,
    BotSightGrid Sight)
{
    /// <summary>The placements of one family, or none.</summary>
    /// <param name="family">The family.</param>
    /// <returns>Its placements.</returns>
    public IReadOnlyList<BotPosition> Placements(StageSpawnFamily family) =>
        Spawns.FirstOrDefault(set => set.Family == family)?.Placements ?? [];
}
