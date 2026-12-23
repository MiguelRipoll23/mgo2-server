namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Gives up a character's Tournament entry: the place, and the slot in the team that
/// entered with it. The connection is not attached to that team between entering and
/// playing, so the team is found from the place.
/// </summary>
/// <param name="registrationService">Service that owns the places.</param>
/// <param name="memberService">Service that owns the rosters.</param>
public sealed class TournamentWithdrawalService(
    TournamentRegistrationService registrationService,
    EventTeamMemberService memberService)
{
    /// <summary>Releases the place a character holds and takes them out of its team.</summary>
    /// <param name="characterIdentifier">Character withdrawing.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>What happened to the place.</returns>
    public async Task<TournamentCancelOutcome> WithdrawAsync(
        int characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        var place = await registrationService.FindLiveAsync(characterIdentifier, cancellationToken);
        var outcome = await registrationService.CancelAsync(characterIdentifier, cancellationToken);
        if (outcome == TournamentCancelOutcome.Released && place?.TeamIdentifier is { } teamIdentifier)
        {
            await memberService.LeaveAsync(teamIdentifier, characterIdentifier, cancellationToken);
        }

        return outcome;
    }
}
