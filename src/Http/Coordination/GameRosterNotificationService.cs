using Mgo2Server.Shared.InternalGrpc;
using Mgo2Server.Shared.InternalGrpc.Contracts;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.Http.Coordination;

/// <summary>Hands the room changes of both kinds of server to every observer.</summary>
/// <param name="observers">Destinations of the changes.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class GameRosterNotificationService(
    IEnumerable<IGameRosterObserver> observers,
    ILogger<GameRosterNotificationService> logger)
{
    /// <summary>Applies one message of a coordination stream.</summary>
    /// <param name="notice">Message a server sent.</param>
    public void Apply(GameRosterNotice notice)
    {
        if (GameRosterNoticeUtils.ToChange(notice) is not { } change)
        {
            logger.LogWarning("A server reported an unknown room change {Kind}; ignored", notice.Kind);
            return;
        }

        foreach (var observer in observers)
        {
            observer.GameRosterChanged(change);
        }
    }
}
