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
/// <param name="logger">Logger of this handler.</param>
public sealed class WorldObjectPickupHandler(ILogger<WorldObjectPickupHandler> logger) : IPeerCommandHandler
{
    private readonly ConcurrentDictionary<string, (ushort Type, byte[] Head)> pendingHeads = new();
    private readonly ConcurrentDictionary<ushort, byte> takers = new();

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

        if (WorldObjectPickupBodiesUtils.IsHead(body, WorldObjectEvent.TakeRequested)
            || WorldObjectPickupBodiesUtils.IsHead(body, WorldObjectEvent.TakenRemovalRequested))
        {
            pendingHeads[sender] = (context.Message.Type, body);
            return;
        }

        if (WorldObjectPickupBodiesUtils.IsItem(body) && pendingHeads.TryRemove(sender, out var pending))
        {
            await AnswerAsync(context, pending.Type, pending.Head, body);
            return;
        }

        // A head that is not followed by its item is passed on as it came.
        if (pendingHeads.TryRemove(sender, out var orphan))
        {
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
        if (head[1] == (byte)WorldObjectEvent.TakeRequested)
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

    private static async Task RelayAsync(PeerContext context, ushort type, byte[] body)
    {
        var relay = context.Relay ?? context.Broadcast;
        await relay(type, body, context.Message.Flags);
    }
}
