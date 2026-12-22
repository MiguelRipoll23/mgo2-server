using Mgo2Server.Shared.Domain.Presence;
using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Forms teams out of the players who hold a Tournament place without a team, so that they
/// are drawn into the bracket like everybody else.
/// <para>
/// A formed team is an ordinary one: led by and named after the player who has waited longest,
/// and ready, because taking the place was each player's decision to play.
/// </para>
/// <para>
/// The players of one team are taken from one lobby, the one the field's teams are in, because
/// a match is announced by the lobby process its players are connected to.
/// </para>
/// </summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
/// <param name="presenceService">Service that says which players are connected, and where.</param>
/// <param name="rosterService">Service that freezes the roster the draw is made with.</param>
/// <param name="sessionDirectory">Lookup of the sessions this process is serving.</param>
/// <param name="options">Event configuration, which sets how long a player waits.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class TournamentFormationService(
    IDbContextFactory<Mgo2DatabaseContext> contextFactory,
    CharacterPresenceService presenceService,
    TournamentRosterService rosterService,
    EventSessionDirectoryService sessionDirectory,
    IOptions<EventOptions> options,
    ILogger<TournamentFormationService> logger)
    : DomainService(contextFactory)
{
    /// <summary>Forms the teams an event's waiting players are due.</summary>
    /// <param name="eventIdentifier">Event whose players are grouped.</param>
    /// <param name="teamCapacity">Teams its field holds.</param>
    /// <param name="fieldIsClosing">Whether the field closes now, with or without them.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Teams formed.</returns>
    public async Task<int> FormAsync(
        int eventIdentifier,
        int teamCapacity,
        bool fieldIsClosing,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        if (await context.TournamentBrackets
                .AnyAsync(bracket => bracket.EventIdentifier == eventIdentifier, cancellationToken))
        {
            // The draw is made; a team formed now could not be seeded into it.
            return 0;
        }

        // A player whose team was disbanded holds a place without a team again.
        await context.TournamentRegistrations
            .Where(registration => registration.EventIdentifier == eventIdentifier
                && registration.TeamIdentifier != null
                && !context.EventTeams.Any(team => team.Identifier == registration.TeamIdentifier))
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(registration => registration.TeamIdentifier, (int?)null),
                cancellationToken);

        var registrations = await context.TournamentRegistrations
            .AsNoTracking()
            .Where(registration => registration.EventIdentifier == eventIdentifier)
            .OrderBy(registration => registration.ReservedAt)
            .ThenBy(registration => registration.Identifier)
            .ToListAsync(cancellationToken);
        var waiting = registrations.Where(registration => registration.TeamIdentifier is null).ToList();
        if (waiting.Count == 0)
        {
            return 0;
        }

        var teams = registrations
            .Where(registration => registration.TeamIdentifier is not null)
            .GroupBy(registration => registration.TeamIdentifier!.Value)
            .ToDictionary(group => group.Key, group => group.First().SlotIndex);
        List<int> teamIdentifiers = [.. teams.Keys];
        var fieldLobby = await context.EventTeams
            .Where(team => teamIdentifiers.Contains(team.Identifier))
            .OrderBy(team => team.Identifier)
            .Select(team => (int?)team.LobbyIdentifier)
            .FirstOrDefaultAsync(cancellationToken);

        var locations = await presenceService.FindLocationsAsync(
            [.. waiting.Select(registration => registration.CharacterIdentifier)],
            cancellationToken);
        var lobby = waiting
            .Where(registration => locations.ContainsKey(registration.CharacterIdentifier))
            .GroupBy(registration => locations[registration.CharacterIdentifier].LobbyIdentifier)
            .Where(group => EventConstants.IsEventSelector(locations[group.First().CharacterIdentifier].LobbySubtype)
                && (fieldLobby is null || group.Key == fieldLobby))
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key)
            .FirstOrDefault();
        if (lobby is null)
        {
            return 0;
        }

        var players = lobby.ToList();
        var waited = DateTimeOffset.UtcNow - players[0].ReservedAt;
        var sizes = TournamentFormationUtils.TeamSizes(
            players.Count,
            teams.Count,
            teamCapacity,
            fieldIsClosing || waited >= TimeSpan.FromMilliseconds(options.Value.TournamentFormationMilliseconds));

        var takenSlots = teams.Values.ToList();
        var formed = 0;
        var next = 0;
        foreach (var size in sizes)
        {
            var slot = TournamentRegistrationUtils.NextSlot(takenSlots, teamCapacity);
            var group = players.GetRange(next, size);
            next += size;
            if (await FormTeamAsync(eventIdentifier, lobby.Key, slot, group, cancellationToken) is not { } team)
            {
                // Another process is grouping the same players; its teams stand.
                break;
            }

            takenSlots.Add(slot);
            await rosterService.FreezeAsync(eventIdentifier, team, cancellationToken);
            logger.LogInformation(
                "Tournament {EventIdentifier} formed team {TeamIdentifier} from {PlayerCount} players who entered alone",
                eventIdentifier,
                team,
                size);
            formed++;
        }

        return formed;
    }

    /// <summary>
    /// Attaches this process's sessions to the teams their players were formed into, so that
    /// a match reaches them. A session already in a team keeps it.
    /// </summary>
    /// <param name="lobbyIdentifier">Lobby this process serves.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task AttachSessionsAsync(int lobbyIdentifier, CancellationToken cancellationToken = default)
    {
        var sessions = sessionDirectory.LobbySessions(lobbyIdentifier)
            .Where(session => session.CharacterIdentifier is not null && session.EventTeamIdentifier is null)
            .ToList();
        if (sessions.Count == 0)
        {
            return;
        }

        List<int> characters = [.. sessions.Select(session => session.CharacterIdentifier!.Value).Distinct()];
        await using var context = await CreateContextAsync(cancellationToken);
        var entries = await context.TournamentRegistrations
            .Where(registration => characters.Contains(registration.CharacterIdentifier)
                && context.EventTeams.Any(team => team.Identifier == registration.TeamIdentifier
                    && team.LobbyIdentifier == lobbyIdentifier
                    && team.Members.Any(member => member.CharacterIdentifier == registration.CharacterIdentifier)))
            .Select(registration => new { registration.CharacterIdentifier, registration.TeamIdentifier })
            .ToListAsync(cancellationToken);

        foreach (var session in sessions)
        {
            // Read again: the player may have joined a team while the query ran.
            var entry = entries.FirstOrDefault(entry => entry.CharacterIdentifier == session.CharacterIdentifier);
            if (entry is not null && session.EventTeamIdentifier is null)
            {
                session.EventTeamIdentifier = entry.TeamIdentifier;
            }
        }
    }

    /// <summary>Writes one team and gives its players' places to it, or neither.</summary>
    private async Task<int?> FormTeamAsync(
        int eventIdentifier,
        int lobbyIdentifier,
        int slot,
        IReadOnlyList<TournamentRegistration> group,
        CancellationToken cancellationToken)
    {
        List<int> identifiers = [.. group.Select(registration => registration.CharacterIdentifier)];
        await using var context = await CreateContextAsync(cancellationToken);
        var characters = await context.Characters
            .AsNoTracking()
            .Where(character => identifiers.Contains(character.Identifier))
            .ToDictionaryAsync(character => character.Identifier, cancellationToken);
        if (characters.Count != identifiers.Count)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var team = new EventTeam
        {
            OwnerCharacterIdentifier = identifiers[0],
            LobbyIdentifier = lobbyIdentifier,
            EventIdentifier = eventIdentifier,
            MatchType = EventConstants.TournamentSelector,
            Name = characters[identifiers[0]].Name,
            State = EventTeamRegistrationUtils.EnteredState,
            Password = string.Empty,
            Sequence = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
        for (var member = 0; member < identifiers.Count; member++)
        {
            var character = characters[identifiers[member]];
            team.Members.Add(new EventTeamMember
            {
                Slot = member,
                CharacterIdentifier = character.Identifier,
                Name = character.Name,
                State = EventConstants.ParticipantReadyState,
                Experience = Math.Max(0, character.Experience),
            });
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        context.EventTeams.Add(team);
        await context.SaveChangesAsync(cancellationToken);

        // The places decide a race: a player another process grouped, or who gave the place
        // up, no longer matches, and the team is rolled back with the transaction.
        List<int> places = [.. group.Select(registration => registration.Identifier)];
        var claimed = await context.TournamentRegistrations
            .Where(registration => places.Contains(registration.Identifier) && registration.TeamIdentifier == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(registration => registration.TeamIdentifier, (int?)team.Identifier)
                    .SetProperty(registration => registration.SlotIndex, slot),
                cancellationToken);
        if (claimed != places.Count)
        {
            return null;
        }

        await transaction.CommitAsync(cancellationToken);
        return team.Identifier;
    }
}
