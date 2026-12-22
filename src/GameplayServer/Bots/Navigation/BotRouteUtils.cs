namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// What a route over a walk grid costs, and how the chain of levels a search answers
/// becomes the few points a body walks through.
/// </summary>
/// <remarks>
/// Costs are in stage units of open walking, so a hop costs what the body would have
/// walked in the time it takes.
/// </remarks>
public static class BotRouteUtils
{
    /// <summary>Cost factor of a step onto a level beside a wall or a drop.</summary>
    private const float EdgePenalty = 1.8f;

    /// <summary>
    /// Cost factor of a step inside a door or a crate: a way round it is taken up to this
    /// much longer, and a door that is the only way in is still walked through.
    /// </summary>
    private const float PlacedPenalty = 5f;

    /// <summary>What a hop costs over its time, so a stair beside a ledge is preferred.</summary>
    private const float HopPenalty = 1_500f;

    /// <summary>Longest straight run kept between two waypoints, in stage units.</summary>
    private const float MaximumLeg = 8_000f;

    /// <summary>What walking onto a level costs.</summary>
    /// <param name="grid">The walk grid.</param>
    /// <param name="to">The level stepped onto.</param>
    /// <param name="distance">How far the step is, along the ground.</param>
    /// <param name="rise">How far it goes up or down.</param>
    /// <returns>The cost.</returns>
    public static float StepCost(BotWalkGrid grid, int to, float distance, float rise)
    {
        ArgumentNullException.ThrowIfNull(grid);

        var cost = distance + (MathF.Abs(rise) * 0.5f);
        if ((grid.Flags[to] & BotWalkGrid.PlacedFlag) != 0)
        {
            return cost * PlacedPenalty;
        }

        return (grid.Flags[to] & BotWalkGrid.EdgeFlag) != 0 ? cost * EdgePenalty : cost;
    }

    /// <summary>What a hop costs.</summary>
    /// <param name="grid">The walk grid.</param>
    /// <param name="hop">The hop.</param>
    /// <returns>The cost.</returns>
    public static float HopCost(BotWalkGrid grid, BotWalkHop hop)
    {
        ArgumentNullException.ThrowIfNull(grid);

        var (climb, fall) = BotHopUtils.SecondsOf(grid.Heights[hop.From], hop.Crest, grid.Heights[hop.To]);
        return HopPenalty + ((climb + fall) * BotLocomotionService.WalkUnitsPerSecond);
    }

    /// <summary>
    /// Whether a body can walk the straight line from a level to a point, staying on
    /// linked ground the whole way.
    /// </summary>
    /// <param name="grid">The walk grid.</param>
    /// <param name="from">The level it starts on.</param>
    /// <param name="toX">Stage <c>x</c> it walks to.</param>
    /// <param name="toZ">Stage <c>z</c> it walks to.</param>
    /// <param name="cost">What the walk costs.</param>
    /// <returns>The level it arrives on, or -1 when the line leaves the ground.</returns>
    public static int WalkStraight(BotWalkGrid grid, int from, float toX, float toZ, out float cost)
    {
        ArgumentNullException.ThrowIfNull(grid);

        cost = 0f;
        var start = grid.PositionOf(from);
        var deltaX = toX - start.X;
        var deltaZ = toZ - start.Z;
        var length = MathF.Sqrt((deltaX * deltaX) + (deltaZ * deltaZ));
        var samples = (int)MathF.Ceiling(length / (grid.CellSize * 0.4f));
        var node = from;
        var column = grid.ColumnOf(from);
        var walked = 0f;
        for (var sample = 1; sample <= samples; sample++)
        {
            var t = sample / (float)samples;
            walked += length / samples;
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
            var arrived = direction < 0 ? -1 : grid.Neighbour(node, column, direction);
            if (arrived < 0)
            {
                return -1;
            }

            cost += StepCost(grid, arrived, walked, grid.Heights[arrived] - grid.Heights[node]);
            walked = 0f;
            node = arrived;
            column = next;
        }

        cost += walked;
        return node;
    }

    /// <summary>Reduces a chain of levels to the corners a body turns at.</summary>
    /// <remarks>
    /// A corner is cut only where the straight line costs no more than the chain does, so
    /// a route that kept off a wall or went round a crate is not pulled back onto it.
    /// </remarks>
    /// <param name="grid">The walk grid.</param>
    /// <param name="chain">The levels the search went over, each with the hop that led to it.</param>
    /// <param name="destination">Where the body wants to be.</param>
    /// <returns>The points to go through at body height, destination last.</returns>
    public static List<BotWaypoint> Smooth(
        BotWalkGrid grid,
        IReadOnlyList<BotRouteStep> chain,
        BotPosition destination)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(chain);
        ArgumentNullException.ThrowIfNull(destination);

        var waypoints = new List<BotWaypoint>();
        var anchor = chain[0];
        for (var index = 1; index < chain.Count; index++)
        {
            var step = chain[index];
            var last = chain[index - 1];
            if (step.Hop is { } hop)
            {
                // The body leaves the ledge from the level the hop starts on.
                if (last.Node != anchor.Node || waypoints.Count == 0)
                {
                    waypoints.Add(new BotWaypoint(Body(grid, last.Node)));
                }

                waypoints.Add(new BotWaypoint(Body(grid, step.Node), hop.Crest + BotPathfindingService.BodyAboveFloor));
                anchor = step;
                continue;
            }

            var candidate = grid.PositionOf(step.Node);
            if (Distance(candidate, grid.PositionOf(anchor.Node)) <= MaximumLeg
                && WalkStraight(grid, anchor.Node, candidate.X, candidate.Z, out var cost) >= 0
                && cost <= ((step.Cost - anchor.Cost) * 1.02f) + 1f)
            {
                continue;
            }

            if (last.Node != anchor.Node)
            {
                anchor = last;
                waypoints.Add(new BotWaypoint(Body(grid, anchor.Node)));
            }
        }

        // The last point is the destination itself when it stands on the goal's column, so
        // a body walks to the spot and not the column's centre.
        var goal = chain[^1];
        if (grid.ColumnAt(destination.X, destination.Z) == grid.ColumnOf(goal.Node))
        {
            waypoints.Add(new BotWaypoint(destination with
            {
                Y = grid.Heights[goal.Node] + BotPathfindingService.BodyAboveFloor,
            }));
        }
        else if (goal.Hop is null)
        {
            waypoints.Add(new BotWaypoint(Body(grid, goal.Node)));
        }

        return waypoints;
    }

    /// <summary>A level's point lifted to body height.</summary>
    private static BotPosition Body(BotWalkGrid grid, int node)
    {
        var floor = grid.PositionOf(node);
        return floor with { Y = floor.Y + BotPathfindingService.BodyAboveFloor };
    }

    private static float Distance(BotPosition left, BotPosition right)
    {
        var x = left.X - right.X;
        var z = left.Z - right.Z;
        return MathF.Sqrt((x * x) + (z * z));
    }
}

/// <summary>One level of the chain a search answers.</summary>
/// <param name="Node">The level.</param>
/// <param name="Cost">What the way to it costs from the start.</param>
/// <param name="Hop">The hop that led to it, or <c>null</c> when it was walked to.</param>
public readonly record struct BotRouteStep(int Node, float Cost, BotWalkHop? Hop);
