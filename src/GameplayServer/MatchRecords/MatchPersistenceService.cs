using Mgo2Server.GameplayServer.Commands.Grpc;
using Mgo2Server.GameplayServer.Identity;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Domain.Games;
using Mgo2Server.Shared.Domain.Rewards;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// Writes the gameplay server's own changes back to the games domain's rows.
/// </summary>
/// <remarks>
/// <para>
/// The lobby owns the join and the team choice, and writes both. A player that
/// reaches the gameplay server without that lobby pass is still a member of the
/// room, so its row and its side are written here as well. The calls are
/// idempotent: a row the lobby already added is left in place.
/// </para>
/// <para>
/// A round is written when it closes, from a snapshot of the score and the
/// roster taken before the next open clears them. The report is the round's,
/// including its winning side, and it is written once per human player.
/// </para>
/// <para>
/// The two moments are the client's own. A player-hosted room's host sends its
/// <c>0x4390</c> report for every in-game player in the round-end step
/// (<c>0x783790</c> in the 1.36 build), and for one player the moment that
/// player's channel is torn down mid-round (<c>0x276078</c>, state <c>0x204</c>).
/// This host writes at the same two moments: <see cref="RecordRoundAsync"/> and
/// <see cref="RecordDepartureAsync"/>.
/// </para>
/// </remarks>
/// <param name="gameService">The games domain's service, which owns the rows.</param>
/// <param name="roundReports">Writer of a round's per-player report.</param>
/// <param name="match">This host's published room.</param>
/// <param name="matchSettings">The room's own rotation and team policy.</param>
/// <param name="roster">The room's roster, which names its human players.</param>
/// <param name="lobbySlots">Reader of the sides the room's rows store.</param>
/// <param name="score">The host's score for the round being written.</param>
/// <param name="roundState">The room's round, read when a player leaves it mid-round.</param>
/// <param name="titles">The characters domain's service that latches the titles a round earns.</param>
/// <param name="hostIdentity">Identity the room is hosted under.</param>
/// <param name="eventRooms">The sides of the event match the room hosts, if any.</param>
/// <param name="lateJoiners">The players who only waited while the round played.</param>
/// <param name="roundRewards">The rewards domain's service that pays a round.</param>
/// <param name="rewardNotices">Client that has each player told what it was paid.</param>
/// <param name="logger">Logger of this service.</param>
public sealed partial class MatchPersistenceService(
    GameService gameService,
    RoundReportService roundReports,
    MatchService match,
    MatchSettingsService matchSettings,
    RoomRosterService roster,
    LobbySlotService lobbySlots,
    MatchScoreService score,
    MatchRoundStateService roundState,
    CharacterTitleService titles,
    HostIdentityService hostIdentity,
    EventRoomService eventRooms,
    LateJoinerService lateJoiners,
    RoundRewardService roundRewards,
    RewardNoticeClientService rewardNotices,
    ILogger<MatchPersistenceService> logger)
{
    /// <summary>
    /// Adds a player to the room's row and, when the room places joiners itself,
    /// gives it the lighter side.
    /// </summary>
    /// <remarks>
    /// It runs after the roster has accepted the profile, so a peer whose join
    /// did not pass through the lobby still has a row and a side to be read from.
    /// The call is fire-and-forget from the join path: a database that is slow
    /// must not hold the roster answer the client is waiting for.
    /// </remarks>
    /// <param name="characterIdentifier">Character that joined the room.</param>
    /// <param name="cancellationToken">Token that cancels the writes.</param>
    public async Task EnsurePlayerAsync(
        int characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        var gameIdentifier = match.MatchIdentifier;
        if (gameIdentifier == 0 || characterIdentifier <= 0)
        {
            return;
        }

        try
        {
            var added = await gameService.AddPlayerAsync(
                gameIdentifier,
                characterIdentifier,
                cancellationToken);

            // A member of an event match is seated on its team's side, and the row
            // says so too, so the round's reports and the lobby read the side the
            // host placed it on (EventRoomService).
            var lineup = await eventRooms.FindAsync(gameIdentifier, cancellationToken);
            if (lineup?.SideOf(characterIdentifier) is { } eventSide)
            {
                await gameService.SetPlayerTeamAsync(
                    gameIdentifier,
                    characterIdentifier,
                    eventSide,
                    cancellationToken);
                logger.LogInformation(
                    "Character {CharacterIdentifier} joined room {GameIdentifier} for event match "
                    + "{MatchIdentifier}; its team holds side {Side}",
                    characterIdentifier,
                    gameIdentifier,
                    lineup.MatchIdentifier,
                    eventSide);
                return;
            }

            if (added)
            {
                if (matchSettings.AutoAssignTeams)
                {
                    await gameService.AssignBalancedTeamAsync(
                        gameIdentifier,
                        characterIdentifier,
                        cancellationToken);
                }

                logger.LogInformation(
                    "Character {CharacterIdentifier} joined room {GameIdentifier}; its roster row was written",
                    characterIdentifier,
                    gameIdentifier);
                return;
            }

            var teams = await gameService.GetPlayerTeamsAsync(gameIdentifier, cancellationToken);
            if (teams.TryGetValue(characterIdentifier, out var team) && RoomSideUtils.IsSide(team))
            {
                return;
            }

            if (!matchSettings.AutoAssignTeams)
            {
                return;
            }

            await gameService.AssignBalancedTeamAsync(
                gameIdentifier,
                characterIdentifier,
                cancellationToken);
            logger.LogInformation(
                "Character {CharacterIdentifier} had no side in room {GameIdentifier}; it was balanced onto one",
                characterIdentifier,
                gameIdentifier);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "Character {CharacterIdentifier} could not be written to room {GameIdentifier}; the room " +
                "keeps serving it from memory",
                characterIdentifier,
                gameIdentifier);
        }
    }

    /// <summary>
    /// Writes one round report for every human player the round was played with, which a
    /// player still waiting for the next round is not.
    /// </summary>
    /// <remarks>
    /// The score, the roster and the rounds-won counters are copied before the
    /// first await, because the next round can open while the database is being
    /// reached and clear them. The winning side is the closing result's; a result
    /// that names no side credits nobody with a win.
    /// </remarks>
    /// <param name="round">The rotation entry the round played.</param>
    /// <param name="roundResult">Result code the round closed on, or <c>null</c>.</param>
    /// <param name="seconds">Seconds the round ran for.</param>
    /// <param name="cancellationToken">Token that cancels the writes.</param>
    public async Task RecordRoundAsync(
        MatchRotationEntry round,
        byte? roundResult,
        int seconds,
        CancellationToken cancellationToken = default)
    {
        var gameIdentifier = match.MatchIdentifier;
        if (gameIdentifier == 0 || !matchSettings.RecordStats)
        {
            return;
        }

        var members = roster.Snapshot()
            .Where(member => !member.IsBot && member.CharacterId > 0 && !lateJoiners.IsWaiting(member))
            .ToArray();
        if (members.Length == 0)
        {
            return;
        }

        var stats = score.SnapshotRound();
        var winningTeam = roundResult is { } result
            ? MatchRecordBodiesUtils.TeamOfResult(result)
            : null;
        var hostIdentifier = (int)hostIdentity.PeerIdentifier;

        try
        {
            var sides = (await lobbySlots.ReadAsync(cancellationToken))
                .ToDictionary(slot => slot.Slot, slot => slot.Team);

            var earnings = new List<(int CharacterIdentifier, int Score, bool Won)>();

            foreach (var member in members)
            {
                var slot = member.SessionSlot;
                stats.TryGetValue(slot, out var player);
                player ??= score.EmptyReport();

                // The column is summed across a character's reports, so it is this
                // round's win and not the game's running count of them.
                var side = sides.GetValueOrDefault(slot);
                var winsForPlayer = winningTeam is not null && side == winningTeam ? 1 : 0;

                // The counters were taken at the close, before the win is awarded
                // (MatchResultService), so its points are added here. Snake's side is
                // awarded none.
                if (winsForPlayer > 0 && winningTeam is (0 or 1))
                {
                    player = player with { Score = player.Score + MatchScoreCounterUtils.WinScore(round.Rule) };
                }

                await roundReports.InsertAsync(
                    BuildReport(
                        gameIdentifier,
                        hostIdentifier,
                        member.CharacterId,
                        round.Rule,
                        winningTeam ?? 0,
                        seconds,
                        winsForPlayer,
                        completed: true,
                        player),
                    cancellationToken);
                await EvaluateTitlesAsync(member.CharacterId, cancellationToken);
                earnings.Add((
                    member.CharacterId,
                    MatchRuleUtils.CountsStatistics(round.Rule) ? player.Score : 0,
                    winsForPlayer > 0));
            }

            logger.LogInformation(
                "The round in rule {Rule} on map {Map} was written for {PlayerCount} player(s) in room "
                + "{GameIdentifier}: side {WinningTeam} won in {Seconds} s",
                round.Rule,
                round.Map,
                members.Length,
                gameIdentifier,
                winningTeam,
                seconds);

            await PayRoundAsync(gameIdentifier, earnings, cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "The round on map {Map} could not be written for room {GameIdentifier}; the room keeps " +
                "serving the next round",
                round.Map,
                gameIdentifier);
        }
    }

    /// <summary>
    /// Pays the round's players and has them told. It runs after every report is written, so
    /// a payment that fails costs nobody a round.
    /// </summary>
    /// <param name="gameIdentifier">Room the round was played in.</param>
    /// <param name="earnings">What each player made of the round.</param>
    /// <param name="cancellationToken">Token that cancels the payments.</param>
    private async Task PayRoundAsync(
        int gameIdentifier,
        IReadOnlyList<(int CharacterIdentifier, int Score, bool Won)> earnings,
        CancellationToken cancellationToken)
    {
        // An event match pays by its own table when it is decided.
        if (await eventRooms.FindAsync(gameIdentifier, cancellationToken) is not null)
        {
            return;
        }

        var rewards = new List<RoundReward>(earnings.Count);
        foreach (var (characterIdentifier, playerScore, won) in earnings)
        {
            rewards.Add(await roundRewards.PayAsync(characterIdentifier, playerScore, won, cancellationToken));
        }

        await rewardNotices.SendAsync(rewards, cancellationToken);
    }
}
