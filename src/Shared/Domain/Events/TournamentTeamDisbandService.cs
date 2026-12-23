using Microsoft.Extensions.Logging;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Sends the members of an entered Tournament team out of the registration lobby.
/// <para>
/// Once the entry is complete the client shows "Your Tournament entry is complete.
/// Team will be temporarily disbanded in a few moments." and waits, without a
/// timeout, for the team-cleared push (<c>0x491A</c>, <c>0xF1C4A8</c>). On it the
/// screen says that the team has been disbanded and where the event is played, and
/// closes. <c>0x491D</c> does the same but blames an absent leader.
/// </para>
/// <para>
/// Only the connections leave the team. The team keeps its roster and its place,
/// and belongs to the Tournament lobby from the moment it entered, where its
/// members meet again.
/// </para>
/// </summary>
/// <param name="teamStateService">Service that moves a team to another lobby.</param>
/// <param name="gameEntryService">Service that says where an event is played.</param>
/// <param name="pushService">Service that tells the members.</param>
/// <param name="sessionDirectory">Lookup of the sessions this process is serving.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class TournamentTeamDisbandService(
    EventTeamStateService teamStateService,
    EventGameEntryService gameEntryService,
    EventTeamPushService pushService,
    EventSessionDirectoryService sessionDirectory,
    ILogger<TournamentTeamDisbandService> logger)
{
    private readonly Lock gate = new();
    private readonly Dictionary<int, (EventSnapshot Team, DateTimeOffset EnteredAt)> pending = [];

    /// <summary>
    /// Hands an entered team to the Tournament lobby and schedules the push that
    /// closes its members' screens. A team that entered in the lobby it plays in
    /// stays together.
    /// </summary>
    /// <param name="team">Team that has just entered.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task ScheduleAsync(EventSnapshot team, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(team);

        if (!await gameEntryService.IsRegistrationLobbyAsync(team.LobbyIdentifier, cancellationToken))
        {
            return;
        }

        lock (gate)
        {
            pending[team.SnapshotIdentifier] = (team, DateTimeOffset.UtcNow);
        }

        var (playLobby, _) = await gameEntryService.FindPlayLobbyAsync(
            EventConstants.TournamentRegistrationSelector,
            team.LobbyIdentifier,
            cancellationToken);
        if (playLobby != team.LobbyIdentifier)
        {
            await teamStateService.MoveToLobbyAsync(team.SnapshotIdentifier, playLobby, cancellationToken);
        }
    }

    /// <summary>Whether a team has entered and its members are still on the entry screen.</summary>
    /// <param name="teamIdentifier">Team to look for.</param>
    public bool IsPending(int teamIdentifier)
    {
        lock (gate)
        {
            return pending.ContainsKey(teamIdentifier);
        }
    }

    /// <summary>Releases the members of every team whose entry message has been up long enough.</summary>
    /// <param name="messageTime">How long the message stays on screen.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Whether any team is still waiting.</returns>
    public async Task<bool> ReleaseDueAsync(TimeSpan messageTime, CancellationToken cancellationToken = default)
    {
        List<EventSnapshot> due;
        lock (gate)
        {
            var enteredBy = DateTimeOffset.UtcNow - messageTime;
            due = [.. pending.Values.Where(entry => entry.EnteredAt <= enteredBy).Select(entry => entry.Team)];
        }

        foreach (var team in due)
        {
            await pushService.PushTeamClearedAsync(team, excludedSession: null, cancellationToken);
            foreach (var session in sessionDirectory.TeamSessions(team.SnapshotIdentifier, excludedSession: null))
            {
                session.EventTeamIdentifier = null;
                session.SelectedEventIdentifier = null;
            }

            // Last, so that a member who disconnects meanwhile does not take the team along.
            lock (gate)
            {
                pending.Remove(team.SnapshotIdentifier);
            }

            logger.LogInformation(
                "Tournament {EventIdentifier} released the members of team {TeamIdentifier} until it is played",
                team.EventIdentifier,
                team.SnapshotIdentifier);
        }

        lock (gate)
        {
            return pending.Count > 0;
        }
    }
}
