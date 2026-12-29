using System.Text.Json;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Domain.Events;
using Mgo2Server.Shared.Domain.Games;
using Mgo2Server.Shared.Domain.Instructors;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameLobbyServer.Commands.Game.Rooms;

/// <summary>
/// What one end-of-round report described: the player, the room, and the
/// counters an event outcome is inferred from.
/// </summary>
/// <param name="TargetIdentifier">Character the report described, or zero.</param>
/// <param name="GameIdentifier">Room the report was for, or zero.</param>
/// <param name="RoundsWon">Rounds the character's team won in the match.</param>
/// <param name="Aborted">Whether the report was for an aborted match.</param>
/// <param name="Score">Score the character reported.</param>
/// <param name="Kills">Kills the character reported.</param>
/// <param name="Deaths">Deaths the character reported.</param>
/// <param name="Completed">Whether the character saw the round end.</param>
public sealed record RoundStatisticsOutcome(
    int TargetIdentifier,
    int GameIdentifier,
    int RoundsWon,
    bool Aborted,
    int Score,
    int Kills,
    int Deaths,
    bool Completed = false)
{
    /// <summary>The report applied to nobody.</summary>
    public static readonly RoundStatisticsOutcome None = new(0, 0, 0, false, 0, 0, 0);

    /// <summary>Whether the report described a player.</summary>
    public bool Applied => TargetIdentifier > 0;
}

/// <summary>Stores the statistics the host reports for one player.</summary>
/// <param name="roundStatisticsProcessor">Processor that applies the round.</param>
/// <param name="instructorService">Service that awards a pending instructor graduation.</param>
/// <param name="eventOutcomeService">Service that owns the results of event matches.</param>
/// <param name="roundRewards">Service that pays the round when no event does.</param>
/// <param name="sessionHelper">Helper used to write the replies.</param>
/// <param name="logger">Logger of this handler.</param>
public sealed class HostUpdateStatsHandler(
    RoundStatisticsProcessor roundStatisticsProcessor,
    InstructorService instructorService,
    EventOutcomeService eventOutcomeService,
    HostedRoundRewardService roundRewards,
    SessionHelper sessionHelper,
    ILogger<HostUpdateStatsHandler> logger) : ICommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        var applied = await roundStatisticsProcessor.ProcessAsync(session, packet, cancellationToken);
        var targetIdentifier = applied.TargetIdentifier;

        // The host reports every player as they leave, combat training included, so
        // the instructor award rides the session ending rather than the graduation
        // packet. An award that misses here is picked up by the next report instead
        // of being lost, and the award itself is latched, so a repeat is harmless.
        // The letter beats the student's mailbox fetch: leaving sends this report
        // first and the fetch a few seconds later.
        if (targetIdentifier > 0 &&
            await instructorService.AwardPendingInstructorSkillAsync(targetIdentifier, cancellationToken))
        {
            logger.LogInformation(
                "Character {TargetIdentifier} awarded the instructor skill and its announcement",
                targetIdentifier);
        }

        if (!await RecordEventReportAsync(applied, cancellationToken))
        {
            await roundRewards.PayAsync(session, applied, cancellationToken);
        }

        await sessionHelper.SendResultAsync(session, CommandConstants.HostUpdateStatsResult, ErrorCodeConstants.ResultNone, cancellationToken);
    }

    /// <summary>
    /// Hands a report for a leased event game to the event subsystem. The match
    /// is looked up from the room rather than from the reporter, so a report is
    /// only ever filed against the game it was played in.
    /// </summary>
    /// <param name="applied">Report that was applied.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Whether the room plays an event match.</returns>
    private async Task<bool> RecordEventReportAsync(
        RoundStatisticsOutcome applied,
        CancellationToken cancellationToken)
    {
        if (!applied.Applied || applied.GameIdentifier <= 0)
        {
            return false;
        }

        // Nothing to do for an ordinary room: only a leased event game has a
        // match, and the lookup is what decides that.
        var matchIdentifier = await eventOutcomeService.FindMatchForGameAsync(
            applied.GameIdentifier,
            cancellationToken);
        if (matchIdentifier <= 0)
        {
            return false;
        }

        var outcome = await eventOutcomeService.RecordAsync(
            matchIdentifier,
            applied.TargetIdentifier,
            applied.RoundsWon,
            applied.Aborted,
            applied.Score,
            applied.Kills,
            applied.Deaths,
            cancellationToken);

        if (outcome == EventReportOutcome.Conflicting)
        {
            // A second, different report for a player who already reported is
            // refused: the first one is what the match was played with, and a
            // late correction cannot flip a decided result.
            logger.LogWarning(
                "Event match {MatchIdentifier}: a conflicting report arrived for character {TargetIdentifier} and was refused",
                matchIdentifier,
                applied.TargetIdentifier);
        }

        return true;
    }
}

