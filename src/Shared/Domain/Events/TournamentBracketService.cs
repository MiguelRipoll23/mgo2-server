using Mgo2Server.Shared.Domain;
using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>Status of a frozen bracket.</summary>
public static class TournamentBracketStatus
{
    /// <summary>The field is frozen and the bracket is being played.</summary>
    public const int Running = 1;

    /// <summary>The bracket was played out and has a champion.</summary>
    public const int Decided = 2;
}

/// <summary>
/// Persists the Tournament bracket. The bracket tree itself is never stored:
/// the frozen seed order and the ledger of results carry it, and the tree is
/// rebuilt from them. That is what makes a restart resume the same bracket, and
/// it is why a replayed result is caught by the tree rather than by a stored
/// flag the process used to hold in memory.
/// </summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
public sealed partial class TournamentBracketService(IDbContextFactory<Mgo2DatabaseContext> contextFactory)
    : DomainService(contextFactory)
{
    /// <summary>Freezes the field into a bracket, with the roster each team is drawn with.</summary>
    /// <param name="eventIdentifier">Event being frozen.</param>
    /// <param name="teamIdentifiers">Entrants in the order they are seeded.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Whether this call froze the field; false when it was already frozen.</returns>
    public async Task<bool> FreezeAsync(
        int eventIdentifier,
        IReadOnlyList<int> teamIdentifiers,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(teamIdentifiers);
        if (eventIdentifier <= 0)
        {
            throw new ArgumentException("A bracket belongs to an event.", nameof(eventIdentifier));
        }

        await using var context = await CreateContextAsync(cancellationToken);
        if (await IsRunningAsync(eventIdentifier, cancellationToken))
        {
            // Seeding is written once and frozen, so a second freeze is refused
            // rather than allowed to reseed a bracket that is being played.
            return false;
        }

        // An event holds one bracket at a time and stays open after it, so a new
        // field replaces the last one that was played out. The results go only when
        // no bracket is left: another lobby may have drawn the field just now.
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.TournamentBrackets
            .Where(bracket => bracket.EventIdentifier == eventIdentifier
                && bracket.Status == TournamentBracketStatus.Decided)
            .ExecuteDeleteAsync(cancellationToken);
        await context.TournamentResults
            .Where(result => result.EventIdentifier == eventIdentifier
                && !context.TournamentBrackets.Any(bracket => bracket.EventIdentifier == eventIdentifier))
            .ExecuteDeleteAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        context.TournamentBrackets.Add(new TournamentBracket
        {
            EventIdentifier = eventIdentifier,
            Status = TournamentBracketStatus.Running,
            CurrentRound = 1,
            CreatedAt = now,
            UpdatedAt = now,
        });

        for (var index = 0; index < teamIdentifiers.Count; index++)
        {
            context.TournamentSeeds.Add(new TournamentSeed
            {
                EventIdentifier = eventIdentifier,
                SeedIndex = index,
                TeamIdentifier = teamIdentifiers[index],
            });
        }

        await TournamentRosterService.AddRostersAsync(context, eventIdentifier, teamIdentifiers, cancellationToken);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Another lobby froze the same field between the check and the write.
            return false;
        }

        return true;
    }

    /// <summary>
    /// Advances the tournament the finished match belonged to. A match that is
    /// not a Tournament match, or whose teams were queued rather than drawn,
    /// reports no result.
    /// </summary>
    /// <param name="matchIdentifier">Match that finished.</param>
    /// <param name="winnerTeamIdentifier">Team that won.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The bracket as it stands, or null when the match had none.</returns>
    public async Task<TournamentAdvance?> AdvanceFromMatchAsync(
        int matchIdentifier,
        int winnerTeamIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var match = await context.EventMatches
            .FirstOrDefaultAsync(
                candidate => candidate.Identifier == matchIdentifier,
                cancellationToken);
        if (match is null || match.MatchType != EventConstants.TournamentSelector)
        {
            // A Survival match has no bracket, and asking for one would freeze an
            // event that never entered a team.
            return null;
        }

        var eventIdentifier = await context.EventTeams
            .Where(team => team.Identifier == match.FirstTeamIdentifier
                || team.Identifier == match.SecondTeamIdentifier)
            .OrderBy(team => team.Identifier)
            .Select(team => (int?)team.EventIdentifier)
            .FirstOrDefaultAsync(cancellationToken);
        // A team with no event, and one naming a zero event, both hold no bracket.
        var eventId = eventIdentifier ?? 0;
        if (eventId <= 0)
        {
            return null;
        }

        // A fixture is only paired once its field is drawn, so a match whose teams
        // are not both seeds was queued. Drawing the field for it would close the
        // event on the teams still entering.
        var seededTeams = await context.TournamentSeeds
            .CountAsync(
                seed => seed.EventIdentifier == eventId
                    && (seed.TeamIdentifier == match.FirstTeamIdentifier
                        || seed.TeamIdentifier == match.SecondTeamIdentifier),
                cancellationToken);
        if (seededTeams != 2)
        {
            return null;
        }

        return await AdvanceAsync(eventId, matchIdentifier, winnerTeamIdentifier, cancellationToken);
    }

    /// <summary>Records a match of a known event and reads the bracket it leaves.</summary>
    /// <param name="eventIdentifier">Event being played.</param>
    /// <param name="matchIdentifier">Match that finished.</param>
    /// <param name="winnerTeamIdentifier">Team that won.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The bracket as it stands, or null when the event has none.</returns>
    public async Task<TournamentAdvance?> AdvanceAsync(
        int eventIdentifier,
        int matchIdentifier,
        int winnerTeamIdentifier,
        CancellationToken cancellationToken = default)
    {
        var outcome = await ReportResultAsync(
            eventIdentifier,
            matchIdentifier,
            winnerTeamIdentifier,
            cancellationToken);
        var tree = await RebuildAsync(eventIdentifier, cancellationToken);
        if (tree is null)
        {
            return null;
        }

        return new TournamentAdvance(
            eventIdentifier,
            matchIdentifier,
            await FindRecordedRoundAsync(eventIdentifier, matchIdentifier, cancellationToken),
            tree.Champion(),
            tree.RunnerUp(),
            outcome);
    }

    /// <summary>Reads the round a match's result was recorded in.</summary>
    /// <param name="eventIdentifier">Event being played.</param>
    /// <param name="matchIdentifier">Match that reported the result.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The recorded round, or zero when the match reported nothing.</returns>
    private async Task<int> FindRecordedRoundAsync(
        int eventIdentifier,
        int matchIdentifier,
        CancellationToken cancellationToken)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var result = await context.TournamentResults
            .FirstOrDefaultAsync(
                candidate => candidate.EventIdentifier == eventIdentifier
                    && candidate.MatchIdentifier == matchIdentifier,
                cancellationToken);
        return result?.RoundIndex ?? 0;
    }

    /// <summary>Reads the submitted teams of an event in seed order.</summary>
    /// <param name="eventIdentifier">Event to read.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<IReadOnlyList<int>> LoadSeedOrderAsync(
        int eventIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var entrants = await context.TournamentRegistrations
            .Where(registration => registration.EventIdentifier == eventIdentifier)
            .Select(registration => new TournamentEntrant(
                registration.SlotIndex,
                registration.TeamIdentifier ?? 0))
            .ToListAsync(cancellationToken);

        return TournamentSeedingUtils.OrderTeamSeeds(entrants);
    }

    /// <summary>
    /// Reads the frozen seed order of a drawn bracket.
    /// <para>
    /// This is not the same read as <see cref="LoadSeedOrderAsync"/>, and the
    /// difference matters once the field has been released: the submitted teams
    /// are what the field was drawn from, while the seeds are what it was drawn
    /// as. A bracket that has been played out no longer has its submissions, and
    /// the bracket it was still describes itself in its seeds.
    /// </para>
    /// </summary>
    /// <param name="eventIdentifier">Event to read.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Team identifiers in the order they were drawn, or an empty list.</returns>
    public async Task<IReadOnlyList<int>> LoadFrozenSeedOrderAsync(
        int eventIdentifier,
        CancellationToken cancellationToken = default)
    {
        if (eventIdentifier <= 0)
        {
            return [];
        }

        await using var context = await CreateContextAsync(cancellationToken);
        var seeds = await context.TournamentSeeds
            .Where(seed => seed.EventIdentifier == eventIdentifier)
            .OrderBy(seed => seed.SeedIndex)
            .Select(seed => seed.TeamIdentifier)
            .ToListAsync(cancellationToken);

        return seeds;
    }

    /// <summary>
    /// Whether an event's bracket is being played. While it is, no team can be added to
    /// it; once it is decided, the event can draw a new one.
    /// </summary>
    /// <param name="eventIdentifier">Event to look for.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<bool> IsRunningAsync(int eventIdentifier, CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.TournamentBrackets.AnyAsync(
            bracket => bracket.EventIdentifier == eventIdentifier
                && bracket.Status == TournamentBracketStatus.Running,
            cancellationToken);
    }

    /// <summary>Lists the events whose bracket is being played.</summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<List<int>> ListRunningAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.TournamentBrackets
            .Where(bracket => bracket.Status == TournamentBracketStatus.Running)
            .OrderBy(bracket => bracket.EventIdentifier)
            .Select(bracket => bracket.EventIdentifier)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Whether either of two teams had a result in an event since a moment.</summary>
    /// <param name="eventIdentifier">Event being played.</param>
    /// <param name="firstTeamIdentifier">First team.</param>
    /// <param name="secondTeamIdentifier">Second team.</param>
    /// <param name="since">Moment to look from.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<bool> HasResultSinceAsync(
        int eventIdentifier,
        int firstTeamIdentifier,
        int secondTeamIdentifier,
        DateTimeOffset since,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.TournamentResults.AnyAsync(
            result => result.EventIdentifier == eventIdentifier
                && result.ReportedAt > since
                && (result.WinnerTeamIdentifier == firstTeamIdentifier
                    || result.WinnerTeamIdentifier == secondTeamIdentifier),
            cancellationToken);
    }

    /// <summary>Reads the bracket as a tree by replaying its recorded results.</summary>
    /// <param name="eventIdentifier">Event to read.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The reconstructed tree, or null when the field is not frozen.</returns>
    public async Task<TournamentBracketTree?> RebuildAsync(
        int eventIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var bracket = await context.TournamentBrackets
            .FirstOrDefaultAsync(
                candidate => candidate.EventIdentifier == eventIdentifier,
                cancellationToken);
        if (bracket is null)
        {
            return null;
        }

        var seeds = await context.TournamentSeeds
            .Where(seed => seed.EventIdentifier == eventIdentifier)
            .OrderBy(seed => seed.SeedIndex)
            .ToListAsync(cancellationToken);
        if (seeds.Count == 0)
        {
            return null;
        }

        var tree = new TournamentBracketTree([.. seeds.Select(seed => seed.TeamIdentifier)]);
        var results = await context.TournamentResults
            .Where(result => result.EventIdentifier == eventIdentifier)
            .OrderBy(result => result.Identifier)
            .ToListAsync(cancellationToken);

        foreach (var result in results)
        {
            Replay(tree, result);
        }

        return tree;
    }
}
