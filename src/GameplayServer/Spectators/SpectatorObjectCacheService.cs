using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.Spectators;

/// <summary>
/// Keeps the objects lying in the round, so a spectator who arrives late is told of each one.
/// </summary>
/// <remarks>
/// An object is up to four records in a row — head, item, position and tail — and only the
/// head names it. They are kept as one group and written again together, because a head
/// repeated without its position would leave the position beside another object's head.
/// </remarks>
public sealed class SpectatorObjectCacheService
{
    private const int RecordCount = 4;
    private const int HeadLength = 6;
    private const int StateShift = 5;
    private const int PlacedState = 3;

    private readonly Dictionary<(ushort Family, ushort Object), UdpMessage?[]> objects = [];
    private readonly Dictionary<ushort, ushort> currentObjects = [];

    /// <summary>Whether a record belongs to an object channel.</summary>
    /// <param name="type">Identifier as written.</param>
    public static bool IsObjectRecord(ushort type) =>
        SpectatorRecordKeyUtils.FamilyOf(type)
            is SpectatorRecordKeyUtils.WorldObject or SpectatorRecordKeyUtils.PlacedDevice;

    /// <summary>Keeps one record of an object, or forgets the object when it has left the world.</summary>
    /// <param name="message">Record of an object channel.</param>
    public void Note(UdpMessage message)
    {
        var body = message.Body;
        if (body.Length == 0 || body[0] >= RecordCount)
        {
            return;
        }

        var family = SpectatorRecordKeyUtils.FamilyOf(message.Type);
        if (body[0] == 0)
        {
            currentObjects.Remove(family);
            if (body.Length < HeadLength || body[1] == 0)
            {
                return;
            }

            var identifier = BinaryUtility.ReadUInt16LittleEndian(body, 2);
            if (body[1] >> StateShift > PlacedState)
            {
                objects.Remove((family, identifier));
                return;
            }

            currentObjects[family] = identifier;
        }

        if (!currentObjects.TryGetValue(family, out var current))
        {
            return;
        }

        if (!objects.TryGetValue((family, current), out var records))
        {
            objects[(family, current)] = records = new UdpMessage?[RecordCount];
        }

        records[body[0]] = message;
    }

    /// <summary>Every kept record, each object's together and in the order the game writes them.</summary>
    public IEnumerable<UdpMessage> Records() => objects.Values.SelectMany(records => records).OfType<UdpMessage>();

    /// <summary>Forgets every object.</summary>
    public void Clear()
    {
        objects.Clear();
        currentObjects.Clear();
    }
}
