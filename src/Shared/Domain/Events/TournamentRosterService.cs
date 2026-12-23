using Mgo2Server.Shared.Domain;
using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// A team's roster as it stood when the field was drawn: who was in it,
/// in what order, and under what name.
/// <para>
/// It is a record rather than a view because a draw is not live. Once a field is
/// frozen the pairings are settled, so the pairing card has to name the roster
/// the draw was made with rather than whoever happens to be in the team now —
/// otherwise the card describes a team the bracket never matched.
/// </para>
/// </summary>
/// <param name="TeamIdentifier">Team the roster belongs to.</param>
/// <param name="Name">Name the team had when the roster was taken.</param>
/// <param name="MemberIdentifiers">Members in roster order.</param>
public readonly record struct EventRoster(
    int TeamIdentifier,
    string Name,
    IReadOnlyList<int> MemberIdentifiers);

/// <summary>
/// Freezes and reads the roster a Tournament team is drawn and shown with.
/// </summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
public sealed class TournamentRosterService(IDbContextFactory<Mgo2DatabaseContext> contextFactory)
    : DomainService(contextFactory)
{
    /// <summary>
    /// Adds the current roster of every drawn team to a bracket that is being
    /// frozen. The caller saves them with the bracket: a roster row references its
    /// bracket, so it cannot be written before the draw, and saving both together
    /// means no drawn team is ever left without one.
    /// </summary>
    /// <param name="context">Context the bracket is being written with.</param>
    /// <param name="eventIdentifier">Event being drawn.</param>
    /// <param name="teamIdentifiers">Teams in the draw.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public static async Task AddRostersAsync(
        Mgo2DatabaseContext context,
        int eventIdentifier,
        IReadOnlyList<int> teamIdentifiers,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(teamIdentifiers);

        var members = await context.EventTeamMembers
            .AsNoTracking()
            .Where(member => teamIdentifiers.Contains(member.TeamIdentifier) && member.CharacterIdentifier != 0)
            .OrderBy(member => member.Slot)
            .ToListAsync(cancellationToken);
        List<int> characters = [.. members.Select(member => member.CharacterIdentifier).Distinct()];
        var names = await context.Characters
            .Where(character => characters.Contains(character.Identifier))
            .ToDictionaryAsync(character => character.Identifier, character => character.Name, cancellationToken);

        // A character holds one place in a draw. Naming one twice would break that
        // rule and refuse the whole bracket, so only their first place is kept.
        var placed = new HashSet<int>();
        foreach (var team in members.GroupBy(member => member.TeamIdentifier))
        {
            var index = 0;
            foreach (var member in team)
            {
                if (!names.TryGetValue(member.CharacterIdentifier, out var name)
                    || !placed.Add(member.CharacterIdentifier))
                {
                    // A member the characters table does not carry cannot be shown on
                    // a card, so it is left out rather than written as a blank.
                    continue;
                }

                context.TournamentRosterMembers.Add(new TournamentRosterMember
                {
                    EventIdentifier = eventIdentifier,
                    TeamIdentifier = team.Key,
                    MemberIndex = index++,
                    CharacterIdentifier = member.CharacterIdentifier,
                    Name = name,
                });
            }
        }
    }

    /// <summary>Reads the frozen roster of one team, or null when it has none.</summary>
    /// <param name="eventIdentifier">Event the roster was drawn in.</param>
    /// <param name="teamIdentifier">Team to read.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<EventRoster?> LoadAsync(
        int eventIdentifier,
        int teamIdentifier,
        CancellationToken cancellationToken = default)
    {
        if (eventIdentifier <= 0 || teamIdentifier <= 0)
        {
            return null;
        }

        await using var context = await CreateContextAsync(cancellationToken);
        var members = await context.TournamentRosterMembers
            .Where(member => member.EventIdentifier == eventIdentifier
                && member.TeamIdentifier == teamIdentifier)
            .OrderBy(member => member.MemberIndex)
            .ToListAsync(cancellationToken);
        if (members.Count == 0)
        {
            return null;
        }

        // The name the card renders is the leader's, and the leader is the first
        // member of the roster the draw copied in slot order.
        return new EventRoster(
            teamIdentifier,
            members[0].Name,
            [.. members.Select(member => member.CharacterIdentifier)]);
    }
}
