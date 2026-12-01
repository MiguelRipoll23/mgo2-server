using System.Runtime.CompilerServices;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Finds routes over a stage's walk grid and answers the questions a walking
/// body asks of it: where the floor is, and whether a straight line is walkable.
/// </summary>
/// <remarks>
/// <para>
/// <b>A route is an A* search over the floor levels, then pulled straight.</b>
/// A step costs its length and half its rise, and a step onto a level beside a
/// wall or a drop costs more, so a route keeps to the middle of a corridor
/// without refusing a narrow door. The chain of levels is then reduced to the
/// corners a body actually has to turn at: a waypoint is dropped while the
/// straight line from the last one kept stays on linked ground.
/// </para>
/// <para>
/// <b>Heights are a body's, not a floor's.</b> A client writes its own standing
/// and walking body 800 over the floor under it — the median of 3 485 such records
/// on Blood Bath against the extracted floor, with the tenth and ninetieth
/// percentiles within ten units of it (<c>switching-standing-crouching-prone</c>,
/// <c>shooting-and-reloading</c>) — and a bot's position record writes its body
/// <see cref="BotPositionBodiesUtils.WireHeightOffset"/> over its simulated height,
/// so a body is simulated <see cref="BodyAboveFloor"/> over its floor. Every point
/// this service takes or returns is at that height and the floor is found by
/// subtracting it; a point read off the wire is a little higher and lands on the
/// same level.
/// </para>
/// <para>
/// The search buffers are kept per grid and reused under a lock, because a room
/// of fifteen bots plans a route each every second and a half.
/// </para>
/// </remarks>
public sealed class BotPathfindingService
{
    /// <summary>How far a body's recorded position sits above its floor.</summary>
    public const float BodyAboveFloor = 600f;

    /// <summary>Levels a single search may expand before it gives up.</summary>
    private const int MaximumExpansions = 200_000;

    /// <summary>Cost factor of a step onto a level beside a wall or a drop.</summary>
    private const float EdgePenalty = 1.8f;

    /// <summary>Longest straight run kept between two waypoints, in stage units.</summary>
    private const float MaximumLeg = 8000f;

    private readonly ConditionalWeakTable<BotWalkGrid, SearchScratch> scratches = new();

    /// <summary>
    /// The level a body stands on: the one in its column nearest its feet, or the
    /// nearest one around it when its column holds none.
    /// </summary>
    /// <param name="grid">The walk grid.</param>
    /// <param name="body">The body's position, at body height.</param>
    /// <param name="radius">How many columns out to look.</param>
    /// <returns>The node, or -1 when none is near.</returns>
    public static int NodeAt(BotWalkGrid grid, BotPosition body, int radius = 8)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(body);

        var floor = body.Y - BodyAboveFloor;
        var centreX = (int)MathF.Floor((body.X - grid.OriginX) / grid.CellSize);
        var centreZ = (int)MathF.Floor((body.Z - grid.OriginZ) / grid.CellSize);
        for (var ring = 0; ring <= radius; ring++)
        {
            var best = -1;
            var bestScore = float.MaxValue;
            for (var z = centreZ - ring; z <= centreZ + ring; z++)
            {
                for (var x = centreX - ring; x <= centreX + ring; x++)
                {
                    if (Math.Max(Math.Abs(x - centreX), Math.Abs(z - centreZ)) != ring
                        || x < 0 || z < 0 || x >= grid.Width || z >= grid.Depth)
                    {
                        continue;
                    }

                    var node = grid.LevelNear((z * grid.Width) + x, floor);
                    if (node < 0)
                    {
                        continue;
                    }

                    var score = MathF.Abs(grid.Heights[node] - floor);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = node;
                    }
                }
            }

