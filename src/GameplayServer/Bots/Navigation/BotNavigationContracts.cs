namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The seam a bot's route is asked through.
/// </summary>
/// <remarks>
/// <b>One implementation routes over the stage's extracted walk grid</b>
/// (<see cref="BotGridNavigationService"/>); the seam stays so the agent that
/// asks for routes never knows how the ground was read.
/// </remarks>
public interface IBotNavigationProvider
{
    /// <summary>
    /// Routes a request, or says why it cannot.
    /// </summary>
    /// <param name="request">Where the route starts and ends.</param>
    /// <returns>The route, or a refusal that is not a path.</returns>
    BotNavigationResult FindPath(BotNavigationRequest request);
}
