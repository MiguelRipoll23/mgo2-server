using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.GameplayServer.StageObjects;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Commands.Peer.Gameplay;

/// <summary>
/// Takes what a peer writes on a turret, a mortar or a catapult and writes the host's answer
/// to the whole room, the asker included.
/// </summary>
/// <remarks>
/// The record itself is not relayed: a client acts on these streams only as the host writes
/// them, and a relayed request would also put another peer's numbers into the host's stream.
/// </remarks>
/// <param name="roster">The room's members, which name the writer's slot.</param>
/// <param name="objects">The stage's usable objects.</param>
/// <param name="matchSettings">The room's settings, which name the round's map.</param>
/// <param name="logger">Logger of this handler.</param>
public sealed class StageObjectHandler(
    RoomRosterService roster,
    StageObjectService objects,
    MatchSettingsService matchSettings,
    ILogger<StageObjectHandler> logger) : IPeerCommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(PeerContext context)
    {
        var body = context.Message.Body;
        var peer = context.Remote.ToString();
        if ((roster.Find(peer) ?? roster.Find(context.Session.DialBackAddress)) is not { } member)
        {
            return;
        }

        var identifier = StageObjectIdentifiersUtils.WireOf(context.Message.Type);
        var answers = objects.Receive(
            identifier,
            member.SessionSlot,
            peer,
            body,
            matchSettings.Map,
            GameClockUtils.NowMilliseconds);
        foreach (var answer in answers)
        {
            await context.Send(identifier, answer, 0);
            await context.Broadcast(identifier, answer, 0);
        }

        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug(
                "UDP {LocalPort}: slot {Slot} wrote {Body} on stage object 0x{Identifier:x4}; the room is written {Answers}",
                context.LocalPort,
                member.SessionSlot,
                Convert.ToHexString(body),
                identifier,
                answers.Count == 0 ? "nothing" : string.Join(' ', answers.Select(Convert.ToHexString)));
        }
    }
}
