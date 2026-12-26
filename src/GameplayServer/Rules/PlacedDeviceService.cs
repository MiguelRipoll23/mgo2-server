using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The host's table of the round's placed devices: mines, C4, magazines, Base's
/// destabilizer and the time bomb.
/// </summary>
/// <remarks>
/// <para>
/// <b>A device is the host's to publish, to its placer as well.</b> A placer's client only
/// asks (action 5): it builds nothing until the host publishes the set-down (<c>65</c>)
/// to everyone, under the host's own placement order. A removal (action 2) is answered the
/// same way, with <c>a5</c> and the position the host kept
/// (<c>different-explosives-mines-grenades-on-me.pcapng</c>, seven of seven, about 180 ms
/// later). Relayed to the others alone, the time bomb never existed on the client that
/// planted it.
/// </para>
/// <para>
/// The rule engine calls this under its own gate and writes the records on the room's beat.
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class PlacedDeviceService(ILogger<PlacedDeviceService> logger)
{
    /// <summary>Highest serial of an owner's object ids: eleven bits, zero skipped.</summary>
    private const int MaximumSerial = 0x7ff;

    private readonly Dictionary<ushort, PlacedDevice> devices = [];
    private ushort lastOrder;

    /// <summary>Starts a round with nothing placed.</summary>
    public void Begin()
    {
        devices.Clear();
        lastOrder = 0;
    }

    /// <summary>The device of an item that was set down last, or <c>null</c>.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The device.</returns>
    public PlacedDevice? Find(WorldObjectItem item) =>
        devices.Values.Where(device => device.Item == (byte)item).MaxBy(device => device.Order);

    /// <summary>A peer set a device down.</summary>
    /// <param name="request">Its head, item, position and tail.</param>
    /// <returns>The records that publish it.</returns>
    public List<RuleRecord> SetDown(IReadOnlyList<byte[]> request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var head = request[0];
        var item = request[1];
        var device = Add(PlacedDeviceBodiesUtils.ObjectIdOf(head), item[1], request[2], request[3]);
        return Publish(
            [head[0], (byte)WorldObjectEvent.SetDown, .. head[2..]],
            PlacedDeviceBodiesUtils.Item(device.Item, item[2], device.Order, item[5]),
            device);
    }

    /// <summary>This host sets a device down for a bot, whose client is this host.</summary>
    /// <param name="slot">The bot's slot.</param>
    /// <param name="item">The item.</param>
    /// <param name="at">Where it stands.</param>
    /// <returns>The records that publish it.</returns>
    public List<RuleRecord> SetDown(byte slot, WorldObjectItem item, RuleStagePoint at)
    {
        var device = Add(
            FreeObjectId(slot),
            (byte)item,
            PlacedDeviceBodiesUtils.Position(at),
            PlacedDeviceBodiesUtils.EmptyTail());
        return Publish(
            PlacedDeviceBodiesUtils.Head((byte)WorldObjectEvent.SetDown, device.ObjectId, slot, 0),
            PlacedDeviceBodiesUtils.Item(device.Item, 0, device.Order, 0),
            device);
    }

    /// <summary>The devices lying in the round.</summary>
    /// <returns>Their object ids.</returns>
    public IReadOnlySet<ushort> Lying() => devices.Keys.ToHashSet();

    /// <summary>This host sets a trap down for a bot, with the tag and tail every captured trap carries.</summary>
    /// <param name="slot">The bot's slot.</param>
    /// <param name="item">The trap.</param>
    /// <param name="at">Where it lies.</param>
    /// <returns>Its object id, and the records that publish it.</returns>
    public (ushort ObjectId, List<RuleRecord> Records) SetDownTrap(byte slot, WorldObjectItem item, RuleStagePoint at)
    {
        var device = Add(
            FreeObjectId(slot), (byte)item, PlacedDeviceBodiesUtils.Position(at), PlacedDeviceBodiesUtils.TrapTail());
        return (device.ObjectId, Publish(
            PlacedDeviceBodiesUtils.Head((byte)WorldObjectEvent.SetDown, device.ObjectId, slot, 0),
            PlacedDeviceBodiesUtils.Item(device.Item, PlacedDeviceBodiesUtils.TrapTag, device.Order, 0),
            device));
    }

    /// <summary>This host takes a bot's trap out of the round.</summary>
    /// <param name="objectId">The trap.</param>
    /// <param name="reason">Why it goes.</param>
    /// <returns>The records that publish it, or none when it is gone already.</returns>
    public List<RuleRecord> RemoveTrap(ushort objectId, WorldObjectRemovalReason reason) =>
        devices.Remove(objectId, out var device)
            ? Publish(
                PlacedDeviceBodiesUtils.Head(
                    (byte)WorldObjectEvent.DeviceRemoved, objectId, WorldObjectHeadUtils.NoSlot, 0),
                PlacedDeviceBodiesUtils.Item(device.Item, PlacedDeviceBodiesUtils.TrapTag, device.Order, (byte)reason),
                device)
            : [];

    /// <summary>A peer asks for a device to be taken out of the round.</summary>
    /// <param name="request">Its head and item; the item's value is the reason.</param>
    /// <returns>The records that publish it, or none for a device this host never placed.</returns>
    public List<RuleRecord> Remove(IReadOnlyList<byte[]> request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var head = request[0];
        var item = request[1];
        if (!devices.Remove(PlacedDeviceBodiesUtils.ObjectIdOf(head), out var device))
        {
            return [];
        }

        return Publish(
            PlacedDeviceBodiesUtils.Head(
                (byte)WorldObjectEvent.DeviceRemoved,
                device.ObjectId,
                WorldObjectHeadUtils.NoSlot,
                PlacedDeviceBodiesUtils.LevelOf(head)),
            PlacedDeviceBodiesUtils.Item(device.Item, item[2], device.Order, item[5]),
            device);
    }

    /// <summary>States a device's level: the bomb's cooling.</summary>
    /// <param name="device">The device.</param>
    /// <param name="level">The level, up to <see cref="PlacedDeviceBodiesUtils.FullLevel"/>.</param>
    /// <returns>The records.</returns>
    public static List<RuleRecord> Update(PlacedDevice device, int level)
    {
        ArgumentNullException.ThrowIfNull(device);
        return
        [
            Record(PlacedDeviceBodiesUtils.Head(PlacedDeviceBodiesUtils.UpdateEvent, device.ObjectId, device.Owner, level)),
            Record(PlacedDeviceBodiesUtils.Item(device.Item, 0, device.Order, PlacedDeviceBodiesUtils.CoolingLevel)),
        ];
    }

    /// <summary>The rule itself ends a device: the bomb's blast and its defuse.</summary>
    /// <param name="device">The device.</param>
    /// <param name="slot">The player who ended it, or zero for nobody.</param>
    /// <param name="reason">Why it ended.</param>
    /// <returns>The records.</returns>
    public List<RuleRecord> End(PlacedDevice device, byte slot, WorldObjectRemovalReason reason)
    {
        ArgumentNullException.ThrowIfNull(device);
        devices.Remove(device.ObjectId);
        return
        [
            Record(PlacedDeviceBodiesUtils.Head((byte)WorldObjectEvent.Removed, device.ObjectId, WorldObjectHeadUtils.NoSlot, 0)),
            Record(PlacedDeviceBodiesUtils.Item(device.Item, slot, device.Order, (byte)reason)),
        ];
    }

    private ushort FreeObjectId(byte slot) =>
        Enumerable.Range(1, MaximumSerial)
            .Select(serial => CarriedItemBodiesUtils.ObjectId(slot, serial))
            .First(objectId => !devices.ContainsKey(objectId));

    private PlacedDevice Add(ushort objectId, byte item, byte[] position, byte[] tail)
    {
        // A request the client repeats keeps the order it was first given.
        var order = devices.TryGetValue(objectId, out var known) && known.Item == item ? known.Order : ++lastOrder;
        var device = new PlacedDevice(objectId, item, order, position, tail);
        devices[objectId] = device;
        logger.LogInformation(
            "Slot {Slot} set device 0x{ObjectId:x4} down (item 0x{Item:x2}, order {Order})",
            device.Owner,
            objectId,
            item,
            order);
        return device;
    }

    private static List<RuleRecord> Publish(byte[] head, byte[] item, PlacedDevice device) =>
        [Record(head), Record(item), Record(device.Position), Record(device.Tail)];

    private static RuleRecord Record(byte[] body) => new(RuleRecordStream.PlacedDevice, 0, body);
}
