using System.Buffers.Binary;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Reads the collision triangles of a stage's GEOM: every polygon of every block
/// the stage's spatial groups and placed references hold, with the attribute word
/// of the primitive it belongs to.
/// </summary>
/// <remarks>
/// <para>
/// <b>The layout is Haven's.</b> A group's block table starts at its block offset
/// and holds <c>(HeadSize - (BlockOffset - DataOffset)) / 32</c> blocks of 32
/// bytes (<c>Formats/Geo/GeomFile.cs</c>, <c>LoadGroups</c>); a block names a
/// face run and a vertex run by absolute offset (<c>GeoBlock.cs</c>). A face run
/// is <c>GeomCount</c> primitives, each a 32-byte header and its elements
/// (<c>Geom.cs</c>); only the polygon primitive carries triangles, and the others
/// are skipped by their own sizes. A polygon is four one-byte vertex indices and a
/// byte of high bits (<c>GeomUtils.FaceBitCalculation</c>), drawn as two
/// triangles; a vertex run is four headers, a base point and the points, all
/// <c>Vector4</c> (<c>GeoVertexHeader.cs</c>, <c>GeomMeshDecoder.cs</c>).
/// </para>
/// <para>
/// <b>Only the extractor reads this.</b> The triangles are reduced to walkable
/// cells and solid spans before anything is written, so the server never carries
/// the stage's geometry.
/// </para>
/// </remarks>
public static class StageCollisionFileUtils
{
    private const int BlockSize = 32;
    private const int PrimitiveHeaderSize = 32;
    private const int ReferenceSize = 0x70;
    private const ushort ReferencesChunkType = 1;
    private const int MaximumBlocksPerGroup = 1 << 20;
    private const int MaximumVertices = 1 << 16;

    /// <summary>Reads every collision triangle a stage's GEOM holds.</summary>
    /// <param name="bytes">The file's contents.</param>
    /// <param name="source">Where the bytes came from, for a refusal to name.</param>
    /// <returns>The triangles, in stage units.</returns>
    public static List<StageTriangle> Read(ReadOnlySpan<byte> bytes, string source = "")
    {
        var chunkCount = BinaryPrimitives.ReadInt32LittleEndian(bytes[8..]);
        var chunks = new Dictionary<ushort, (int Size, int Offset)>();
        for (var index = 0; index < chunkCount; index++)
        {
            var cursor = StageGeomFileUtils.HeaderSize + (index * StageGeomFileUtils.ChunkEntrySize);
            chunks[BinaryPrimitives.ReadUInt16LittleEndian(bytes[cursor..])] = (
                BinaryPrimitives.ReadInt32LittleEndian(bytes[(cursor + 4)..]),
                BinaryPrimitives.ReadInt32LittleEndian(bytes[(cursor + 8)..]));
        }

        var triangles = new List<StageTriangle>();
        var seen = new HashSet<int>();

        if (chunks.TryGetValue(StageGeomFileUtils.GroupChunkType, out var groupChunk))
        {
            foreach (var blockOffset in GroupBlocks(bytes, groupChunk.Offset, source))
            {
                if (seen.Add(blockOffset))
                {
                    ReadBlock(bytes, blockOffset, triangles, source);
                }
            }
        }

        if (chunks.TryGetValue(ReferencesChunkType, out var referenceChunk))
        {
            foreach (var blockOffset in ReferenceBlocks(bytes, referenceChunk.Offset, referenceChunk.Size))
            {
                if (seen.Add(blockOffset))
                {
                    var first = triangles.Count;
                    ReadBlock(bytes, blockOffset, triangles, source);
                    for (var index = first; index < triangles.Count; index++)
                    {
                        triangles[index] = triangles[index] with { IsPlaced = true };
                    }
                }
            }
        }

        return triangles;
    }

    /// <summary>The offset of every block the stage's groups list.</summary>
    private static List<int> GroupBlocks(ReadOnlySpan<byte> bytes, int offset, string source)
    {
        var blocks = new List<int>();
        for (var group = 0; group < 4096; group++)
        {
            var start = offset + (group * StageGeomFileUtils.GroupSize);
            if (start + StageGeomFileUtils.GroupSize > bytes.Length)
            {
                throw new InvalidDataException($"GEOM '{source}' ends inside its group run.");
            }

            var headSize = BinaryPrimitives.ReadInt32LittleEndian(bytes[(start + 44)..]);
            var flag = BinaryPrimitives.ReadInt32LittleEndian(bytes[(start + 48)..]);
            var dataOffset = BinaryPrimitives.ReadInt32LittleEndian(bytes[(start + 56)..]);
            var blockOffset = BinaryPrimitives.ReadInt32LittleEndian(bytes[(start + 60)..]);
            var count = (headSize - (blockOffset - dataOffset)) / BlockSize;

            for (var index = 0; index < count && index < MaximumBlocksPerGroup; index++)
            {
                var block = blockOffset + (index * BlockSize);
                if (block > 0 && block + BlockSize <= bytes.Length)
                {
                    blocks.Add(block);
                }
            }

            if (flag == 1)
            {
                break;
            }
        }

        return blocks;
    }

