using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Domain.Events;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameLobbyServer.Commands.Game.Events;

/// <summary>
/// Answers a client that returns to its team, with the full snapshot it rebuilds its
/// event cache from. The team has an assigned game, or has entered a Tournament and
/// waits in its lobby for the draw.
/// <para>
/// The snapshot does not end the client's wait when it names an event: the end of the
/// entrant table does (<c>Parse_4A12_EventEntrantListEnd</c>, <c>0xF229BC</c>), and that
/// is only read once the active-event record has opened the same event.
/// </para>
/// </summary>
public sealed class GetAssignedGameSnapshotHandler(
    EventAssignmentService assignmentService,
    TournamentTeamReturnService returnService,
    EventEntrantTableService entrantTableService,
    EventHostRoomPoolService roomPool,
    SessionHelper sessionHelper) : ICommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        // The request is one selector word and nothing else.
        if (session.CharacterIdentifier is not { } characterIdentifier
            || packet.Payload.Length != EventConstants.SnapshotSelectorRequestWireSize)
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        var selector = new PacketReader(packet.Payload).ReadInt32();
        var entered = await returnService.ReturnAsync(session, cancellationToken);
        var assignment = await EventAssignmentSupport.FindForSessionAsync(
            session,
            characterIdentifier,
            assignmentService,
            cancellationToken);
        if (assignment?.TeamOfCharacter(characterIdentifier) is { } assignedTeam)
        {
            // The client names its team, as the game entry table gave it (0x98D8E0).
            if (selector != assignedTeam.SnapshotIdentifier && selector != assignment.ActiveStateIdentifier)
            {
                await RefuseAsync(session, cancellationToken);
                return;
            }

            await SendTeamAsync(
                session,
                assignedTeam,
                EventConstants.ActiveEventAssignedState,
                assignment.ActivationTimeSeconds,
                cancellationToken);
            if (await entrantTableService.BuildAsync(assignment, cancellationToken) is { } table)
            {
                await entrantTableService.PushAsync(session, assignment, assignedTeam, table, cancellationToken);
                return;
            }

            await SendEmptyTableAsync(session, assignedTeam, cancellationToken);
            return;
        }

        if (entered is null || selector != entered.Identifier)
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        var team = EventTeamService.BuildSnapshot(entered);
        team.HostEnvironment = await roomPool.FindEnvironmentAsync(team.MatchType, cancellationToken);
        await SendTeamAsync(
            session,
            team,
            EventConstants.TeamEnteredState,
            baseTimeSeconds: 0,
            cancellationToken);
        await SendEmptyTableAsync(session, team, cancellationToken);
    }

    /// <summary>
    /// Writes the snapshot, then the live event state it has just cleared. The state
    /// quotes the team of the snapshot, because the client drops a record that names
    /// another.
    /// </summary>
    private async Task SendTeamAsync(
        TcpSession session,
        EventSnapshot team,
        int teamState,
        int baseTimeSeconds,
        CancellationToken cancellationToken)
    {
        var writer = new PacketWriter();
        EventSnapshotUtils.WriteFull(writer, team);
        await sessionHelper.SendPacketAsync(
            session,
            CommandConstants.GetActiveGameSnapshotResult,
            writer.Build(),
            cancellationToken);

        var activeEventWriter = new PacketWriter();
        EventActiveEventUtils.WriteActiveEventState(
            activeEventWriter,
            team.SnapshotIdentifier,
            team.Sequence,
            team.EventIdentifier,
            teamState,
            EventActiveEventService.BuildParticipantStates(team),
            team.HostEnvironment,
            baseTimeSeconds,
            flagByte: 0,
            detailByte: 0);
        await sessionHelper.SendPacketAsync(
            session,
            CommandConstants.ActiveEventStart,
            activeEventWriter.Build(),
            cancellationToken);
    }

    private Task SendEmptyTableAsync(TcpSession session, EventSnapshot team, CancellationToken cancellationToken) =>
        EventEntrantListSupport.SendEmptyAsync(
            sessionHelper,
            session,
            CommandConstants.EventEntrantListStart,
            CommandConstants.EventEntrantListEnd,
            team.EventIdentifier,
            cancellationToken);

    private Task RefuseAsync(TcpSession session, CancellationToken cancellationToken) =>
        sessionHelper.SendResultAsync(
            session,
            CommandConstants.GetActiveGameSnapshotResult,
            EventConstants.ResultActiveStateMismatch,
            cancellationToken);
}
