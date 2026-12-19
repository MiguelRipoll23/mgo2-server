using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The run's area records: one kind-<c>0x01</c> or kind-<c>0x02</c> record per area the
/// round's rule raises (<see cref="StageAreaUtils"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>A team area</b> (<c>0x78AF50</c>) is the side, the outline byte, the packed centre,
/// a sixteen-bit yaw and a counted list of packed points: twenty bytes for a centre
/// alone, fifty-two with four points. <b>A base area</b> (<c>0x78A3D0</c>) is the index,
/// the base's time byte (<c>0x26</c>: the scripts' <c>-time 19</c>, doubled), the outline
/// byte, the starting owner (none), then the same centre, yaw and points: fifty-four
/// bytes. <c>base-enemy-won-first-round</c> t+7.959 and <c>bomb-rule</c> t+7.642 carry
/// both shapes.
/// </para>
/// <para>
/// A packed position is three signed 21-bit values in a little-endian eight-byte word,
/// x in bits 42–62, y in bits 21–41 and z in bits 0–20 (<c>0x7505B0</c>). The header's
/// own index is the record's place among its kind in the run, which the client takes
/// for the node's counter; the payload's index is the area's.
/// </para>
/// </remarks>
public static class StageAreaRecordBodiesUtils
{
    /// <summary>A base's time byte: <c>-time 19</c>, which the client carries doubled.</summary>
    private const byte BaseTime = 0x26;

    /// <summary>A base's starting owner: nobody.</summary>
    private const byte NoOwner = 0x00;

    /// <summary>Mask of one packed value.</summary>
    private const long PackedMask = 0x1fffff;

    /// <summary>Builds the run's records for some areas, each under its ordinal.</summary>
    /// <param name="areas">The areas, in send order.</param>
    /// <param name="runOrdinals">The run's own values from the roster exchange's counter.</param>
    /// <param name="firstOrdinal">Where in <paramref name="runOrdinals"/> the first area goes.</param>
    /// <param name="kindCounts">
    /// Records of each kind already written in this run, which the next record of the
    /// kind counts on from; updated as records are built.
    /// </param>
    /// <returns>One message per area.</returns>
    public static List<MatchRecordFramesUtils.RecordMessage> Build(
        IReadOnlyList<StageArea> areas,
        IReadOnlyList<byte> runOrdinals,
        int firstOrdinal,
        Dictionary<RoomRecordKind, int> kindCounts)
    {
        var records = new List<MatchRecordFramesUtils.RecordMessage>(areas.Count);
        for (var index = 0; index < areas.Count; index++)
        {
            var area = areas[index];
            var node = kindCounts.GetValueOrDefault(area.Kind);
            kindCounts[area.Kind] = node + 1;
            records.Add(new(UdpCommandConstants.RoomRecord, Body(area, (byte)node), runOrdinals[firstOrdinal + index]));
        }

        return records;
    }

    /// <summary>One area's record body.</summary>
    /// <param name="area">The area.</param>
    /// <param name="node">The record's place among its kind in the run.</param>
    /// <returns>The body.</returns>
    public static byte[] Body(StageArea area, byte node)
    {
        var payload = new List<byte>();
        if (area.Kind == RoomRecordKind.BaseArea)
        {
            payload.Add(BaseTime);
        }

        payload.Add(area.Outline);
        if (area.Kind == RoomRecordKind.BaseArea)
        {
            payload.Add(NoOwner);
        }

        AddPacked(payload, area.Centre);

        // The yaw: every captured area's prop faces nought.
        payload.Add(0x00);
        payload.Add(0x00);
        payload.Add((byte)area.Points.Count);
        foreach (var point in area.Points)
        {
            AddPacked(payload, point);
        }

        var length = PlayerProfileRecordUtility.FixedPrefixLength + 1 + payload.Count;
        return MatchRecordBodiesUtils.RosterShapedRecord(length, (byte)area.Kind, node, area.Index, [.. payload]);
    }

    /// <summary>Appends a position as the client packs it.</summary>
    private static void AddPacked(List<byte> payload, StagePosition position)
    {
        var packed = ((position.X & PackedMask) << 42) | ((position.Y & PackedMask) << 21) | (position.Z & PackedMask);
        for (var shift = 0; shift < 64; shift += 8)
        {
            payload.Add((byte)((ulong)packed >> shift));
        }
    }
}
