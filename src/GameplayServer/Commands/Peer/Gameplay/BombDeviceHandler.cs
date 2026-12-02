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
/// as the unhandled stream always was. **[U]** the update's exact layout: this host
/// reads its item byte only.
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

    /// <summary>Reason byte of a defuse.</summary>
    public const byte DefusedReason = 0x03;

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

    /// <inheritdoc />
    public async Task HandleAsync(PeerContext context)
    {
        var body = context.Message.Body;
        var member = roster.Find(context.Remote.ToString()) ?? roster.Find(context.Session.DialBack.ToString());
        if (IsBombUpdate(body) && !IsDefuse(body) && member is not null)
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
