using Mgo2Server.Shared.Persistence.Entities;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// The abandoned-match half of <see cref="EventMatchmakingService"/>: a match
/// that holds a room nobody from either team ever reached is given up, so the
/// room goes back to the pool for the next pair.
/// <para>
/// Without it a match whose players never arrived — a peer connection that
/// never formed, a client that left the screen, a team that re-formed — keeps
/// its claim on the host forever, and every later pairing is refused the only
/// room that could take it.
/// </para>
/// </summary>
public sealed partial class EventMatchmakingService
{
    /// <summary>
    /// Cancels an abandoned match and forgets the pairing this process held for
    /// its two teams. Neither team is re-queued: its members are back on the
    /// formation screen, and entering again is their decision.
    /// </summary>
    /// <param name="match">Match nobody is playing.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Whether the match was still live.</returns>
    public async Task<bool> ReleaseAbandonedAsync(EventMatch match, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(match);

        lock (gate)
        {
            pairedByTeam.Remove(match.FirstTeamIdentifier);
            pairedByTeam.Remove(match.SecondTeamIdentifier);
        }

        return await assignmentService.CancelAsync(match.Identifier, cancellationToken);
    }
}
