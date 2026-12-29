namespace Mgo2Server.GameplayServer.Combat;

/// <summary>How hard an actor's CQC is on the stamina of whom it holds.</summary>
/// <param name="ChokePerSecond">What a choke takes a second, in the client's points out of 1000.</param>
/// <param name="ThrowPoints">What a throw to the ground takes, in the wire's points out of 250.</param>
/// <param name="SpeedTenths">How fast its holds play, in tenths of the ordinary speed.</param>
public sealed record CqcStrength(int ChokePerSecond, int ThrowPoints, int SpeedTenths);
