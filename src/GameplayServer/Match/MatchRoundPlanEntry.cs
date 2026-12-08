namespace Mgo2Server.GameplayServer.Match;

/// <summary>
/// One round the room plays: the rotation entry it is played on, that entry's slot in
/// the rotation the client is told, and the stage the round belongs to.
/// </summary>
/// <param name="Entry">The rule, map and options the round is played under.</param>
/// <param name="RotationIndex">The entry's slot in the rotation the client is told.</param>
/// <param name="Stage">The stage the round belongs to, counted from zero.</param>
public sealed record MatchRoundPlanEntry(MatchRotationEntry Entry, int RotationIndex, int Stage);
