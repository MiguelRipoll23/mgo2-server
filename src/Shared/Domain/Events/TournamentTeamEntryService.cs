using Microsoft.Extensions.Logging;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Enters a team formed on the registration screens into its Tournament once every member is
/// ready.
/// <para>
/// The client sends nothing after the last ready decision (<c>0x4930</c>): its formation screen
/// waits, without a timeout, for the active-event start (<c>0x4A00</c>) that tells it the entry
/// is complete. The decision is therefore the entry, and this service is what answers it.
/// </para>
/// </summary>
/// <param name="teamService">Service that owns the teams.</param>
/// <param name="teamStateService">Service that records a team's state.</param>
/// <param name="submissionService">Service that gives a team its place in the event.</param>
/// <param name="pushService">Service that tells the members.</param>
/// <param name="disbandService">Service that sends the members on to the Tournament lobby.</param>
/// <param name="sweepSignal">Signal that wakes the sweeps that draw the field.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class TournamentTeamEntryService(
    EventTeamService teamService,
    EventTeamStateService teamStateService,
    TournamentSubmissionService submissionService,
    EventTeamPushService pushService,
    TournamentTeamDisbandService disbandService,
    EventSweepSignalService sweepSignal,
    ILogger<TournamentTeamEntryService> logger)
{
    /// <summary>Gives a team its place in the event when it is formed, ready and not entered yet.</summary>
    /// <param name="teamIdentifier">Team whose member has just decided.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>What became of the entry.</returns>
    public async Task<TournamentTeamEntryOutcome> SubmitReadyAsync(
        int teamIdentifier,
        CancellationToken cancellationToken = default)
    {
        var team = await teamService.FindAsync(teamIdentifier, cancellationToken);
        if (team is null
            || team.MatchType != EventConstants.TournamentSelector
            || team.State != EventConstants.TeamJoinableState
            || !EventTeamRegistrationUtils.IsReady(team.Members))
        {
            return TournamentTeamEntryOutcome.NotDue;
        }

        var outcome = await submissionService.SubmitTeamAsync(
            team.EventIdentifier,
            teamIdentifier,
            team.OwnerCharacterIdentifier,
            cancellationToken);
        if (outcome is not (TournamentSubmitOutcome.Registered or TournamentSubmitOutcome.AlreadyRegistered))
        {
            logger.LogWarning(
                "Tournament {EventIdentifier} refused team {TeamIdentifier}: {Outcome}",
                team.EventIdentifier,
                teamIdentifier,
                outcome);
            return TournamentTeamEntryOutcome.Refused;
        }

        logger.LogInformation(
            "Tournament {EventIdentifier} entered team {TeamIdentifier}",
            team.EventIdentifier,
            teamIdentifier);
        return TournamentTeamEntryOutcome.Entered;
    }

    /// <summary>Marks a submitted team as entered and moves its members off the formation screen.</summary>
    /// <param name="teamIdentifier">Team that was given its place.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task AnnounceAsync(int teamIdentifier, CancellationToken cancellationToken = default)
    {
        if (!await teamStateService.SetAsync(
                teamIdentifier,
                EventTeamRegistrationUtils.EnteredState,
                cancellationToken)
            || await teamService.FindAsync(teamIdentifier, cancellationToken) is not { } team)
        {
            return;
        }

        var snapshot = EventTeamService.BuildSnapshot(team);
        await pushService.PushActiveEventStateAsync(
            snapshot,
            EventTeamRegistrationUtils.EnteredState,
            cancellationToken);
        await disbandService.ScheduleAsync(snapshot, cancellationToken);
        sweepSignal.Raise();
    }
}
