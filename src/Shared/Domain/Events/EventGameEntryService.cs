using Mgo2Server.Shared.Domain.Lobbies;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Assembles the entry the game-entry information table shows for one
/// character: the room it was assigned to, or the Tournament place it holds
/// while there is no room yet.
/// <para>
/// One character holds at most one entry here, because a character holds one team
/// and one place. A character that reserved a place and was then paired has both
/// rows, and the assignment is the entry: the reservation is the same claim in an
/// earlier state, not a second game to open.
/// </para>
/// <para>
/// A place is taken in the registration lobby and played in the Tournament lobby,
/// so its entry names the latter whichever lobby the character asks from: that is
/// the lobby the client has to let it into.
/// </para>
/// </summary>
/// <param name="registrationService">Service that owns the reserved places.</param>
/// <param name="assignmentService">Service that owns the assigned games.</param>
/// <param name="teamService">Service that owns the teams, read for the entry's name.</param>
/// <param name="scheduleService">Service that owns the events, read for the entry's start.</param>
/// <param name="lobbyService">Service that owns the lobbies, read for where an event is played.</param>
public sealed class EventGameEntryService(
    TournamentRegistrationService registrationService,
    EventAssignmentService assignmentService,
    EventTeamService teamService,
    EventScheduleService scheduleService,
    LobbyService lobbyService)
{
    /// <summary>Start time of an entry whose event names no moment.</summary>
    private const int NoStartTime = -1;

    /// <summary>Returns the entry a character holds, or null when it holds none.</summary>
    /// <param name="characterIdentifier">Character the table is for.</param>
    /// <param name="teamIdentifier">Team the session is attached to, or zero when it is in none.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<EventGameEntry?> FindForCharacterAsync(
        int characterIdentifier,
        int teamIdentifier,
        CancellationToken cancellationToken = default)
    {
        if (characterIdentifier <= 0)
        {
            return null;
        }

        return await FindAssignedAsync(characterIdentifier, teamIdentifier, cancellationToken)
            ?? await FindReservedAsync(characterIdentifier, cancellationToken);
    }

    /// <summary>
    /// The lobby an event is played in, which is the Tournament lobby for an event
    /// entered through the registration lobby and the caller's own otherwise.
    /// </summary>
    /// <param name="lobbySubtype">Lobby mode the event is entered through.</param>
    /// <param name="lobbyIdentifier">Lobby the caller is asking from.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The lobby and its subtype.</returns>
    public async Task<(int Identifier, int Subtype)> FindPlayLobbyAsync(
        int lobbySubtype,
        int lobbyIdentifier,
        CancellationToken cancellationToken = default)
    {
        if (lobbySubtype != EventConstants.TournamentRegistrationSelector)
        {
            return (lobbyIdentifier, lobbySubtype);
        }

        // With no Tournament lobby running there is nothing to be let into, and
        // the entry still has to be shown and cancelled where it was made.
        var tournament = await lobbyService.FindListedGameLobbyAsync(
            EventConstants.TournamentSelector,
            cancellationToken);
        return (tournament?.Identifier ?? lobbyIdentifier, EventConstants.TournamentSelector);
    }

    /// <summary>Whether a lobby is the one Tournament teams are formed in.</summary>
    /// <param name="lobbyIdentifier">Lobby to look for.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<bool> IsRegistrationLobbyAsync(
        int lobbyIdentifier,
        CancellationToken cancellationToken = default) =>
        (await lobbyService.FindListedGameLobbyAsync(
            EventConstants.TournamentRegistrationSelector,
            cancellationToken))?.Identifier == lobbyIdentifier;

    private async Task<EventGameEntry?> FindAssignedAsync(
        int characterIdentifier,
        int teamIdentifier,
        CancellationToken cancellationToken)
    {
        if (teamIdentifier <= 0)
        {
            return null;
        }

        var assignment = await assignmentService.FindByTeamAsync(teamIdentifier, cancellationToken);
        var team = assignment?.TeamOfCharacter(characterIdentifier);
        if (assignment is null || team is null)
        {
            return null;
        }

        return new EventGameEntry
        {
            LobbyIdentifier = assignment.LobbyIdentifier,
            LobbySubtype = assignment.LobbySubtype,
            EventIdentifier = team.EventIdentifier,
            EventState = EventConstants.EventListStateAcceptingEntries,
            StartTimeSeconds = assignment.ActivationTimeSeconds,
            TeamIdentifier = team.SnapshotIdentifier,
            TeamName = team.Name,
        };
    }

    private async Task<EventGameEntry?> FindReservedAsync(
        int characterIdentifier,
        CancellationToken cancellationToken)
    {
        var reservation = await registrationService.FindLiveAsync(characterIdentifier, cancellationToken);
        if (reservation is null)
        {
            return null;
        }

        var lobby = await lobbyService.FindListedGameLobbyAsync(
                EventConstants.TournamentSelector,
                cancellationToken)
            ?? await lobbyService.FindListedGameLobbyAsync(
                EventConstants.TournamentRegistrationSelector,
                cancellationToken);
        if (lobby is null)
        {
            return null;
        }

        var schedule = await scheduleService.FindAsync(reservation.EventIdentifier, cancellationToken);
        var team = reservation.TeamIdentifier is { } reservedTeam and > 0
            ? await teamService.FindAsync(reservedTeam, cancellationToken)
            : null;

        return new EventGameEntry
        {
            LobbyIdentifier = lobby.Identifier,
            LobbySubtype = EventConstants.TournamentSelector,
            EventIdentifier = reservation.EventIdentifier,
            EventState = schedule is null
                ? EventConstants.EventListStateAcceptingEntries
                : EventScheduleListUtils.StateOf(schedule),
            StartTimeSeconds = schedule is { PublishStart: > 0 and <= int.MaxValue }
                ? (int)schedule.PublishStart
                : NoStartTime,
            TeamIdentifier = reservation.TeamIdentifier ?? 0,
            TeamName = team?.Name ?? string.Empty,
        };
    }
}
