using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Domain.Games;
using Microsoft.Extensions.Logging;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.MatchRecords;

public sealed partial class MatchPersistenceService
{
    /// <summary>
    /// Writes the report of a player who left while a round was playing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A player-hosted room's host does the same: the channel entry's teardown
    /// state (<c>0x204</c> in <c>P2P_ChannelEntry_Tick</c>, <c>0x276078</c> in the 1.36
    /// build) asks the report dispatcher (<c>0x27D258</c>, kind 0) for the leaving slot's
    /// <c>0x4390</c> before the entry is released, so a quitter's round reaches the
    /// lobby 84 ms after its <c>0x4380</c> (<c>docs/OBSERVED.md</c>, "Voluntary
    /// quitters ARE reported"). Without it a player who leaves mid-round is not in
    /// the roster the round's close reads, and the round is lost for them.
    /// </para>
    /// <para>
    /// The counters are taken synchronously and made the slot's baseline, as the
    /// client rebaselines after the send, so the round's close does not write them
    /// a second time. No side has won yet, so the report names none and credits
    /// no win.
    /// </para>
    /// </remarks>
    /// <param name="member">The roster member that is leaving.</param>
    /// <param name="cancellationToken">Token that cancels the writes.</param>
    public async Task RecordDepartureAsync(
        RosterMember member,
        CancellationToken cancellationToken = default)
    {
        var gameIdentifier = match.MatchIdentifier;
        if (gameIdentifier == 0 || member.IsBot || member.CharacterId <= 0 || !matchSettings.RecordStats)
        {
            return;
        }

        var round = roundState.RoundSettings;
        if (!roundState.IsOpen || round is null)
        {
            return;
        }

        var slot = member.SessionSlot;
        var player = score.TakePlayerReport(slot);
        var seconds = roundState.OpenedAt is { } openedAt
            ? (int)Math.Max(0, Math.Round((GameClockUtils.Now - openedAt).TotalSeconds))
            : 0;
        var hostIdentifier = (int)hostIdentity.PeerIdentifier;

        try
        {
            await roundReports.InsertAsync(
                BuildReport(
                    gameIdentifier,
                    hostIdentifier,
                    member.CharacterId,
                    round.Rule,
                    0,
                    seconds,
                    0,
                    completed: false,
                    player),
                cancellationToken);
            await EvaluateTitlesAsync(member.CharacterId, cancellationToken);

            logger.LogInformation(
                "Character {CharacterIdentifier} left room {GameIdentifier} mid-round; its round was "
                + "written: {Kills} kill(s), {Deaths} death(s), score {Score} in {Seconds} s",
                member.CharacterId,
                gameIdentifier,
                player.Kills,
                player.Deaths,
                player.Score,
                seconds);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "Character {CharacterIdentifier} left room {GameIdentifier} mid-round, but its round "
                + "could not be written",
                member.CharacterId,
                gameIdentifier);
        }
    }

    /// <summary>
    /// Latches the titles the written round earned, after its statistics have
    /// landed, as the lobby does for a player-hosted room's report.
    /// </summary>
    /// <param name="characterIdentifier">Character whose titles are evaluated.</param>
    /// <param name="cancellationToken">Token that cancels the evaluation.</param>
    private async Task EvaluateTitlesAsync(int characterIdentifier, CancellationToken cancellationToken)
    {
        var unlocked = await titles.EvaluateAsync(characterIdentifier, cancellationToken: cancellationToken);
        if (unlocked.Count > 0)
        {
            logger.LogInformation(
                "Character {CharacterIdentifier} unlocked title {Titles} at the end of the round",
                characterIdentifier,
                string.Join(',', unlocked));
        }
    }

    /// <summary>
    /// The report one player's round is stored as.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A round under a rule that does not count (<see cref="MatchRuleUtils.CountsStatistics"/>)
    /// is still written, as the client still reports it, but with every counter at
    /// zero: the client's host rebaselines those rounds before it reports them.
    /// </para>
    /// <para>
    /// A detail counter this host does not count is stored as unknown. The experience is
    /// zero too: the rating pass that moves it runs after this report is taken, and saves
    /// the character's total itself (<see cref="MatchRatingService"/>).
    /// </para>
    /// </remarks>
    private RoundReportInput BuildReport(
        int gameIdentifier,
        int hostIdentifier,
        int characterIdentifier,
        int rule,
        short winningTeam,
        int seconds,
        int wins,
        bool completed,
        PlayerRoundStats player) =>
        new(
            gameIdentifier,
            hostIdentifier,
            characterIdentifier,
            Clamped(rule),
            winningTeam,
            Math.Max(0, seconds),
            0,
            false,
            match.LobbySubtype,
            MatchRuleUtils.CountsStatistics(rule) ? CountersOf(wins, player) : NoCounters,
            completed,
            DetailCountersOf(MatchRuleUtils.CountsStatistics(rule) ? player : score.EmptyReport()));

    private static readonly RoundCounters NoCounters = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    private static short?[] DetailCountersOf(PlayerRoundStats player) =>
        [.. player.Details.Select(value => value is { } counted ? Clamped(counted) : (short?)null)];

    private static RoundCounters CountersOf(int wins, PlayerRoundStats player) =>
        new(
            Clamped(wins),
            Clamped(player.Kills),
            Clamped(player.Deaths),
            Clamped(player.Score),
            Clamped(player.KnockoutsDealt),
            Clamped(player.KnockoutsReceived),
            Clamped(player.HeadshotKills),
            Clamped(player.HeadshotDeaths),
            Clamped(player.HeadshotKnockouts),
            Clamped(player.HeadshotKnockoutsReceived),
            Clamped(player.LockOnKills),
            Clamped(player.LockOnDeaths),
            Clamped(player.LockOnKnockouts),
            Clamped(player.LockOnKnockoutsReceived),
            Clamped(player.BestKillStreak));

    private static short Clamped(int value) =>
        (short)Math.Clamp(value, short.MinValue, short.MaxValue);
}
