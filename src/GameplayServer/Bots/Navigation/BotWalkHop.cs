namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// A way between two floor levels that no step joins: a ledge climbed, a low wall
/// vaulted or a drop taken.
/// </summary>
/// <remarks>
/// It is one way. A body drops from a roof it cannot climb back to, so the way up, where
/// there is one, is a hop of its own.
/// </remarks>
/// <param name="From">The level it leaves.</param>
/// <param name="To">The level it lands on.</param>
/// <param name="Crest">The highest floor the body passes over between the two.</param>
public readonly record struct BotWalkHop(int From, int To, float Crest);
