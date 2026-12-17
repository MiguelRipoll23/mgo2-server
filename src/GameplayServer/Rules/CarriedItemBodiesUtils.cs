using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The four records of the event the host writes on the object stream when a player
/// carrying a box's item — the drum can, the ENVG — falls: the item lies where he fell.
/// </summary>
/// <remarks>
/// <para>
/// Measured in <c>grabbing-items-and-objetives.pcapng</c>: slot 14 takes the drum can
/// (<c>00 83 02 00 0e 00</c>, 219.24 s), is killed (<c>09 03 0e</c>, 232.40 s), and the
/// host writes, in one frame, the head under the payload class bit and the rest plain:
/// </para>
/// <code>
/// 9250 00 64 01 70 0e 00                  Dropped, object 0x7001 (14 &lt;&lt; 11 | 1), by slot 14
/// 1250 01 71 00 05 00 00                  the drum can, placement order 5
/// 1250 02 05 fb 55 0f bf f9 e0 40 00      x/10, y, z/10, and the can lying on its side
/// 1250 03 00 00 00 21 00 21 00 21         the boxes' own tail
/// </code>
/// <para>
/// That group is slot 14's own drop, written by its client (ELF <c>0x729888</c>) and
/// published by the host. This host builds the same group only for a carrier who left
/// the round and can write nothing more. The dropped object is then taken like any box
/// (<c>00 63</c> → <c>00 83</c>).
/// </para>
/// </remarks>
public static class CarriedItemBodiesUtils
{
    /// <summary>Records the drop writes, in order: head, item, position, tail.</summary>
    public const int DropRecords = 4;

    /// <summary>The serial an owner's object ids carry: eleven bits, zero skipped.</summary>
    public const int SerialMask = 0x7ff;

    /// <summary>The angle bytes a fallen drum can carries, the same in both drops measured.</summary>
    private static readonly byte[] DrumCanAngles = [0xe0, 0x40, 0x00];

    /// <summary>The tail every object event of the boxes carries.</summary>
    private static readonly byte[] Tail = [(byte)WorldObjectRecordType.Tail, 0x00, 0x00, 0x00, 0x21, 0x00, 0x21, 0x00, 0x21];

    /// <summary>The object id of a dropped item: the dropper's slot above an eleven-bit serial.</summary>
    /// <param name="slot">The dropper's slot.</param>
    /// <param name="serial">The dropper's serial, from one.</param>
    /// <returns>The object id.</returns>
    public static ushort ObjectId(byte slot, int serial) => (ushort)((slot << 11) | (serial & SerialMask));

    /// <summary>The four bodies of a drop.</summary>
    /// <param name="objectId">The dropped object's id.</param>
    /// <param name="slot">The dropper's slot.</param>
    /// <param name="item">The item.</param>
    /// <param name="order">The host's placement order.</param>
    /// <param name="at">Where it lies, in stage units.</param>
    /// <returns>Head, item, position and tail.</returns>
    public static byte[][] Drop(ushort objectId, byte slot, WorldObjectItem item, ushort order, RuleStagePoint at)
    {
        var x = Clamp(at.X / 10);
        var y = Clamp(at.Y);
        var z = Clamp(at.Z / 10);
        var angles = item == WorldObjectItem.DrumCan ? DrumCanAngles : [0x00, 0x00, 0x00];
        return
        [
            [(byte)WorldObjectRecordType.Head, (byte)WorldObjectEvent.Dropped, (byte)objectId, (byte)(objectId >> 8), slot, 0x00],
            [(byte)WorldObjectRecordType.Item, (byte)item, 0x00, (byte)order, (byte)(order >> 8), 0x00],
            [
                (byte)WorldObjectRecordType.Position,
                (byte)x, (byte)(x >> 8),
                (byte)y, (byte)(y >> 8),
                (byte)z, (byte)(z >> 8),
                angles[0], angles[1], angles[2],
            ],
            [.. Tail],
        ];
    }

    private static short Clamp(int value) => (short)Math.Clamp(value, short.MinValue, short.MaxValue);
}
