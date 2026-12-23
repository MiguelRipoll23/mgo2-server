namespace Mgo2Server.GameplayServer.Rules;

/// <summary>What a hit on a sneaker counts as (<see cref="SneakingDiscoveryService"/>).</summary>
public enum SneakingDiscovery
{
    /// <summary>The sneaker was already discovered.</summary>
    None,

    /// <summary>A new discovery.</summary>
    Spotted,

    /// <summary>The first discovery of Snake's current life.</summary>
    FirstOfLife,
}
