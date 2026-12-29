using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mgo2Server.GameplayServer.Match;

/// <summary>
/// Reads the spawn files the build embeds: one JSON document per stage under
/// <c>Match/Data/Spawns</c>, written by <c>tools/extract_spawn_points.py</c>.
/// </summary>
/// <remarks>
/// <b>A file that does not hold together is refused.</b> A missing or unknown rule, a list
/// of the wrong length, a name that is not its map's stage and a map stated twice are build
/// faults, and each is reported with the file it is in.
/// </remarks>
public static class StageSpawnFileUtils
{
    /// <summary>Prefix of the embedded resource names, followed by the stage name.</summary>
    public const string ResourcePrefix = "spawns/";

    private const int SharedPoints = 32;
    private const int SidePoints = 16;
    private const int HomeRespawnPoints = 4;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>Reads and checks every stage's file.</summary>
    /// <returns>The stages' spawns by map id.</returns>
    /// <exception cref="InvalidDataException">Thrown when a file is not a stage's spawns.</exception>
    public static FrozenDictionary<int, StageSpawns> ReadEmbedded()
    {
        var stages = new Dictionary<int, StageSpawns>();
        foreach (var resource in typeof(StageSpawnFileUtils).Assembly.GetManifestResourceNames())
        {
            if (!resource.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            {
                continue;
            }

            using var stream = typeof(StageSpawnFileUtils).Assembly.GetManifestResourceStream(resource)!;
            var spawns = Read(stream, resource[ResourcePrefix.Length..]);
            if (!stages.TryAdd(spawns.Map, spawns))
            {
                throw Fault(spawns.Stage, $"map {spawns.Map} is {stages[spawns.Map].Stage}'s already");
            }
        }

        return stages.ToFrozenDictionary();
    }

    /// <summary>Reads and checks one stage's file.</summary>
    /// <param name="stream">The JSON document.</param>
    /// <param name="stage">The stage the file is named after.</param>
    /// <returns>The stage's spawns.</returns>
    /// <exception cref="InvalidDataException">Thrown when the file is not the stage's spawns.</exception>
    public static StageSpawns Read(Stream stream, string stage)
    {
        ArgumentNullException.ThrowIfNull(stream);

        StageSpawns spawns;
        try
        {
            spawns = JsonSerializer.Deserialize<StageSpawns>(stream, Options) ?? throw Fault(stage, "it is empty");
        }
        catch (JsonException exception)
        {
            throw Fault(stage, exception.Message.TrimEnd('.'), exception);
        }

        // A map may have a name and no stage in the table, as Perilous Palace does.
        if (spawns.Stage != stage || (MatchMapUtils.Stage(spawns.Map) ?? stage) != stage)
        {
            throw Fault(stage, $"it states map {spawns.Map} on stage '{spawns.Stage}'");
        }

        foreach (var (name, markers, expected) in ListsOf(spawns))
        {
            if (markers.Count != expected)
            {
                throw Fault(stage, $"{name} has {markers.Count} points and not {expected}");
            }
        }

        return spawns;
    }

    /// <summary>Every list of a stage with the number of markers its script names.</summary>
    private static IEnumerable<(string Name, IReadOnlyList<SpawnMarker> Markers, int Expected)> ListsOf(
        StageSpawns spawns) =>
    [
        (nameof(spawns.Deathmatch), spawns.Deathmatch, SharedPoints),
        (nameof(spawns.StealthDeathmatch), spawns.StealthDeathmatch, SharedPoints),
        (nameof(spawns.SneakingCapture), spawns.SneakingCapture, SharedPoints),
        .. ListsOf(nameof(spawns.TeamDeathmatch), spawns.TeamDeathmatch, SidePoints),
        .. ListsOf(nameof(spawns.Rescue), spawns.Rescue, 0),
        .. ListsOf(nameof(spawns.Capture), spawns.Capture, SidePoints),
        .. ListsOf(nameof(spawns.Base), spawns.Base, HomeRespawnPoints),
        .. ListsOf(nameof(spawns.Bomb), spawns.Bomb, SidePoints),
        .. ListsOf(nameof(spawns.TeamSneaking), spawns.TeamSneaking, 0),
        .. ListsOf(nameof(spawns.Interval), spawns.Interval, SidePoints),
        .. ListsOf(nameof(spawns.Race), spawns.Race, HomeRespawnPoints),
        ("Sneaking Snake", spawns.Sneaking.Snake, SidePoints),
        ("Sneaking MarkTwo", spawns.Sneaking.MarkTwo, SidePoints),
    ];

    private static IEnumerable<(string Name, IReadOnlyList<SpawnMarker> Markers, int Expected)> ListsOf(
        string rule, RuleSpawns spawns, int respawnPoints) =>
    [
        ($"{rule} side A initial", spawns.SideA.Initial, SidePoints),
        ($"{rule} side A respawn", spawns.SideA.Respawn ?? [], respawnPoints),
        ($"{rule} side B initial", spawns.SideB.Initial, SidePoints),
        ($"{rule} side B respawn", spawns.SideB.Respawn ?? [], respawnPoints),
    ];

    private static InvalidDataException Fault(string stage, string reason, Exception? cause = null) =>
        new($"The spawn file of stage '{stage}' is not readable: {reason}.", cause);
}
