using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Routes a bot over the walk grid this build ships for the round's stage.
/// </summary>
/// <remarks>
/// <para>
/// <b>The route follows the stage's own floors.</b> It is an A* search over the
/// floor levels <c>tools/stage-navigation</c> cut from the stage's body
/// collision, pulled straight to the corners a body has to turn at
/// (<see cref="BotPathfindingService"/>), so a bot goes round a building rather
/// than through it, up a ramp rather than up a wall, and over a bridge at the
/// bridge's height.
/// </para>
/// <para>
/// <b>It never returns a straight line it did not check.</b> A map with no data,
/// a body off the ground, or a destination no walk reaches is a refusal with
/// the reason, which the caller can act on — a bot that stands still is better
/// than one that walks through a wall.
/// </para>
/// </remarks>
/// <param name="catalog">The build's navigation data.</param>
/// <param name="pathfinding">The route search.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class BotGridNavigationService(
    BotNavigationCatalogService catalog,
    BotPathfindingService pathfinding,
    ILogger<BotGridNavigationService> logger) : IBotNavigationProvider
{
    /// <inheritdoc />
    public BotNavigationResult FindPath(BotNavigationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!catalog.TryRead(request.Map, out var data, out var reason))
        {
            return BotNavigationResult.Unavailable(reason);
        }

        // A bot with no position starts from its own mode's first placement, which
        // is the one point of the map this host can state for it.
        var from = request.From;
        if (from is null)
        {
            if (StageSpawnRuleUtils.Select(data, request.Rule).FirstOrDefault() is not { } placement)
            {
                return BotNavigationResult.Unavailable(
                    $"Stage {data.Stage} states no placement, so a route has no origin.");
            }

            from = placement with { Y = placement.Y + BotPathfindingService.BodyAboveFloor };
        }

        var path = pathfinding.FindPath(data.Walk, from, request.To, out var refusal);
        if (path is null)
        {
            return new BotNavigationResult(BotNavigationStatus.Failed, null, refusal);
        }

        // Trace, not Debug: every bot plans again every second and a half.
        logger.LogTrace(
            "Routed map {Map} over {WaypointCount} waypoint(s) from {FromX},{FromZ} to {ToX},{ToZ}",
            request.Map,
            path.Count,
            from.X,
            from.Z,
            request.To.X,
            request.To.Z);

        return new BotNavigationResult(
            BotNavigationStatus.Succeeded,
            new BotPath(path),
            $"A route of {path.Count} waypoint(s) over stage {data.Stage}'s walk grid.");
    }
}
