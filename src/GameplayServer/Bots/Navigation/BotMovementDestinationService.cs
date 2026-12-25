namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Chooses where a bot walks to: its mode's placement, the next point of a
/// patrol, or a side-step that keeps a fight open.
/// </summary>
/// <remarks>
/// <para>
/// <b>Every point it returns is on ground the bot can reach.</b> A patrol point is a
/// placement or a floor level a route leads to (<see cref="BotGroundReach.Reaches"/>),
/// so a bot never sets out for a rooftop only a ladder reaches, and it lies on the
/// stage's main ground or the bot's own, so a bot drops out of its base and does not
/// drop into a pit it cannot leave. A side-step is a straight walk the grid links the
/// whole way.
/// </para>
/// <para>
/// <b>A patrol crosses the map.</b> The working host's bots walk the whole stage
/// between fights (slot 1 of <c>game-with-bots-workingserver</c> runs
/// <c>x 20750 → 25160</c> in twenty-one seconds), so a patrol point is at least
/// <see cref="MinimumPatrolLeg"/> away; half the time it is one of the stage's
/// own placements, which are where its modes put players, and otherwise any
/// floor of the same ground, so two bots rarely walk the same tour.
/// </para>
/// <para>
/// Points are returned at body height (<see cref="BotPathfindingService.BodyAboveFloor"/>
/// over the floor); a stage's placements are stated on the floor itself.
/// </para>
/// </remarks>
/// <param name="catalog">The build's navigation data.</param>
public sealed class BotMovementDestinationService(BotNavigationCatalogService catalog)
{
    /// <summary>Shortest distance to a new patrol point, in stage units.</summary>
    public const float MinimumPatrolLeg = 6000f;

    /// <summary>Longest distance to a new patrol point, in stage units.</summary>
    public const float MaximumPatrolLeg = 30000f;

    /// <summary>How far from a spawn the stage's placement for it may be.</summary>
    private const float SpawnReach = 1000f;

    /// <summary>Where a bot in a slot would move to on a map: its mode's placement.</summary>
    /// <param name="map">The round's map, in the replay decoder's numbering.</param>
    /// <param name="sessionSlot">The slot the bot holds, which picks its placement.</param>
    /// <param name="rule">The round's rule, which picks the placement family.</param>
    /// <returns>A placement the stage states, or no position and why.</returns>
    public BotMovementDestination Choose(int map, byte sessionSlot, int rule)
    {
        if (!catalog.TryRead(map, out var data, out var reason))
        {
            return new BotMovementDestination(null, reason);
        }

        var placements = StageSpawnRuleUtils.Select(data, rule);
        if (placements.Count == 0)
        {
            return new BotMovementDestination(
                null,
                $"Stage {data.Stage} states no placement for rule {rule}, so no destination is derived.");
        }

        var index = sessionSlot % placements.Count;
        return new BotMovementDestination(
            Lift(placements[index]),
            $"Slot {sessionSlot} takes placement {index} of the {placements.Count} stage {data.Stage} "
            + $"states for rule {rule}.");
    }

