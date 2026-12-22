namespace Mgo2Server.GameplayServer.Gameplay;

/// <summary>
/// How high a body is off the floor, which its motion decides
/// (<see cref="ActorMotionUtils.PostureOf"/>).
/// </summary>
public enum ActorPosture : byte
{
    /// <summary>On its feet.</summary>
    Standing,

    /// <summary>On its feet with its head down.</summary>
    Crouched,

    /// <summary>On its stomach.</summary>
    Prone,

    /// <summary>On the floor and not in control of itself, or on its back.</summary>
    Lying,
}
