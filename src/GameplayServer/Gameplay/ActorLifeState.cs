namespace Mgo2Server.GameplayServer.Gameplay;

/// <summary>The low three bits of a position record's state word.</summary>
public enum ActorLifeState : byte
{
    /// <summary>Placed at a spawn point and not in play yet: <c>20 00</c>.</summary>
    NotInPlay = 0,

    /// <summary>Alive, a stunned or sleeping body included.</summary>
    Alive = 1,

    /// <summary>Dead: <c>22 1A</c>.</summary>
    Dead = 2,
}
