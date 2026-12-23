using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Domain.Events;
using Mgo2Server.Shared.Domain.Lobbies;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameLobbyServer.Commands.Game.Events;

/// <summary>Serves the event information record for the connected lobby's selector.</summary>
/// <param name="informationService">Service that builds the record.</param>
/// <param name="lobbyService">Service that owns the lobby metadata.</param>
/// <param name="roomPool">Service that owns the settings the hosts play with.</param>
/// <param name="sessionHelper">Helper used to write the reply.</param>
public sealed class GetEventInformationHandler(
    EventInformationService informationService,
    LobbyService lobbyService,
    EventHostRoomPoolService roomPool,
    SessionHelper sessionHelper) : ICommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        if (packet.Payload.Length != 1)
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        // The byte names which of the three event screens is being opened.
        var selector = packet.Payload[0];
        if (!EventConstants.IsEventSelector(selector))
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        // The record describes a lobby, so a connection in none has none to
        // describe.
        if (session.LobbyIdentifier is null)
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        var lobbyIdentifier = session.LobbyIdentifier.Value;

        var lobby = await lobbyService.FindByIdAsync(lobbyIdentifier, cancellationToken);
        if (lobby.SubtypeIdentifier != selector)
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        await sessionHelper.SendPacketAsync(
            session,
            CommandConstants.GetEventInformationResult,
            informationService.BuildRecord(
                selector,
                await roomPool.FindEnvironmentAsync(selector, cancellationToken)),
            cancellationToken);
    }

    private Task RefuseAsync(TcpSession session, CancellationToken cancellationToken) =>
        sessionHelper.SendResultAsync(
            session,
            CommandConstants.GetEventInformationResult,
            ErrorCodeConstants.ResultGeneral,
            cancellationToken);
}

/// <summary>
/// Serves the event information record for one event, which is what a detail
/// screen opened from a browse-list row asks for. The client keeps the
/// identifier it sent and drops a <c>0x4905</c> whose identifier differs
/// (<c>0xF16850</c>), leaving the screen loading forever, so the reply always
/// echoes the identifier asked for.
/// </summary>
/// <param name="informationService">Service that builds the record.</param>
/// <param name="scheduleService">Service that owns the listed events.</param>
/// <param name="roomPool">Service that owns the settings the hosts play with.</param>
/// <param name="sessionHelper">Helper used to write the reply.</param>
public sealed class GetEventInformationByIdHandler(
    EventInformationService informationService,
    EventScheduleService scheduleService,
    EventHostRoomPoolService roomPool,
    SessionHelper sessionHelper) : ICommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        var eventIdentifier = packet.Payload.Length == 4
            ? (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(packet.Payload)
            : 0;

        // The transient record is the standing Survival event; any other
        // identifier is a browse-list row and is described as its own mode.
        int? selector = eventIdentifier == EventConstants.TransientEventIdentifier
            ? EventConstants.SurvivalSelector
            : (await scheduleService.FindPublishedAsync(eventIdentifier, cancellationToken))?.LobbySubtype;
        if (selector is null)
        {
            await sessionHelper.SendResultAsync(
                session,
                CommandConstants.GetEventInformationByIdResult,
                ErrorCodeConstants.ResultGeneral,
                cancellationToken);
            return;
        }

        await sessionHelper.SendPacketAsync(
            session,
            CommandConstants.GetEventInformationByIdResult,
            informationService.BuildRecord(
                eventIdentifier,
                selector.Value,
                DateTimeOffset.UtcNow,
                await roomPool.FindEnvironmentAsync(selector.Value, cancellationToken)),
            cancellationToken);
    }
}

/// <summary>
/// Answers the saved team-creation preset request. No preset is stored, and the
/// client's own not-found path builds localized defaults, so the documented
/// not-found result is returned rather than a synthesized empty preset.
/// </summary>
/// <param name="sessionHelper">Helper used to write the reply.</param>
public sealed class GetTeamCreateInformationHandler(
    SessionHelper sessionHelper) : ICommandHandler
{
    /// <inheritdoc />
    public Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        var result = packet.Payload.Length == 0
            ? EventConstants.TeamCreatePresetNotFound
            : ErrorCodeConstants.ResultGeneral;

        return sessionHelper.SendResultAsync(
            session,
            CommandConstants.GetTeamCreateInformationResult,
            result,
            cancellationToken);
    }
}

/// <summary>
/// Answers a directly reachable event screen whose success body is not
/// recovered. One handler serves all five commands, because they differ only in
/// their identifiers and the shape the screen sends.
/// </summary>
/// <param name="sessionHelper">Helper used to write the reply.</param>
public sealed class EventAdjacentRequestHandler(
    SessionHelper sessionHelper) : ICommandHandler
{
    /// <inheritdoc />
    public Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        if (!EventAdjacentRequestUtils.TryResolve(packet.Header.Command, out var request))
        {
            // A command with no mapping has no reply id either, so it is left
            // alone rather than answered with an identifier the client may not
            // parse.
            return Task.CompletedTask;
        }

        var result = request.IsExpectedShape(packet.Payload.Length)
            ? ErrorCodeConstants.ResultFeatureNotImplemented
            : ErrorCodeConstants.ResultGeneral;

        return sessionHelper.SendResultAsync(session, request.ResponseCommand, result, cancellationToken);
    }
}
