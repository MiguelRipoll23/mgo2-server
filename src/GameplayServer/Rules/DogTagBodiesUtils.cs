namespace Mgo2Server.GameplayServer.Rules;

/// <summary>One dog tag of the round.</summary>
/// <param name="Serial">Order it was dropped in; the oldest makes room for a new one.</param>
/// <param name="Victim">Slot of the player it fell from.</param>
/// <param name="Team">Side of that player: the tag's kind.</param>
/// <param name="Holder">Slot that carries it, or <see cref="DogTagBodiesUtils.OnFloor"/>.</param>
/// <param name="Position">Where it lies, in stage units.</param>
/// <param name="DroppedAt">When it fell, in monotonic milliseconds.</param>
public sealed record DogTag(
    int Serial,
    byte Victim,
    byte Team,
    byte Holder,
    RuleStagePoint Position,
    long DroppedAt);

/// <summary>
/// The records of the dog tags' stream (<c>DogTagManager</c>, wire <c>0x12E1</c>/<c>0x1AE1</c>).
/// </summary>
/// <remarks>
/// <c>pcapng3</c> has the pair a body search makes: <c>01 04 00 18 e1f2 1b02 80fb</c>, the tag
/// of slot 4 falling, and 1.01 s later <c>04 12 00</c>, Snake in slot 18 collecting it.
/// Positions are signed little-endian tenths of a stage unit.
/// </remarks>
public static class DogTagBodiesUtils
{
    /// <summary>The holder of a tag nobody carries.</summary>
    public const byte OnFloor = 0x18;

    /// <summary>Request: the whole state; <c>08 slot</c>.</summary>
    public const byte RequestSnapshot = 0x08;

    /// <summary>Request: this slot may drop a tag again; <c>09 slot</c>.</summary>
    public const byte RequestRearm = 0x09;

    /// <summary>Request: pick a tag up; <c>0a slot tag</c>.</summary>
    public const byte RequestPickup = 0x0A;

    /// <summary>Request: put a carried tag down; <c>0b tag</c>.</summary>
    public const byte RequestDrop = 0x0B;

    /// <summary>Stage units in one unit of a tag's position.</summary>
    private const int WireScale = 10;

    /// <summary>The state a slot asked for: <c>00 slot</c>, each tag, the tag count and the totals.</summary>
    /// <param name="slot">Slot that asked.</param>
    /// <param name="tags">The tags by index.</param>
    /// <param name="count">How many tags the stage holds.</param>
    /// <param name="totals">Tags collected by each side.</param>
    /// <returns>The body.</returns>
    public static byte[] Snapshot(byte slot, IEnumerable<(byte Index, DogTag Tag)> tags, byte count, byte[] totals) =>
    [
        0x00, slot,
        .. tags.SelectMany(entry => (byte[])
            [entry.Index, entry.Tag.Team, entry.Tag.Holder, .. PositionBytes(entry.Tag.Position)]),
        count,
        .. totals,
    ];

    /// <summary>A tag fell: <c>01 victim tag holder X Y Z</c>.</summary>
    /// <param name="index">Index of the tag.</param>
    /// <param name="tag">The tag.</param>
    /// <returns>The body.</returns>
    public static byte[] Dropped(byte index, DogTag tag) =>
        [0x01, tag.Victim, index, tag.Holder, .. PositionBytes(tag.Position)];

    /// <summary>A tag is gone: <c>03 tag</c>.</summary>
    /// <param name="index">Index of the tag.</param>
    /// <returns>The body.</returns>
    public static byte[] Removed(byte index) => [0x03, index];

    /// <summary>A tag was collected for its collector's side: <c>04 slot tag</c>.</summary>
    /// <param name="slot">Slot that collected it.</param>
    /// <param name="index">Index of the tag.</param>
    /// <returns>The body.</returns>
    public static byte[] Collected(byte slot, byte index) => [0x04, slot, index];

    /// <summary>A tag is carried: <c>05 tag slot</c>.</summary>
    /// <param name="index">Index of the tag.</param>
    /// <param name="slot">Slot that asked for it.</param>
    /// <returns>The body.</returns>
    public static byte[] PickedUp(byte index, byte slot) => [0x05, index, slot];

    /// <summary>A side's total is set: <c>06 team total</c>.</summary>
    /// <param name="team">The side.</param>
    /// <param name="total">Its total.</param>
    /// <returns>The body.</returns>
    public static byte[] Total(byte team, byte total) => [0x06, team, total];

    /// <summary>A carried tag was put down: <c>07 tag X Y Z</c>.</summary>
    /// <param name="index">Index of the tag.</param>
    /// <param name="position">Where it lies.</param>
    /// <returns>The body.</returns>
    public static byte[] PutDown(byte index, RuleStagePoint position) =>
        [0x07, index, .. PositionBytes(position)];

    private static byte[] PositionBytes(RuleStagePoint point) =>
        [.. Tenths(point.X), .. Tenths(point.Y), .. Tenths(point.Z)];

    private static byte[] Tenths(int value)
    {
        var tenths = (short)Math.Clamp(value / WireScale, short.MinValue, short.MaxValue);
        return [(byte)tenths, (byte)(tenths >> 8)];
    }
}
