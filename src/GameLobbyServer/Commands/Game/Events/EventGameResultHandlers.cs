using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Domain.Events;
using Mgo2Server.Shared.Domain.Games;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameLobbyServer.Commands.Game.Events;

/// <summary>
/// Handles the terminal result (<c>0x43B0</c>) a client reports as its event match ends.
/// <para>
/// The 1.36 client sends it from every seat, host or not, once its last game's
/// result screens are over (<c>Match_TickGameEndState</c> <c>0x7811D8</c> →
/// <c>P2P_EndSessionReportingEventTeams</c> <c>0x274188</c> →
/// <c>Tcp_SendEventMatchResult</c> <c>0xF11BB0</c>), and waits on wait slot
/// <c>0x3B</c> for the <c>0x43B1</c> answer. In a room a player hosts, the host's
/// report decides the match; in a dedicated host's room, the players' reports do.
/// </para>
/// <para>
/// This is the report that decides a match directly instead of inferring it from
/// the players' statistics. Both paths end in the same service, so accepting
/// this one does not fork the rules — it just means the outcome arrives as the
/// host states it rather than as the server reads it.
/// </para>
/// </summary>
public sealed class ReportEventGameResultHandler(
    EventOutcomeService outcomeService,
    EventMatchService matchService,
    GameService gameService,
    SessionHelper sessionHelper,
    ILogger<ReportEventGameResultHandler> logger) : ICommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        // Without a character there is nobody to attribute the report to.
        if (session.CharacterIdentifier is null)
        {
            await RefuseAsync(session, EventConstants.EventGameResultMalformed, cancellationToken);
            return;
        }

        var characterIdentifier = session.CharacterIdentifier.Value;

        // A report of another length is not the record a client sends.
        if (packet.Payload.Length != EventConstants.EventGameResultWireSize)
        {
            await RefuseAsync(session, EventConstants.EventGameResultMalformed, cancellationToken);
            return;
        }

        // A report is about the room its connection is in, and no other.
        if (session.GameIdentifier is null)
        {
            await RefuseAsync(session, EventConstants.EventGameResultNoRoom, cancellationToken);
            return;
        }

        var gameIdentifier = session.GameIdentifier.Value;

        var game = await gameService.FindByIdAsync(gameIdentifier, cancellationToken);
        if (game is null)
        {
            await RefuseAsync(session, EventConstants.EventGameResultNoRoom, cancellationToken);
            return;
        }

        var reader = new PacketReader(packet.Payload);
        _ = reader.ReadInt32();
        _ = reader.ReadUInt8();
        _ = reader.ReadInt32();
        var winnerIdentity = reader.ReadInt32();
        var loserIdentity = reader.ReadInt32();
        var outcomeReason = reader.ReadInt32();

        var matchIdentifier = await outcomeService.FindMatchForGameAsync(gameIdentifier, cancellationToken);
        if (matchIdentifier <= 0)
        {
            // Every player of a dedicated host's match reports, so all but the first
            // arrive after the match was decided and gave its room back. Each of them
            // is waiting on wait slot 0x3B for this answer, so a room that hosts event
            // matches answers it as taken; any other room never played one.
            var hostsEvents = EventHostEligibilityUtils.IsHostRoleMode(game.LobbySubtype);
            if (hostsEvents)
            {
                await AcknowledgeAsync(session, cancellationToken);
            }
            else
            {
                await RefuseAsync(session, EventConstants.EventGameResultMalformed, cancellationToken);
            }

            return;
        }

        if (game.HostIdentifier == characterIdentifier)
        {
            // A player hosting the room states the result as the room's host.
            var decision = await outcomeService.ReportTerminalAsync(
                matchIdentifier,
                winnerIdentity,
                loserIdentity,
                cancellationToken);
            if (decision is null)
            {
                await RefuseAsync(session, EventConstants.EventGameResultMalformed, cancellationToken);
                return;
            }

            await AcknowledgeAsync(session, cancellationToken);
            return;
        }

        // A dedicated host sends no report, so its match is decided by its players'.
        // Only a member of one of the two teams may decide it.
        if (!await matchService.IsParticipantAsync(matchIdentifier, characterIdentifier, cancellationToken))
        {
            await RefuseAsync(session, EventConstants.EventGameResultNotHost, cancellationToken);
            return;
        }

        var outcome = await outcomeService.ReportFromParticipantAsync(
            matchIdentifier,
            characterIdentifier,
            winnerIdentity,
            loserIdentity,
            outcomeReason,
            cancellationToken);
        logger.LogInformation(
            "Event match {MatchIdentifier}: character {CharacterIdentifier} reported winner {WinnerIdentity}, "
            + "loser {LoserIdentity}, reason {OutcomeReason}; {Result}",
            matchIdentifier,
            characterIdentifier,
            winnerIdentity,
            loserIdentity,
            outcomeReason,
            outcome is { } decided
                ? $"team {decided.Winner} won, {decided.Delivered} session(s) told"
                : "it decided nothing, so the match waits for another report or for its room to empty");

        // The player is answered either way: the report was heard, and a match it
        // did not decide is decided by another report or given up when its room
        // empties (EventRoomReleaseService).
        await AcknowledgeAsync(session, cancellationToken);
    }

    private Task AcknowledgeAsync(TcpSession session, CancellationToken cancellationToken) =>
        sessionHelper.SendResultAsync(
            session,
            CommandConstants.ReportEventGameResultAck,
            ErrorCodeConstants.ResultNone,
            cancellationToken);

    private Task RefuseAsync(TcpSession session, int result, CancellationToken cancellationToken) =>
        sessionHelper.SendResultAsync(
            session,
            CommandConstants.ReportEventGameResultAck,
            unchecked((uint)result),
            cancellationToken);
}