    /// <summary>The next point of a bot's patrol, on the ground it stands on.</summary>
    /// <param name="map">The round's map.</param>
    /// <param name="from">Where the bot is, at body height.</param>
    /// <returns>A point to walk to, or no position and why.</returns>
    public BotMovementDestination ChoosePatrol(int map, BotPosition from)
    {
        ArgumentNullException.ThrowIfNull(from);

        if (!catalog.TryRead(map, out var data, out var reason))
        {
            return new BotMovementDestination(null, reason);
        }

        var grid = data.Walk;
        var start = BotPathfindingService.NodeAt(grid, from);
        if (start < 0)
        {
            return new BotMovementDestination(null, $"The bot stands on no ground stage {data.Stage}'s data knows.");
        }

        var placements = data.Spawns.SelectMany(set => set.Placements).ToList();
        for (var attempt = 0; attempt < 48; attempt++)
        {
            var candidate = attempt % 2 == 0 && placements.Count > 0
                ? BotPathfindingService.NodeAt(grid, Lift(placements[Random.Shared.Next(placements.Count)]), radius: 2)
                : Random.Shared.Next(grid.NodeCount);
            if (candidate < 0
                || (grid.Flags[candidate] & (BotWalkGrid.EdgeFlag | BotWalkGrid.PlacedFlag)) != 0
                || !CanPatrol(grid.Ground, start, candidate))
            {
                continue;
            }

            var point = grid.PositionOf(candidate);
            var distance = Distance(point, from);
            if (distance is >= MinimumPatrolLeg and <= MaximumPatrolLeg)
            {
                return new BotMovementDestination(
                    Lift(point),
                    $"A patrol point {distance:0} units away on stage {data.Stage}'s ground.");
            }
        }

        return new BotMovementDestination(null, $"No patrol point of stage {data.Stage} lies on the bot's ground.");
    }

    /// <summary>A walkable point around a place, on the same ground as the place itself.</summary>
    /// <param name="map">The map.</param>
    /// <param name="place">The place, at a standing body's height.</param>
    /// <param name="radius">How far from it the point may lie, in stage units.</param>
    /// <returns>The point, or <c>null</c> when none was found.</returns>
    public BotPosition? ChooseNear(int map, BotPosition place, float radius)
    {
        ArgumentNullException.ThrowIfNull(place);
        if (!catalog.TryRead(map, out var data, out _))
        {
            return null;
        }

        var grid = data.Walk;
        var centre = BotPathfindingService.NodeAt(grid, place);
        for (var attempt = 0; centre >= 0 && attempt < 12; attempt++)
        {
            var angle = Random.Shared.NextSingle() * 2f * MathF.PI;
            var reach = MathF.Sqrt(Random.Shared.NextSingle()) * radius;
            var candidate = BotPathfindingService.NodeAt(
                grid,
                place with { X = place.X + (MathF.Sin(angle) * reach), Z = place.Z + (MathF.Cos(angle) * reach) },
                radius: 1);
            if (candidate >= 0
                && (grid.Flags[candidate] & (BotWalkGrid.EdgeFlag | BotWalkGrid.PlacedFlag)) == 0
                && CanPatrol(grid.Ground, centre, candidate)
                && Distance(grid.PositionOf(candidate), place) <= radius)
            {
                return Lift(grid.PositionOf(candidate));
            }
        }

        return null;
    }

    /// <summary>
    /// The point on the floor under a spawn, at body height, or the point itself when the
    /// map has no data.
    /// </summary>
    /// <remarks>
    /// A spawn's record states no height, only the lift over a floor at zero, and eleven
    /// stages have none there: Silo Sunset's floor is at -6 000. The stage's own placement
    /// at the spawn states the floor.
    /// </remarks>
    /// <param name="map">The round's map.</param>
    /// <param name="spawn">The spawn, at the height its record gives.</param>
    /// <returns>The point a body stands on there.</returns>
    public BotPosition StandOn(int map, BotPosition spawn)
    {
        ArgumentNullException.ThrowIfNull(spawn);

        if (!catalog.TryRead(map, out var data, out _))
        {
            return spawn;
        }

        var placement = data.Spawns.SelectMany(set => set.Placements).MinBy(point => Distance(point, spawn));
        var near = placement is not null && Distance(placement, spawn) <= SpawnReach ? Lift(placement) with
        {
            X = spawn.X,
            Z = spawn.Z,
        } : spawn;
        var node = BotPathfindingService.NodeAt(data.Walk, near);
        if (node < 0)
        {
            return near;
        }

        var floor = Lift(data.Walk.PositionOf(node));
        return data.Walk.ColumnAt(spawn.X, spawn.Z) == data.Walk.ColumnOf(node) ? near with { Y = floor.Y } : floor;
    }

