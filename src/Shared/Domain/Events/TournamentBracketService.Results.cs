using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// The result half of <see cref="TournamentBracketService"/>: the ledger a bracket is
/// advanced by and replayed from.
/// </summary>
public sealed partial class TournamentBracketService
{
    /// <summary>
    /// Records the result of the fixture two teams played and advances the
    /// bracket. The fixture is resolved from <em>both</em> teams rather than from
    /// the winner alone: a match that paired two teams the bracket never put
    /// together is not this bracket's fixture, and resolving it against whoever
    /// the winner was drawn to meet would advance a team past an opponent it
    /// never faced.
    /// </summary>
    /// <param name="eventIdentifier">Event being played.</param>
    /// <param name="matchIdentifier">Match the fixture was played as.</param>
    /// <param name="winnerTeamIdentifier">Winning team.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>What happened to the bracket.</returns>
    public async Task<TournamentResultOutcome> ReportResultAsync(
        int eventIdentifier,
        int matchIdentifier,
        int winnerTeamIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var match = await context.EventMatches
            .FirstOrDefaultAsync(
                candidate => candidate.Identifier == matchIdentifier,
                cancellationToken);
        if (match is null)
        {
            return TournamentResultOutcome.NotAFixture;
        }

        // A match that already reported a result is answered from the ledger
        // before the tree is consulted, because a resolved fixture is no longer
        // a ready one: without this a repeated report would be indistinguishable
        // from a match that was never part of the draw.
        var recorded = await context.TournamentResults
            .FirstOrDefaultAsync(
                result => result.EventIdentifier == eventIdentifier
                    && result.MatchIdentifier == matchIdentifier,
                cancellationToken);
        if (recorded is not null)
        {
            // The same claim again is the same report. A different one is not a
            // replay of anything, and a decided fixture is not this call's to
            // reopen, so a conflicting claim records nothing.
            return recorded.WinnerTeamIdentifier == winnerTeamIdentifier
                ? TournamentResultOutcome.Replayed
                : TournamentResultOutcome.NotAFixture;
        }

        var tree = await RebuildAsync(eventIdentifier, cancellationToken);
        if (tree is null)
        {
            return TournamentResultOutcome.NotAFixture;
        }

        var fixture = tree.ReadyFixtureOf(match.FirstTeamIdentifier, match.SecondTeamIdentifier);
        if (fixture.Node == 0
            || (winnerTeamIdentifier != fixture.FirstTeamIdentifier
                && winnerTeamIdentifier != fixture.SecondTeamIdentifier))
        {
            // Either the two teams are not playing a fixture, or the winner is
            // not one of the two that played it.
            return TournamentResultOutcome.NotAFixture;
        }

        var outcome = tree.RecordWinner(fixture.Node, winnerTeamIdentifier);
        if (outcome == TournamentResultOutcome.NotAFixture)
        {
            return outcome;
        }

        var bracket = await context.TournamentBrackets
            .FirstOrDefaultAsync(
                candidate => candidate.EventIdentifier == eventIdentifier,
                cancellationToken);
        if (bracket is null)
        {
            return TournamentResultOutcome.NotAFixture;
        }

        var now = DateTimeOffset.UtcNow;
        context.TournamentResults.Add(new TournamentResult
        {
            EventIdentifier = eventIdentifier,
            MatchIdentifier = matchIdentifier,
            RoundIndex = fixture.Round,
            FirstTeamIdentifier = fixture.FirstTeamIdentifier,
            SecondTeamIdentifier = fixture.SecondTeamIdentifier,
            WinnerTeamIdentifier = winnerTeamIdentifier,
            ReportedAt = now,
        });

        var champion = tree.Champion();
        bracket.CurrentRound = Math.Max(1, tree.NextRound());
        bracket.ChampionTeamIdentifier = champion == 0 ? null : champion;
        bracket.Status = champion == 0 ? TournamentBracketStatus.Running : TournamentBracketStatus.Decided;
        bracket.UpdatedAt = now;

        await context.SaveChangesAsync(cancellationToken);
        return outcome;
    }

    private static void Replay(TournamentBracketTree tree, TournamentResult result)
    {
        var fixture = tree.ReadyFixtureOf(result.FirstTeamIdentifier, result.SecondTeamIdentifier);
        if (fixture.Node != 0)
        {
            tree.RecordWinner(fixture.Node, result.WinnerTeamIdentifier);
        }
    }
}
