using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Domain.Events;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameLobbyServer.Commands.Game.Events;

/// <summary>
/// Answers the snapshot selector the client sends when it opens an assigned
/// game. The reply is the full active-game snapshot, host environment included,
/// because the client rebuilds its event cache from it.
/// </summary>
public sealed class GetAssignedGameSnapshotHandler(
    EventAssignmentService assignmentService,
    SessionHelper sessionHelper) : ICommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        // Without a character there is no assignment to build a snapshot of.
        if (session.CharacterIdentifier is null)
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        var characterIdentifier = session.CharacterIdentifier.Value;

        // The request is one selector word and nothing else.
        if (packet.Payload.Length != EventConstants.SnapshotSelectorRequestWireSize)
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        var selector = new PacketReader(packet.Payload).ReadInt32();
        var assignment = await EventAssignmentSupport.FindForSessionAsync(
            session,
            characterIdentifier,
            assignmentService,
            cancellationToken);
        var team = assignment?.TeamOfCharacter(characterIdentifier);
        if (assignment is null || team is null || selector != assignment.ActiveStateIdentifier)
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        var writer = new PacketWriter();
        EventSnapshotUtils.WriteFull(writer, team);
        await sessionHelper.SendPacketAsync(
            session,
            CommandConstants.GetActiveGameSnapshotResult,
            writer.Build(),
            cancellationToken);

        // The snapshot reply clears the client's event caches, so the live
        // event state is restored immediately after it rather than on the next
        // screen the player opens. The restore quotes the team the snapshot just
        // wrote, because the client checks the record's leading pair against that
        // team record and drops a record quoting anything else.
        var activeEventWriter = new PacketWriter();
        EventActiveEventUtils.WriteActiveEventState(
            activeEventWriter,
            team.SnapshotIdentifier,
            team.Sequence,
            team.EventIdentifier,
            EventConstants.ActiveEventAssignedState,
            EventActiveEventService.BuildParticipantStates(team),
            team.HostEnvironment,
            assignment.ActivationTimeSeconds,
            flagByte: 0,
            detailByte: 0);
        await sessionHelper.SendPacketAsync(
            session,
            CommandConstants.ActiveEventStart,
            activeEventWriter.Build(),
            cancellationToken);
    }

    private Task RefuseAsync(TcpSession session, CancellationToken cancellationToken) =>
        sessionHelper.SendResultAsync(
            session,
            CommandConstants.GetActiveGameSnapshotResult,
            EventConstants.ResultActiveStateMismatch,
            cancellationToken);
}

/// <summary>
/// Confirms the assignment the client selected. A confirmation is only accepted
/// while the room it names is still held by that match and the match still holds
/// the confirming character, so a confirmation that lost a race is answered as a
/// mismatch rather than silently replacing a newer assignment.
/// </summary>
public sealed class ConfirmEventAssignmentHandler(
    EventAssignmentService assignmentService,
    SessionHelper sessionHelper) : ICommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        // Without a character there is no confirmation to attribute.
        if (session.CharacterIdentifier is null)
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        var characterIdentifier = session.CharacterIdentifier.Value;

        // A confirmation of another length is not the record the client sends.
        if (packet.Payload.Length != EventConstants.ConfirmationRequestWireSize)
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        var assignment = await EventAssignmentSupport.FindForSessionAsync(
            session,
            characterIdentifier,
            assignmentService,
            cancellationToken);
        var team = assignment?.TeamOfCharacter(characterIdentifier);
        if (assignment is null || team is null)
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        var writer = new PacketWriter();
        EventAssignedGameUtils.WriteConfirmationResponse(writer, characterIdentifier, team);
        await sessionHelper.SendPacketAsync(
            session,
            CommandConstants.ConfirmActiveGameAssignmentResult,
            writer.Build(),
            cancellationToken);
    }

    private Task RefuseAsync(TcpSession session, CancellationToken cancellationToken) =>
        sessionHelper.SendResultAsync(
            session,
            CommandConstants.ConfirmActiveGameAssignmentResult,
            EventConstants.ResultActiveStateMismatch,
            cancellationToken);
}

