namespace Mgo2Server.GameplayServer.Gameplay;

/// <summary>
/// What the state word that opens a position record says: whether the actor is in
/// play, the motion it plays and whether it runs.
/// </summary>
/// <param name="Motion">The motion.</param>
/// <param name="Running">Whether the actor moves at its full gait.</param>
/// <param name="Life">Whether the actor is in play, alive or dead.</param>
public readonly record struct ActorPose(
    ActorMotion Motion,
    bool Running = false,
    ActorLifeState Life = ActorLifeState.Alive);
