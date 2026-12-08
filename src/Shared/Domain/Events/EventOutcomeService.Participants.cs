using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// The result a match's own players report when a dedicated host ran it.
/// </summary>
public sealed partial class EventOutcomeService
{
    /// <summary>
    /// Completes a match from the <c>0x43B0</c> report one of its players sent.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Every player of an event match reports, not only the host.</b> The 1.36
    /// client sends <c>0x43B0</c> from <c>P2P_EndSessionReportingEventTeams</c>
    /// (<c>0x274188</c>) whenever its session carries the event bit <c>0x400</c>, and
    /// a dedicated host is no client, so the players' reports are the only terminal
    /// result such a match has. The first one that resolves decides it.
    /// </para>
    /// <para>
    /// <b>A report names the sides by the reporter's own record.</b> The client picks
    /// <c>rec+0x14</c> as the winner when side 0 won and <c>rec+0x4C</c> otherwise,
    /// and this server writes each recipient's record with its own team first
    /// (<see cref="EventAssignmentUtils.WriteMatchFound"/>). The dedicated host seats
    /// the match's first team on side 0 and its second on side 1
    /// (<c>EventRoomService</c>), so a first-team player's report reads as written
    /// and a second-team player's report names the teams the other way round.
    /// </para>
    /// <para>
    /// A report of reason <c>0</c> is a round nobody won (the 0x43B0 spec's
    /// <c>outcome_reason</c>) and decides nothing.
    /// </para>
    /// </remarks>
    /// <param name="matchIdentifier">Match the report is for.</param>
    /// <param name="reporterIdentifier">Character that sent the report.</param>
    /// <param name="winnerIdentity">Identity the report named first.</param>
    /// <param name="loserIdentity">Identity the report named second.</param>
    /// <param name="outcomeReason">The report's reason word: 0 undecided, 2 or 5 decided.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>What the decision produced, or null when the report decided nothing.</returns>
    public async Task<EventOutcomeDecision?> ReportFromParticipantAsync(
        int matchIdentifier,
        int reporterIdentifier,
        int winnerIdentity,
        int loserIdentity,
        int outcomeReason,
        CancellationToken cancellationToken = default)
    {
        if (outcomeReason == 0)
        {
            return null;
        }

        await using var context = await CreateContextAsync(cancellationToken);
        var match = await context.EventMatches
            .AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.Identifier == matchIdentifier, cancellationToken);
        if (match is null || match.State != EventConstants.MatchAssignedState)
        {
            return null;
        }

        var teams = await context.EventTeams
            .AsNoTracking()
            .Include(team => team.Members)
            .Where(team => team.Identifier == match.FirstTeamIdentifier
                || team.Identifier == match.SecondTeamIdentifier)
            .ToListAsync(cancellationToken);
        var first = teams.FirstOrDefault(team => team.Identifier == match.FirstTeamIdentifier);
        var second = teams.FirstOrDefault(team => team.Identifier == match.SecondTeamIdentifier);
        if (first is null || second is null)
        {
            return null;
        }

        var reporterTeam = teams.FirstOrDefault(team =>
            team.Members.Any(member => member.CharacterIdentifier == reporterIdentifier));
        if (reporterTeam is null)
        {
            return null;
        }

        var named = EventOutcomeUtils.ResolveTerminalWinner(
            first.Identifier,
            first.OwnerCharacterIdentifier,
            second.Identifier,
            second.OwnerCharacterIdentifier,
            winnerIdentity,
            loserIdentity);
        if (named == 0)
        {
            return null;
        }

        var winner = reporterTeam.Identifier == second.Identifier
            ? (named == first.Identifier ? second.Identifier : first.Identifier)
            : named;
        var loser = winner == first.Identifier ? second.Identifier : first.Identifier;
        return await FinishAsync(matchIdentifier, winner, loser, cancellationToken);
    }
}
