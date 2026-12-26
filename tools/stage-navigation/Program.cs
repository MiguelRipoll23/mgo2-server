using System.Diagnostics;
using Mgo2Server.GameplayServer.Bots;

// Extracts what bots need from the client's stages and writes one binary file per
// stage: the placements its modes name, the ground a body can walk (from the
// stage's body collision) and what stops a bullet (from its bullet collision).
// The server embeds the files, so a run needs no stage files, and no triangle of
// a stage is ever written.

var stageDirectory = args.ElementAtOrDefault(0)
    ?? "/Users/miguel/Documents/Metal Gear Online 2/game/stage";
var dictionaryPath = args.ElementAtOrDefault(1) ?? ".gametools/Haven/dictionary.txt";
var outputDirectory = args.ElementAtOrDefault(2) ?? "src/GameplayServer/Bots/Data";
var only = args.Skip(3).ToHashSet(StringComparer.OrdinalIgnoreCase);

if (!Directory.Exists(stageDirectory))
{
    Console.Error.WriteLine($"The stage directory '{stageDirectory}' does not exist.");
    return 1;
}

var names = LoadNames(dictionaryPath);
Console.WriteLine($"Read {names.Count} name(s) from '{dictionaryPath}'.");
Directory.CreateDirectory(outputDirectory);

var written = 0;
foreach (var directory in Directory.EnumerateDirectories(stageDirectory).Order(StringComparer.Ordinal))
{
    var stage = Path.GetFileName(directory);
    // A stage's GEOM is named after it, except where the directory holds one GEOM
    // under another name (sm_dd keeps n021a.geom, sm_ll n019a.geom).
    var path = Path.Combine(directory, stage + ".geom");
    if (!File.Exists(path) && Directory.GetFiles(directory, "*.geom") is [var single])
    {
        path = single;
    }

    if (!File.Exists(path) || (only.Count > 0 && !only.Contains(stage)))
    {
        continue;
    }

    try
    {
        var clock = Stopwatch.StartNew();
        var bytes = File.ReadAllBytes(path);
        var geometry = StageGeomFileUtils.Read(bytes, path);
        var triangles = StageCollisionFileUtils.Read(bytes, path);
        var spawns = Families(geometry, names);
        var anchors = spawns.SelectMany(set => set.Placements).ToList();
        if (anchors.Count == 0)
        {
            Console.WriteLine($"{stage}: skipped, the stage names no placement to walk from.");
            continue;
        }

        var bounds = Bounds(geometry, anchors, triangles);
        var walk = StageWalkGridBuilderUtils.BuildWalk(bounds, triangles, anchors);
        if (walk.NodeCount == 0)
        {
            Console.WriteLine($"{stage}: skipped, no placement stands on walkable ground.");
            continue;
        }

        var sight = StageWalkGridBuilderUtils.BuildSight(bounds, triangles);
        var map = new BotNavigationMap(stage, bounds, spawns, walk, sight);
        var output = Path.Combine(outputDirectory, stage + BotNavigationFileUtils.Extension);
        using (var stream = File.Create(output))
        {
            BotNavigationFileUtils.Write(stream, map);
        }

        written++;
        Console.WriteLine(
            $"{stage}: {triangles.Count} triangle(s) -> {walk.NodeCount} floor level(s) over "
            + $"{walk.Width}x{walk.Depth} columns, {walk.Hops.Count} hop(s), {sight.Bottoms.Length} sight span(s), "
            + $"{new FileInfo(output).Length} bytes, {clock.ElapsedMilliseconds} ms");
    }
    catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException)
    {
        Console.WriteLine($"{stage}: skipped ({exception.GetType().Name}: {exception.Message})");
    }
}

Console.WriteLine($"Wrote {written} stage(s) to '{Path.GetFullPath(outputDirectory)}'.");
return 0;

static Dictionary<uint, string> LoadNames(string path)
{
    var names = new Dictionary<uint, string>();
    if (!File.Exists(path))
    {
        Console.Error.WriteLine(
            $"The dictionary '{path}' does not exist; no placement can be named, so no stage can be anchored.");
        return names;
    }

    foreach (var line in File.ReadLines(path))
    {
        var name = line.Trim();
        if (name.Length > 0)
        {
            names[StageNameHashUtils.Hash(name)] = name;
        }
    }

    return names;
}

