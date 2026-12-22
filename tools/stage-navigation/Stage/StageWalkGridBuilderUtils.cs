namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Builds a stage's walk grid and sight grid from its collision triangles.
/// </summary>
/// <remarks>
/// <para>
/// <b>Which triangles mean what is the GEOM's own attribute word.</b> The stage
/// carries two meshes: the one bodies collide with, flagged <c>Player</c>
/// (<c>0x10</c>, as in <c>0x20A000834</c>), and a finer one bullets collide
/// with, flagged <c>Bullet</c> (<c>0x40</c>, as in <c>0x100840DC2</c>). Haven
/// names the bits in <c>GeoCollisionAttributes.cs</c>. The walk grid is cut from
/// the first and the sight grid from the second; a triangle that lets bullets
/// through (<c>TypeThrough</c>, <c>0x8000</c>) is not sight-blocking.
/// </para>
/// <para>
/// <b>A floor level is a surface facing up with a standing body's room above
/// it.</b> Every upward surface at a column's centre is a candidate; it is kept
/// when the body mesh has nothing between a step above it and a standing body's
/// height. Two levels of neighbouring columns are linked when a body can step
/// between them, and a diagonal only when both columns beside it are open, so a
/// route never cuts a corner through a wall.
/// </para>
/// <para>
/// <b>A placed object marks the ground and does not close it.</b> The doors and crates of
/// a stage are references of their own, apart from its walls. Players of 29 recorded
/// matches walk through them (1 020 times on Tomb of Tubes, whose doors otherwise cut it
/// into sixteen pieces) and through a wall next to never, because a door opens and a crate
/// is set out for some rules only. A level inside one carries
/// <see cref="BotWalkGrid.PlacedFlag"/>, which a route goes round where it can.
/// </para>
/// <para>
/// <b>Only ground a spawn can reach is kept.</b> Roofs, the stage's outer
/// shell and sealed rooms are islands no placement stands in, and dropping them
/// keeps a bot from being routed to ground it could never walk to.
/// </para>
/// </remarks>
public static class StageWalkGridBuilderUtils
{
    /// <summary>Width of a walk column, in stage units.</summary>
    public const float WalkCellSize = 250f;

    /// <summary>Width of a sight column, in stage units.</summary>
    public const float SightCellSize = 200f;

    /// <summary>Highest rise a body steps up between neighbouring columns.</summary>
    public const float StepHeight = 300f;

    /// <summary>Room a standing body needs above its floor.</summary>
    public const float Clearance = 1600f;

    /// <summary>Lowest upward share of a surface's normal that counts as floor: about 50 degrees of slope.</summary>
    public const float FloorUpness = 0.64f;

    /// <summary>Collision bit of geometry bodies stop against.</summary>
    public const ulong PlayerBit = 0x10;

    /// <summary>Collision bit of the walls that keep a body from walking off a ledge.</summary>
    public const ulong DontFallBit = 0x20000;

    /// <summary>Collision bit of geometry bullets stop against.</summary>
    public const ulong BulletBit = 0x40;

    /// <summary>Collision bit of geometry bullets pass through.</summary>
    public const ulong ThroughBit = 0x8000;

    /// <summary>Builds the walk grid.</summary>
    /// <param name="bounds">The box to cover.</param>
    /// <param name="triangles">Every collision triangle of the stage.</param>
    /// <param name="anchors">Points on the floor a body is known to stand on.</param>
    /// <returns>The grid.</returns>
    public static BotWalkGrid BuildWalk(StageBounds bounds, IReadOnlyList<StageTriangle> triangles, IReadOnlyList<BotPosition> anchors)
    {
        var layout = StageColumnLayout.Over(bounds, WalkCellSize);
        var body = triangles.Where(triangle => (triangle.Attribute & PlayerBit) != 0 && !triangle.IsPlaced).ToList();
        var solids = StageRasterUtils.Spans(layout, body);
        var placed = StageRasterUtils.Spans(
            layout,
            triangles.Where(triangle => (triangle.Attribute & PlayerBit) != 0 && triangle.IsPlaced));
        var candidates = StageRasterUtils.Floors(
            layout,
            body.Where(triangle => StageRasterUtils.Upness(triangle) >= FloorUpness));

        // Levels per column: candidates merged within a step, kept where a body fits.
        var levels = new List<float>[layout.Count];
        for (var column = 0; column < layout.Count; column++)
        {
            levels[column] = [];
            if (candidates[column] is not { } floors)
            {
                continue;
            }

            floors.Sort();
            var merged = new List<float>();
            foreach (var floor in floors)
            {
                // A platform within a step of the floor under it leaves no room between
                // them: the body stands on the platform, and a level kept below it is a
                // way under it that no body has.
                if (merged.Count > 0 && floor - merged[^1] <= StepHeight)
                {
                    merged[^1] = floor;
                }
                else
                {
                    merged.Add(floor);
                }
            }

            foreach (var floor in merged)
            {
                if (Fits(solids[column], floor) && levels[column].Count < BotWalkGrid.MaximumLevels)
                {
                    levels[column].Add(floor);
                }
            }
        }

        var keep = Reachable(layout, levels, anchors);
        var grid = Pack(layout, levels, keep, placed);

        // A ledge's own invisible wall stops a walk and not a climb or a jump over it.
        var hops = StageHopBuilderUtils.Build(
            grid,
            StageRasterUtils.Spans(
                layout,
                triangles.Where(triangle => (triangle.Attribute & (PlayerBit | DontFallBit)) == PlayerBit)));
        return new BotWalkGrid(
            grid.CellSize,
            grid.OriginX,
            grid.OriginZ,
            grid.Width,
            grid.Depth,
            grid.ColumnStart,
            grid.Heights,
            grid.Links,
            grid.Flags,
            hops);
    }

