using Mgo2Server.GameplayServer.Match;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The bot navigation data this build ships, one embedded <c>.botnav</c> per stage,
/// loaded the first time a map asks for it.
/// </summary>
/// <remarks>
/// <para>
/// <b>It reads the build's own resources and nothing off the disk.</b> The files
/// are written by <c>tools/stage-navigation</c> into
/// <c>src/GameplayServer/Bots/Data</c> and embedded under
/// <see cref="BotNavigationFileUtils.ResourcePrefix"/>, so a host has the ground
/// and the sight lines of every map without a client install. A map id becomes a
/// stage through the room's own table (<see cref="MatchMapUtils.Stage"/>).
/// </para>
/// <para>
/// A stage is loaded once and kept, and so is a refusal: a resource that is
/// missing or does not read is logged once and answered with the same sentence
/// after that.
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class BotNavigationCatalogService(ILogger<BotNavigationCatalogService> logger)
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, (BotNavigationMap? Map, string Reason)> stages =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The navigation data of a map, or why there is none.</summary>
    /// <param name="map">Map, in the replay decoder's numbering.</param>
    /// <param name="data">The map's data, when this returns <c>true</c>.</param>
    /// <param name="reason">Why there is none, when this returns <c>false</c>.</param>
    /// <returns><c>true</c> when the map has data.</returns>
    public bool TryRead(int map, out BotNavigationMap data, out string reason)
    {
        var stage = MatchMapUtils.Stage(map);
        if (stage is null)
        {
            data = null!;
            reason = $"Map {map} is named by no stage, so no navigation data exists for it.";
            return false;
        }

        lock (gate)
        {
            if (!stages.TryGetValue(stage, out var entry))
            {
                entry = Load(stage, map);
                stages[stage] = entry;
            }

            data = entry.Map!;
            reason = entry.Reason;
            return entry.Map is not null;
        }
    }

    /// <summary>Reads one stage's embedded data.</summary>
    private (BotNavigationMap? Map, string Reason) Load(string stage, int map)
    {
        using var stream = BotNavigationFileUtils.OpenEmbedded(stage);
        if (stream is null)
        {
            var missing = $"This build ships no bot navigation data for stage {stage} (map {map}); "
                + "run tools/stage-navigation over the client's stages and rebuild.";
            logger.LogWarning("{Reason}", missing);
            return (null, missing);
        }

        try
        {
            var data = BotNavigationFileUtils.Read(stream);
            logger.LogInformation(
                "Read bot navigation for stage {Stage}: {Levels} floor level(s), {Spans} sight span(s)",
                stage,
                data.Walk.NodeCount,
                data.Sight.Bottoms.Length);
            return (data, string.Empty);
        }
        catch (InvalidDataException exception)
        {
            logger.LogError(exception, "The bot navigation data for stage {Stage} could not be read", stage);
            return (null, $"The bot navigation data for stage {stage} does not read: {exception.Message}");
        }
    }
}
