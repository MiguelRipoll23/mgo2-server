using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Who carries a box's item — the drum can, the ENVG — and the drop the host owes the
/// room when that player leaves the round with it, so another player can take it up.
/// </summary>
/// <remarks>
/// <para>
/// <b>A carrier who falls drops the item itself.</b> Its client writes the drop under
/// its own object id (ELF <c>0x729888</c>) and the host publishes it back to everyone
/// (<c>WorldObjectPickupHandler</c>), so this host writes nothing for a carrier who is
/// down: a second drop of its own landed on the same object id and left the item
/// impossible to take. Only a carrier who left the round, whose client can write
/// nothing more, is dropped here (<see cref="CarriedItemBodiesUtils"/>).
/// </para>
/// <para>
/// The round's two boxes are objects <c>1</c> (the ENVG) and <c>2</c> (the drum can),
/// the numbers their opening events give them; a dropped item is the dropper's slot
/// above a serial (<see cref="CarriedItemBodiesUtils.ObjectId"/>). A peer's take
/// request carries whatever item byte its buffer last held, so the item is known from
/// the object id alone.
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class CarriedItemService(ILogger<CarriedItemService> logger)
{
    /// <summary>The object id of the round's first box, the ENVG.</summary>
    public const ushort EnvgBoxObjectId = 1;

    /// <summary>The object id of the round's second box, the drum can.</summary>
    public const ushort DrumCanBoxObjectId = 2;

    /// <summary>The first placement order a drop takes: the two boxes hold 1 and 2.</summary>
    private const ushort FirstDropOrder = 3;

    private readonly Lock gate = new();
    private readonly Dictionary<ushort, WorldObjectItem> objects = [];
    private readonly Dictionary<byte, (ushort ObjectId, WorldObjectItem Item)> carriers = [];
    private readonly Dictionary<byte, int> serials = [];
    private readonly Dictionary<byte, RuleStagePoint> lastPositions = [];
    private ushort nextOrder = FirstDropOrder;

    /// <summary>Starts a round: its two boxes stand, nobody carries anything.</summary>
    public void Begin()
    {
        lock (gate)
        {
            objects.Clear();
            carriers.Clear();
            serials.Clear();
            lastPositions.Clear();
            nextOrder = FirstDropOrder;
            objects[EnvgBoxObjectId] = WorldObjectItem.ENVG;
            objects[DrumCanBoxObjectId] = WorldObjectItem.DrumCan;
        }
    }

    /// <summary>The host gave a player an object off the object stream.</summary>
    /// <param name="objectId">The object.</param>
    /// <param name="slot">The taker's slot.</param>
    public void NoteTaken(ushort objectId, byte slot)
    {
        lock (gate)
        {
            if (objects.TryGetValue(objectId, out var item))
            {
                carriers[slot] = (objectId, item);
                logger.LogInformation("Slot {Slot} carries the {Item} (object 0x{ObjectId:x4})", slot, item, objectId);
            }
        }
    }

    /// <summary>
    /// A peer wrote a drop of its own: whatever it carried is no longer its, and the
    /// object it names lies in the world to be taken.
    /// </summary>
    /// <param name="slot">The dropper's slot.</param>
    /// <param name="objectId">The dropped object's id.</param>
    /// <param name="item">The item byte the drop names.</param>
    /// <returns>The host's placement order for the dropped object.</returns>
    public ushort NoteDroppedByPeer(byte slot, ushort objectId, byte item)
    {
        lock (gate)
        {
            if (carriers.Remove(slot, out var carried))
            {
                objects.Remove(carried.ObjectId);
                objects[objectId] = carried.Item;
            }
            else if (Enum.IsDefined((WorldObjectItem)item))
            {
                objects[objectId] = (WorldObjectItem)item;
            }

            return nextOrder++;
        }
    }

    /// <summary>
    /// Advances one beat: every carrier that fell or left the round lets its item go
    /// where it last stood.
    /// </summary>
    /// <param name="participants">The round's players.</param>
    /// <returns>The drops' bodies, four per drop.</returns>
    public List<byte[]> Advance(IReadOnlyList<RuleParticipant> participants)
    {
        lock (gate)
        {
            var bySlot = new Dictionary<byte, RuleParticipant>();
            foreach (var participant in participants)
            {
                bySlot.TryAdd(participant.Slot, participant);
                if (participant is { Alive: true, Position: { } position })
                {
                    lastPositions[participant.Slot] = position;
                }
            }

            var bodies = new List<byte[]>();
            foreach (var (slot, carried) in carriers.ToList())
            {
                // A carrier who is down drops the item from its own client.
                var holder = bySlot.GetValueOrDefault(slot);
                if (holder is not null)
                {
                    continue;
                }

                carriers.Remove(slot);
                var at = lastPositions.TryGetValue(slot, out var last) ? last : (RuleStagePoint?)null;
                if (at is not { } lying)
                {
                    logger.LogWarning("Slot {Slot} lost the {Item} with no known position; it is not dropped", slot, carried.Item);
                    continue;
                }

                var serial = serials.GetValueOrDefault(slot) % CarriedItemBodiesUtils.SerialMask + 1;
                serials[slot] = serial;
                var objectId = CarriedItemBodiesUtils.ObjectId(slot, serial);
                objects.Remove(carried.ObjectId);
                objects[objectId] = carried.Item;
                bodies.AddRange(CarriedItemBodiesUtils.Drop(objectId, slot, carried.Item, nextOrder++, lying));
                logger.LogInformation(
                    "Slot {Slot} left the round and drops the {Item} as object 0x{ObjectId:x4}",
                    slot,
                    carried.Item,
                    objectId);
            }

            return bodies;
        }
    }
}