    /// <summary>The offset of every block a placed reference holds.</summary>
    /// <remarks>
    /// A reference whose own box covers the stage's origin is a model the stage's script
    /// sets out elsewhere (<see cref="IsTemplate"/>), so its blocks are left out.
    /// A reference's blocks follow one another, and a block that is not flagged
    /// <c>0x10</c> carries a material header behind it (<c>LoadReferences</c>);
    /// that header's length is its first word of entries, four bytes each, after a
    /// four-byte count.
    /// </remarks>
    private static List<int> ReferenceBlocks(ReadOnlySpan<byte> bytes, int offset, int size)
    {
        var blocks = new List<int>();
        for (var cursor = offset; cursor + ReferenceSize <= offset + size + ReferenceSize
            && cursor + ReferenceSize <= bytes.Length; cursor += ReferenceSize)
        {
            var blockCount = BinaryPrimitives.ReadUInt16LittleEndian(bytes[(cursor + 14)..]);
            if (blockCount == 0)
            {
                break;
            }

            if (IsTemplate(bytes[cursor..]))
            {
                continue;
            }

            var blockOffset = BinaryPrimitives.ReadInt32LittleEndian(bytes[(cursor + 0x68)..]);
            var position = blockOffset;
            for (var index = 0; index < blockCount && position > 0 && position + BlockSize <= bytes.Length; index++)
            {
                blocks.Add(position);
                var flag = bytes[position];
                position += BlockSize;
                if (flag != 0x10)
                {
                    position = SkipMaterialHeader(bytes, position);
                    if (position < 0)
                    {
                        break;
                    }
                }
            }
        }

        return blocks;
    }

    /// <summary>
    /// Whether a reference is a model kept at the origin for the stage's script to set
    /// out, rather than an object that stands where the file puts it.
    /// </summary>
    /// <remarks>
    /// Item boxes, trees, vehicles and sliding doors (<c>COL_ibox_d</c>,
    /// <c>COL_s02a_tree01</c>, <c>COL_s04a31a_slidedoor_a_l</c>) all lie on the origin of
    /// the stages that hold them, on top of one another. Read as they lie, they are a
    /// pile of obstacles in the middle of a stage that has none there.
    /// </remarks>
    /// <param name="reference">The reference's record: its half sizes, then its centre.</param>
    /// <returns><c>true</c> when the object's box covers the origin.</returns>
    private static bool IsTemplate(ReadOnlySpan<byte> reference) =>
        MathF.Abs(BinaryPrimitives.ReadSingleLittleEndian(reference[16..]))
            <= BinaryPrimitives.ReadSingleLittleEndian(reference)
        && MathF.Abs(BinaryPrimitives.ReadSingleLittleEndian(reference[24..]))
            <= BinaryPrimitives.ReadSingleLittleEndian(reference[8..]);

    /// <summary>
    /// Where a reference block's material header ends, which is where the next
    /// block starts (<c>GeoMaterialHeader.cs</c>).
    /// </summary>
    /// <remarks>
    /// The header's first word is four bytes in file order: the material run's
    /// offset and size, then the colour run's, each offset in words from the
    /// header. Each run ends on a zero word, and the stream is left after the last
    /// run read.
    /// </remarks>
    /// <returns>The offset after the header, or -1 when it does not hold together.</returns>
    private static int SkipMaterialHeader(ReadOnlySpan<byte> bytes, int start)
    {
        if (start + 4 > bytes.Length)
        {
            return -1;
        }

        static int Run(ReadOnlySpan<byte> bytes, int start, int offsetWords)
        {
            var at = start + ((offsetWords + 1) * 4);
            for (var guard = 0; guard < 4096 && at + 4 <= bytes.Length; guard++, at += 4)
            {
                if (BinaryPrimitives.ReadUInt32LittleEndian(bytes[at..]) == 0)
                {
                    return at + 4;
                }
            }

            return -1;
        }

        var end = start + 4;
        if (bytes[start + 1] > 0)
        {
            end = Run(bytes, start, bytes[start]);
        }

        if (end >= 0 && bytes[start + 3] > 0)
        {
            end = Run(bytes, start, bytes[start + 2]);
        }

        return end;
    }

