using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.GameplayServer.Rules;
using Mgo2Server.GameplayServer.StageObjects;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Commands.Peer.Gameplay;

/// <summary>
/// Takes a peer's dog tag request — the state, a pickup, a drop — and writes the host's
/// answer to the whole room.
/// </summary>
/// <param name="roster">The room's members, which name the writer's slot.</param>
/// <param name="positions">The players' positions, where a carried tag is put down.</param>
/// <param name="rules">The round's rule, which owns the tags.</param>
/// <param name="logger">Logger of this handler.</param>
public sealed class DogTagHandler(
    RoomRosterService roster,
    PlayerPositionService positions,
    RuleEngineService rules,
    ILogger<DogTagHandler> logger) : IPeerCommandHandler
{
    /// <summary>Stage units in one unit of the actor stream's position record.</summary>
    private const int WireScale = 10;

    /// <inheritdoc />
    public async Task HandleAsync(PeerContext context)
    {
        var body = context.Message.Body;
        var peer = context.Remote.ToString();
        if ((roster.Find(peer) ?? roster.Find(context.Session.DialBackAddress)) is not { } member)
        {
            return;
        }

        RuleStagePoint? position = positions.TryGet(member.CharacterId, out var reported)
            ? new RuleStagePoint(reported.X * WireScale, reported.Y * WireScale, reported.Z * WireScale)
            : null;
        var identifier = StageObjectIdentifiersUtils.WireOf(context.Message.Type);
        var answers = rules.RequestDogTag(identifier, member.SessionSlot, peer, body, position);
        foreach (var answer in answers)
        {
            await context.Send(identifier, answer, 0);
            await context.Broadcast(identifier, answer, 0);
        }

        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug(
                "UDP {LocalPort}: slot {Slot} asked {Body} of the dog tags; the room is written {Answers}",
                context.LocalPort,
                member.SessionSlot,
                Convert.ToHexString(body),
                answers.Count == 0 ? "nothing" : string.Join(' ', answers.Select(Convert.ToHexString)));
        }
    }
}
