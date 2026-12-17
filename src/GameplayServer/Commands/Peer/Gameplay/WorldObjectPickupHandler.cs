using System.Collections.Concurrent;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Commands.Peer.Gameplay;

/// <summary>
/// Answers a peer picking an object up off the world-object stream (<c>0x1a50</c>,
/// <c>0x1250</c>): an item box — the ENVG, the drum can — or an item another player
/// dropped.
/// </summary>
/// <remarks>
/// <para>
/// <b>The object is the host's to give.</b> A peer near an object writes a take request
/// (<see cref="WorldObjectEvent.TakeRequested"/>) and its item record, and holds nothing
/// until the host answers it with the same two records under
/// <see cref="WorldObjectEvent.Taken"/>. It then asks for the object to be taken out of
/// the world (<see cref="WorldObjectEvent.TakenRemovalRequested"/>), which the host
/// answers with <see cref="WorldObjectEvent.Removed"/>
/// (<see cref="WorldObjectPickupBodiesUtils"/>). Relayed unanswered, as every record of
/// this stream used to be, the request reached the other peers and never the host's
/// answer, so nobody could pick anything up.
/// </para>
/// <para>
/// <b>Each answer goes to the asker and to the room</b>: the room has to see the box
/// go as much as the asker has to hold it. A second request for an object another
/// player has just been given is not answered.
/// </para>
/// <para>
/// A head and its item record arrive as two records of one frame, so the head is
/// kept until the item behind it is read. Every other record of the stream is
/// relayed as before.
/// </para>
/// </remarks>
/// <param name="carriedItems">Who carries a box's item, so the host drops it when the carrier falls.</param>
/// <param name="logger">Logger of this handler.</param>
public sealed class WorldObjectPickupHandler(
    Rules.CarriedItemService carriedItems,
    ILogger<WorldObjectPickupHandler> logger) : IPeerCommandHandler
{
    private readonly ConcurrentDictionary<string, (ushort Type, byte[] Head)> pendingHeads = new();
    private readonly ConcurrentDictionary<ushort, byte> takers = new();
    private readonly ConcurrentDictionary<string, List<UdpMessage>> pendingDrops = new();

    /// <summary>
    /// The object stream's identifiers: both rounds' sets, each with and without the
    /// payload class bit.
    /// </summary>
    public static IReadOnlyList<ushort> Identifiers { get; } =
    [
        .. new[] { MatchRecordGenerationUtils.First.ItemBox, MatchRecordGenerationUtils.First.Sibling.ItemBox }
            .SelectMany(identifier => new[] { identifier, (ushort)(identifier | Rules.RuleRecordBodiesUtils.PayloadClassBit) }),
    ];

    /// <inheritdoc />
    public async Task HandleAsync(PeerContext context)
    {
        var body = context.Message.Body;
        var sender = context.Remote.ToString();

        if (WorldObjectPickupBodiesUtils.IsRequest(body, WorldObjectEvent.TakeRequested)
            || WorldObjectPickupBodiesUtils.IsRequest(body, WorldObjectEvent.TakenRemovalRequested))
        {
            pendingHeads[sender] = (context.Message.Type, body);
            return;
        }

        if (WorldObjectPickupBodiesUtils.IsItem(body) && pendingHeads.TryRemove(sender, out var pending))
        {
            await AnswerAsync(context, pending.Type, pending.Head, body);
            return;
        }

        // A peer's drop — head, item, position, tail — is kept whole and published
        // back to the dropper as well as to the room (DropAsync).
        if (WorldObjectPickupBodiesUtils.IsRequest(body, WorldObjectEvent.Dropped))
        {
            await FlushDropAsync(context, sender);
            pendingDrops[sender] = [context.Message];
            return;
        }

        if (pendingDrops.TryGetValue(sender, out var drop))
        {
            drop.Add(context.Message);
            if (drop.Count < Rules.CarriedItemBodiesUtils.DropRecords)
            {
                return;
            }

            pendingDrops.TryRemove(sender, out _);
            await DropAsync(context, drop);
            return;
        }

        // A head this host does not answer is passed on; its bytes are logged, since
        // no other line says what a peer asked of an object.
        if (body.Length == WorldObjectPickupBodiesUtils.RecordLength
            && body[0] == (byte)WorldObjectRecordType.Head
            && body.AsSpan(1).IndexOfAnyExcept((byte)0) >= 0)
        {
            logger.LogDebug(
                "UDP {LocalPort}: object head {Body} (0x{Type:x4}) from {Sender} is relayed unanswered",
                context.LocalPort,
                Convert.ToHexString(body),
                context.Message.Type,
                sender);
        }

        // A head that is not followed by its item is passed on as it came.
        if (pendingHeads.TryRemove(sender, out var orphan))
        {
            logger.LogDebug(
                "UDP {LocalPort}: object head {Head} from {Sender} was followed by {Body} (0x{Type:x4}), not its item; both are relayed unanswered",
                context.LocalPort,
                Convert.ToHexString(orphan.Head),
                sender,
                Convert.ToHexString(body),
                context.Message.Type);
            await RelayAsync(context, orphan.Type, orphan.Head);
        }

        await RelayAsync(context, context.Message.Type, body);
    }

    private async Task AnswerAsync(PeerContext context, ushort headType, byte[] head, byte[] item)
    {
        var objectId = WorldObjectPickupBodiesUtils.ObjectIdOf(head);
        var slot = WorldObjectHeadUtils.ActorSlotOf(head);
        byte[] answerHead;
        byte[] answerItem;
        if (WorldObjectPickupBodiesUtils.IsRequest(head, WorldObjectEvent.TakeRequested))
        {
            if (takers.TryGetValue(objectId, out var taker) && taker != slot)
            {
                logger.LogDebug(
                    "UDP {LocalPort}: slot {Slot} asked for object 0x{ObjectId:x4}, already given to slot {Taker}",
                    context.LocalPort,
                    slot,
                    objectId,
                    taker);
                return;
            }

            takers[objectId] = slot;
            carriedItems.NoteTaken(objectId, slot);
            answerHead = WorldObjectPickupBodiesUtils.Taken(head);
            answerItem = item;
            logger.LogInformation(
                "UDP {LocalPort}: slot {Slot} picks up object 0x{ObjectId:x4} (item 0x{Item:x2})",
                context.LocalPort,
                slot,
                objectId,
                item[1]);
        }
        else
        {
            takers.TryRemove(objectId, out _);
            answerHead = WorldObjectPickupBodiesUtils.Removed(head);
            answerItem = WorldObjectPickupBodiesUtils.RemovedItem(item);
            logger.LogDebug(
                "UDP {LocalPort}: object 0x{ObjectId:x4} taken out of the world for slot {Slot}",
                context.LocalPort,
                objectId,
                slot);
        }

        // The head keeps the request's identifier (0x9a50 in the capture) and the item
        // record goes plain, as the real host writes them.
        var itemType = (ushort)(headType & ~Rules.RuleRecordBodiesUtils.PayloadClassBit);
        if (context.SendRecords is { } sendRecords)
        {
            await sendRecords(
            [
                UdpMessage.Create(headType, answerHead, context.Message.Flags),
                UdpMessage.Create(itemType, answerItem, context.Message.Flags),
            ]);
        }
        else
        {
            await context.Send(headType, answerHead, context.Message.Flags);
            await context.Send(itemType, answerItem, context.Message.Flags);
        }

        await context.Broadcast(headType, answerHead, context.Message.Flags);
        await context.Broadcast(itemType, answerItem, context.Message.Flags);
    }

    /// <summary>
    /// Publishes a peer's drop to the room and back to the dropper.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The dropper's client writes the drop and waits for the host to publish it.</b>
    /// Its drop writer (ELF <c>0x729888</c>) sends action 4 under its own object id —
    /// its slot above its serial — and only a host applies it locally. The host's
    /// action-4 arm of <c>PlacedDevice_HostDispatchAction</c> (<c>0x732998</c>) stores
    /// the record and publishes it as <c>0x64</c> (the client asks with <c>0x04</c>, as the local run's log shows) and publishes the entry to
    /// every peer, the dropper among them, which is the <c>0x64</c> group
    /// <c>grabbing-items-and-objetives.pcapng</c> shows a third player at 232.28 s. A
    /// drop relayed to the others alone left it on the dropper's side as a request
    /// nobody answered, and that player could not take the item up again.
    /// </para>
    /// <para>
    /// The item record's placement order is the host's (<c>0x7315A8</c>); the peer's
    /// carries whatever its buffer held, so this host writes its own.
    /// </para>
    /// </remarks>
    private async Task DropAsync(PeerContext context, List<UdpMessage> records)
    {
        // The client asks with state 0 (`04`); the host publishes state 3 (`64`), the
        // event every peer places the dropped object on.
        var head = records[0].Body;
        if (head[1] != (byte)WorldObjectEvent.Dropped)
        {
            head = [.. head];
            head[1] = (byte)WorldObjectEvent.Dropped;
            records[0] = records[0] with { Body = head };
        }

        // The published head rides under the payload class bit and the rest plain, as
        // the reference host writes a drop (CarriedItemBodiesUtils).
        records[0] = records[0] with { Type = (ushort)(records[0].Type | Rules.RuleRecordBodiesUtils.PayloadClassBit) };

        var slot = WorldObjectHeadUtils.ActorSlotOf(head);
        var objectId = WorldObjectPickupBodiesUtils.ObjectIdOf(head);
        var item = records[1].Body;
        if (WorldObjectPickupBodiesUtils.IsItem(item))
        {
            var order = carriedItems.NoteDroppedByPeer(slot, objectId, item[1]);
            item = [.. item];
            item[3] = (byte)order;
            item[4] = (byte)(order >> 8);
            records[1] = records[1] with { Body = item };
        }

        logger.LogInformation(
            "UDP {LocalPort}: slot {Slot} drops object 0x{ObjectId:x4} (item 0x{Item:x2}); published to the room and back to the dropper",
            context.LocalPort,
            slot,
            objectId,
            item.Length > 1 ? item[1] : 0);

        if (context.SendRecords is { } sendRecords)
        {
            await sendRecords([.. records]);
        }
        else
        {
            foreach (var record in records)
            {
                await context.Send(record.Type, record.Body, record.Flags);
            }
        }

        foreach (var record in records)
        {
            await context.Broadcast(record.Type, record.Body, record.Flags);
        }
    }

    /// <summary>Relays an unfinished drop as it came, when the next head starts.</summary>
    private async Task FlushDropAsync(PeerContext context, string sender)
    {
        if (pendingDrops.TryRemove(sender, out var unfinished))
        {
            foreach (var record in unfinished)
            {
                await RelayAsync(context, record.Type, record.Body);
            }
        }
    }

    private static async Task RelayAsync(PeerContext context, ushort type, byte[] body)
    {
        var relay = context.Relay ?? context.Broadcast;
        await relay(type, body, context.Message.Flags);
    }
}
