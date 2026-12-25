namespace Mgo2Server.GameplayServer.Match;

/// <summary>
/// The point a stage's aim and impact points are written from, in stage units.
/// </summary>
/// <param name="X">Stage <c>x</c>.</param>
/// <param name="Y">Stage height.</param>
/// <param name="Z">Stage <c>z</c>.</param>
public readonly record struct StageOrigin(float X, float Y, float Z);