    /// <summary>Decodes one block's polygons into triangles.</summary>
    private static void ReadBlock(
        ReadOnlySpan<byte> bytes,
        int block,
        List<StageTriangle> triangles,
        string source)
    {
        var geomCount = bytes[block + 1];
        var vertexOffset = BinaryPrimitives.ReadInt32LittleEndian(bytes[(block + 12)..]);
        var faceOffset = BinaryPrimitives.ReadInt32LittleEndian(bytes[(block + 16)..]);
        if (vertexOffset <= 0 || faceOffset <= 0 || vertexOffset + 16 > bytes.Length || faceOffset >= bytes.Length)
        {
            return;
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(bytes[vertexOffset..]);
        var vertexStart = BinaryPrimitives.ReadInt32LittleEndian(bytes[(vertexOffset + 4)..]);
        var positionStart = BinaryPrimitives.ReadInt32LittleEndian(bytes[(vertexOffset + 12)..]);
        if (length <= 0 || length > MaximumVertices || vertexStart < 0 || vertexStart >= length
            || positionStart < 0 || positionStart >= length
            || vertexOffset + 16 + (length * 16) > bytes.Length)
        {
            return;
        }

        var data = vertexOffset + 16;
        var baseX = BinaryPrimitives.ReadSingleLittleEndian(bytes[(data + (positionStart * 16))..]);
        var baseY = BinaryPrimitives.ReadSingleLittleEndian(bytes[(data + (positionStart * 16) + 4)..]);
        var baseZ = BinaryPrimitives.ReadSingleLittleEndian(bytes[(data + (positionStart * 16) + 8)..]);
        var vertexCount = length - vertexStart;

        static StageVector Vertex(ReadOnlySpan<byte> bytes, int data, int vertexStart, float baseX, float baseY, float baseZ, int index)
        {
            var at = data + ((vertexStart + index) * 16);
            return new StageVector(
                BinaryPrimitives.ReadSingleLittleEndian(bytes[at..]) + baseX,
                BinaryPrimitives.ReadSingleLittleEndian(bytes[(at + 4)..]) + baseY,
                BinaryPrimitives.ReadSingleLittleEndian(bytes[(at + 8)..]) + baseZ);
        }

        var cursor = faceOffset;
        for (var primitive = 0; primitive < geomCount; primitive++)
        {
            if (cursor + PrimitiveHeaderSize > bytes.Length)
            {
                throw new InvalidDataException($"GEOM '{source}' ends inside a primitive at 0x{cursor:X}.");
            }

            // The packed word is little-endian here: its low byte carries the
            // primitive type in its low three bits and its high byte the count.
            // Haven names the bytes in big-endian order (Length, Type, Field002,
            // Field003), which is why its little-endian mode reads these as lines.
            var flag = BinaryPrimitives.ReadUInt32LittleEndian(bytes[cursor..]);
            var count = (int)(flag >> 24);
            var type = (byte)(flag >> 16);
            var field3 = (byte)flag;
            var attribute = BinaryPrimitives.ReadUInt64LittleEndian(bytes[(cursor + 24)..]);
            cursor += PrimitiveHeaderSize;

            switch (flag & 0x7)
            {
                case 0: // dot
                    cursor += count * 32;
                    break;
                case 1: // line
                    cursor += count * 48;
                    break;
                case 2: // polygon
                    for (var index = 0; index < count; index++)
                    {
                        var at = cursor + (index * 8);
                        var high = bytes[at + 4];
                        var a = bytes[at] + ((high & 0x03) << 8);
                        var b = bytes[at + 1] + (((high >> 2) & 0x03) << 8);
                        var c = bytes[at + 2] + (((high >> 4) & 0x03) << 8);
                        var d = bytes[at + 3] + (((high >> 6) & 0x03) << 8);
                        if (a >= vertexCount || b >= vertexCount || c >= vertexCount || d >= vertexCount)
                        {
                            continue;
                        }

                        var polygonAttribute = BinaryPrimitives.ReadUInt16LittleEndian(bytes[(at + 6)..]);
                        Add(triangles, Vertex(bytes, data, vertexStart, baseX, baseY, baseZ, a), Vertex(bytes, data, vertexStart, baseX, baseY, baseZ, b), Vertex(bytes, data, vertexStart, baseX, baseY, baseZ, c), attribute, polygonAttribute);
                        if (d != c)
                        {
                            Add(triangles, Vertex(bytes, data, vertexStart, baseX, baseY, baseZ, a), Vertex(bytes, data, vertexStart, baseX, baseY, baseZ, c), Vertex(bytes, data, vertexStart, baseX, baseY, baseZ, d), attribute, polygonAttribute);
                        }
                    }

                    cursor += count * 8;
                    if (count % 2 == 1)
                    {
                        cursor += 8;
                    }

                    break;
                case 3: // box
                    cursor += count * 96;
                    if (field3 == 0x23)
                    {
                        cursor += 16;
                    }

                    break;
                case 4: // field
                    cursor += 32;
                    if (type != 0 && field3 == 0x24)
                    {
                        cursor += 16;
                    }

                    break;
                case 5: // reference
                    cursor += count * ReferenceSize;
                    break;
                default:
                    return;
            }
        }
    }

    private static void Add(
        List<StageTriangle> triangles,
        StageVector a,
        StageVector b,
        StageVector c,
        ulong attribute,
        ushort polygonAttribute)
    {
        if (!a.IsFinite || !b.IsFinite || !c.IsFinite)
        {
            return;
        }

        triangles.Add(new StageTriangle(a, b, c, attribute, polygonAttribute));
    }
}
