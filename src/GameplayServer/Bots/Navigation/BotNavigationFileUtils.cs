using System.IO.Compression;
using System.Text;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The binary file one stage's bot navigation data is shipped in: a
/// <c>.botnav</c> under <c>src/GameplayServer/Bots/Data</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Layout.</b> The whole file is one GZip stream; inside it everything is
/// little-endian:
/// </para>
/// <code>
/// "MGO2BNV1"                       magic
/// u8 length, ASCII                 stage name
/// 6 × f32                          bounds: min x, y, z, max x, y, z
/// u8 families, then per family:    u8 family, u16 count, count × (3 × f32)
/// walk grid:   f32 cell, f32 origin x, f32 origin z, u16 width, u16 depth,
///              width × depth × u8   floor levels per column (z-major),
///              nodes × i16          floor height, as the change from the node before,
///              nodes × u32          links, four bits per direction,
///              nodes × u8           flags
/// sight grid:  f32 cell, f32 origin x, f32 origin z, u16 width, u16 depth,
///              width × depth × u8   spans per column,
///              spans × i16          span bottoms, each as the change from the one before,
///              spans × i16          span heights, top less bottom
/// </code>
/// <para>
/// Heights are stored as <c>i16</c> in units of <see cref="HeightScale"/>, which
/// covers ±131 000 stage units at a resolution finer than any step a body takes,
/// and runs of heights as differences, because neighbouring columns stand at
/// nearly the same height and the differences compress far better.
/// Arrays are written field by field rather than node by node, so the
/// compressor sees long runs of like values.
/// </para>
/// <para>
/// <b>A file that does not hold together is refused</b>: a wrong magic, a level
/// count above <see cref="BotWalkGrid.MaximumLevels"/> or a stream that ends
/// early is a build fault, not a smaller map.
/// </para>
/// </remarks>
public static class BotNavigationFileUtils
{
    /// <summary>File extension of a stage's navigation data.</summary>
    public const string Extension = ".botnav";

    /// <summary>Prefix of the embedded resource names, followed by the stage name.</summary>
    public const string ResourcePrefix = "botnav/";

    /// <summary>Stage units per stored height step.</summary>
    public const float HeightScale = 4f;

    private static readonly byte[] Magic = "MGO2BNV2"u8.ToArray();

    /// <summary>Opens the data this assembly ships for a stage, or <c>null</c>.</summary>
    /// <param name="stage">Stage name, such as <c>n007a</c>.</param>
    /// <returns>The stream, or <c>null</c> when the build carries none.</returns>
    public static Stream? OpenEmbedded(string stage) =>
        typeof(BotNavigationFileUtils).Assembly.GetManifestResourceStream(
            ResourcePrefix + stage.ToLowerInvariant());

    /// <summary>Writes one stage's data.</summary>
    /// <param name="stream">Where to write.</param>
    /// <param name="map">The stage's data.</param>
    public static void Write(Stream stream, BotNavigationMap map)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(map);

        using var compressed = new GZipStream(stream, CompressionLevel.SmallestSize, leaveOpen: true);
        using var writer = new BinaryWriter(compressed, Encoding.ASCII, leaveOpen: true);

        writer.Write(Magic);
        var name = Encoding.ASCII.GetBytes(map.Stage);
        writer.Write((byte)name.Length);
        writer.Write(name);

        var bounds = map.Bounds;
        foreach (var value in new[] { bounds.MinX, bounds.MinY, bounds.MinZ, bounds.MaxX, bounds.MaxY, bounds.MaxZ })
        {
            writer.Write(value);
        }

        writer.Write((byte)map.Spawns.Count);
        foreach (var set in map.Spawns)
        {
            writer.Write((byte)set.Family);
            writer.Write((ushort)set.Placements.Count);
            foreach (var point in set.Placements)
            {
                writer.Write(point.X);
                writer.Write(point.Y);
                writer.Write(point.Z);
            }
        }

        var walk = map.Walk;
        WriteGridHeader(writer, walk.CellSize, walk.OriginX, walk.OriginZ, walk.Width, walk.Depth);
        WriteCounts(writer, walk.ColumnStart);
        WriteDeltas(writer, walk.Heights);

        foreach (var link in walk.Links)
        {
            writer.Write(link);
        }

        writer.Write(walk.Flags);
        writer.Write(walk.Hops.Count);
        foreach (var hop in walk.Hops)
        {
            writer.Write(hop.From);
            writer.Write(hop.To);
            writer.Write(ToStored(hop.Crest));
        }

