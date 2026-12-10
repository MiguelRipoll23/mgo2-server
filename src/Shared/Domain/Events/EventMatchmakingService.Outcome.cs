namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// The decided-match half of <see cref="EventMatchmakingService"/>: where each
/// Survival team goes once its match has a result.
/// </summary>
public sealed partial class EventMatchmakingService
{
    /// <summary>
    /// Moves the two teams of a decided Survival match on.
    /// <para>
    /// <b>The winner is queued again.</b> 1.36 leaves a winner told
    /// <c>0x4E22</c> on "Please wait until the next match begins" and sends
    /// nothing of its own, so the server puts the team back in the queue; the pairing sweep
    /// then finds it an opponent and announces it (<c>0x4E20</c>, "Your next
    /// opponent has been determined").
    /// </para>
    /// <para>
    /// <b>A team whose run is over is released.</b> The client goes back to team
    /// entry by itself after <c>0x4E21</c> or <c>0x4E23</c>, so the team row is
    /// put back in the joinable state quietly: the members ready up and enter
    /// again, and that entry is what queues it.
    /// </para>
    /// </summary>
    /// <param name="winnerIdentifier">Team that won.</param>
    /// <param name="loserIdentifier">Team that lost.</param>
    /// <param name="winnerContinues">Whether the winner's run goes on to another match.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task ContinueAfterOutcomeAsync(
        int winnerIdentifier,
        int loserIdentifier,
        bool winnerContinues,
        CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            pairedByTeam.Remove(winnerIdentifier);
            pairedByTeam.Remove(loserIdentifier);
            RemoveWaitingLocked(winnerIdentifier);
            RemoveWaitingLocked(loserIdentifier);
        }

        await ReleaseQuietlyAsync(loserIdentifier, cancellationToken);
        if (winnerContinues)
        {
            await RequeueQuietlyAsync(winnerIdentifier, cancellationToken);
        }
        else
        {
            await ReleaseQuietlyAsync(winnerIdentifier, cancellationToken);
        }
    }

    /// <summary>
    /// Puts a team that is still entered back in the queue without telling it
    /// it entered: its screen is already on the waiting state <c>0x4E22</c> left
    /// it in, and the entered push would move it a second time.
    /// </summary>
    private async Task RequeueQuietlyAsync(int teamIdentifier, CancellationToken cancellationToken)
    {
        var team = await teamService.FindAsync(teamIdentifier, cancellationToken);
        if (team is null || !IsReady(team))
        {
            await ReleaseQuietlyAsync(teamIdentifier, cancellationToken);
            return;
        }

        if (await matchService.FindActiveByTeamAsync(teamIdentifier, cancellationToken) is not null)
        {
            return;
        }

        if (team.State != EventTeamRegistrationUtils.EnteredState)
        {
            await teamStateService.SetAsync(teamIdentifier, EventTeamRegistrationUtils.EnteredState, cancellationToken);
        }

        bool queued;
        lock (gate)
        {
            queued = !IsWaitingLocked(teamIdentifier);
            if (queued)
            {
                EnqueueLocked(team.LobbyIdentifier, team.MatchType, teamIdentifier);
                enteredAt[teamIdentifier] = DateTimeOffset.UtcNow;
            }
        }

        if (queued)
        {
            sweepSignal.Raise();
        }
    }

    private async Task ReleaseQuietlyAsync(int teamIdentifier, CancellationToken cancellationToken)
    {
        if (teamIdentifier <= 0)
        {
            return;
        }

        var team = await teamService.FindAsync(teamIdentifier, cancellationToken);
        if (team is not null && EventTeamRegistrationUtils.ReleasedState(team.State) is int state)
        {
            await teamStateService.SetAsync(teamIdentifier, state, cancellationToken);
        }
    }
}
