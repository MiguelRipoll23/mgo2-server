namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// A grid of square columns laid over a stage's ground plane.
/// </summary>
/// <param name="CellSize">Width of a column, in stage units.</param>
/// <param name="OriginX">Stage <c>x</c> of the first column's edge.</param>
/// <param name="OriginZ">Stage <c>z</c> of the first column's edge.</param>
/// <param name="Width">Columns along <c>x</c>.</param>
/// <param name="Depth">Columns along <c>z</c>.</param>
public sealed record StageColumnLayout(float CellSize, float OriginX, float OriginZ, int Width, int Depth)
{
    /// <summary>How many columns the grid holds.</summary>
    public int Count => Width * Depth;

    /// <summary>A grid covering a box at a cell size, capped at the format's 65 535 columns a side.</summary>
    /// <param name="bounds">The box.</param>
    /// <param name="cellSize">Width of a column.</param>
    /// <returns>The layout.</returns>
    public static StageColumnLayout Over(StageBounds bounds, float cellSize)
    {
        var width = (int)Math.Clamp(MathF.Ceiling((bounds.MaxX - bounds.MinX) / cellSize), 1f, ushort.MaxValue);
        var depth = (int)Math.Clamp(MathF.Ceiling((bounds.MaxZ - bounds.MinZ) / cellSize), 1f, ushort.MaxValue);
        return new StageColumnLayout(cellSize, bounds.MinX, bounds.MinZ, width, depth);
    }

    /// <summary>Stage <c>x</c> of a column's centre.</summary>
    public float CentreX(int column) => OriginX + (((column % Width) + 0.5f) * CellSize);

    /// <summary>Stage <c>z</c> of a column's centre.</summary>
    public float CentreZ(int column) => OriginZ + (((column / Width) + 0.5f) * CellSize);
}

/// <summary>
/// Rasterises triangles into the columns of a grid: the vertical range a
/// triangle covers inside each column it crosses, and the height of an upward
/// surface at a column's centre.
/// </summary>
public static class StageRasterUtils
{
    /// <summary>
    /// Adds the vertical range each triangle covers inside every column it crosses
    /// to that column's spans.
    /// </summary>
    /// <remarks>
    /// The triangle is clipped to the column's square, so a wall that only grazes
    /// a column contributes the heights it has there; a triangle lying on a column
    /// edge counts for both columns, which keeps a wall from slipping between two.
    /// </remarks>
    /// <param name="layout">The grid.</param>
    /// <param name="triangles">The triangles.</param>
    /// <returns>Per column, the merged spans, or <c>null</c> for an empty column.</returns>
    public static List<(float Bottom, float Top)>?[] Spans(StageColumnLayout layout, IEnumerable<StageTriangle> triangles)
    {
        var spans = new List<(float Bottom, float Top)>?[layout.Count];
        var polygon = new List<StageVector>(12);
        var scratch = new List<StageVector>(12);

        foreach (var triangle in triangles)
        {
            var (first, last) = ColumnRange(layout, triangle);
            for (var row = first.Z; row <= last.Z; row++)
            {
                for (var column = first.X; column <= last.X; column++)
                {
                    var x0 = layout.OriginX + (column * layout.CellSize);
                    var z0 = layout.OriginZ + (row * layout.CellSize);
                    polygon.Clear();
                    polygon.Add(triangle.A);
                    polygon.Add(triangle.B);
                    polygon.Add(triangle.C);
                    if (!Clip(polygon, scratch, x0, z0, x0 + layout.CellSize, z0 + layout.CellSize))
                    {
                        continue;
                    }

                    var bottom = float.MaxValue;
                    var top = float.MinValue;
                    foreach (var point in polygon)
                    {
                        bottom = MathF.Min(bottom, point.Y);
                        top = MathF.Max(top, point.Y);
                    }

                    var index = (row * layout.Width) + column;
                    (spans[index] ??= []).Add((bottom, top));
                }
            }
        }

        for (var index = 0; index < spans.Length; index++)
        {
            if (spans[index] is { } list)
            {
                spans[index] = Merge(list, 8f);
            }
        }

        return spans;
    }

    /// <summary>
    /// The heights of every upward-facing surface at each column's centre.
    /// </summary>
    /// <remarks>
    /// A triangle too small to cover any column centre still gives its own
    /// column a floor at its centroid, so a narrow step or ledge is not lost.
    /// </remarks>
    /// <param name="layout">The grid.</param>
    /// <param name="triangles">Surfaces already known to face up.</param>
    /// <returns>Per column, the floor heights found, or <c>null</c>.</returns>
    public static List<float>?[] Floors(StageColumnLayout layout, IEnumerable<StageTriangle> triangles)
    {
        var floors = new List<float>?[layout.Count];
        foreach (var triangle in triangles)
        {
            var (first, last) = ColumnRange(layout, triangle);
            var covered = false;
            for (var row = first.Z; row <= last.Z; row++)
            {
                for (var column = first.X; column <= last.X; column++)
                {
                    var index = (row * layout.Width) + column;
                    if (HeightAt(triangle, layout.CentreX(index), layout.CentreZ(index)) is { } height)
                    {
                        (floors[index] ??= []).Add(height);
                        covered = true;
                    }
                }
            }

            if (!covered)
            {
                var x = (triangle.A.X + triangle.B.X + triangle.C.X) / 3f;
                var z = (triangle.A.Z + triangle.B.Z + triangle.C.Z) / 3f;
                var column = (int)MathF.Floor((x - layout.OriginX) / layout.CellSize);
                var row = (int)MathF.Floor((z - layout.OriginZ) / layout.CellSize);
                if (column >= 0 && row >= 0 && column < layout.Width && row < layout.Depth)
                {
                    (floors[(row * layout.Width) + column] ??= []).Add((triangle.A.Y + triangle.B.Y + triangle.C.Y) / 3f);
                }
            }
        }

        return floors;
    }

