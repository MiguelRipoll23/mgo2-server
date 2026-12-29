using Mgo2Server.Shared.Domain.Games;

namespace Mgo2Server.Http.Coordination;

/// <summary>
/// A destination of the room changes the servers report over their coordination streams.
/// The Discord integration is one.
/// </summary>
/// <remarks>
/// The call is made from the stream that carried the change, so an observer queues what it
/// has to do and returns at once.
/// </remarks>
public interface IGameRosterObserver
{
    /// <summary>Takes a change a server reported.</summary>
    /// <param name="change">Change that was written to the database.</param>
    void GameRosterChanged(GameRosterChange change);
}