            // A level more than a storey away is another floor of the building, not
            // this body's ground; keep looking outwards for one at its own height.
            if (best >= 0 && (bestScore <= 2000f || ring == radius))
            {
                return best;
            }
        }

        return -1;
    }

    /// <summary>
    /// The floor under a point near a known floor height, or <c>null</c> when the
    /// column holds no level within a step or two of it.
    /// </summary>
    /// <param name="grid">The walk grid.</param>
    /// <param name="x">Stage <c>x</c>.</param>
    /// <param name="z">Stage <c>z</c>.</param>
    /// <param name="nearFloor">The floor height the body last stood on.</param>
    /// <returns>The floor height.</returns>
    public static float? FloorAt(BotWalkGrid grid, float x, float z, float nearFloor)
    {
        var node = grid.LevelNear(grid.ColumnAt(x, z), nearFloor);
        return node >= 0 && MathF.Abs(grid.Heights[node] - nearFloor) <= 900f ? grid.Heights[node] : null;
    }

    /// <summary>
    /// Whether a body can walk the straight line from a level to a point, staying
    /// on linked ground the whole way.
    /// </summary>
    /// <param name="grid">The walk grid.</param>
    /// <param name="from">The level it starts on.</param>
    /// <param name="toX">Stage <c>x</c> it walks to.</param>
    /// <param name="toZ">Stage <c>z</c> it walks to.</param>
    /// <returns>The level it arrives on, or -1 when the line leaves the ground.</returns>
    public static int WalkStraight(BotWalkGrid grid, int from, float toX, float toZ)
    {
        var start = grid.PositionOf(from);
        var deltaX = toX - start.X;
        var deltaZ = toZ - start.Z;
        var length = MathF.Sqrt((deltaX * deltaX) + (deltaZ * deltaZ));
        var samples = (int)MathF.Ceiling(length / (grid.CellSize * 0.4f));
        var node = from;
        var column = grid.ColumnOf(from);
        for (var sample = 1; sample <= samples; sample++)
        {
            var t = sample / (float)samples;
            var next = grid.ColumnAt(start.X + (deltaX * t), start.Z + (deltaZ * t));
            if (next < 0)
            {
                return -1;
            }

            if (next == column)
            {
                continue;
            }

            var stepX = (next % grid.Width) - (column % grid.Width);
            var stepZ = (next / grid.Width) - (column / grid.Width);
            var direction = Array.IndexOf(BotWalkGrid.Directions, (stepX, stepZ));
            node = direction < 0 ? -1 : grid.Neighbour(node, column, direction);
            if (node < 0)
            {
                return -1;
            }

            column = next;
        }

        return node;
    }

    /// <summary>Finds a route between two body positions.</summary>
    /// <param name="grid">The walk grid.</param>
    /// <param name="from">Where the body is.</param>
    /// <param name="to">Where it wants to be.</param>
    /// <param name="reason">Why there is no route, when this returns <c>null</c>.</param>
    /// <returns>The waypoints to walk through at body height, destination last.</returns>
    public IReadOnlyList<BotPosition>? FindPath(BotWalkGrid grid, BotPosition from, BotPosition to, out string reason)
    {
        ArgumentNullException.ThrowIfNull(grid);

        var start = NodeAt(grid, from);
        var goal = NodeAt(grid, to);
        if (start < 0 || goal < 0)
        {
            reason = start < 0
                ? "The body stands on no walkable ground the stage's data knows."
                : "The destination is on no walkable ground the stage's data knows.";
            return null;
        }

        if (grid.ComponentOf(start) != grid.ComponentOf(goal))
        {
            reason = "The destination is on ground no walk from the body's ground reaches.";
            return null;
        }

        var chain = Search(grid, start, goal);
        if (chain is null)
        {
            reason = "The search gave up before it joined the two levels.";
            return null;
        }

        reason = string.Empty;
        return Smooth(grid, chain, to);
    }

    /// <summary>A* over the levels; the chain of nodes from start to goal.</summary>
    private List<int>? Search(BotWalkGrid grid, int start, int goal)
    {
        var scratch = scratches.GetValue(grid, created => new SearchScratch(created.NodeCount));
        lock (scratch)
        {
            var generation = scratch.Begin();
            var goalPosition = grid.PositionOf(goal);
            var open = new PriorityQueue<int, float>();
            scratch.Visit(start, generation, 0f, -1);
            open.Enqueue(start, Heuristic(grid, start, goalPosition));
            var expansions = 0;

            while (open.TryDequeue(out var node, out _))
            {
                if (node == goal)
                {
                    var chain = new List<int>();
                    for (var at = goal; at >= 0; at = scratch.Parent[at])
                    {
                        chain.Add(at);
                    }

                    chain.Reverse();
                    return chain;
                }

                if (scratch.Closed[node] == generation)
                {
                    continue;
                }

                scratch.Closed[node] = generation;
                if (++expansions > MaximumExpansions)
                {
                    return null;
                }

                var column = grid.ColumnOf(node);
                for (var direction = 0; direction < BotWalkGrid.Directions.Length; direction++)
                {
                    var neighbour = grid.Neighbour(node, column, direction);
                    if (neighbour < 0 || scratch.Closed[neighbour] == generation)
                    {
                        continue;
                    }

                    var step = grid.CellSize * ((direction & 1) == 0 ? 1f : 1.41421356f);
                    step += MathF.Abs(grid.Heights[neighbour] - grid.Heights[node]) * 0.5f;
                    if ((grid.Flags[neighbour] & BotWalkGrid.EdgeFlag) != 0)
                    {
                        step *= EdgePenalty;
                    }

                    var cost = scratch.Cost[node] + step;
                    if (scratch.Stamp[neighbour] == generation && cost >= scratch.Cost[neighbour])
                    {
                        continue;
                    }

                    scratch.Visit(neighbour, generation, cost, node);
                    open.Enqueue(neighbour, cost + Heuristic(grid, neighbour, goalPosition));
                }
            }

            return null;
        }
    }

    /// <summary>Reduces a chain of levels to the corners a body turns at.</summary>
    private static List<BotPosition> Smooth(BotWalkGrid grid, List<int> chain, BotPosition destination)
    {
        var waypoints = new List<BotPosition>();
        var anchor = chain[0];
        for (var index = 1; index < chain.Count; index++)
        {
            var candidate = grid.PositionOf(chain[index]);
            var anchorPosition = grid.PositionOf(anchor);
            var leg = MathF.Sqrt(
                ((candidate.X - anchorPosition.X) * (candidate.X - anchorPosition.X))
                + ((candidate.Z - anchorPosition.Z) * (candidate.Z - anchorPosition.Z)));
            if (leg <= MaximumLeg && WalkStraight(grid, anchor, candidate.X, candidate.Z) >= 0)
            {
                continue;
            }

            anchor = chain[index - 1];
            waypoints.Add(Body(grid.PositionOf(anchor)));
        }

        // The last point is the destination itself when it stands on the goal's
        // column, so a body walks to the spot and not the column's centre.
        var goal = chain[^1];
        var last = grid.ColumnAt(destination.X, destination.Z) == grid.ColumnOf(goal)
            ? new BotPosition(destination.X, grid.Heights[goal] + BodyAboveFloor, destination.Z)
            : Body(grid.PositionOf(goal));
        waypoints.Add(last);
        return waypoints;
    }

    /// <summary>A floor point lifted to body height.</summary>
    private static BotPosition Body(BotPosition floor) => floor with { Y = floor.Y + BodyAboveFloor };

    /// <summary>The octile distance between a level and the goal, a lower bound of any route.</summary>
    private static float Heuristic(BotWalkGrid grid, int node, BotPosition goal)
    {
        var position = grid.PositionOf(node);
        var deltaX = MathF.Abs(position.X - goal.X);
        var deltaZ = MathF.Abs(position.Z - goal.Z);
        return MathF.Max(deltaX, deltaZ) + (0.41421356f * MathF.Min(deltaX, deltaZ));
    }

    /// <summary>One grid's search buffers, stamped per search so they are never cleared.</summary>
    private sealed class SearchScratch(int nodes)
    {
        private int generation;

        public float[] Cost { get; } = new float[nodes];

        public int[] Parent { get; } = new int[nodes];

        public int[] Stamp { get; } = new int[nodes];

        public int[] Closed { get; } = new int[nodes];

        public int Begin()
        {
            if (++generation == int.MaxValue)
            {
                Array.Clear(Stamp);
                Array.Clear(Closed);
                generation = 1;
            }

            return generation;
        }

        public void Visit(int node, int stamp, float cost, int parent)
        {
            Stamp[node] = stamp;
            Cost[node] = cost;
            Parent[node] = parent;
        }
    }
}