    /// <summary>
    /// A point beside a bot, across its line to the enemy, that it can walk to in a
    /// straight line and still see the enemy from.
    /// </summary>
    /// <param name="map">The round's map.</param>
    /// <param name="from">Where the bot is, at body height.</param>
    /// <param name="enemy">The point it keeps in sight.</param>
    /// <param name="eyeHeight">Its eye's height over its body position.</param>
    /// <returns>The point, or <c>null</c> when no side has room.</returns>
    public BotPosition? ChooseStrafe(int map, BotPosition from, BotPosition enemy, float eyeHeight)
    {
        if (!catalog.TryRead(map, out var data, out _))
        {
            return null;
        }

        var grid = data.Walk;
        var start = BotPathfindingService.NodeAt(grid, from, radius: 2);
        if (start < 0)
        {
            return null;
        }

        var deltaX = enemy.X - from.X;
        var deltaZ = enemy.Z - from.Z;
        var length = MathF.Max(1f, MathF.Sqrt((deltaX * deltaX) + (deltaZ * deltaZ)));
        var side = Random.Shared.Next(2) == 0 ? 1f : -1f;
        for (var attempt = 0; attempt < 4; attempt++, side = -side)
        {
            var reach = 500f + (Random.Shared.NextSingle() * 700f);
            var x = from.X + (-deltaZ / length * reach * side);
            var z = from.Z + (deltaX / length * reach * side);
            var arrival = BotRouteUtils.WalkStraight(grid, start, x, z, out _);
            if (arrival < 0)
            {
                continue;
            }

            var point = new BotPosition(x, grid.Heights[arrival] + BotPathfindingService.BodyAboveFloor, z);
            if (BotLineOfSightUtils.IsClear(data.Sight, point with { Y = point.Y + eyeHeight }, enemy))
            {
                return point;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether nothing that stops a bullet lies between two points on a map. A map
    /// with no data answers <c>true</c>, so a bot on it still fights.
    /// </summary>
    /// <param name="map">The round's map.</param>
    /// <param name="from">Where the line starts.</param>
    /// <param name="to">Where it ends.</param>
    /// <returns><c>true</c> when the line is clear.</returns>
    public bool CanSee(int map, BotPosition from, BotPosition to) =>
        !catalog.TryRead(map, out var data, out _) || BotLineOfSightUtils.IsClear(data.Sight, from, to);

    /// <summary>
    /// The floor a body walking at a point stands on, near the floor it stood on
    /// last, or <c>null</c> when the map has no data or the column no level there.
    /// </summary>
    /// <param name="map">The round's map.</param>
    /// <param name="x">Stage <c>x</c>.</param>
    /// <param name="z">Stage <c>z</c>.</param>
    /// <param name="bodyHeight">The body's height before the step.</param>
    /// <returns>The body height at that point.</returns>
    public float? BodyHeightAt(int map, float x, float z, float bodyHeight) =>
        catalog.TryRead(map, out var data, out _)
            && BotPathfindingService.FloorAt(data.Walk, x, z, bodyHeight - BotPathfindingService.BodyAboveFloor) is { } floor
            ? floor + BotPathfindingService.BodyAboveFloor
            : null;

    /// <summary>Whether a bot may set out from one level for another on its patrol.</summary>
    private static bool CanPatrol(BotGroundReach ground, int from, int to) =>
        ground.PieceOf(to) == ground.PieceOf(from)
        || (ground.PieceOf(to) == ground.MainPiece && ground.Reaches(from, to));

    /// <summary>A floor point lifted to body height.</summary>
    private static BotPosition Lift(BotPosition floor) => floor with { Y = floor.Y + BotPathfindingService.BodyAboveFloor };

    private static float Distance(BotPosition left, BotPosition right)
    {
        var x = left.X - right.X;
        var z = left.Z - right.Z;
        return MathF.Sqrt((x * x) + (z * z));
    }
}
