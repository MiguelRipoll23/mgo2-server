namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Whether a straight line between two points is clear of what stops a bullet.
/// </summary>
/// <remarks>
/// <para>
/// <b>The line is walked column by column over the sight grid.</b> In each
/// column it crosses, the heights it passes at are compared with the column's
/// solid spans; any overlap is a wall, a floor or a crate in the way. The walk is
/// an exact grid traversal, so a line that clips the corner of a column is
/// tested against it.
/// </para>
/// <para>
/// <b>The two end columns are not tested.</b> A shooter standing against a wall
/// shares its column with that wall, and so does a target crouched behind a
/// crate; the columns between them are what say whether the shot is open.
/// </para>
/// </remarks>
public static class BotLineOfSightUtils
{
    /// <summary>Whether nothing that stops a bullet lies between two points.</summary>
    /// <param name="sight">The stage's sight grid.</param>
    /// <param name="from">Where the line starts, such as a shooter's eye.</param>
    /// <param name="to">Where it ends, such as a target's chest.</param>
    /// <returns><c>true</c> when the line is clear.</returns>
    public static bool IsClear(BotSightGrid sight, BotPosition from, BotPosition to)
    {
        ArgumentNullException.ThrowIfNull(sight);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        var startX = (from.X - sight.OriginX) / sight.CellSize;
        var startZ = (from.Z - sight.OriginZ) / sight.CellSize;
        var endX = (to.X - sight.OriginX) / sight.CellSize;
        var endZ = (to.Z - sight.OriginZ) / sight.CellSize;
        var column = (int)MathF.Floor(startX);
        var row = (int)MathF.Floor(startZ);
        var lastColumn = (int)MathF.Floor(endX);
        var lastRow = (int)MathF.Floor(endZ);

        var deltaX = endX - startX;
        var deltaZ = endZ - startZ;
        var stepX = Math.Sign(deltaX);
        var stepZ = Math.Sign(deltaZ);
        var spanX = stepX == 0 ? float.MaxValue : MathF.Abs(1f / deltaX);
        var spanZ = stepZ == 0 ? float.MaxValue : MathF.Abs(1f / deltaZ);
        var nextX = stepX == 0 ? float.MaxValue : (stepX > 0 ? (column + 1 - startX) : (startX - column)) * spanX;
        var nextZ = stepZ == 0 ? float.MaxValue : (stepZ > 0 ? (row + 1 - startZ) : (startZ - row)) * spanZ;

        var entered = 0f;
        var guard = Math.Abs(lastColumn - column) + Math.Abs(lastRow - row) + 2;
        for (var step = 0; step < guard; step++)
        {
            var left = MathF.Min(MathF.Min(nextX, nextZ), 1f);
            var interior = !(column == (int)MathF.Floor(startX) && row == (int)MathF.Floor(startZ))
                && !(column == lastColumn && row == lastRow);
            if (interior && Blocked(sight, column, row, from.Y + ((to.Y - from.Y) * entered), from.Y + ((to.Y - from.Y) * left)))
            {
                return false;
            }

            if (column == lastColumn && row == lastRow)
            {
                return true;
            }

            entered = left;
            if (nextX < nextZ)
            {
                column += stepX;
                nextX += spanX;
            }
            else
            {
                row += stepZ;
                nextZ += spanZ;
            }
        }

        return true;
    }

    /// <summary>Whether a column has a solid span between two heights.</summary>
    private static bool Blocked(BotSightGrid sight, int column, int row, float first, float second)
    {
        if (column < 0 || row < 0 || column >= sight.Width || row >= sight.Depth)
        {
            return false;
        }

        var low = MathF.Min(first, second);
        var high = MathF.Max(first, second);
        var index = (row * sight.Width) + column;
        for (var span = sight.ColumnStart[index]; span < sight.ColumnStart[index + 1]; span++)
        {
            if (sight.Bottoms[span] <= high && sight.Tops[span] >= low)
            {
                return true;
            }
        }

        return false;
    }
}
