using System.Text.Json.Serialization;

namespace Mgo2Server.GameplayServer.Match;

/// <summary>One of a stage's own spawn markers, as its GEOM places it.</summary>
/// <param name="Heading">The way the player faces, a signed sixteen-bit turn.</param>
/// <param name="X">First coordinate.</param>
/// <param name="Y">Height of the ground.</param>
/// <param name="Z">Third coordinate.</param>
/// <remarks>
/// The constructor is named to the reader because a struct has an empty one too, which would
/// take a marker with a coordinate missing as one at zero.
/// </remarks>
[method: JsonConstructor]
public readonly record struct SpawnMarker(short Heading, int X, int Y, int Z)
{
    /// <summary>The marker as an entry states it, at the height a body is placed at.</summary>
    /// <returns>The entry point.</returns>
    public MapEntryPoint ToEntryPoint() => new(Heading, X, Y + MapEntryPoint.HeightLift, Z);
}

/// <summary>Where one side of a rule spawns.</summary>
/// <param name="Initial">The markers a round starts on, in the order the host deals them.</param>
/// <param name="Respawn">The markers after a death, or <c>null</c> when they are the initial ones.</param>
public sealed record SideSpawns(IReadOnlyList<SpawnMarker> Initial, IReadOnlyList<SpawnMarker>? Respawn = null);

/// <summary>Where the two sides of a rule spawn. Team 0 holds side A until the sides swap.</summary>
/// <param name="SideA">The attackers' markers.</param>
/// <param name="SideB">The defenders' markers.</param>
public sealed record RuleSpawns(SideSpawns SideA, SideSpawns SideB);

/// <summary>Where Sneaking's two unique characters enter.</summary>
/// <param name="Snake">Snake's markers.</param>
/// <param name="MarkTwo">Metal Gear Mk. II's markers.</param>
public sealed record SneakingSpawns(IReadOnlyList<SpawnMarker> Snake, IReadOnlyList<SpawnMarker> MarkTwo);

/// <summary>Every spawn marker of one stage: a file of <c>Match/Data/Spawns</c>.</summary>
/// <param name="Map">Map id from a rotation triple.</param>
/// <param name="Stage">Stage name, such as <c>n007a</c>, which is also the file's name.</param>
/// <param name="Deathmatch">Deathmatch's markers, shared by both sides.</param>
/// <param name="StealthDeathmatch">Stealth Deathmatch's markers, shared by both sides.</param>
/// <param name="SneakingCapture">Sneaking Capture's markers, shared by both sides.</param>
/// <param name="TeamDeathmatch">Team Deathmatch's markers, which Sneaking's two teams use too.</param>
/// <param name="Rescue">Rescue's markers.</param>
/// <param name="Capture">Capture's markers.</param>
/// <param name="Base">Base's markers.</param>
/// <param name="Bomb">Bomb's markers.</param>
/// <param name="TeamSneaking">Team Sneaking's markers.</param>
/// <param name="Interval">Interval's markers.</param>
/// <param name="Race">Race's markers.</param>
/// <param name="Sneaking">The markers of Sneaking's Snake and Mk. II.</param>
public sealed record StageSpawns(
    int Map,
    string Stage,
    IReadOnlyList<SpawnMarker> Deathmatch,
    IReadOnlyList<SpawnMarker> StealthDeathmatch,
    IReadOnlyList<SpawnMarker> SneakingCapture,
    RuleSpawns TeamDeathmatch,
    RuleSpawns Rescue,
    RuleSpawns Capture,
    RuleSpawns Base,
    RuleSpawns Bomb,
    RuleSpawns TeamSneaking,
    RuleSpawns Interval,
    RuleSpawns Race,
    SneakingSpawns Sneaking);
