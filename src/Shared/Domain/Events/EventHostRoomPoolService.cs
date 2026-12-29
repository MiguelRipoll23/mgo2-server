using System.Text.Json;
using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Domain.Games;
using Mgo2Server.Shared.Persistence.Entities;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// The rooms a match may be hosted in, read from the one place they live: the
/// games table, and the one place the choice of host is made.
/// <para>
/// It is a service of its own because "which room can host this match" is asked
/// from more than one place, and the answer was once assembled in each of them.
/// A reader that asked a slightly different question found a host available, or
/// found none, depending on which reader it was. Both the assignment that leases
/// a room and the readers that report which room is free ask here now.
/// </para>
/// <para>
/// The rooms are deliberately not narrowed by lobby. A dedicated host is a room
/// rented for a role, and the role sets the room's mode when it is created, so a
/// host opened in another lobby is still the host the match needs.
/// </para>
/// </summary>
/// <param name="gameService">Service that owns the rooms.</param>
/// <param name="characterService">Service that owns the characters' host settings.</param>
public sealed class EventHostRoomPoolService(
    GameService gameService,
    CharacterService characterService)
{
    /// <summary>Every room a match could be hosted in.</summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The rooms, each with the roster the idle rule reads.</returns>
    public async Task<List<Game>> ListAsync(CancellationToken cancellationToken = default) =>
        await gameService.FindHostRoomCandidatesAsync(cancellationToken);

    /// <summary>
    /// Picks the room that hosts a match out of a candidate list.
    /// <para>
    /// What a room is running is its host's saved settings, so the hosts of the
    /// candidates are read once here rather than one room at a time inside the
    /// rule. A host that has never pushed its settings is simply absent from the
    /// map, and the rule treats an absent host as one that has nothing to offer.
    /// </para>
    /// </summary>
    /// <param name="rooms">Rooms to choose from, as <see cref="ListAsync"/> returned them.</param>
    /// <param name="matchType">Mode of the match.</param>
    /// <param name="participantCount">Players the match brings.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The first room that may take the match, or null when none may.</returns>
    public async Task<Game?> FindHostAsync(
        List<Game> rooms,
        int matchType,
        int participantCount,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rooms);

        var hostSettings = await characterService.FindHostSettingsAsync(
            rooms.Select(room => room.HostIdentifier),
            cancellationToken);

        // Whether a room is already taken is the room's own lock, which the
        // eligibility rules read, so no separate claim state is passed in: the
        // lock is written before the match names the room, and a room that
        // carries one is refused until its match gives it back.
        return SelectHost(rooms, matchType, participantCount, hostSettings);
    }

    /// <summary>
    /// The settings the event screens state for a mode: those of the dedicated host
    /// that would take its next match, with its whole rotation. While every host is
    /// busy it is the first one of the mode. With none publishing a room there is
    /// nothing to state, and the settings are empty.
    /// </summary>
    /// <param name="selector">Event mode. The registration lobby's entrants play in the Tournament one.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The settings to state.</returns>
    public async Task<EventHostEnvironment> FindEnvironmentAsync(
        int selector,
        CancellationToken cancellationToken = default)
    {
        var mode = selector == EventConstants.TournamentRegistrationSelector
            ? EventConstants.TournamentSelector
            : selector;
        var rooms = (await ListAsync(cancellationToken)).Where(room => room.LobbySubtype == mode).ToList();
        var hostSettings = await characterService.FindHostSettingsAsync(
            rooms.Select(room => room.HostIdentifier),
            cancellationToken);

        var host = SelectHost(rooms, mode, participantCount: 0, hostSettings)
            ?? rooms.FirstOrDefault(room => EventHostEligibilityUtils.IsDedicatedEventHost(
                hostSettings.GetValueOrDefault(room.HostIdentifier)));
        return EnvironmentOf(host, hostSettings);
    }

    /// <summary>The settings of one room's host, with its whole rotation.</summary>
    /// <param name="gameIdentifier">Room to read.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The settings, empty when the room is gone.</returns>
    public async Task<EventHostEnvironment> FindRoomEnvironmentAsync(
        int gameIdentifier,
        CancellationToken cancellationToken = default)
    {
        var room = await gameService.FindByIdAsync(gameIdentifier, cancellationToken);
        return await ReadEnvironmentAsync(room, cancellationToken);
    }

    /// <summary>
    /// The settings a match is played with: its room's, with the one map the room
    /// states for the match instead of the host's whole rotation.
    /// </summary>
    /// <param name="gameIdentifier">Room the match holds.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The settings, empty when the room is gone.</returns>
    public async Task<EventHostEnvironment> FindMatchEnvironmentAsync(
        int gameIdentifier,
        CancellationToken cancellationToken = default)
    {
        var room = await gameService.FindByIdAsync(gameIdentifier, cancellationToken);
        var environment = await ReadEnvironmentAsync(room, cancellationToken);
        var rounds = room is null ? [] : JsonSerializer.Deserialize<List<int[]>>(room.Games) ?? [];
        for (var slot = 0; slot < EventHostEnvironment.RotationSlots; slot++)
        {
            var round = slot < rounds.Count ? rounds[slot] : [0, 0, 0];
            environment.SetRotation(slot, round[0], round[1], round[2]);
        }

        return environment;
    }

    private async Task<EventHostEnvironment> ReadEnvironmentAsync(Game? room, CancellationToken cancellationToken) =>
        EnvironmentOf(
            room,
            room is null
                ? []
                : await characterService.FindHostSettingsAsync([room.HostIdentifier], cancellationToken));

    /// <summary>A room's settings, read from its host's row.</summary>
    private static EventHostEnvironment EnvironmentOf(
        Game? room,
        Dictionary<int, CharacterHostSettings> hostSettings)
    {
        // The event screens count the host's own seat: the client takes one off this
        // figure before it opens the rules (0xA91964), and the room's row counts it too.
        if (room is null || !hostSettings.TryGetValue(room.HostIdentifier, out var settings))
        {
            return new EventHostEnvironment { MaximumPlayers = EventHostEligibilityUtils.DedicatedHostPlayerSlots };
        }

        var environment = EventHostSettingsEnvironmentUtils.ToEnvironment(settings);
        environment.MaximumPlayers =
            Math.Min(room.MaximumPlayers, EventHostEligibilityUtils.MatchPlayerCapacity + EventHostEligibilityUtils.DedicatedHostPlayerSlots);
        return environment;
    }

    /// <summary>
    /// Picks the room that hosts a match out of a candidate list.
    /// </summary>
    /// <param name="rooms">Rooms to choose from, as <see cref="ListAsync"/> returned them.</param>
    /// <param name="matchType">Mode of the match.</param>
    /// <param name="participantCount">Players the match brings.</param>
    /// <param name="hostSettings">Saved settings of each candidate's host, keyed by character.</param>
    /// <returns>The first room that may take the match, or null when none may.</returns>
    public static Game? SelectHost(
        List<Game> rooms,
        int matchType,
        int participantCount,
        IReadOnlyDictionary<int, CharacterHostSettings> hostSettings)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        ArgumentNullException.ThrowIfNull(hostSettings);

        return rooms.FirstOrDefault(room =>
            EventHostEligibilityUtils.IsEligibleHost(
                room,
                matchType,
                participantCount,
                hostSettings.GetValueOrDefault(room.HostIdentifier)));
    }
}
