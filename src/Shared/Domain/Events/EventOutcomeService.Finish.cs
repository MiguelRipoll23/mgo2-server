namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// The finishing half of <see cref="EventOutcomeService"/>: what a decided match
/// does to its two teams, in the order their screens need it.
/// </summary>
public sealed partial class EventOutcomeService
{
    /// <summary>
    /// The single place a match is finished, whichever path decided it. Both
    /// paths share it so a terminal result and an inferred one cannot drift apart.
    /// <para>
    /// <b>Order.</b> The match is paid first, which moves both streaks. A
    /// Tournament bracket is advanced and pushed next, because the client works
    /// out the placing its "finished all of its matches" modal prints from the
    /// bracket it holds. The outcome goes last (<see cref="EventOutcomePushService"/>).
    /// Then each team is moved on: a Survival winner goes back to the queue for its
    /// next opponent, and a Survival team whose run is over (a loser, or the winner of
    /// the run's final match) is released to enter again, with its streak and reward
    /// reset. A Tournament team with no match left is disbanded instead
    /// (<see cref="TournamentTeamFinishService"/>).
    /// </para>
    /// <para>
    /// A completion that pays nothing was already finished by the other decision
    /// path, so it tells nobody anything a second time.
    /// </para>
    /// </summary>
    private async Task<EventOutcomeDecision> FinishAsync(
        int matchIdentifier,
        int winnerTeamIdentifier,
        int loserTeamIdentifier,
        CancellationToken cancellationToken)
    {
        // The loser's modal prints the streak that ended, which payment resets.
        var loser = await teamService.FindAsync(loserTeamIdentifier, cancellationToken);
        var loserPreviousStreak = loser?.ConsecutiveWins ?? 0;

        var payouts = await assignmentService.CompleteAsync(
            matchIdentifier,
            winnerTeamIdentifier,
            cancellationToken);
        if (payouts.Count == 0)
        {
            return new EventOutcomeDecision(winnerTeamIdentifier, loserTeamIdentifier, 0, null, 0);
        }

        // A Survival match answers nothing here rather than freezing an event
        // that never entered a team.
        var bracket = await bracketService.AdvanceFromMatchAsync(
            matchIdentifier,
            winnerTeamIdentifier,
            cancellationToken);
        var bracketDelivered = 0;
        var winnerIsChampion = false;
        if (bracket is { } advance)
        {
            winnerIsChampion = advance.ChampionTeamIdentifier == winnerTeamIdentifier;

            // A decided bracket owes its field nothing further: the entries have
            // all been drawn, so their places are released before the bracket is
            // shown, and the seeds the bracket push reads outlive them.
            if (advance.Outcome == TournamentResultOutcome.Recorded
                && advance.ChampionTeamIdentifier != 0)
            {
                await registrationService.ReleaseEventAsync(
                    advance.EventIdentifier,
                    cancellationToken);
            }

            bracketDelivered = await bracketPushService.PushAdvanceAsync(advance, cancellationToken);
        }

        var winnerStreak = payouts
            .Where(payout => payout.TeamIdentifier == winnerTeamIdentifier)
            .Select(payout => payout.Streak)
            .FirstOrDefault();
        var runLength = options.Value.SurvivalRunLength;
        var isSurvival = loser?.MatchType == EventConstants.SurvivalSelector;

        // A Tournament match with no bracket behind it was queued like a Survival
        // one and is a single match: its winner is the champion of it, so both
        // teams are told they finished and both are disbanded.
        // The mode is the match's: a loser that quit has no team row left to read it from.
        var match = await matchService.FindAsync(matchIdentifier, cancellationToken);
        var isTournament = match?.MatchType == EventConstants.TournamentSelector;
        var isQueuedTournament = isTournament && bracket is null;
        if (isQueuedTournament)
        {
            winnerIsChampion = true;
            if (match is not null)
            {
                await bracketPushService.PushSingleMatchAsync(
                    match.FirstTeamIdentifier,
                    match.SecondTeamIdentifier,
                    winnerTeamIdentifier,
                    cancellationToken);
            }
        }

        var winnerRunComplete = (isSurvival && runLength > 0 && winnerStreak >= runLength)
            || isQueuedTournament;

        var delivered = await outcomePushService.PushOutcomeAsync(
            new EventOutcomeNotice(
                winnerTeamIdentifier,
                loserTeamIdentifier,
                loserPreviousStreak,
                winnerRunComplete,
                winnerIsChampion),
            cancellationToken);

        // A Survival team on a run is a lobby-wide story, so the streak is
        // announced once the payment has moved it. It is inert for every other
        // mode and for a streak too short to be news.
        await streakAnnouncementService.AnnounceAsync(winnerTeamIdentifier, cancellationToken);

        if (isSurvival || isQueuedTournament)
        {
            await matchmakingService.ContinueAfterOutcomeAsync(
                winnerTeamIdentifier,
                loserTeamIdentifier,
                winnerContinues: !winnerRunComplete,
                cancellationToken);
            await rewardService.EndRunAsync(loserTeamIdentifier, cancellationToken);
            if (winnerRunComplete)
            {
                await rewardService.EndRunAsync(winnerTeamIdentifier, cancellationToken);
            }
        }

        // Last, because a team nobody is attached to is deleted at once.
        if (isTournament)
        {
            await teamFinishService.ScheduleAsync(loserTeamIdentifier, cancellationToken);
            if (winnerIsChampion)
            {
                await teamFinishService.ScheduleAsync(winnerTeamIdentifier, cancellationToken);
            }
        }

        return new EventOutcomeDecision(
            winnerTeamIdentifier,
            loserTeamIdentifier,
            delivered,
            bracket,
            bracketDelivered);
    }
}
