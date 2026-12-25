using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// The result a dedicated host states for the match it ran.
/// </summary>
public sealed partial class EventMatchService
{
    /// <summary>
    /// Records which side took a match that is still in play. The lobby's outcome sweep
    /// finishes it from there, because the sessions that are told live in that process
    /// (<see cref="EventOutcomeService.TryCompleteAsync"/>).
    /// </summary>
    /// <param name="matchIdentifier">Match that was played.</param>
    /// <param name="winningSide">Side that won: 0 for the first team, 1 for the second.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Whether the match was in play and now holds the result.</returns>
    public async Task<bool> RecordResultAsync(
        int matchIdentifier,
        byte winningSide,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var match = await context.EventMatches
            .FirstOrDefaultAsync(candidate => candidate.Identifier == matchIdentifier, cancellationToken);
        if (match is null || match.State != EventConstants.MatchAssignedState)
        {
            return false;
        }

        match.WinnerTeamIdentifier = winningSide == 0
            ? match.FirstTeamIdentifier
            : match.SecondTeamIdentifier;
        match.UpdatedAt = DateTimeOffset.UtcNow;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return false;
        }

        return true;
    }
}
