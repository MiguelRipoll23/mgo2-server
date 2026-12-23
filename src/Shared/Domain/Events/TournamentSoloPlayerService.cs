using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Owns the "Allow Solo Players" option of a Tournament team: "Allow Solo Players to
/// join Teams if there are empty slots just before the match starts."
/// <para>
/// The leader sets it when creating the team (<c>0x4910</c>) or later from the team menu
/// (<c>0x4F13</c>). Players who entered alone are placed when the field closes.
/// </para>
/// </summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class TournamentSoloPlayerService(
    IDbContextFactory<Mgo2DatabaseContext> contextFactory,
    ILogger<TournamentSoloPlayerService> logger)
    : DomainService(contextFactory)
{
    /// <summary>Option bit marking a team that takes solo players.</summary>
    public const int AcceptSoloPlayersFlag = 0x08;

    /// <summary>Option bit marking a team with a level limit.</summary>
    private const int LevelLimitFlag = 0x10;

    /// <summary>Opens a team's empty slots to solo players.</summary>
    /// <param name="eventIdentifier">Event the team is entered in.</param>
    /// <param name="teamIdentifier">Team to open.</param>
    /// <param name="characterIdentifier">Character asking, which must lead the team.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Whether the team is open to solo players.</returns>
    public async Task<bool> AcceptAsync(
        int eventIdentifier,
        int teamIdentifier,
        int characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var team = await context.EventTeams.FirstOrDefaultAsync(
            candidate => candidate.Identifier == teamIdentifier
                && candidate.EventIdentifier == eventIdentifier
                && candidate.MatchType == EventConstants.TournamentSelector
                && candidate.OwnerCharacterIdentifier == characterIdentifier,
            cancellationToken);
        if (team is null)
        {
            return false;
        }

        team.FlagBits |= AcceptSoloPlayersFlag;
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Places waiting players in the empty slots of the teams that take them, the
    /// smallest team first so that the field is as even as it can be.
    /// </summary>
    /// <param name="lobbyIdentifier">Lobby the players and the teams are in.</param>
    /// <param name="teamSlots">Teams of the field and the place each holds in it.</param>
    /// <param name="players">Places of the waiting players, longest wait first.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Places of the players no team took.</returns>
    public async Task<List<TournamentRegistration>> FillAsync(
        int lobbyIdentifier,
        IReadOnlyDictionary<int, int> teamSlots,
        IReadOnlyList<TournamentRegistration> players,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(teamSlots);
        ArgumentNullException.ThrowIfNull(players);

        List<int> teamIdentifiers = [.. teamSlots.Keys];
        List<int> characterIdentifiers = [.. players.Select(player => player.CharacterIdentifier)];
        await using var context = await CreateContextAsync(cancellationToken);
        var teams = await context.EventTeams
            .AsNoTracking()
            .Include(team => team.Members)
            .Where(team => teamIdentifiers.Contains(team.Identifier)
                && team.LobbyIdentifier == lobbyIdentifier
                && (team.FlagBits & AcceptSoloPlayersFlag) != 0)
            .ToListAsync(cancellationToken);
        if (teams.Count == 0)
        {
            return [.. players];
        }

        var characters = await context.Characters
            .AsNoTracking()
            .Where(character => characterIdentifiers.Contains(character.Identifier))
            .ToDictionaryAsync(character => character.Identifier, cancellationToken);
        var remaining = new List<TournamentRegistration>();
        foreach (var player in players)
        {
            var team = characters.TryGetValue(player.CharacterIdentifier, out var character)
                ? teams
                    .Where(team => team.Members.Count < EventConstants.TeamMemberLimit && Admits(team, character))
                    .OrderBy(team => team.Members.Count)
                    .ThenBy(team => teamSlots[team.Identifier])
                    .FirstOrDefault()
                : null;
            if (team is null
                || !await PlaceAsync(player, character!, team, teamSlots[team.Identifier], cancellationToken))
            {
                remaining.Add(player);
            }
        }

        return remaining;
    }

    private static bool Admits(EventTeam team, Character character) =>
        (team.FlagBits & LevelLimitFlag) == 0
        || Math.Abs(LevelUtils.CalculateLevel(character.Experience) - team.LevelLimitBase)
            <= team.LevelLimitTolerance;

    /// <summary>Gives one player's place and a slot to a team, or neither.</summary>
    private async Task<bool> PlaceAsync(
        TournamentRegistration player,
        Character character,
        EventTeam team,
        int fieldSlot,
        CancellationToken cancellationToken)
    {
        var member = new EventTeamMember
        {
            TeamIdentifier = team.Identifier,
            Slot = Enumerable.Range(0, EventConstants.TeamMemberLimit)
                .First(slot => team.Members.All(existing => existing.Slot != slot)),
            CharacterIdentifier = character.Identifier,
            Name = character.Name,
            State = EventConstants.ParticipantReadyState,
            Experience = Math.Max(0, character.Experience),
        };

        await using var context = await CreateContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // The place decides a race with the player giving it up or another process.
        var claimed = await context.TournamentRegistrations
            .Where(registration => registration.Identifier == player.Identifier && registration.TeamIdentifier == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(registration => registration.TeamIdentifier, (int?)team.Identifier)
                    .SetProperty(registration => registration.SlotIndex, fieldSlot),
                cancellationToken);
        if (claimed != 1)
        {
            return false;
        }

        context.EventTeamMembers.Add(member);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // The team is gone, or another process filled the slot; the place is rolled back.
            return false;
        }

        await transaction.CommitAsync(cancellationToken);
        team.Members.Add(member);
        logger.LogInformation(
            "Tournament {EventIdentifier} placed solo player {CharacterIdentifier} in team {TeamIdentifier}",
            player.EventIdentifier,
            character.Identifier,
            team.Identifier);
        return true;
    }
}
