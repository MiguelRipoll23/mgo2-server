using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Domain.Events;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameLobbyServer.Commands.Game.Events;

/// <summary>
/// Withdraws the caller from the Tournament, which is how a player leaves the "Searching for a
/// team to join" screen: the client only moves on when the result is zero, and shows "Unable to
/// cancel Tournament" (1503) otherwise.
/// <para>
/// The player gives up the place they hold. When the sweep has just given them a team instead,
/// it is that team they leave, like the team they entered with.
/// </para>
/// </summary>
public sealed class WithdrawFromTournamentHandler(
    TournamentWithdrawalService withdrawalService,
    EventMatchmakingService matchmakingService,
    EventTeamMemberService memberService,
    SessionHelper sessionHelper) : ICommandHandler
{
    /// <summary>Logical size of the request: one event identifier.</summary>
    private const int RequestWireSize = 4;

    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        if (session.CharacterIdentifier is not { } characterIdentifier
            || packet.Payload.Length != RequestWireSize)
        {
            await ReplyAsync(session, ErrorCodeConstants.ResultGeneral, cancellationToken);
            return;
        }

        // A character holds one place at most, so the event the request names adds nothing.
        var outcome = await withdrawalService.WithdrawAsync(characterIdentifier, cancellationToken);
        if (outcome == TournamentCancelOutcome.AlreadyFrozen)
        {
            // The bracket is waiting for this team, so its place is not given up.
            await ReplyAsync(session, EventConstants.ResultActiveStateMismatch, cancellationToken);
            return;
        }

        if (session.EventTeamIdentifier is { } teamIdentifier)
        {
            // The queue and any match are released before the roster changes, so the team is
            // never paired with a member missing.
            await matchmakingService.CancelAsync(teamIdentifier, cancellationToken);
            await memberService.LeaveAsync(teamIdentifier, characterIdentifier, cancellationToken);
            session.EventTeamIdentifier = null;
        }

        // Holding nothing is what was asked for, so a repeat succeeds too.
        await ReplyAsync(session, ErrorCodeConstants.ResultNone, cancellationToken);
    }

    private Task ReplyAsync(TcpSession session, uint result, CancellationToken cancellationToken) =>
        sessionHelper.SendResultAsync(
            session,
            CommandConstants.WithdrawFromTournamentResult,
            result,
            cancellationToken);
}
