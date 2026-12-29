using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Owns the bot teams Survival and Tournament fall back to when a team has no
/// human opponent.
/// <para>
/// A bot team is an ordinary team row named <c>BOTS-01</c>, <c>BOTS-02</c>, …
/// whose roster is the bots' real character rows — <c>BOT-01</c>, <c>BOT-02</c>,
/// … — got or created by the characters domain, the same rows the gameplay host
/// seats its bots as. It is formed already entered and ready, with a full roster
/// of <see cref="EventConstants.TeamMemberLimit"/> bots, and it is never put in
/// the queue: it exists for one match, or for the Tournament bracket it fills a
/// place of, and once that is over the team is removed.
/// </para>
/// <para>
/// Every bot team is filled from the same characters, <c>BOT-01</c> to
/// <c>BOT-06</c>: the game does not mind one character sitting in several
/// teams, so concurrent bot teams share them rather than each taking new rows.
/// </para>
/// </summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
/// <param name="characters">The characters domain's service, which owns the bot rows.</param>
public sealed class EventBotTeamService(
    IDbContextFactory<Mgo2DatabaseContext> contextFactory,
    CharacterService characters)
    : DomainService(contextFactory)
{
    /// <summary>Prefix every bot team's name starts with.</summary>
    public const string TeamNamePrefix = "BOTS-";

    /// <summary>Highest number a bot team is named with.</summary>
    private const int HighestNumber = byte.MaxValue;

    /// <summary>
    /// Shortest life of a bot team. One that was just formed has no match or bracket yet,
    /// and must not be taken for one whose match is over.
    /// </summary>
    private static readonly TimeSpan MinimumLife = TimeSpan.FromMinutes(1);

    /// <summary>Whether a team is one this service formed.</summary>
    /// <param name="team">Team to test.</param>
    public static bool IsBotTeam(EventTeam team)
    {
        ArgumentNullException.ThrowIfNull(team);
        return team.Name.StartsWith(TeamNamePrefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The name of the numbered bot team, as <c>BOTS-01</c>.</summary>
    /// <param name="number">The team's number.</param>
    /// <returns>The team name.</returns>
    public static string TeamName(int number) => $"{TeamNamePrefix}{number:00}";

    /// <summary>
    /// Forms the bot team that plays <paramref name="opponent"/>: a full roster of
    /// bots, entered and ready.
    /// </summary>
    /// <param name="opponent">The human team the bots play; its members must be loaded.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The bot team with its roster, or <c>null</c> when every team number is taken.</returns>
    public async Task<EventTeam?> CreateOpponentAsync(
        EventTeam opponent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(opponent);

        const int size = EventConstants.TeamMemberLimit;

        await using var context = await CreateContextAsync(cancellationToken);
        var takenTeamNames = (await context.EventTeams
                .Where(team => team.Name.StartsWith(TeamNamePrefix))
                .Select(team => team.Name)
                .ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var roster = await AllocateBotsAsync(size, cancellationToken);
        var teamName = Enumerable.Range(1, HighestNumber)
            .Select(TeamName)
            .FirstOrDefault(name => !takenTeamNames.Contains(name));
        if (teamName is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var botTeam = new EventTeam
        {
            OwnerCharacterIdentifier = roster[0].Identifier,
            LobbyIdentifier = opponent.LobbyIdentifier,
            EventIdentifier = opponent.EventIdentifier,
            MatchType = opponent.MatchType,
            Name = teamName,
            Comment = string.Empty,
            FlagBits = 0,
            Password = string.Empty,
            State = EventTeamRegistrationUtils.EnteredState,
            Sequence = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };

        for (var slot = 0; slot < roster.Count; slot++)
        {
            botTeam.Members.Add(new EventTeamMember
            {
                Slot = slot,
                CharacterIdentifier = roster[slot].Identifier,
                Name = roster[slot].Name,
                State = EventConstants.ParticipantReadyState,
                Experience = Math.Max(0, roster[slot].Experience),
            });
        }

        context.EventTeams.Add(botTeam);
        await context.SaveChangesAsync(cancellationToken);
        return botTeam;
    }

    /// <summary>
    /// Removes the lobby's bot teams that no longer hold a live match: the match
    /// they were formed for has finished or was cancelled, and no bracket being played
    /// names them. A knocked-out team stays until then, for the name its row shows.
    /// </summary>
    /// <param name="lobbyIdentifier">Lobby to clean.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The identifiers of the removed teams.</returns>
    public async Task<List<int>> RemoveIdleAsync(
        int lobbyIdentifier,
        CancellationToken cancellationToken = default)
    {
        var formedBy = DateTimeOffset.UtcNow - MinimumLife;
        await using var context = await CreateContextAsync(cancellationToken);
        var candidates = await context.EventTeams
            .Where(team => team.LobbyIdentifier == lobbyIdentifier
                && team.Name.StartsWith(TeamNamePrefix)
                && team.CreatedAt < formedBy
                && !context.TournamentSeeds.Any(seed => seed.TeamIdentifier == team.Identifier
                    && context.TournamentBrackets.Any(bracket =>
                        bracket.EventIdentifier == seed.EventIdentifier
                        && bracket.Status == TournamentBracketStatus.Running))
                && !context.EventMatches.Any(match =>
                    (match.State == EventConstants.MatchPairedState
                        || match.State == EventConstants.MatchAssignedState)
                    && (match.FirstTeamIdentifier == team.Identifier
                        || match.SecondTeamIdentifier == team.Identifier)))
            .ToListAsync(cancellationToken);

        // A player cannot name a team BOTS-something, so every such team is one
        // this service formed.
        if (candidates.Count > 0)
        {
            context.EventTeams.RemoveRange(candidates);
            await context.SaveChangesAsync(cancellationToken);
        }

        return [.. candidates.Select(team => team.Identifier)];
    }

    /// <summary>
    /// Takes the first <paramref name="size"/> bot characters, creating their rows
    /// when they do not exist yet.
    /// </summary>
    /// <param name="size">Bots wanted.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The bot characters, <c>BOT-01</c> upward.</returns>
    private async Task<List<Character>> AllocateBotsAsync(int size, CancellationToken cancellationToken)
    {
        var roster = new List<Character>();
        for (var number = 1; number <= size; number++)
        {
            var identifier = await characters.EnsureBotAsync(CharacterService.BotName(number), cancellationToken);
            if (await characters.FindByIdAsync(identifier, cancellationToken) is { } character)
            {
                roster.Add(character);
            }
        }

        return roster;
    }
}