    /// <summary>The upward component of a triangle's unit normal, whichever way it winds.</summary>
    /// <param name="triangle">The triangle.</param>
    /// <returns>Zero for a wall, one for a level floor.</returns>
    public static float Upness(StageTriangle triangle)
    {
        var ux = triangle.B.X - triangle.A.X;
        var uy = triangle.B.Y - triangle.A.Y;
        var uz = triangle.B.Z - triangle.A.Z;
        var vx = triangle.C.X - triangle.A.X;
        var vy = triangle.C.Y - triangle.A.Y;
        var vz = triangle.C.Z - triangle.A.Z;
        var nx = (uy * vz) - (uz * vy);
        var ny = (uz * vx) - (ux * vz);
        var nz = (ux * vy) - (uy * vx);
        var length = MathF.Sqrt((nx * nx) + (ny * ny) + (nz * nz));
        return length <= 1e-6f ? 0f : MathF.Abs(ny) / length;
    }

    /// <summary>Sorts and joins spans that overlap or sit within a gap of each other.</summary>
    public static List<(float Bottom, float Top)> Merge(List<(float Bottom, float Top)> spans, float gap)
    {
        spans.Sort((left, right) => left.Bottom.CompareTo(right.Bottom));
        var merged = new List<(float Bottom, float Top)>(spans.Count);
        foreach (var span in spans)
        {
            if (merged.Count > 0 && span.Bottom <= merged[^1].Top + gap)
            {
                merged[^1] = (merged[^1].Bottom, MathF.Max(merged[^1].Top, span.Top));
            }
            else
            {
                merged.Add(span);
            }
        }

        return merged;
    }

    private static ((int X, int Z) First, (int X, int Z) Last) ColumnRange(StageColumnLayout layout, StageTriangle triangle)
    {
        var minX = MathF.Min(triangle.A.X, MathF.Min(triangle.B.X, triangle.C.X));
        var maxX = MathF.Max(triangle.A.X, MathF.Max(triangle.B.X, triangle.C.X));
        var minZ = MathF.Min(triangle.A.Z, MathF.Min(triangle.B.Z, triangle.C.Z));
        var maxZ = MathF.Max(triangle.A.Z, MathF.Max(triangle.B.Z, triangle.C.Z));
        return (
            (Index(minX, layout.OriginX, layout.CellSize, layout.Width), Index(minZ, layout.OriginZ, layout.CellSize, layout.Depth)),
            (Index(maxX, layout.OriginX, layout.CellSize, layout.Width), Index(maxZ, layout.OriginZ, layout.CellSize, layout.Depth)));
    }

    private static int Index(float value, float origin, float cell, int count) =>
        Math.Clamp((int)MathF.Floor((value - origin) / cell), 0, count - 1);

    /// <summary>The height of a triangle's plane at a point inside its ground projection.</summary>
    private static float? HeightAt(StageTriangle triangle, float x, float z)
    {
        var a = triangle.A;
        var b = triangle.B;
        var c = triangle.C;
        var denominator = ((b.Z - c.Z) * (a.X - c.X)) + ((c.X - b.X) * (a.Z - c.Z));
        if (MathF.Abs(denominator) < 1e-3f)
        {
            return null;
        }

        var first = (((b.Z - c.Z) * (x - c.X)) + ((c.X - b.X) * (z - c.Z))) / denominator;
        var second = (((c.Z - a.Z) * (x - c.X)) + ((a.X - c.X) * (z - c.Z))) / denominator;
        var third = 1f - first - second;
        const float tolerance = -1e-4f;
        return first < tolerance || second < tolerance || third < tolerance
            ? null
            : (first * a.Y) + (second * b.Y) + (third * c.Y);
    }

    /// <summary>Clips a polygon to an axis-aligned square in the ground plane, in place.</summary>
    private static bool Clip(List<StageVector> polygon, List<StageVector> scratch, float x0, float z0, float x1, float z1)
    {
        ClipAxis(polygon, scratch, point => point.X - x0, (from, to, t) => Lerp(from, to, t));
        ClipAxis(polygon, scratch, point => x1 - point.X, (from, to, t) => Lerp(from, to, t));
        ClipAxis(polygon, scratch, point => point.Z - z0, (from, to, t) => Lerp(from, to, t));
        ClipAxis(polygon, scratch, point => z1 - point.Z, (from, to, t) => Lerp(from, to, t));
        return polygon.Count > 0;
    }

    private static void ClipAxis(
        List<StageVector> polygon,
        List<StageVector> scratch,
        Func<StageVector, float> inside,
        Func<StageVector, StageVector, float, StageVector> lerp)
    {
        if (polygon.Count == 0)
        {
            return;
        }

        scratch.Clear();
        for (var index = 0; index < polygon.Count; index++)
        {
            var current = polygon[index];
            var next = polygon[(index + 1) % polygon.Count];
            var currentSide = inside(current);
            var nextSide = inside(next);
            if (currentSide >= 0f)
            {
                scratch.Add(current);
            }

            if ((currentSide >= 0f) != (nextSide >= 0f))
            {
                scratch.Add(lerp(current, next, currentSide / (currentSide - nextSide)));
            }
        }

        polygon.Clear();
        polygon.AddRange(scratch);
    }

    private static StageVector Lerp(StageVector from, StageVector to, float t) => new(
        from.X + ((to.X - from.X) * t),
        from.Y + ((to.Y - from.Y) * t),
        from.Z + ((to.Z - from.Z) * t));
}
