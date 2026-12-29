using Mgo2Server.Shared.Domain.Games;
using Mgo2Server.Shared.InternalGrpc.Contracts;

namespace Mgo2Server.Shared.InternalGrpc;

/// <summary>Converts a room change to and from the message both coordination streams carry.</summary>
public static class GameRosterNoticeUtils
{
    /// <summary>Builds the message of a change.</summary>
    /// <param name="change">Change to report.</param>
    public static GameRosterNotice ToNotice(GameRosterChange change) => new()
    {
        GameIdentifier = change.GameIdentifier,
        CharacterIdentifier = change.CharacterIdentifier,
        Kind = change.Kind switch
        {
            GameRosterChangeKind.PlayerJoined => GameRosterNotice.Types.Kind.PlayerJoined,
            GameRosterChangeKind.PlayerLeft => GameRosterNotice.Types.Kind.PlayerLeft,
            GameRosterChangeKind.Closed => GameRosterNotice.Types.Kind.Closed,
            _ => GameRosterNotice.Types.Kind.Unspecified,
        },
    };

    /// <summary>Reads the change of a message.</summary>
    /// <param name="notice">Message a server sent.</param>
    /// <returns>The change, or <c>null</c> when this build does not know its kind.</returns>
    public static GameRosterChange? ToChange(GameRosterNotice notice)
    {
        GameRosterChangeKind? kind = notice.Kind switch
        {
            GameRosterNotice.Types.Kind.PlayerJoined => GameRosterChangeKind.PlayerJoined,
            GameRosterNotice.Types.Kind.PlayerLeft => GameRosterChangeKind.PlayerLeft,
            GameRosterNotice.Types.Kind.Closed => GameRosterChangeKind.Closed,
            _ => null,
        };
        return kind is { } known
            ? new GameRosterChange(notice.GameIdentifier, known, notice.CharacterIdentifier)
            : null;
    }
}
