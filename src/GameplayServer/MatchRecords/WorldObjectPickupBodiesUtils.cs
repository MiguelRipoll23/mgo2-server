using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The host's answers to a peer picking an object up off the world-object stream: an item
/// box (the ENVG, the drum can) or an item a player dropped.
/// </summary>
/// <remarks>
/// <para>
/// <b>A pickup is two requests and two answers</b>, each a head and its item record,
/// measured in <c>grabbing-items-and-objetives.pcapng</c> (63.19 s, 378.73 s):
/// </para>
/// <code>
/// peer  9a50 00 63 01 70 70 06 / 1a50 01 c0 1e 41 34 01   take request
/// host  9a50 00 83 01 70 70 06 / 1a50 01 c0 1e 41 34 01   taken: the head's event, nothing else
/// peer  9a50 00 62 01 70 70 06 / 1a50 01 c0 1e 41 34 01   take it out of the world
/// host  9a50 00 a0 01 70 78 06 / 1a50 01 c0 1e 00 00 01   removed: nobody acts, no order
/// </code>
/// <para>
/// The removal names nobody in the actor's slot bits (<see cref="WorldObjectHeadUtils.NoSlot"/>)
/// and keeps the tag above them, and its item record loses the placement order; the bots'
/// own pickups in the same capture (<c>00 83 02 00 0e 00</c> then <c>00 a0 02 00 18 00</c>)
/// read the same way.
/// </para>
/// </remarks>
public static class WorldObjectPickupBodiesUtils
{
    /// <summary>Length of a head and of an item record.</summary>
    public const int RecordLength = 6;

    /// <summary>Mask of the actor's slot bits in the head's fifth byte.</summary>
    private const byte SlotMask = 0x1f;

    /// <summary>Whether a body is a head of the given event.</summary>
    /// <param name="body">The record's body.</param>
    /// <param name="worldEvent">The event.</param>
    /// <returns><c>true</c> for that head.</returns>
    public static bool IsHead(ReadOnlySpan<byte> body, WorldObjectEvent worldEvent) =>
        body.Length == RecordLength && body[0] == (byte)WorldObjectRecordType.Head && body[1] == (byte)worldEvent;

    /// <summary>Mask of the action bits in a head's event byte.</summary>
    private const byte ActionMask = 0x0f;

    /// <summary>
    /// Whether a body is a head asking the host for the given event's action, in whatever
    /// state the asker holds the object.
    /// </summary>
    /// <remarks>
    /// The host's dispatch (<c>PlacedDevice_HostDispatchAction</c>, ELF <c>0x7321C0</c>)
    /// jumps on the event byte's low four bits alone, so a take asked as <c>03</c> — a
    /// dropped object the asker still holds at state 0 — is the same take as <c>63</c>.
    /// </remarks>
    /// <param name="body">The record's body.</param>
    /// <param name="request">The request whose action is wanted.</param>
    /// <returns><c>true</c> for a head of that action.</returns>
    public static bool IsRequest(ReadOnlySpan<byte> body, WorldObjectEvent request) =>
        body.Length == RecordLength
        && body[0] == (byte)WorldObjectRecordType.Head
        && (body[1] & ActionMask) == ((byte)request & ActionMask);

    /// <summary>Whether a body is an item record.</summary>
    /// <param name="body">The record's body.</param>
    /// <returns><c>true</c> for an item record.</returns>
    public static bool IsItem(ReadOnlySpan<byte> body) =>
        body.Length == RecordLength && body[0] == (byte)WorldObjectRecordType.Item;

    /// <summary>The object id a head names: a little-endian sixteen at byte 2.</summary>
    /// <param name="head">The head.</param>
    /// <returns>The object id.</returns>
    public static ushort ObjectIdOf(ReadOnlySpan<byte> head) => (ushort)(head[2] | (head[3] << 8));

    /// <summary>The host's taken head: the request's head under <see cref="WorldObjectEvent.Taken"/>.</summary>
    /// <param name="request">The peer's take request.</param>
    /// <returns>The head.</returns>
    public static byte[] Taken(ReadOnlySpan<byte> request)
    {
        var head = request.ToArray();
        head[1] = (byte)WorldObjectEvent.Taken;
        return head;
    }

    /// <summary>
    /// The host's removed head: the request's head under <see cref="WorldObjectEvent.Removed"/>,
    /// with nobody in the actor's slot bits.
    /// </summary>
    /// <param name="request">The peer's removal request.</param>
    /// <returns>The head.</returns>
    public static byte[] Removed(ReadOnlySpan<byte> request)
    {
        var head = request.ToArray();
        head[1] = (byte)WorldObjectEvent.Removed;
        head[4] = (byte)((head[4] & ~SlotMask) | WorldObjectHeadUtils.NoSlot);
        return head;
    }

    /// <summary>The removed item record: the request's item with the placement order cleared.</summary>
    /// <param name="item">The peer's item record.</param>
    /// <returns>The item record.</returns>
    public static byte[] RemovedItem(ReadOnlySpan<byte> item)
    {
        var record = item.ToArray();
        record[3] = 0;
        record[4] = 0;
        return record;
    }
}
