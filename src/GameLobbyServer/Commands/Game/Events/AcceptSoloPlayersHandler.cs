using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Domain.Events;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameLobbyServer.Commands.Game.Events;

/// <summary>
/// Opens the caller's Tournament team to solo players (<c>0x4F13</c>). On a zero result the
/// client sets the option in its own copy of the team.
/// </summary>
/// <param name="soloPlayerService">Service that owns the option.</param>
/// <param name="sessionHelper">Helper used to write the reply.</param>
public sealed class AcceptSoloPlayersHandler(
    TournamentSoloPlayerService soloPlayerService,
    SessionHelper sessionHelper) : ICommandHandler
{
    /// <summary>Size of the request: the event, the team and the answer.</summary>
    private const int RequestWireSize = 9;

    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        var isAccepted = false;
        if (session.CharacterIdentifier is { } characterIdentifier && packet.Payload.Length == RequestWireSize)
        {
            var reader = new PacketReader(packet.Payload);
            var eventIdentifier = reader.ReadInt32();
            var teamIdentifier = reader.ReadInt32();

            // The client only ever sends a yes: an accepted answer cannot be taken back.
            isAccepted = packet.Payload[^1] == 1
                && await soloPlayerService.AcceptAsync(
                    eventIdentifier,
                    teamIdentifier,
                    characterIdentifier,
                    cancellationToken);
        }

        await sessionHelper.SendResultAsync(
            session,
            CommandConstants.AcceptSoloPlayersResult,
            isAccepted ? ErrorCodeConstants.ResultNone : ErrorCodeConstants.ResultGeneral,
            cancellationToken);
    }
}