/// <summary>
/// Removes the caller from an assigned game, or releases the Tournament place
/// it holds. One command carries both because the client sends the same request
/// for either, and the reservation is tried first so a pending place is released
/// before a game entry is looked for.
/// <para>
/// The request names the entry by its key, which is the lobby it is played in,
/// and the reply quotes that key so the client drops the row it cached.
/// </para>
/// </summary>
public sealed class RemoveEventGameEntryHandler(
    EventAssignmentService assignmentService,
    EventGameEntryService gameEntryService,
    TournamentRegistrationService registrationService,
    TournamentWithdrawalService withdrawalService,
    SessionHelper sessionHelper) : ICommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        // Without a character there is no entry to remove.
        if (session.CharacterIdentifier is null)
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        var characterIdentifier = session.CharacterIdentifier.Value;

        // The request is one selector and nothing else.
        if (packet.Payload.Length != EventConstants.GameEntryRemoveRequestWireSize)
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        var requested = new PacketReader(packet.Payload).ReadInt32();
        var entry = await gameEntryService.FindForCharacterAsync(
            characterIdentifier,
            session.EventTeamIdentifier ?? 0,
            cancellationToken);

        // A player holds one entry, so the key only has to be one that entry could
        // have been shown under: its own, or the lobby the player is in when the
        // Tournament lobby was not running as the screen was opened.
        if (entry is null
            || (requested != 0
                && requested != entry.LobbyIdentifier
                && requested != session.LobbyIdentifier))
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        if (!await RemoveAsync(session, characterIdentifier, requested, cancellationToken))
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        var writer = new PacketWriter();
        writer.WriteInt32(0);
        writer.WriteInt32(entry.LobbyIdentifier);
        await sessionHelper.SendPacketAsync(
            session,
            CommandConstants.RemoveEventGameEntryResult,
            writer.Build(),
            cancellationToken);
    }

    private async Task<bool> RemoveAsync(
        TcpSession session,
        int characterIdentifier,
        int requested,
        CancellationToken cancellationToken)
    {
        if (await registrationService.FindLiveAsync(characterIdentifier, cancellationToken) is not null)
        {
            // A place in a field that has been drawn is not released, and saying it
            // was would tell the client its entry is gone while the bracket is
            // still waiting for it.
            return await withdrawalService.WithdrawAsync(characterIdentifier, cancellationToken)
                == TournamentCancelOutcome.Released;
        }

        // Leaving a game takes the pair apart for both teams, so it has to be named.
        if (requested == 0)
        {
            return false;
        }

        var assignment = await EventAssignmentSupport.FindForSessionAsync(
            session,
            characterIdentifier,
            assignmentService,
            cancellationToken);
        if (assignment is null)
        {
            return false;
        }

        await assignmentService.CancelAsync(assignment.MatchIdentifier, cancellationToken);
        return true;
    }

    private Task RefuseAsync(TcpSession session, CancellationToken cancellationToken) =>
        sessionHelper.SendResultAsync(
            session,
            CommandConstants.RemoveEventGameEntryResult,
            EventConstants.ResultActiveStateMismatch,
            cancellationToken);
}

/// <summary>
/// Serves the roster behind an assigned game. Both selectors must name the
/// assignment the caller holds, which is what keeps a cached detail screen from
/// being answered with a newer match's roster.
/// </summary>
public sealed class GetAssignedMemberInformationHandler(
    EventAssignmentService assignmentService,
    SessionHelper sessionHelper) : ICommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        // Without a character there is no roster to read.
        if (session.CharacterIdentifier is null)
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        var characterIdentifier = session.CharacterIdentifier.Value;

        // The request is the pair of selectors and nothing else.
        if (packet.Payload.Length != EventConstants.AssignedMemberInformationRequestWireSize)
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        var reader = new PacketReader(packet.Payload);
        var detailSelector = reader.ReadInt32();
        var snapshotSelector = reader.ReadInt32();
        var assignment = await EventAssignmentSupport.FindForSessionAsync(
            session,
            characterIdentifier,
            assignmentService,
            cancellationToken);
        var team = assignment?.TeamOfCharacter(characterIdentifier);
        if (assignment is null
            || team is null
            || detailSelector != assignment.ActiveStateIdentifier
            || snapshotSelector != assignment.ActiveStateIdentifier)
        {
            await RefuseAsync(session, cancellationToken);
            return;
        }

        var writer = new PacketWriter();
        EventAssignedGameUtils.WriteAssignedMemberInformation(writer, team);
        await sessionHelper.SendPacketAsync(
            session,
            CommandConstants.GetAssignedMemberInformationResult,
            writer.Build(),
            cancellationToken);
    }

    private Task RefuseAsync(TcpSession session, CancellationToken cancellationToken) =>
        sessionHelper.SendResultAsync(
            session,
            CommandConstants.GetAssignedMemberInformationResult,
            EventConstants.ResultActiveStateMismatch,
            cancellationToken);
}

/// <summary>
/// Shared lookup of the assignment a session holds. The team the session is
/// attached to is routing context, so it selects which match to read; the
/// match itself is still read from storage and never inferred from it.
/// </summary>
internal static class EventAssignmentSupport
{
    /// <summary>Finds the assignment of the team a session is attached to.</summary>
    /// <param name="session">Session asking.</param>
    /// <param name="characterIdentifier">Character the session belongs to.</param>
    /// <param name="assignmentService">Service that owns the assignments.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The assignment, or null when the character is in none.</returns>
    public static async Task<EventAssignment?> FindForSessionAsync(
        TcpSession session,
        int characterIdentifier,
        EventAssignmentService assignmentService,
        CancellationToken cancellationToken)
    {
        if (session.EventTeamIdentifier is null)
        {
            return null;
        }

        var teamIdentifier = session.EventTeamIdentifier.Value;

        var assignment = await assignmentService.FindByTeamAsync(teamIdentifier, cancellationToken);
        return assignment?.TeamOfCharacter(characterIdentifier) is null ? null : assignment;
    }
}
