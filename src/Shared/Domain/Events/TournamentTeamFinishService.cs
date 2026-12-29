using Microsoft.Extensions.Logging;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Disbands a Tournament team that has played all of its matches.
/// <para>
/// After the result the client goes back to its waiting room, which offers no new
/// entry and has no way out of its own: it waits to be told that the team is gone.
/// Each member is warned (<c>0x49B5</c>) and then cleared (<c>0x491A</c>), on which the
/// client says that the team has been disbanded and leaves the screen.
/// </para>
/// <para>
/// Clearing the team wipes the record a client coming back from the room confirms
/// with (<c>0x491B</c>), and takes the place of the result modal. Each member is
/// therefore released only after that confirmation, or after
/// <see cref="ReturnDeadline"/> when it never confirms.
/// </para>
/// </summary>
/// <param name="registrationService">Service that owns the places.</param>
/// <param name="teamService">Service that owns the teams.</param>
/// <param name="teamStateService">Service that deletes the team.</param>
/// <param name="sessionDirectory">Lookup of the sessions this process is serving.</param>
/// <param name="sweepSignal">Signal that wakes the sweep that releases the members.</param>
/// <param name="sessionHelper">Helper used to write the pushes.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class TournamentTeamFinishService(
    TournamentRegistrationService registrationService,
    EventTeamService teamService,
    EventTeamStateService teamStateService,
    EventSessionDirectoryService sessionDirectory,
    EventSweepSignalService sweepSignal,
    SessionHelper sessionHelper,
    ILogger<TournamentTeamFinishService> logger)
{
    /// <summary>Longest a member is waited for. One who was not in the room never confirms.</summary>
    private static readonly TimeSpan ReturnDeadline = TimeSpan.FromMinutes(2);

    private readonly Lock gate = new();
    private readonly Dictionary<int, FinishedTeam> pending = [];

    /// <summary>Releases a finished team's places and schedules its disbanding.</summary>
    /// <param name="teamIdentifier">Team that has no match left.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task ScheduleAsync(int teamIdentifier, CancellationToken cancellationToken = default)
    {
        await registrationService.ReleaseTeamAsync(teamIdentifier, cancellationToken);
        if (await teamService.FindAsync(teamIdentifier, cancellationToken) is not { } team
            || EventBotTeamService.IsBotTeam(team))
        {
            // Bot teams are removed by the pairing sweep, once their bracket is over.
            return;
        }

        lock (gate)
        {
            pending.TryAdd(teamIdentifier, new FinishedTeam(team.Sequence, DateTimeOffset.UtcNow + ReturnDeadline));
        }

        sweepSignal.Raise();
    }

    /// <summary>Whether a team has finished and is about to be disbanded.</summary>
    /// <param name="teamIdentifier">Team to look for.</param>
    public bool IsPending(int teamIdentifier)
    {
        lock (gate)
        {
            return pending.ContainsKey(teamIdentifier);
        }
    }

    /// <summary>Records that a member is back from the room and is being shown the result.</summary>
    /// <param name="session">Session of the member.</param>
    public void MarkReturned(TcpSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        lock (gate)
        {
            if (session.EventTeamIdentifier is { } teamIdentifier
                && pending.TryGetValue(teamIdentifier, out var team))
            {
                team.ReturnedAt.TryAdd(session, DateTimeOffset.UtcNow);
            }
        }
    }

    /// <summary>
    /// Moves every member of a finished team on: warned once the result has been up for
    /// <paramref name="messageTime"/>, and cleared after the same time again. A team
    /// nobody is attached to any more is deleted.
    /// </summary>
    /// <param name="messageTime">How long each message stays on screen.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Whether any team is still waiting.</returns>
    public async Task<bool> ReleaseDueAsync(TimeSpan messageTime, CancellationToken cancellationToken = default)
    {
        List<KeyValuePair<int, FinishedTeam>> teams;
        lock (gate)
        {
            teams = [.. pending];
        }

        foreach (var (teamIdentifier, team) in teams)
        {
            foreach (var session in sessionDirectory.TeamSessions(teamIdentifier, excludedSession: null))
            {
                await AdvanceAsync(session, teamIdentifier, team, messageTime, cancellationToken);
            }

            if (sessionDirectory.TeamSessions(teamIdentifier, excludedSession: null).Count > 0)
            {
                continue;
            }

            await teamStateService.DisbandAsync(teamIdentifier, cancellationToken);
            lock (gate)
            {
                pending.Remove(teamIdentifier);
            }

            logger.LogInformation("Disbanded team {TeamIdentifier}: its Tournament is over", teamIdentifier);
        }

        lock (gate)
        {
            return pending.Count > 0;
        }
    }

    private async Task AdvanceAsync(
        TcpSession session,
        int teamIdentifier,
        FinishedTeam team,
        TimeSpan messageTime,
        CancellationToken cancellationToken)
    {
        DateTimeOffset returnedAt;
        lock (gate)
        {
            returnedAt = team.ReturnedAt.GetValueOrDefault(session, team.ReturnDeadline);
        }

        var now = DateTimeOffset.UtcNow;
        if (now < returnedAt + messageTime)
        {
            return;
        }

        if (!team.WarnedAt.TryGetValue(session, out var warnedAt))
        {
            team.WarnedAt[session] = now;
            await SendAsync(session, CommandConstants.EventTeamDisbandNotice, teamIdentifier, team, cancellationToken);
            return;
        }

        if (now < warnedAt + messageTime)
        {
            return;
        }

        // Detached first: the client is free to enter another team as soon as it is cleared.
        session.EventTeamIdentifier = null;
        session.SelectedEventIdentifier = null;
        session.EventReturnStanding = null;
        await SendAsync(session, CommandConstants.EventTeamCleared, teamIdentifier, team, cancellationToken);
    }

    private Task SendAsync(
        TcpSession session,
        ushort command,
        int teamIdentifier,
        FinishedTeam team,
        CancellationToken cancellationToken)
    {
        var writer = new PacketWriter();
        writer.WriteInt32(teamIdentifier);
        writer.WriteUInt16(team.Sequence);
        return sessionHelper.SendPacketAsync(session, command, writer.Build(), cancellationToken);
    }

    /// <summary>A team being disbanded, and how far each of its members has got.</summary>
    /// <param name="Sequence">Serial the members' clients hold.</param>
    /// <param name="ReturnDeadline">When a member who has not confirmed is taken as returned.</param>
    private sealed record FinishedTeam(int Sequence, DateTimeOffset ReturnDeadline)
    {
        /// <summary>When each member came back from the room; guarded by the service's lock.</summary>
        public Dictionary<TcpSession, DateTimeOffset> ReturnedAt { get; } = [];

        /// <summary>When each member was warned; only the sweep touches it.</summary>
        public Dictionary<TcpSession, DateTimeOffset> WarnedAt { get; } = [];
    }
}