/// <summary>
/// Applies one end-of-round report: stores the frame as a round report, then
/// applies the experience it carries. The frame is the statistics store, so the
/// report is only stored when the target verifiably played the round — there is no
/// accumulator left for a dropped report to have already dirtied.
/// </summary>
/// <param name="gameService">Service that owns the rooms.</param>
/// <param name="characterService">Service that owns the character records.</param>
/// <param name="roundReportService">Service that owns the round reports.</param>
/// <param name="titleService">Service that latches the titles a round earns.</param>
/// <param name="logger">Logger of this processor.</param>
public sealed class RoundStatisticsProcessor(
    GameService gameService,
    CharacterService characterService,
    RoundReportService roundReportService,
    CharacterTitleService titleService,
    ILogger<RoundStatisticsProcessor> logger)
{
    /// <summary>Offset of the target character identifier.</summary>
    private const int TargetOffset = 0x00;

    /// <summary>Offset of the detail counters, whose first is the consecutive kills.</summary>
    private const int DetailCountersOffset = 0x2f;

    /// <summary>Offset of the round-completed word: one when the player saw the round end.</summary>
    private const int CompletedOffset = 0x1f;

    /// <summary>Offset of the team-win word: one when the player's side won the round.</summary>
    private const int TeamWinOffset = 0x23;

    /// <summary>Offset of the round duration word.</summary>
    private const int SecondsOffset = 0x25;

    /// <summary>Offset of the absolute experience total.</summary>
    private const int ExperienceOffset = 0x27;

    /// <summary>Offset of the aborted flag in the longer build layout.</summary>
    private const int AbortedOffset = 0xb7;

    /// <summary>Offset of struct A, the fifteen counters.</summary>
    private const int StructAOffset = 0x05;

    /// <summary>Applies one report.</summary>
    /// <param name="session">Connection the report arrived on.</param>
    /// <param name="packet">Report to process.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The character the report described, or zero when nothing was applied.</returns>
    public async Task<RoundStatisticsOutcome> ProcessAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        if (session.CharacterIdentifier is null)
        {
            return RoundStatisticsOutcome.None;
        }

        var reporterIdentifier = session.CharacterIdentifier.Value;

        var payload = packet.Payload;
        if (payload.Length < ExperienceOffset + 4)
        {
            return RoundStatisticsOutcome.None;
        }

        short ReadInt16(int offset) =>
            offset + 2 <= payload.Length ? unchecked((short)BinaryUtility.ReadUInt16BigEndian(payload, offset)) : (short)0;

        var game = session.GameIdentifier is { } gameIdentifier
            ? await gameService.FindByIdAsync(gameIdentifier, cancellationToken)
            : null;

        // The host frame carries the target; a self-report names its sender.
        var targetIdentifier = payload.Length >= TargetOffset + 4
            ? BinaryUtility.ReadUInt32BigEndian(payload, TargetOffset)
            : (uint)reporterIdentifier;
        var isHostFrame = targetIdentifier != (uint)reporterIdentifier;

        if (isHostFrame && (game is null || game.HostIdentifier != reporterIdentifier))
        {
            logger.LogWarning(
                "A host statistics report arrived from a non-host connection (character {ReporterIdentifier})",
                reporterIdentifier);
        }

        var experience = (int)BinaryUtility.ReadUInt32BigEndian(payload, ExperienceOffset);
        var aborted = payload.Length > AbortedOffset && payload[AbortedOffset] == 1;

        var played = game is not null &&
            await gameService.IsInGameAsync(game.Identifier, game.HostIdentifier, (int)targetIdentifier, cancellationToken);

        if (game is not null && !played)
        {
            logger.LogWarning(
                "Room {GameIdentifier}: a statistics report named character {TargetIdentifier}, who neither is in the room nor played the round; dropped",
                game.Identifier,
                targetIdentifier);
            return RoundStatisticsOutcome.None;
        }

        var gameMode = ResolveGameMode(game);
        var round = Parse(payload, gameMode, experience, aborted, ReadInt16);

        if (game is not null)
        {
            // The whole frame is stored: these rows are the match history and the
            // statistics every screen is derived from.
            await roundReportService.InsertAsync(
                new RoundReportInput(
                    game.Identifier,
                    game.HostIdentifier,
                    (int)targetIdentifier,
                    (short)round.GameMode,
                    (short)BinaryUtility.ReadUInt16BigEndian(payload, TeamWinOffset),
                    (short)BinaryUtility.ReadUInt16BigEndian(payload, SecondsOffset),
                    experience,
                    aborted,
                    session.LobbyIdentifier is null ? (short)0 : (short)(await ResolveLobbySubtypeAsync(game, cancellationToken)),
                    new RoundCounters(
                        (short)round.Wins,
                        (short)round.Kills,
                        (short)round.Deaths,
                        (short)round.Score,
                        (short)round.Stuns,
                        (short)round.StunsReceived,
                        (short)round.HeadshotKills,
                        (short)round.HeadshotDeaths,
                        (short)round.HeadshotStuns,
                        (short)round.HeadshotStunsReceived,
                        (short)round.LockKills,
                        (short)round.LockDeaths,
                        (short)round.LockStuns,
                        (short)round.LockStunsReceived,
                        (short)round.ConsecutiveKills),
                    ReadInt16(CompletedOffset) != 0,
                    ReadDetailCounters(payload)),
                cancellationToken);
        }

        await characterService.AddExperienceAsync((int)targetIdentifier, round.Experience, round.Aborted, cancellationToken);

        // Titles are evaluated after the statistics and the experience have
        // landed, because both feed the requirements. Evaluating here rather than
        // deriving the rank on read is what keeps a title once the ratio behind it
        // falls, and it is also where the player is told about it: the client
        // shows the badge, not an announcement.
        var unlocked = await titleService.EvaluateAsync((int)targetIdentifier, cancellationToken: cancellationToken);
        if (unlocked.Count > 0)
        {
            logger.LogInformation(
                "Character {TargetIdentifier} unlocked title {Titles} at the end of the round",
                targetIdentifier,
                string.Join(',', unlocked));
        }

        return new RoundStatisticsOutcome(
            (int)targetIdentifier,
            game?.Identifier ?? 0,
            round.Wins,
            round.Aborted,
            round.Score,
            round.Kills,
            round.Deaths,
            ReadInt16(CompletedOffset) != 0);
    }

    private async Task<int> ResolveLobbySubtypeAsync(
        Mgo2Server.Shared.Persistence.Entities.Game game,
        CancellationToken cancellationToken)
    {
        var lobby = await gameService.FindLobbyAsync(game.LobbyIdentifier, cancellationToken);
        return lobby?.SubtypeIdentifier ?? 0;
    }

    /// <summary>Reads the detail counters, or <c>null</c> when the report is too short for them.</summary>
    private static short?[]? ReadDetailCounters(byte[] payload)
    {
        if (payload.Length < DetailCountersOffset + RoundDetailCounterUtils.Count * sizeof(short))
        {
            return null;
        }

        var counters = new short?[RoundDetailCounterUtils.Count];
        for (var index = 0; index < counters.Length; index++)
        {
            counters[index] = unchecked((short)BinaryUtility.ReadUInt16BigEndian(
                payload,
                DetailCountersOffset + index * sizeof(short)));
        }

        return counters;
    }

    /// <summary>Reads the active mode out of the room's stored rotation.</summary>
    private static int ResolveGameMode(Mgo2Server.Shared.Persistence.Entities.Game? game)
    {
        if (game is null)
        {
            return 0;
        }

        try
        {
            var rounds = JsonSerializer.Deserialize<List<int[]>>(game.Games);
            if (rounds is null || game.CurrentGame < 0 || game.CurrentGame >= rounds.Count)
            {
                return 0;
            }

            var entry = rounds[game.CurrentGame];
            return entry.Length > 0 ? entry[0] : 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// Parses the reported frame in the layout the client sends: struct A is
    /// fifteen signed counters, and the absolute experience arrives separately.
    /// </summary>
    /// <remarks>
    /// The order is that of the client's live counters: its kill handler
    /// (<c>0x74DC60</c>) raises number 2 for a lock-on kill and 11 for the death, and its
    /// knock-out handler (<c>0x74C478</c>) 10 and 12 for a lock-on stun. Number 13 says the
    /// round was completed; 14, that it was played without dying, is not stored.
    /// </remarks>
    private static RoundStatistics Parse(
        byte[] payload,
        int gameMode,
        int experience,
        bool aborted,
        Func<int, short> readInt16) =>
        new()
        {
            Aborted = aborted,
            GameMode = gameMode,
            Wins = readInt16(TeamWinOffset),
            Kills = readInt16(StructAOffset + 2 * 0),
            Deaths = readInt16(StructAOffset + 2 * 1),
            StunsReceived = readInt16(StructAOffset + 2 * 5),
            Score = readInt16(StructAOffset + 2 * 3),
            Stuns = readInt16(StructAOffset + 2 * 4),
            HeadshotKills = readInt16(StructAOffset + 2 * 6),
            HeadshotDeaths = readInt16(StructAOffset + 2 * 7),
            HeadshotStuns = readInt16(StructAOffset + 2 * 8),
            HeadshotStunsReceived = readInt16(StructAOffset + 2 * 9),
            LockKills = readInt16(StructAOffset + 2 * 2),
            LockDeaths = readInt16(StructAOffset + 2 * 11),
            LockStuns = readInt16(StructAOffset + 2 * 10),
            LockStunsReceived = readInt16(StructAOffset + 2 * 12),
            ConsecutiveKills = payload.Length >= DetailCountersOffset + sizeof(short)
                ? readInt16(DetailCountersOffset)
                : 0,
            Time = readInt16(SecondsOffset),
            Experience = experience,
        };
}
