namespace Mgo2Server.Shared.Types;

/// <summary>
/// Standing a connection was shown when its event match was decided. The client asks
/// for it again when it comes back from the room, after the match has closed.
/// </summary>
/// <param name="TeamIdentifier">Team the standing is of.</param>
/// <param name="Reward">Reward the result paid the team's run.</param>
/// <param name="Wins">Streak the result modal prints.</param>
public readonly record struct EventReturnStanding(int TeamIdentifier, int Reward, int Wins);
