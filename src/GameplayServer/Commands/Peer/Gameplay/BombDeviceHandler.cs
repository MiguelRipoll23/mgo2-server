using System.Collections.Concurrent;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rules;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Commands.Peer.Gameplay;

/// <summary>
/// Reads a peer's record on the placed-devices object for Bomb's defuse, and passes
/// the record on to the room as before.
/// </summary>
/// <remarks>
/// <para>
/// <b>The defuse is the bomb's own "gone" event.</b> The replay decoder reads the
/// placed bomb on object <c>0x125a</c> (the item-box state stream, <c>0x1a5a</c> in the
/// first round's set): event code <c>0xa0</c> with the item record
/// <c>01 2e &lt;slot&gt; &lt;?&gt; 00 &lt;reason&gt;</c>, reason <c>3</c> for a defuse by that
/// slot — five of five within 0.6–1.4 m of the bomb, using coolant — and reason
/// <c>1</c> for a blast, 60.0 s after the plant.
/// </para>
/// <para>
/// <b>The host decides it from the defenders' cooling.</b> A peer spraying coolant on
/// the planted bomb writes the device's update (<c>0x735828</c>), which is counted
/// toward <c>-time_to_defuse</c> (<see cref="RuleEngineService.NoteBombCoolingAsync"/>);
/// a ready-made defuse record from a peer is honoured too. Every record is relayed,
/// as the unhandled stream always was. The update is a head with action 1 and an item
/// record whose second byte is the cooling player's slot (<see cref="WorldObjectRecordType"/>).
/// </para>
/// <para>
/// <b>The plant is the device's set-down.</b> A carrier plants by readying the bomb
/// and setting it down ("Bomb can only be placed in certain areas", the item's own
/// text), and every peer that learns of the device builds the time bomb
/// (<c>0x7E7A10</c>), which marks the rule planted (<c>Bomb_MarkPlantedIfBombRule</c>,
/// <c>0x7639E0</c>). On the wire that is the stream's event: a head
/// <c>00 65 &lt;n&gt; &lt;slot &lt;&lt; 3&gt; …</c> (<see cref="WorldObjectEvent.SetDown"/>),
/// the item <c>01 2e …</c> and the position, each its own record in that order. The
/// item after a set-down head is the plant, not a cooling update.
/// </para>
/// </remarks>
/// <param name="roster">The room's members, which name the writer's slot.</param>
/// <param name="rules">The round's rule.</param>
/// <param name="logger">Logger of this handler.</param>
public sealed class BombDeviceHandler(
    Rooms.RoomRosterService roster,
    RuleEngineService rules,
    ILogger<BombDeviceHandler> logger) : IPeerCommandHandler
{
    /// <summary>Type of the device's item record.</summary>
    public const byte ItemRecordType = 0x01;

    /// <summary>Item id of the bomb.</summary>
    public const byte BombItem = 0x2e;

    /// <summary>Base's SOP destabilizer: the item a side buys and sets down.</summary>
    public const byte DestabilizerItem = 0x44;

    /// <summary>Reason byte of a defuse.</summary>
    public const byte DefusedReason = 0x03;

    private readonly ConcurrentDictionary<string, (byte Event, byte OwnerSlot)> lastHeads = new();
    private readonly ConcurrentDictionary<string, byte> pendingPlants = new();

    /// <summary>Every identifier the placed-devices object travels under.</summary>
    public static IReadOnlyList<ushort> Identifiers { get; } =
    [
        .. new[] { MatchRecordGenerationUtils.First.ItemBoxState, MatchRecordGenerationUtils.First.Sibling.ItemBoxState }
            .SelectMany(identifier => new[] { identifier, (ushort)(identifier | RuleRecordBodiesUtils.PayloadClassBit) }),
    ];

    /// <summary>Whether a body is the bomb device's item record: <c>01 2e …</c>, six bytes.</summary>
    /// <param name="body">The record's body.</param>
    /// <returns><c>true</c> for the bomb's own update.</returns>
    public static bool IsBombUpdate(ReadOnlySpan<byte> body) =>
        body.Length == 6 && body[0] == ItemRecordType && body[1] == BombItem;

    /// <summary>Whether a body is the bomb's defuse: <c>01 2e &lt;slot&gt; &lt;?&gt; 00 03</c>.</summary>
    /// <param name="body">The record's body.</param>
    /// <returns><c>true</c> for a defuse.</returns>
    public static bool IsDefuse(ReadOnlySpan<byte> body) =>
        body.Length == 6 && body[0] == ItemRecordType && body[1] == BombItem && body[5] == DefusedReason;

    /// <summary>
    /// Whether a body is an event's head: <c>00 &lt;event&gt; &lt;object id, 16&gt; &lt;tag &lt;&lt; 5 | actor slot, 16&gt;</c>
    /// (<see cref="WorldObjectHeadUtils"/>).
    /// </summary>
    /// <param name="body">The record's body.</param>
    /// <returns><c>true</c> for a head.</returns>
    public static bool IsHead(ReadOnlySpan<byte> body) =>
        body.Length == 6 && body[0] == (byte)WorldObjectRecordType.Head;

    /// <summary>
    /// The stage point of a position record: <c>x</c> and <c>z</c> are tenths of a stage
    /// unit and <c>y</c> stage units, each a signed little-endian sixteen.
    /// </summary>
    /// <param name="body">The record's body.</param>
    /// <returns>The point, or <c>null</c> for any other record.</returns>
    public static RuleStagePoint? PositionOf(ReadOnlySpan<byte> body) =>
        body.Length == 10 && body[0] == (byte)WorldObjectRecordType.Position
            ? new RuleStagePoint(
                (short)(body[1] | (body[2] << 8)) * 10,
                (short)(body[3] | (body[4] << 8)),
                (short)(body[5] | (body[6] << 8)) * 10)
            : null;

    /// <inheritdoc />
    public async Task HandleAsync(PeerContext context)
    {
        var body = context.Message.Body;
        var sender = context.Remote.ToString();
        var member = roster.Find(sender) ?? roster.Find(context.Session.DialBackAddress);

        // A plant waits for the position behind its item; anything else first
        // plants it where it is unknown.
        if (pendingPlants.TryRemove(sender, out var planter))
        {
            await rules.NoteBombSetDownAsync(planter, PositionOf(body));
        }

        var lastHead = lastHeads.TryGetValue(sender, out var head) ? head : default;
        if (IsHead(body))
        {
            // A set-down's object id is the placer's: owner << 11 | serial.
            lastHeads[sender] = (body[1], WorldObjectHeadUtils.OwnerSlotOf(body));
        }
        else if (IsBombUpdate(body) && lastHead.Event == (byte)WorldObjectEvent.SetDown && !IsDefuse(body))
        {
            var slot = lastHead.OwnerSlot;
            logger.LogInformation(
                "UDP {LocalPort}: {RemoteAddress} set the bomb down: slot {Slot} planted it",
                context.LocalPort,
                context.Remote,
                slot);
            pendingPlants[sender] = slot;
        }
        else if (body.Length >= 2 && body[0] == ItemRecordType && body[1] == DestabilizerItem
                 && lastHead.Event == (byte)WorldObjectEvent.SetDown)
        {
            // **[I]** that the destabilizer travels the stream as the time bomb does:
            // its device (0x7DEC70) is built from the same set-down.
            logger.LogInformation(
                "UDP {LocalPort}: {RemoteAddress} set the destabilizer down: slot {Slot}",
                context.LocalPort,
                context.Remote,
                lastHead.OwnerSlot);
            await rules.NoteDestabilizerSetDownAsync(lastHead.OwnerSlot);
        }
        else if (IsBombUpdate(body) && !IsDefuse(body) && member is not null)
        {
            // A peer writes the bomb's update only from its own cooling path
            // (0x7E6270's client branch, 0x735828); the host sums it.
            await rules.NoteBombCoolingAsync(member.SessionSlot);
        }
        else if (IsDefuse(body))
        {
            logger.LogInformation(
                "UDP {LocalPort}: {RemoteAddress} reports the bomb defused by slot {Slot}",
                context.LocalPort,
                context.Remote,
                body[2]);
            await rules.NoteBombDefusedAsync(body[2]);
        }

        var relay = context.Relay ?? context.Broadcast;
        await relay(context.Message.Type, body, context.Message.Flags);
    }
}
