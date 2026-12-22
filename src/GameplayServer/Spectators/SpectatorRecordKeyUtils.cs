using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Spectators;

/// <summary>What a record means to the room state kept for spectators who arrive late.</summary>
/// <param name="Kind">What is done with the record.</param>
/// <param name="Key">State the record replaces or removes.</param>
public readonly record struct SpectatorRecordKey(SpectatorRecordKeyKind Kind, string Key = "");

/// <summary>What is done with a record the room was written.</summary>
public enum SpectatorRecordKeyKind
{
    /// <summary>An event, or a record that says nothing a late spectator needs.</summary>
    Passing,

    /// <summary>A value that replaces the one held under the same key.</summary>
    Retained,

    /// <summary>The end of the value held under the key.</summary>
    Removal,

    /// <summary>A whole state block, which opens a run: what the last round placed is over.</summary>
    RunOpening,
}

/// <summary>
/// Names the piece of room state each record writes, so only the latest copy of each is kept
/// for a spectator who arrives while the room is already playing.
/// </summary>
/// <remarks>
/// Both record generations write the same state (they differ in bit <c>0x0800</c>), and the
/// timed bit changes nothing about it, so both bits are dropped from the key.
/// </remarks>
public static class SpectatorRecordKeyUtils
{
    /// <summary>Key prefix of what a round places: areas, points, targets, gauges, the clock.</summary>
    public const string RoundPrefix = "round/";

    /// <summary>Identifier of the world objects, without its generation and timed bits.</summary>
    public const ushort WorldObject = 0x1250;

    /// <summary>Identifier of the placed devices, without its generation and timed bits.</summary>
    public const ushort PlacedDevice = 0x125a;

    private const ushort VariantBits = 0x8800;
    private const ushort Room = 0x1001;
    private const ushort Operations = 0x1254;
    private const ushort FirstTarget = 0x1256;
    private const ushort SecondTarget = 0x1257;
    private const ushort FirstGauge = 0x1267;
    private const ushort LastGauge = 0x126b;
    private const int ArrayLength = 26;
    private const int ScoreMaskEnd = 23;
    private const int RoomMaskEnd = 9;
    private const int RecordHeaderLength = 7;

    private static readonly SpectatorRecordKey Passing = new(SpectatorRecordKeyKind.Passing);

    /// <summary>A record's identifier without its generation and timed bits.</summary>
    /// <param name="type">Identifier as written.</param>
    public static ushort FamilyOf(ushort type) => (ushort)(type & ~VariantBits);

    /// <summary>Reads what a record does to the state kept for a late spectator.</summary>
    /// <param name="message">Record the room was written.</param>
    public static SpectatorRecordKey KeyOf(UdpMessage message)
    {
        var body = message.Body;
        var family = FamilyOf(message.Type);
        if (family < UdpCommandConstants.TickRecordThreshold)
        {
            // Class 0 is a hit, which happened once.
            return message.Flags == 0 ? Passing : Retain($"tick/{family:x}/{message.Flags:x}");
        }

        if (body.Length == 0)
        {
            return Passing;
        }

        return family switch
        {
            Room => RoomKeyOf(body),
            Operations => OperationsKeyOf(body),
            FirstTarget or SecondTarget => Retain($"{RoundPrefix}{family:x}/{body[0]}"),
            >= FirstGauge and <= LastGauge when body[0] == 0x03 => Retain($"{RoundPrefix}{family:x}"),
            _ => Passing,
        };
    }

    private static SpectatorRecordKey RoomKeyOf(byte[] body)
    {
        switch (body[0])
        {
            case 0x85 or 0x86 when body.Length == ArrayLength:
                return Retain($"array/{body[0]:x}");

            // A score names the values it carries by mask, so two deltas of one player are
            // the same state only when their masks are equal; the later one still wins,
            // because the kept records are written again in the order they arrived.
            case 0x0b when body.Length >= RoomMaskEnd && body[1] == 0:
                return Retain($"settings/{Convert.ToHexString(body, 2, RoomMaskEnd - 2)}");
            case 0x0b when body.Length >= ScoreMaskEnd:
                return Retain($"score/{Convert.ToHexString(body, 1, ScoreMaskEnd - 1)}");

            case 0x07 when body.Length > RecordHeaderLength:
                return VersionedKeyOf(body);
            default:
                return Passing;
        }
    }

    private static SpectatorRecordKey VersionedKeyOf(byte[] body)
    {
        var kind = body[3];
        var isSeat = kind is 0x00 or 0x04 or 0x05;
        var key = isSeat ? $"seat/{kind}/{body[5]}" : $"{RoundPrefix}node/{kind}/{body[4]}/{body[5]}";
        return body[6] switch
        {
            0 => Retain(key),
            1 when body.Length == RecordHeaderLength + 2 => new SpectatorRecordKey(SpectatorRecordKeyKind.Removal, key),
            _ => Passing,
        };
    }

    private static SpectatorRecordKey OperationsKeyOf(byte[] body) => body[0] switch
    {
        0x00 => new SpectatorRecordKey(SpectatorRecordKeyKind.RunOpening, $"{RoundPrefix}state"),
        0x01 => Retain($"{RoundPrefix}clock"),
        0x02 when body.Length >= 3 => Retain($"{RoundPrefix}state/{body[1]}/{body[2]}"),
        0x0b => Retain($"{RoundPrefix}countdown"),
        _ => Passing,
    };

    private static SpectatorRecordKey Retain(string key) => new(SpectatorRecordKeyKind.Retained, key);
}
