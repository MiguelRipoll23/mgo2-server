namespace Mgo2Server.GameplayServer.StageObjects;

/// <summary>The kinds of stage object whose user this host decides.</summary>
public enum StageObjectKind
{
    /// <summary>A fixed machine gun (<c>TurretNet</c>).</summary>
    Turret,

    /// <summary>A mortar (<c>MortarNet</c>).</summary>
    Mortar,

    /// <summary>A catapult a player rides.</summary>
    Catapult,

    /// <summary>An object one player at a time holds (<see cref="HeldObjectService"/>).</summary>
    HeldObject,
}

/// <summary>
/// The identifiers the usable stage objects and the dog tags travel under: one stream per
/// object, in both generations.
/// </summary>
/// <remarks>
/// The low eleven bits are the client's own virtual ids, each registered as
/// <c>base + index</c>: catapults <c>0x2CD</c> (17), dog tags <c>0x2E1</c>, held
/// objects <c>0x2E2</c> (16), mortars <c>0x2F3</c> (8) and turrets <c>0x2FC</c> (8).
/// </remarks>
public static class StageObjectIdentifiersUtils
{
    /// <summary>The bit every sequenced record's identifier carries.</summary>
    private const ushort SequencedBit = 0x1000;

    /// <summary>The bit the two generations differ by.</summary>
    private const ushort GenerationBit = 0x0800;

    /// <summary>The payload class bit a timed record carries.</summary>
    private const ushort TimedBit = 0x8000;

    /// <summary>The low bits that are the client's virtual id.</summary>
    private const ushort VirtualIdMask = 0x07FF;

    /// <summary>Virtual id of the dog tags' stream.</summary>
    private const ushort DogTagsId = 0x2E1;

    private static readonly (StageObjectKind Kind, ushort First, int Count)[] Ranges =
    [
        (StageObjectKind.Catapult, 0x2CD, 17),
        (StageObjectKind.HeldObject, 0x2E2, 16),
        (StageObjectKind.Mortar, 0x2F3, 8),
        (StageObjectKind.Turret, 0x2FC, 8),
    ];

    /// <summary>Every identifier a usable stage object's record arrives under.</summary>
    public static IReadOnlyList<ushort> Identifiers { get; } =
    [
        .. Ranges
            .SelectMany(range => Enumerable.Range(range.First, range.Count))
            .SelectMany(id => WireForms((ushort)id)),
    ];

    /// <summary>Every identifier a dog tag record arrives under.</summary>
    public static IReadOnlyList<ushort> DogTagIdentifiers { get; } = [.. WireForms(DogTagsId)];

    /// <summary>The kind of object an identifier belongs to.</summary>
    /// <param name="identifier">Identifier of a record.</param>
    /// <returns>The kind, or <c>null</c> when it is no usable stage object's.</returns>
    public static StageObjectKind? KindOf(ushort identifier)
    {
        var id = identifier & VirtualIdMask;
        foreach (var range in Ranges)
        {
            if (id >= range.First && id < range.First + range.Count)
            {
                return range.Kind;
            }
        }

        return null;
    }

    /// <summary>The number of an object among the stage's objects of its kind.</summary>
    /// <param name="identifier">Identifier of the object's stream, in any of its forms.</param>
    /// <returns>The number, or -1 when it is no usable stage object's.</returns>
    public static int IndexOf(ushort identifier)
    {
        var id = identifier & VirtualIdMask;
        foreach (var range in Ranges)
        {
            if (id >= range.First && id < range.First + range.Count)
            {
                return id - range.First;
            }
        }

        return -1;
    }

    /// <summary>The plain identifier this host writes a stream's records under.</summary>
    /// <param name="identifier">Identifier of the stream, in any of its forms.</param>
    /// <returns>The identifier with only its generation and virtual id left.</returns>
    public static ushort WireOf(ushort identifier) =>
        (ushort)(SequencedBit | (identifier & (GenerationBit | VirtualIdMask)));

    /// <summary>The dog tags' identifier in a generation.</summary>
    /// <param name="operations">The generation's operations identifier.</param>
    /// <returns>The identifier.</returns>
    public static ushort DogTagsOf(ushort operations) =>
        (ushort)(SequencedBit | (operations & GenerationBit) | DogTagsId);

    /// <summary>
    /// The streams a client opens at zero each time it enters a generation: its stage builds
    /// the objects again, and their channels with them.
    /// </summary>
    /// <param name="operations">The generation's operations identifier.</param>
    /// <returns>The identifiers.</returns>
    public static IEnumerable<ushort> StreamsOf(ushort operations) =>
        Ranges
            .SelectMany(range => Enumerable.Range(range.First, range.Count))
            .Append(DogTagsId)
            .Select(id => (ushort)(SequencedBit | (operations & GenerationBit) | id));

    private static IEnumerable<ushort> WireForms(ushort id)
    {
        foreach (var generation in new[] { 0, GenerationBit })
        {
            var plain = (ushort)(SequencedBit | generation | id);
            yield return plain;
            yield return (ushort)(plain | TimedBit);
        }
    }
}