        var sight = map.Sight;
        WriteGridHeader(writer, sight.CellSize, sight.OriginX, sight.OriginZ, sight.Width, sight.Depth);
        WriteCounts(writer, sight.ColumnStart);
        WriteDeltas(writer, sight.Bottoms);
        for (var span = 0; span < sight.Tops.Length; span++)
        {
            writer.Write((short)(ToStored(sight.Tops[span]) - ToStored(sight.Bottoms[span])));
        }
    }

    /// <summary>Reads one stage's data.</summary>
    /// <param name="stream">The file's contents.</param>
    /// <returns>The stage's data.</returns>
    /// <exception cref="InvalidDataException">The file is not one this server writes.</exception>
    public static BotNavigationMap Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        using var decompressed = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
        using var reader = new BinaryReader(decompressed, Encoding.ASCII, leaveOpen: true);

        try
        {
            if (!reader.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic))
            {
                throw new InvalidDataException("The file is not bot navigation data: its magic is wrong.");
            }

            var stage = Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadByte()));
            var bounds = new StageBounds(
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle());

            var families = reader.ReadByte();
            var spawns = new List<StageSpawnSet>(families);
            for (var family = 0; family < families; family++)
            {
                var kind = (StageSpawnFamily)reader.ReadByte();
                var count = reader.ReadUInt16();
                var points = new List<BotPosition>(count);
                for (var index = 0; index < count; index++)
                {
                    points.Add(new BotPosition(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()));
                }

                spawns.Add(new StageSpawnSet(kind, points));
            }

            var (walkCell, walkX, walkZ, walkWidth, walkDepth) = ReadGridHeader(reader);
            var walkStart = ReadCounts(reader, walkWidth * walkDepth, BotWalkGrid.MaximumLevels);
            var nodes = walkStart[^1];
            var heights = ReadDeltas(reader, nodes);

            var links = new uint[nodes];
            for (var node = 0; node < nodes; node++)
            {
                links[node] = reader.ReadUInt32();
            }

            var flags = ReadExactly(reader, nodes);
            var hops = new List<BotWalkHop>();
            for (var remaining = reader.ReadInt32(); remaining > 0; remaining--)
            {
                hops.Add(new BotWalkHop(reader.ReadInt32(), reader.ReadInt32(), FromStored(reader.ReadInt16())));
            }

            var walk = new BotWalkGrid(walkCell, walkX, walkZ, walkWidth, walkDepth, walkStart, heights, links, flags, hops);

            var (sightCell, sightX, sightZ, sightWidth, sightDepth) = ReadGridHeader(reader);
            var sightStart = ReadCounts(reader, sightWidth * sightDepth, byte.MaxValue);
            var spans = sightStart[^1];
            var bottoms = ReadDeltas(reader, spans);
            var tops = new float[spans];
            for (var span = 0; span < spans; span++)
            {
                tops[span] = bottoms[span] + FromStored(reader.ReadInt16());
            }

            var sight = new BotSightGrid(sightCell, sightX, sightZ, sightWidth, sightDepth, sightStart, bottoms, tops);
            return new BotNavigationMap(stage, bounds, spawns, walk, sight);
        }
        catch (EndOfStreamException exception)
        {
            throw new InvalidDataException("The bot navigation data ends inside a record.", exception);
        }
    }

    private static void WriteGridHeader(BinaryWriter writer, float cell, float originX, float originZ, int width, int depth)
    {
        writer.Write(cell);
        writer.Write(originX);
        writer.Write(originZ);
        writer.Write(checked((ushort)width));
        writer.Write(checked((ushort)depth));
    }

    private static (float Cell, float OriginX, float OriginZ, int Width, int Depth) ReadGridHeader(BinaryReader reader)
    {
        var cell = reader.ReadSingle();
        var originX = reader.ReadSingle();
        var originZ = reader.ReadSingle();
        var width = reader.ReadUInt16();
        var depth = reader.ReadUInt16();
        if (!(cell > 0f) || !float.IsFinite(originX) || !float.IsFinite(originZ))
        {
            throw new InvalidDataException("A grid in the bot navigation data states no usable cell.");
        }

        return (cell, originX, originZ, width, depth);
    }

    private static void WriteCounts(BinaryWriter writer, int[] columnStart)
    {
        for (var column = 0; column + 1 < columnStart.Length; column++)
        {
            writer.Write(checked((byte)(columnStart[column + 1] - columnStart[column])));
        }
    }

    private static int[] ReadCounts(BinaryReader reader, int columns, int maximum)
    {
        var counts = ReadExactly(reader, columns);
        var start = new int[columns + 1];
        for (var column = 0; column < columns; column++)
        {
            if (counts[column] > maximum)
            {
                throw new InvalidDataException(
                    $"A column of the bot navigation data states {counts[column]} entries, more than {maximum}.");
            }

            start[column + 1] = start[column] + counts[column];
        }

        return start;
    }

    private static byte[] ReadExactly(BinaryReader reader, int count)
    {
        var bytes = reader.ReadBytes(count);
        return bytes.Length == count
            ? bytes
            : throw new EndOfStreamException();
    }

    /// <summary>Writes heights as each one's difference from the one before, in stored units.</summary>
    private static void WriteDeltas(BinaryWriter writer, float[] heights)
    {
        short previous = 0;
        foreach (var height in heights)
        {
            var stored = ToStored(height);
            writer.Write((short)(stored - previous));
            previous = stored;
        }
    }

    /// <summary>Reads heights written by <see cref="WriteDeltas"/>.</summary>
    private static float[] ReadDeltas(BinaryReader reader, int count)
    {
        var heights = new float[count];
        short stored = 0;
        for (var index = 0; index < count; index++)
        {
            stored = (short)(stored + reader.ReadInt16());
            heights[index] = FromStored(stored);
        }

        return heights;
    }

    private static short ToStored(float height) =>
        (short)Math.Clamp(MathF.Round(height / HeightScale), short.MinValue, short.MaxValue);

    private static float FromStored(short stored) => stored * HeightScale;
}
