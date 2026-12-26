using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The records of the placed-devices stream (<c>0x1a5a</c>, <c>0x125a</c>): the requests
/// a peer writes, and what the host publishes for them.
/// </summary>
/// <remarks>
/// The event byte is <c>state &lt;&lt; 5 | action</c>. A peer's state bits are whatever its
/// buffer last held (<c>a5</c>, <c>05</c>), so a request is told by its action alone
/// (<c>PlacedDevice_HostDispatchAction</c>, ELF <c>0x7321C0</c>).
/// </remarks>
public static class PlacedDeviceBodiesUtils
{
    /// <summary>The event byte of a host's update: state 6, action 1.</summary>
    public const byte UpdateEvent = 0xc1;

    /// <summary>The action of an update.</summary>
    public const byte UpdateAction = 1;

    /// <summary>The action of a removal.</summary>
    public const byte RemovalAction = 2;

    /// <summary>The action of a set-down.</summary>
    public const byte SetDownAction = 5;

    /// <summary>The item value of an update that states the bomb's cooling level.</summary>
    public const byte CoolingLevel = 1;

    /// <summary>The full cooling level, which defuses the bomb.</summary>
    public const int FullLevel = 0xff;

    /// <summary>Length of a head and of an item record.</summary>
    private const int ShortRecordLength = 6;

    /// <summary>Length of a position record.</summary>
    private const int PositionLength = 10;

    /// <summary>Length of a tail record.</summary>
    private const int TailLength = 9;

    private const byte ActionMask = 0x0f;
    private const int SlotBits = 5;
    private const byte SlotMask = 0x1f;

    /// <summary>Whether a body is an event's head.</summary>
    /// <param name="body">The record's body.</param>
    /// <returns><c>true</c> for a head.</returns>
    public static bool IsHead(ReadOnlySpan<byte> body) =>
        body.Length == ShortRecordLength && body[0] == (byte)WorldObjectRecordType.Head;

    /// <summary>The action of a head.</summary>
    /// <param name="head">The head's body.</param>
    /// <returns>The action.</returns>
    public static byte ActionOf(ReadOnlySpan<byte> head) => (byte)(head[1] & ActionMask);

    /// <summary>The object a head names.</summary>
    /// <param name="head">The head's body.</param>
    /// <returns>The object id.</returns>
    public static ushort ObjectIdOf(ReadOnlySpan<byte> head) => (ushort)(head[2] | (head[3] << 8));

    /// <summary>The value above the actor's slot: an update's level.</summary>
    /// <param name="head">The head's body.</param>
    /// <returns>The value.</returns>
    public static int LevelOf(ReadOnlySpan<byte> head) => (head[4] | (head[5] << 8)) >> SlotBits;

    /// <summary>How many records an action writes behind and with its head.</summary>
    /// <param name="action">The action.</param>
    /// <returns>Four for a set-down, two for the others.</returns>
    public static int RecordsOf(byte action) => action == SetDownAction ? 4 : 2;

    /// <summary>Whether records are the whole of the event their head opens.</summary>
    /// <param name="records">The bodies, the head first.</param>
    /// <returns><c>true</c> when each record is the one its place calls for.</returns>
    public static bool IsWhole(IReadOnlyList<byte[]> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        return records.Count >= 2
            && records.Count == RecordsOf(ActionOf(records[0]))
            && IsRecord(records[1], WorldObjectRecordType.Item, ShortRecordLength)
            && (records.Count == 2
                || (IsRecord(records[2], WorldObjectRecordType.Position, PositionLength)
                    && IsRecord(records[3], WorldObjectRecordType.Tail, TailLength)));
    }

    /// <summary>
    /// The stage point of a position record: <c>x</c> and <c>z</c> are tenths of a stage
    /// unit and <c>y</c> stage units, each a signed little-endian sixteen.
    /// </summary>
    /// <param name="body">The record's body.</param>
    /// <returns>The point.</returns>
    public static RuleStagePoint PointOf(ReadOnlySpan<byte> body) =>
        new(
            (short)(body[1] | (body[2] << 8)) * 10,
            (short)(body[3] | (body[4] << 8)),
            (short)(body[5] | (body[6] << 8)) * 10);

    /// <summary>The position record of a stage point, facing nowhere in particular.</summary>
    /// <param name="at">The point.</param>
    /// <returns>The body.</returns>
    public static byte[] Position(RuleStagePoint at)
    {
        var x = Clamp(at.X / 10);
        var y = Clamp(at.Y);
        var z = Clamp(at.Z / 10);
        return
        [
            (byte)WorldObjectRecordType.Position,
            (byte)x, (byte)(x >> 8),
            (byte)y, (byte)(y >> 8),
            (byte)z, (byte)(z >> 8),
            0, 0, 0,
        ];
    }

    /// <summary>A tail record with nothing in it.</summary>
    /// <returns>The body.</returns>
    public static byte[] EmptyTail() => [(byte)WorldObjectRecordType.Tail, 0, 0, 0, 0, 0, 0, 0, 0];

    /// <summary>The tag byte of every captured trap's item record.</summary>
    public const byte TrapTag = 0x6c;

    /// <summary>The tail of a trap, as 38 captured ones carry it. What its bytes say is not known.</summary>
    /// <returns>The body.</returns>
    public static byte[] TrapTail() =>
        [(byte)WorldObjectRecordType.Tail, 0x01, 0x00, 0x0f, 0x01, 0x0c, 0x50, 0xb3, 0xfe];

    /// <summary>A head.</summary>
    /// <param name="worldEvent">The event byte.</param>
    /// <param name="objectId">The device.</param>
    /// <param name="actor">The acting slot, or <see cref="WorldObjectHeadUtils.NoSlot"/>.</param>
    /// <param name="level">The value above the slot.</param>
    /// <returns>The body.</returns>
    public static byte[] Head(byte worldEvent, ushort objectId, byte actor, int level)
    {
        var packed = (level << SlotBits) | (actor & SlotMask);
        return
        [
            (byte)WorldObjectRecordType.Head,
            worldEvent,
            (byte)objectId, (byte)(objectId >> 8),
            (byte)packed, (byte)(packed >> 8),
        ];
    }

    /// <summary>An item record.</summary>
    /// <param name="item">The item.</param>
    /// <param name="slot">The slot the event names.</param>
    /// <param name="order">The host's placement order.</param>
    /// <param name="value">The event's value: an update's kind, a removal's reason.</param>
    /// <returns>The body.</returns>
    public static byte[] Item(byte item, byte slot, ushort order, byte value) =>
        [(byte)WorldObjectRecordType.Item, item, slot, (byte)order, (byte)(order >> 8), value];

    private static bool IsRecord(byte[] body, WorldObjectRecordType type, int length) =>
        body.Length == length && body[0] == (byte)type;

    private static short Clamp(int value) => (short)Math.Clamp(value, short.MinValue, short.MaxValue);
}
