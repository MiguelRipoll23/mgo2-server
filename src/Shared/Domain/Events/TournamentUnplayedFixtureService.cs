using Mgo2Server.Shared.Domain.Presence;
using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Decides the fixtures of a bracket that nobody can play: two bot teams, or a team whose
/// players are gone. Without it the bracket would wait for them for good, and with it
/// every team still in the draw.
/// <para>
/// Only the earliest open round is decided, so two bot teams do not reach the final while
/// the first round is still being played.
/// </para>
/// </summary>
/// <param name="bracketService">Service that owns the brackets.</param>
/// <param name="matchService">Service that owns the pairings.</param>
/// <param name="teamService">Service that owns the teams.</param>
/// <param name="presenceService">Service that says which players are connected.</param>
/// <param name="registrationService">Service that owns the places.</param>
/// <param name="bracketPushService">Service that shows the bracket to its entrants.</param>
/// <param name="outcomePushService">Service that tells a champion it has finished.</param>
/// <param name="teamFinishService">Service that disbands a team with no match left.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class TournamentUnplayedFixtureService(
    TournamentBracketService bracketService,
    EventMatchService matchService,
    EventTeamService teamService,
    CharacterPresenceService presenceService,
    TournamentRegistrationService registrationService,
    EventBracketPushService bracketPushService,
    EventOutcomePushService outcomePushService,
    TournamentTeamFinishService teamFinishService,
    ILogger<TournamentUnplayedFixtureService> logger)
{
    /// <summary>How long none of a team's players may be connected before it forfeits.</summary>
    private static readonly TimeSpan AbsenceLimit = TimeSpan.FromMinutes(1);

    private readonly Dictionary<int, DateTimeOffset> absentSince = [];

    /// <summary>
    /// Settles the fixtures of the brackets played in a lobby. Only the lobby's outcome
    /// sweep calls this, one run at a time: the sessions it tells live in that process.
    /// </summary>
    /// <param name="lobbyIdentifier">Lobby this process serves.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Whether the lobby has a bracket being played.</returns>
    public async Task<bool> SettleAsync(int lobbyIdentifier, CancellationToken cancellationToken = default)
    {
        var isPlaying = false;
        foreach (var eventIdentifier in await bracketService.ListRunningAsync(cancellationToken))
        {
            bool settled;
            do
            {
                (settled, var isHere) = await SettleRoundAsync(eventIdentifier, lobbyIdentifier, cancellationToken);
                isPlaying |= isHere;
            }
            while (settled);
        }

        if (!isPlaying)
        {
            absentSince.Clear();
        }

        return isPlaying;
    }

    private async Task<(bool Settled, bool IsHere)> SettleRoundAsync(
        int eventIdentifier,
        int lobbyIdentifier,
        CancellationToken cancellationToken)
    {
        if (await bracketService.RebuildAsync(eventIdentifier, cancellationToken) is not { } tree)
        {
            return (false, false);
        }

        var settled = false;
        var isHere = false;
        var round = tree.NextRound();
        foreach (var fixture in tree.ReadyFixtures().Where(fixture => fixture.Round == round))
        {
            var first = await teamService.FindAsync(fixture.FirstTeamIdentifier, cancellationToken);
            var second = await teamService.FindAsync(fixture.SecondTeamIdentifier, cancellationToken);

            // With both teams deleted no lobby owns the fixture, so any may close it.
            var fixtureLobby = first?.LobbyIdentifier ?? second?.LobbyIdentifier ?? lobbyIdentifier;
            if (fixtureLobby != lobbyIdentifier)
            {
                continue;
            }

            isHere = true;
            var winner = await FindWinnerAsync(fixture, first, second, cancellationToken);
            if (winner != 0
                && await ReleasePairingAsync(fixture, cancellationToken)
                && await RecordAsync(eventIdentifier, lobbyIdentifier, fixture, winner, first, second, cancellationToken))
            {
                settled = true;
            }
        }

        return (settled, isHere);
    }

    /// <summary>Returns the team a fixture goes to without being played, or zero when it can be played.</summary>
    private async Task<int> FindWinnerAsync(
        TournamentFixture fixture,
        EventTeam? first,
        EventTeam? second,
        CancellationToken cancellationToken)
    {
        if (first is not null
            && second is not null
            && EventBotTeamService.IsBotTeam(first)
            && EventBotTeamService.IsBotTeam(second))
        {
            return Random.Shared.Next(2) == 0 ? first.Identifier : second.Identifier;
        }

        var isFirstGone = await IsGoneAsync(first, cancellationToken);
        var isSecondGone = await IsGoneAsync(second, cancellationToken);
        if (isSecondGone)
        {
            return fixture.FirstTeamIdentifier;
        }

        return isFirstGone ? fixture.SecondTeamIdentifier : 0;
    }

    private async Task<bool> IsGoneAsync(EventTeam? team, CancellationToken cancellationToken)
    {
        if (team is null)
        {
            return true;
        }

        if (EventBotTeamService.IsBotTeam(team))
        {
            return false;
        }

        var connected = await presenceService.FindLocationsAsync(
            [.. team.Members.Select(member => member.CharacterIdentifier)],
            cancellationToken);
        if (connected.Count > 0)
        {
            absentSince.Remove(team.Identifier);
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        absentSince.TryAdd(team.Identifier, now);
        return now - absentSince[team.Identifier] >= AbsenceLimit;
    }

    /// <summary>
    /// Cancels a pairing still waiting for a room. A match that has one is left alone: the
    /// host states its result, or the abandoned-match sweep gives it up.
    /// </summary>
    /// <returns>Whether the fixture holds no match any more.</returns>
    private async Task<bool> ReleasePairingAsync(TournamentFixture fixture, CancellationToken cancellationToken)
    {
        var match = await matchService.FindActiveByTeamAsync(fixture.FirstTeamIdentifier, cancellationToken)
            ?? await matchService.FindActiveByTeamAsync(fixture.SecondTeamIdentifier, cancellationToken);
        return match is null
            || (match.State == EventConstants.MatchPairedState
                && await matchService.SetStateAsync(
                    match.Identifier,
                    EventConstants.MatchCancelledState,
                    cancellationToken: cancellationToken));
    }

    private async Task<bool> RecordAsync(
        int eventIdentifier,
        int lobbyIdentifier,
        TournamentFixture fixture,
        int winner,
        EventTeam? first,
        EventTeam? second,
        CancellationToken cancellationToken)
    {
        var match = await matchService.RecordUnplayedAsync(
            lobbyIdentifier,
            EventConstants.TournamentSelector,
            fixture.FirstTeamIdentifier,
            fixture.SecondTeamIdentifier,
            winner,
            cancellationToken);
        if (await bracketService.AdvanceAsync(eventIdentifier, match.Identifier, winner, cancellationToken)
                is not { Outcome: TournamentResultOutcome.Recorded } advance)
        {
            return false;
        }

        var loser = winner == fixture.FirstTeamIdentifier
            ? fixture.SecondTeamIdentifier
            : fixture.FirstTeamIdentifier;
        logger.LogInformation(
            "Tournament {EventIdentifier} round {Round} went to team {WinnerIdentifier} over {LoserIdentifier} unplayed",
            eventIdentifier,
            fixture.Round,
            winner,
            loser);

        var isChampion = advance.ChampionTeamIdentifier == winner;
        if (isChampion)
        {
            await registrationService.ReleaseEventAsync(eventIdentifier, cancellationToken);
        }

        // Two bot teams have nobody to tell, and a team with a match ahead reads their
        // result from the table that match is announced with.
        var winningTeam = first?.Identifier == winner ? first : second;
        if (winningTeam is not null && !EventBotTeamService.IsBotTeam(winningTeam))
        {
            await bracketPushService.PushAdvanceAsync(advance, cancellationToken);
            if (isChampion)
            {
                await outcomePushService.PushOutcomeAsync(
                    new EventOutcomeNotice(
                        winner,
                        loser,
                        LoserPreviousStreak: 0,
                        WinnerRunComplete: true,
                        WinnerIsChampion: true),
                    cancellationToken);
                await teamFinishService.ScheduleAsync(winner, cancellationToken);
            }
        }

        await teamFinishService.ScheduleAsync(loser, cancellationToken);
        return true;
    }
}