    /// <summary>Builds the sight grid.</summary>
    /// <param name="bounds">The box to cover.</param>
    /// <param name="triangles">Every collision triangle of the stage.</param>
    /// <returns>The grid.</returns>
    public static BotSightGrid BuildSight(StageBounds bounds, IReadOnlyList<StageTriangle> triangles)
    {
        var layout = StageColumnLayout.Over(bounds, SightCellSize);
        var spans = StageRasterUtils.Spans(
            layout,
            triangles.Where(triangle => (triangle.Attribute & BulletBit) != 0 && (triangle.Attribute & ThroughBit) == 0));

        var start = new int[layout.Count + 1];
        var bottoms = new List<float>();
        var tops = new List<float>();
        for (var column = 0; column < layout.Count; column++)
        {
            // A column's spans are merged once more at a coarser gap so a column
            // fits the format's byte count; a gap of a hand's width is no window.
            var list = spans[column] is { } found ? StageRasterUtils.Merge(found, 60f) : [];
            while (list.Count > byte.MaxValue)
            {
                list = StageRasterUtils.Merge(list, 240f);
            }

            foreach (var (bottom, top) in list)
            {
                bottoms.Add(bottom);
                tops.Add(top);
            }

            start[column + 1] = bottoms.Count;
        }

        return new BotSightGrid(
            layout.CellSize, layout.OriginX, layout.OriginZ, layout.Width, layout.Depth, start, [.. bottoms], [.. tops]);
    }