// The box the grids cover: the stage's own bounds markers joined with every
// placement it names, with a margin, and never wider than its collision reaches.
static StageBounds Bounds(StageGeomFile geometry, List<BotPosition> anchors, List<StageTriangle> triangles)
{
    const float margin = 4000f;
    var minX = anchors.Min(point => point.X) - margin;
    var maxX = anchors.Max(point => point.X) + margin;
    var minZ = anchors.Min(point => point.Z) - margin;
    var maxZ = anchors.Max(point => point.Z) + margin;
    if (geometry.DeclaredBounds() is { } declared)
    {
        minX = MathF.Min(minX, declared.MinX);
        maxX = MathF.Max(maxX, declared.MaxX);
        minZ = MathF.Min(minZ, declared.MinZ);
        maxZ = MathF.Max(maxZ, declared.MaxZ);
    }

    var body = triangles.Where(triangle => (triangle.Attribute & StageWalkGridBuilderUtils.PlayerBit) != 0)
        .SelectMany(triangle => new[] { triangle.A, triangle.B, triangle.C })
        .ToList();
    if (body.Count > 0)
    {
        minX = MathF.Max(minX, body.Min(point => point.X));
        maxX = MathF.Min(maxX, body.Max(point => point.X));
        minZ = MathF.Max(minZ, body.Min(point => point.Z));
        maxZ = MathF.Min(maxZ, body.Max(point => point.Z));
    }

    var minY = body.Count > 0 ? body.Min(point => point.Y) : anchors.Min(point => point.Y);
    var maxY = body.Count > 0 ? body.Max(point => point.Y) : anchors.Max(point => point.Y);
    return new StageBounds(minX, minY, minZ, maxX, maxY, maxZ);
}

static List<StageSpawnSet> Families(
    StageGeomFile geometry,
    IReadOnlyDictionary<uint, string> names)
{
    var placements = new Dictionary<StageSpawnFamily, List<BotPosition>>();
    // A position is kept once per family: two modes may share a point, and each still
    // needs it (Nuclear Nival places team deathmatch on other modes' points).
    var seen = new HashSet<(StageSpawnFamily Family, float X, float Y, float Z)>();

    foreach (var effect in geometry.Effects)
    {
        if (effect.Depth == 0 || !names.TryGetValue(effect.NameHash, out var name))
        {
            continue;
        }

        var family = FamilyOf(name);
        if (family is null || !seen.Add((family.Value, effect.X, effect.Y, effect.Z)))
        {
            continue;
        }

        if (!placements.TryGetValue(family.Value, out var points))
        {
            points = [];
            placements[family.Value] = points;
        }

        points.Add(new BotPosition(effect.X, effect.Y, effect.Z));
    }

    return
    [
        .. placements
            .OrderBy(entry => entry.Key)
            .Select(entry => new StageSpawnSet(entry.Key, entry.Value)),
    ];
}

// The families are the stages' own names, read through Haven's dictionary: a
// placement is a point of a mode's spawn set, and the minimap twin is not one.
static StageSpawnFamily? FamilyOf(string name)
{
    if (name.StartsWith("PRP_MINI_", StringComparison.Ordinal))
    {
        return null;
    }

    if (name.Contains("RESCUE", StringComparison.Ordinal))
    {
        return StageSpawnFamily.Rescue;
    }

    if (name.Contains("SNEAKING", StringComparison.Ordinal))
    {
        return StageSpawnFamily.Sneaking;
    }

    // The home gate is the family the room's own player entry is written from: one
    // side is A01..A16 and the other B01..B16, and a map's measured spawn lands on
    // one of each (Blood Bath's room entry is exactly A01 and B01).
    if (name.StartsWith("PRP_HOMEGATE_A", StringComparison.Ordinal))
    {
        return StageSpawnFamily.HomeGateA;
    }

    if (name.StartsWith("PRP_HOMEGATE_B", StringComparison.Ordinal))
    {
        return StageSpawnFamily.HomeGateB;
    }

    if (name.Contains("HOMEBASE", StringComparison.Ordinal))
    {
        return StageSpawnFamily.Base;
    }

    if (name.Contains("BOMB", StringComparison.Ordinal))
    {
        return StageSpawnFamily.Bomb;
    }

    if (name.Contains("TEAM_DEATHMATCH", StringComparison.Ordinal))
    {
        return StageSpawnFamily.TeamDeathmatch;
    }

    if (name.Contains("DEATHMATCH", StringComparison.Ordinal))
    {
        return StageSpawnFamily.Deathmatch;
    }

    if (name.Contains("CAP", StringComparison.Ordinal))
    {
        return StageSpawnFamily.Capture;
    }

    return null;
}
