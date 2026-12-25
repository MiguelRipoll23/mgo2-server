using System.Collections.Concurrent;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rules;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Commands.Peer.Gameplay;

/// <summary>
/// Reads a peer's events on the placed-devices stream (<c>0x1a5a</c>, <c>0x125a</c>) —
/// mines, C4, the destabilizer and the time bomb — and hands each whole one to the rule
/// engine, which publishes the host's answer to the room and to the asker
/// (<see cref="RuleEngineService.NotePlacedDeviceAsync"/>).
/// </summary>
/// <remarks>
/// An event is a run of records: a head and its item, and for a set-down the position and
/// the tail. They are kept until the run is whole. What the host does not answer is relayed
/// to the other peers as it came.
/// </remarks>
/// <param name="roster">The room's members, which name the writer's slot.</param>
/// <param name="rules">The round's rule.</param>
/// <param name="logger">Logger of this handler.</param>
public sealed class PlacedDeviceHandler(
    Rooms.RoomRosterService roster,
    RuleEngineService rules,
    ILogger<PlacedDeviceHandler> logger) : IPeerCommandHandler
{
    private readonly ConcurrentDictionary<string, List<UdpMessage>> pending = new();

    /// <summary>Every identifier the placed-devices object travels under.</summary>
    public static IReadOnlyList<ushort> Identifiers { get; } =
    [
        .. new[] { MatchRecordGenerationUtils.First.ItemBoxState, MatchRecordGenerationUtils.First.Sibling.ItemBoxState }
            .SelectMany(identifier => new[] { identifier, (ushort)(identifier | RuleRecordBodiesUtils.PayloadClassBit) }),
    ];

    /// <inheritdoc />
    public async Task HandleAsync(PeerContext context)
    {
        var sender = context.Remote.ToString();
        var body = context.Message.Body;
        if (PlacedDeviceBodiesUtils.IsHead(body))
        {
            // The run before it never became whole.
            if (pending.TryRemove(sender, out var unfinished))
            {
                await RelayAsync(context, unfinished);
            }

            pending[sender] = [context.Message];
            return;
        }

        if (!pending.TryGetValue(sender, out var records))
        {
            await RelayAsync(context, [context.Message]);
            return;
        }

        records.Add(context.Message);
        if (records.Count < PlacedDeviceBodiesUtils.RecordsOf(PlacedDeviceBodiesUtils.ActionOf(records[0].Body)))
        {
            return;
        }

        pending.TryRemove(sender, out _);
        await AnswerAsync(context, records);
    }

    private async Task AnswerAsync(PeerContext context, List<UdpMessage> records)
    {
        var bodies = records.Select(record => record.Body).ToList();
        var member = roster.Find(context.Remote.ToString()) ?? roster.Find(context.Session.DialBackAddress);
        logger.LogDebug(
            "UDP {LocalPort}: {RemoteAddress} (slot {Slot}) writes device event {Records}",
            context.LocalPort,
            context.Remote,
            member?.SessionSlot,
            string.Join(' ', bodies.Select(Convert.ToHexString)));
        if (member is null || !await rules.NotePlacedDeviceAsync(member.SessionSlot, bodies))
        {
            await RelayAsync(context, records);
            return;
        }

        // **[I]** that the destabilizer travels the stream as the time bomb does: its
        // device (0x7DEC70) is built from the same set-down.
        if (PlacedDeviceBodiesUtils.ActionOf(bodies[0]) == PlacedDeviceBodiesUtils.SetDownAction
            && bodies[1][1] == (byte)WorldObjectItem.BaseBuster)
        {
            await rules.NoteDestabilizerSetDownAsync(member.SessionSlot);
        }
    }

    private static async Task RelayAsync(PeerContext context, List<UdpMessage> records)
    {
        var relay = context.Relay ?? context.Broadcast;
        foreach (var record in records)
        {
            await relay(record.Type, record.Body, record.Flags);
        }
    }
}
