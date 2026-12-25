using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>How a decided match ended for its two teams, as their screens must be told.</summary>
/// <param name="WinnerIdentifier">Team that won.</param>
/// <param name="LoserIdentifier">Team that lost.</param>
/// <param name="LoserPreviousStreak">Streak the loser carried into the match, which its modal prints.</param>
/// <param name="WinnerRunComplete">Whether the win was a Survival run's final match.</param>
/// <param name="WinnerIsChampion">Whether the win decided a Tournament bracket.</param>
public readonly record struct EventOutcomeNotice(
    int WinnerIdentifier,
    int LoserIdentifier,
    int LoserPreviousStreak,
    bool WinnerRunComplete,
    bool WinnerIsChampion);

/// <summary>
/// Tells both teams how their match ended, in the packet their mode's screen
/// raises the right modal from (1.36, <c>docs/EVENT_MESSAGES.md</c>):
/// <list type="bullet">
/// <item>Survival winner: <c>0x4E22</c>, UI event 48, "Match #%d has ended",
/// and the team waits for its next opponent.</item>
/// <item>Survival winner of the run's final match: <c>0x4E23</c>, UI event 50,
/// "The final match has ended. You have set a new record…".</item>
/// <item>Survival loser: <c>0x4E21</c>, UI event 49, "Your streak now stands /
/// ends at %d wins", then team entry again.</item>
/// <item>Tournament loser, and the champion: <c>0x4A29</c>, UI event 36, "Good
/// job. Your team has finished all of its matches." and the placing. A winner
/// still in the bracket is told nothing here: the bracket push names its next
/// round.</item>
/// </list>
/// <para>
/// <b>The standing goes first.</b> Every one of those modals prints a streak and
/// a reward, and the client reads both from its event record — fields only the
/// assignment-confirmation reply writes (<c>0x491C</c>, <c>0xF1CA2C</c>). The
/// reply the client got when it joined holds the standing from before the match,
/// so it is restated with the one the result just paid before the outcome lands.
/// A loser is shown the streak it carried in, since that is the streak that ended.
/// </para>
/// <para>
/// <b>It is asked for again.</b> A client coming back from the room confirms with
/// <c>0x491B</c>, which clears the reward it holds, and opens the screen that raises the
/// modal only after a success. The standing is therefore kept on the session
/// (<see cref="TcpSession.EventReturnStanding"/>) for that reply.
/// </para>
/// </summary>
/// <param name="teamService">Service that owns the teams, read for their final standing.</param>
/// <param name="sessionDirectory">Lookup of the sessions this lobby is serving.</param>
/// <param name="sessionHelper">Helper used to write the pushes.</param>
public sealed class EventOutcomePushService(
    EventTeamService teamService,
    EventSessionDirectoryService sessionDirectory,
    SessionHelper sessionHelper)
{
    /// <summary>Pushes the outcome to every session of both teams.</summary>
    /// <param name="notice">How the match ended.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Sessions the outcome was delivered to.</returns>
    public async Task<int> PushOutcomeAsync(
        EventOutcomeNotice notice,
        CancellationToken cancellationToken = default)
    {
        var delivered = await PushToTeamAsync(notice.WinnerIdentifier, won: true, notice, cancellationToken);
        delivered += await PushToTeamAsync(notice.LoserIdentifier, won: false, notice, cancellationToken);
        return delivered;
    }

    private async Task<int> PushToTeamAsync(
        int teamIdentifier,
        bool won,
        EventOutcomeNotice notice,
        CancellationToken cancellationToken)
    {
        if (teamIdentifier <= 0)
        {
            return 0;
        }

        var sessions = sessionDirectory.TeamSessions(teamIdentifier, excludedSession: null);
        if (sessions.Count == 0)
        {
            // A team whose members have all left needs no notification; the
            // outcome is already recorded, and nothing is owed to a screen that
            // is not connected.
            return 0;
        }

        var team = await teamService.FindAsync(teamIdentifier, cancellationToken);
        if (team is null)
        {
            return 0;
        }

        var snapshot = EventTeamService.BuildSnapshot(team);
        var command = OutcomeCommand(snapshot.MatchType, won, notice);
        if (command is not ushort outcomeCommand)
        {
            return 0;
        }

        var returnStanding = new EventReturnStanding(
            snapshot.SnapshotIdentifier,
            snapshot.PaidReward,
            won ? snapshot.ConsecutiveWins : notice.LoserPreviousStreak);
        var standingWriter = new PacketWriter();
        EventAssignedGameUtils.WriteStanding(
            standingWriter,
            returnStanding.TeamIdentifier,
            returnStanding.Reward,
            returnStanding.Wins);
        var standing = standingWriter.Build();
        var payload = BuildOutcomePayload(outcomeCommand, snapshot);

        var delivered = 0;
        foreach (TcpSession session in sessions)
        {
            // Kept before the push: the client confirms as soon as it leaves the room.
            session.EventReturnStanding = returnStanding;
            await sessionHelper.SendPacketAsync(
                session,
                CommandConstants.ConfirmActiveGameAssignmentResult,
                standing,
                cancellationToken);
            await sessionHelper.SendPacketAsync(session, outcomeCommand, payload, cancellationToken);
            delivered++;
        }

        return delivered;
    }

    private static ushort? OutcomeCommand(int matchType, bool won, EventOutcomeNotice notice)
    {
        if (matchType == EventConstants.SurvivalSelector)
        {
            if (!won)
            {
                return CommandConstants.EventMatchLoserReturn;
            }

            return notice.WinnerRunComplete
                ? CommandConstants.EventStateUpdate
                : CommandConstants.EventMatchWinnerContinue;
        }

        if (matchType == EventConstants.TournamentSelector)
        {
            return !won || notice.WinnerIsChampion
                ? CommandConstants.EventTeamFinished
                : null;
        }

        return null;
    }

    private static byte[] BuildOutcomePayload(ushort command, EventSnapshot team)
    {
        var writer = new PacketWriter();

        // A team record's state byte must never be the client's automatic-
        // formation literal (EventConstants.TeamAutoFormationState).
        var state = team.State == EventConstants.TeamAutoFormationState
            ? EventConstants.TeamEnteredState
            : team.State;
        if (command == CommandConstants.EventTeamFinished)
        {
            // 0xF214EC checks the event identifier against the one 0x4A00 opened
            // the event with (session+0x22CF8) and drops the record otherwise.
            EventRecordUtils.WriteEventState(
                writer,
                team.SnapshotIdentifier,
                team.Sequence,
                team.EventIdentifier,
                state,
                EventActiveEventService.BuildParticipantStates(team));
        }
        else
        {
            EventAssignmentUtils.WriteStateUpdate(writer, team.SnapshotIdentifier, team.Sequence, team);
        }

        return writer.Build();
    }
}
