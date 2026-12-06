namespace Mgo2Server.Http.Coordination;

/// <summary>
/// A destination of the global player count of the deployment. The Discord
/// integration is one.
/// </summary>
/// <remarks>
/// The observers are told about a total rather than asked for one, so a
/// destination that is slow or unavailable cannot hold up the coordination
/// stream of a lobby. Every call is expected to report its own failures instead
/// of throwing them into the coordinator.
/// </remarks>
public interface IPlayerPresenceObserver
{
    /// <summary>
    /// Reports the total of connected players across every lobby, whatever
    /// moved it: a character that connected or disconnected, or a whole lobby
    /// that went away.
    /// </summary>
    /// <param name="totalPlayers">Total after the change.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    Task PlayerTotalChangedAsync(int totalPlayers, CancellationToken cancellationToken);
}
