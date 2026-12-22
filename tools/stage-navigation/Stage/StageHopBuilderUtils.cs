namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Finds the ledges a body climbs, the low walls it vaults and the drops it takes, as the
/// hops of a walk grid.
/// </summary>
/// <remarks>
/// <para>
/// <b>The limits are what players do.</b> Over the tracks of 29 recorded matches a climb
/// ends 1 000 over where it began (157 of them) and hardly ever higher. None of the 34
/// falls of about 6 000 to 7 000 hurt, and six of the seven longer ones cost 125 of health.
/// </para>
/// <para>
/// <b>The wall over a ledge is no wall to a hop.</b> Ledges carry an invisible wall
/// (<see cref="StageWalkGridBuilderUtils.DontFallBit"/>) that keeps a body from walking
/// off them, and players climb and roll through it. The solids this reads leave it out,
/// and hold the placed objects, which stand in the way in some rules.
/// </para>
/// </remarks>
public static class StageHopBuilderUtils
{
    /// <summary>Highest ledge a body climbs, above the level it leaves.</summary>
    public const float ClimbHeight = 1050f;

    /// <summary>
    /// Highest wall a body vaults: the one between the red base and the stage on Hazard
    /// House, which players cross all match, is 1 163.
    /// </summary>
    public const float VaultHeight = 1200f;

    /// <summary>Longest drop a body takes, which is the longest that does not hurt it.</summary>
    public const float DropHeight = 7000f;

    /// <summary>Room a body needs over the crest it crosses, on its way over.</summary>
    private const float CrossingClearance = 1000f;

    /// <summary>Columns a hop spans at most: a wall or a ledge's lip takes one or two.</summary>
    private const int Reach = 3;

    /// <summary>Steps of walking a hop has to save to be worth one.</summary>
    private const int WalkedSteps = 16;

    /// <summary>Finds a grid's hops.</summary>
    /// <param name="grid">The grid, with its links.</param>
    /// <param name="solids">What a body collides with, per column.</param>
    /// <returns>The hops.</returns>
    public static List<BotWalkHop> Build(BotWalkGrid grid, IReadOnlyList<List<(float Bottom, float Top)>?> solids)
    {
        var hops = new List<BotWalkHop>();
        for (var node = 0; node < grid.NodeCount; node++)
        {
            if (grid.Flags[node] != BotWalkGrid.EdgeFlag)
            {
                continue;
            }

            HashSet<int>? walked = null;
            var column = grid.ColumnOf(node);
            for (var direction = 0; direction < BotWalkGrid.Directions.Length; direction++)
            {
                if (grid.Neighbour(node, column, direction) < 0
                    && Across(grid, solids, node, direction) is { } hop
                    && !(walked ??= WalkedFrom(grid, node)).Contains(hop.To))
                {
                    hops.Add(hop);
                }
            }
        }

        return hops;
    }

    /// <summary>The nearest level across an edge in a direction that a body can get to.</summary>
    private static BotWalkHop? Across(
        BotWalkGrid grid,
        IReadOnlyList<List<(float Bottom, float Top)>?> solids,
        int node,
        int direction)
    {
        var column = grid.ColumnOf(node);
        var (offsetX, offsetZ) = BotWalkGrid.Directions[direction];
        var between = new List<int>(Reach);
        for (var step = 1; step <= Reach; step++)
        {
            var x = (column % grid.Width) + (offsetX * step);
            var z = (column / grid.Width) + (offsetZ * step);
            if (x < 0 || z < 0 || x >= grid.Width || z >= grid.Depth)
            {
                return null;
            }

            var target = (z * grid.Width) + x;

            // The highest level in reach is the one a body falling past it lands on.
            for (var level = grid.ColumnStart[target + 1] - 1; level >= grid.ColumnStart[target]; level--)
            {
                var rise = grid.Heights[level] - grid.Heights[node];
                if (rise > ClimbHeight || rise < -DropHeight || (grid.Flags[level] & BotWalkGrid.PlacedFlag) != 0)
                {
                    continue;
                }

                if (CrestOf(grid, solids, node, between, level) is { } crest)
                {
                    return new BotWalkHop(node, level, crest);
                }
            }

            between.Add(target);
        }

        return null;
    }

    /// <summary>
    /// The height a body has to get over between two levels, or <c>null</c> when it is out
    /// of its reach or there is no room over it.
    /// </summary>
    private static float? CrestOf(
        BotWalkGrid grid,
        IReadOnlyList<List<(float Bottom, float Top)>?> solids,
        int from,
        List<int> between,
        int to)
    {
        var start = grid.Heights[from];
        var end = grid.Heights[to];
        var crest = MathF.Max(start, end);
        for (var isHigher = true; isHigher;)
        {
            isHigher = false;
            foreach (var column in between)
            {
                foreach (var (bottom, top) in solids[column] ?? [])
                {
                    if (top > crest && bottom < crest + CrossingClearance)
                    {
                        crest = top;
                        isHigher = true;
                    }
                }
            }

            if (crest > start + VaultHeight)
            {
                return null;
            }
        }

        return IsClear(solids[grid.ColumnOf(from)], start, crest) && IsClear(solids[grid.ColumnOf(to)], end, crest)
            ? crest
            : null;
    }

    /// <summary>Whether nothing is in a body's way between a floor and the crest over it.</summary>
    private static bool IsClear(List<(float Bottom, float Top)>? solids, float floor, float crest) =>
        solids is null
        || solids.TrueForAll(solid =>
            solid.Top <= floor + StageWalkGridBuilderUtils.StepHeight || solid.Bottom >= crest + CrossingClearance);

    /// <summary>The levels a short walk leads to, which need no hop.</summary>
    private static HashSet<int> WalkedFrom(BotWalkGrid grid, int node)
    {
        var seen = new HashSet<int> { node };
        var edge = new List<int> { node };
        for (var step = 0; step < WalkedSteps && edge.Count > 0; step++)
        {
            var next = new List<int>();
            foreach (var at in edge)
            {
                var column = grid.ColumnOf(at);
                for (var direction = 0; direction < BotWalkGrid.Directions.Length; direction++)
                {
                    var neighbour = grid.Neighbour(at, column, direction);
                    if (neighbour >= 0 && seen.Add(neighbour))
                    {
                        next.Add(neighbour);
                    }
                }
            }

            edge = next;
        }

        return seen;
    }
}
