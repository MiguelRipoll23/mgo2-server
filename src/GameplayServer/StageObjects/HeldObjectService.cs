using Mgo2Server.GameplayServer.MatchRecords;

namespace Mgo2Server.GameplayServer.StageObjects;

/// <summary>
/// The stage's held objects: the ones a single player at a time holds, such as an object that
/// follows the player using it. The host decides who holds each.
/// </summary>
/// <remarks>
/// The client builds one stream per object, <c>0x2E2</c> plus the object's number, sixteen at
/// most (<c>0x728450</c>). A client asks for the holder with <c>FF</c> and its slot until it
/// is told (<c>0x751C78</c>), claims a free object by naming itself (<c>0x752270</c>) and
/// gives it back by naming nobody (<c>0x7524E8</c>). The host answers a claim or a release
/// with the holder it settled on, to the whole room, whether it accepted it or not
/// (<c>0x752380</c>): a client that took the object and is not named drops it.
/// </remarks>
/// <param name="sequences">Says which entry of the set an object's state belongs to.</param>
public sealed class HeldObjectService(MatchRecordSequenceService sequences)
{
    /// <summary>The holder of a free object.</summary>
    public const byte Nobody = 0x18;

    private const byte SnapshotOpcode = 0xFF;
    private const byte HostSlot = 0x00;

    private readonly StageObjectTable<HeldObjectState> objects = new(sequences);

    /// <summary>Applies a peer's record to its object.</summary>
    /// <param name="identifier">Identifier of the object's stream.</param>
    /// <param name="slot">Slot of the peer that wrote it.</param>
    /// <param name="body">The record's body.</param>
    /// <returns>The records the room is owed.</returns>
    public IReadOnlyList<byte[]> Receive(ushort identifier, byte slot, ReadOnlySpan<byte> body)
    {
        if (body.Length != 2)
        {
            return [];
        }

        var held = objects.Of(identifier);
        if (body[0] == SnapshotOpcode)
        {
            return body[1] == slot ? [[SnapshotOpcode, slot, held.Holder]] : [];
        }

        var holder = body[1];
        if (body[0] != slot || holder == held.Holder || (holder != slot && holder != Nobody))
        {
            return [];
        }

        if (held.Holder == Nobody || held.Holder == slot)
        {
            held.Holder = holder;
        }

        return [[HostSlot, held.Holder]];
    }

    /// <summary>Frees the objects whose holder left the room, which no client does for it.</summary>
    /// <param name="present">Slots with a player.</param>
    /// <returns>The records the room is owed, with the identifier each travels under.</returns>
    public IReadOnlyList<(ushort Identifier, byte[] Body)> Advance(IReadOnlySet<byte> present)
    {
        List<(ushort Identifier, byte[] Body)> records = [];
        foreach (var (identifier, held) in objects.Snapshot())
        {
            if (held.Holder != Nobody && !present.Contains(held.Holder))
            {
                held.Holder = Nobody;
                records.Add((identifier, [HostSlot, Nobody]));
            }
        }

        return records;
    }

    /// <summary>Drops every object, because the room has emptied.</summary>
    public void Reset() => objects.Reset();

    private sealed class HeldObjectState
    {
        public byte Holder { get; set; } = Nobody;
    }
}