    /// <summary>Whether a standing body fits above a floor in a column.</summary>
    private static bool Fits(List<(float Bottom, float Top)>? solids, float floor)
    {
        if (solids is null)
        {
            return true;
        }

        var low = floor + StepHeight;
        var high = floor + Clearance;
        foreach (var (bottom, top) in solids)
        {
            if (top > low && bottom < high)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The level of a neighbouring column a body can step to, or -1.</summary>
    private static int StepTo(List<float> levels, float from)
    {
        var best = -1;
        var bestRise = float.MaxValue;
        for (var index = 0; index < levels.Count; index++)
        {
            var rise = MathF.Abs(levels[index] - from);
            if (rise <= StepHeight && rise < bestRise)
            {
                bestRise = rise;
                best = index;
            }
        }

        return best;
    }

    /// <summary>The level a body takes in each direction, -1 where there is none.</summary>
    private static int[] LinksOf(StageColumnLayout layout, List<float>[] levels, int column, float height)
    {
        var x = column % layout.Width;
        var z = column / layout.Width;
        var links = new int[8];
        for (var direction = 0; direction < 8; direction++)
        {
            links[direction] = -1;
            var (offsetX, offsetZ) = BotWalkGrid.Directions[direction];
            if (x + offsetX < 0 || z + offsetZ < 0 || x + offsetX >= layout.Width || z + offsetZ >= layout.Depth)
            {
                continue;
            }

            var target = column + offsetX + (offsetZ * layout.Width);
            var level = StepTo(levels[target], height);
            if (level < 0)
            {
                continue;
            }

            if (offsetX != 0 && offsetZ != 0)
            {
                var landing = levels[target][level];
                var alongX = levels[column + offsetX];
                var alongZ = levels[column + (offsetZ * layout.Width)];
                if (StepTo(alongX, height) < 0 || StepTo(alongX, landing) < 0
                    || StepTo(alongZ, height) < 0 || StepTo(alongZ, landing) < 0)
                {
                    continue;
                }
            }

            links[direction] = level;
        }

        return links;
    }

    /// <summary>Marks every level joined to a level an anchor stands on.</summary>
    private static HashSet<(int Column, int Level)> Reachable(
        StageColumnLayout layout,
        List<float>[] levels,
        IReadOnlyList<BotPosition> anchors)
    {
        var seen = new HashSet<(int Column, int Level)>();
        var pending = new Queue<(int Column, int Level)>();
        foreach (var anchor in anchors)
        {
            if (Seed(layout, levels, anchor) is { } seed && seen.Add(seed))
            {
                pending.Enqueue(seed);
            }
        }

        while (pending.TryDequeue(out var current))
        {
            var links = LinksOf(layout, levels, current.Column, levels[current.Column][current.Level]);
            for (var direction = 0; direction < 8; direction++)
            {
                if (links[direction] < 0)
                {
                    continue;
                }

                var (offsetX, offsetZ) = BotWalkGrid.Directions[direction];
                var next = (current.Column + offsetX + (offsetZ * layout.Width), links[direction]);
                if (seen.Add(next))
                {
                    pending.Enqueue(next);
                }
            }
        }

        return seen;
    }

    /// <summary>The level nearest an anchor, searching a few columns around it.</summary>
    private static (int Column, int Level)? Seed(StageColumnLayout layout, List<float>[] levels, BotPosition anchor)
    {
        var x = (int)MathF.Floor((anchor.X - layout.OriginX) / layout.CellSize);
        var z = (int)MathF.Floor((anchor.Z - layout.OriginZ) / layout.CellSize);
        (int Column, int Level)? best = null;
        var bestScore = float.MaxValue;
        for (var radius = 0; radius <= 6 && best is null; radius++)
        {
            for (var row = z - radius; row <= z + radius; row++)
            {
                for (var column = x - radius; column <= x + radius; column++)
                {
                    if (column < 0 || row < 0 || column >= layout.Width || row >= layout.Depth)
                    {
                        continue;
                    }

                    var index = (row * layout.Width) + column;
                    for (var level = 0; level < levels[index].Count; level++)
                    {
                        var rise = MathF.Abs(levels[index][level] - anchor.Y);
                        if (rise <= 900f && rise < bestScore)
                        {
                            bestScore = rise;
                            best = (index, level);
                        }
                    }
                }
            }
        }

        return best;
    }

    /// <summary>Packs the kept levels into the grid's arrays, with their links and flags.</summary>
    private static BotWalkGrid Pack(
        StageColumnLayout layout,
        List<float>[] levels,
        HashSet<(int Column, int Level)> keep,
        List<(float Bottom, float Top)>?[] placed)
    {
        // Renumber each column's kept levels so the local index is dense.
        var local = new int[layout.Count][];
        var start = new int[layout.Count + 1];
        for (var column = 0; column < layout.Count; column++)
        {
            local[column] = new int[levels[column].Count];
            var count = 0;
            for (var level = 0; level < levels[column].Count; level++)
            {
                local[column][level] = keep.Contains((column, level)) ? count++ : -1;
            }

            start[column + 1] = start[column] + count;
        }

        var nodes = start[^1];
        var heights = new float[nodes];
        var links = new uint[nodes];
        var flags = new byte[nodes];
        for (var column = 0; column < layout.Count; column++)
        {
            for (var level = 0; level < levels[column].Count; level++)
            {
                if (local[column][level] < 0)
                {
                    continue;
                }

                var node = start[column] + local[column][level];
                var height = levels[column][level];
                heights[node] = height;
                var word = 0u;
                var open = 0;
                var found = LinksOf(layout, levels, column, height);
                for (var direction = 0; direction < 8; direction++)
                {
                    var (offsetX, offsetZ) = BotWalkGrid.Directions[direction];
                    var target = found[direction] < 0
                        ? -1
                        : local[column + offsetX + (offsetZ * layout.Width)][found[direction]];
                    word |= (uint)(target < 0 ? BotWalkGrid.NoLink : target) << (direction * 4);
                    open += target < 0 ? 0 : 1;
                }

                links[node] = word;
                flags[node] = (byte)((open < 8 ? BotWalkGrid.EdgeFlag : 0)
                    | (Fits(placed[column], height) ? 0 : BotWalkGrid.PlacedFlag));
            }
        }

        return new BotWalkGrid(layout.CellSize, layout.OriginX, layout.OriginZ, layout.Width, layout.Depth, start, heights, links, flags);
    }
}
