using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.GameplayServer.Rules;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Commands.Peer.Gameplay;

/// <summary>
/// Reads what a peer writes on a carried target's object — its request to take the
/// target, or the word that it let the target go — and hands it to the round's rule.
/// </summary>
/// <remarks>
/// <para>
/// <b>The target is the host's to give.</b> A peer near a free target writes
/// <c>00 &lt;its slot&gt;</c> on the target's object and waits; only the host's answer,
/// <c>00 &lt;holder&gt;</c> to every peer, moves the target onto a player
/// (<c>TgtObj_TickOwnership</c> and <c>TgtObj_SendHolderOrRequest</c>, native port
/// <c>0x102e7690</c>/<c>0x102e6cc0</c>). A request is therefore answered and not
/// relayed: relayed, two peers reaching for the same frog would each be told the
/// other's request and neither would be given it.
/// </para>
/// <para>
/// A record this host does not read on the object — anything other than a request
/// or a release — is relayed as every unhandled record is.
/// </para>
/// </remarks>
/// <param name="roster">The room's members, which name the writer's slot.</param>
/// <param name="positions">The players' positions, where a released target lies.</param>
/// <param name="rules">The round's rule.</param>
/// <param name="logger">Logger of this handler.</param>
public sealed class TargetObjectHandler(
    RoomRosterService roster,
    PlayerPositionService positions,
    RuleEngineService rules,
    ILogger<TargetObjectHandler> logger) : IPeerCommandHandler
{
    /// <summary>Stage units in one unit of the actor stream's position record.</summary>
    private const int WireScale = 10;

    /// <inheritdoc />
    public async Task HandleAsync(PeerContext context)
    {
        var body = context.Message.Body;
        var member = roster.Find(context.Remote.ToString())
            ?? roster.Find(context.Session.DialBack.ToString());
        if (RuleRecordBodiesUtils.TargetIndexOf(context.Message.Type) is { } index && member is not null)
        {
            RuleStagePoint? position = positions.TryGet(member.RemoteAddress, out var reported)
                ? new RuleStagePoint(reported.X * WireScale, reported.Y * WireScale, reported.Z * WireScale)
                : null;
            if (rules.NoteTargetRecord(index, member.SessionSlot, body, position))
            {
                if (logger.IsEnabled(LogLevel.Debug))
                {
                    logger.LogDebug(
                        "UDP {LocalPort}: slot {Slot} wrote {Body} on target {Index}; the round's rule answers it",
                        context.LocalPort,
                        member.SessionSlot,
                        Convert.ToHexString(body),
                        index);
                }

                return;
            }
        }

        var relay = context.Relay ?? context.Broadcast;
        await relay(context.Message.Type, body, context.Message.Flags);
    }
}
