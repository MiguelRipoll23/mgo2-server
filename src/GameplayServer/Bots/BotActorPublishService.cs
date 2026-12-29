using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Writes the room's bots into the round: while one is open, every bot's actor
/// block goes to each peer at the capture's own cadence.
/// </summary>
/// <remarks>
/// <para>
/// <b>A roster entry puts a bot on the briefing screen; these records put it in
/// the map.</b> The client builds an actor from the position record its slot's
/// block carries — that is why a room whose host writes no block shows the bots
/// in the briefing and nothing at all in the game — and the state and vitals
/// records beside it are what make the actor alive rather than a corpse.
/// </para>
/// <para>
/// <b>The cadence is the recorded host's.</b> The working-server capture writes
/// actor records on the 33 ms match beat, with every actor in the room in the
/// same frame. This writer uses that same beat for the room's bots.
/// </para>
/// <para>
/// <b>It writes only while the round is open.</b> A briefing's client is not in
/// the map, and the room's own entry is the round's record; blocks written
/// ahead of the round are the "round start in place of the briefing screen"
/// failure the room's entry already avoids (<see cref="Rooms.TeamArrayService"/>).
/// </para>
/// </remarks>
/// <param name="bots">The room's bot population, which holds every bot's slot and side.</param>
/// <param name="roundState">The room's round, which says when one is playing and on which map.</param>
/// <param name="matchSettings">This host's room settings, which name the map before a round opens.</param>
/// <param name="roster">The room's roster, which hands out the run's ordinals.</param>
/// <param name="score">The host's own score, which a kill a bot lands feeds.</param>
/// <param name="scoreboard">Publisher of the scoreboard a kill changes.</param>
/// <param name="results">The round's result, whose ticket check a bot's kill can reach.</param>
/// <param name="matchStart">The round's opener, which closes a round a side's tickets end.</param>
/// <param name="ticks">The room's tick clock its waits are counted on.</param>
/// <param name="adaptiveDifficulty">How well each bot does against the players.</param>
/// <param name="traps">The traps the bots set down.</param>
/// <param name="skillLevels">The players' skills, which set their CQC and how fast they come round.</param>
/// <param name="wakes">Who plays the waking animation on whom.</param>
/// <param name="logger">Logger of this service.</param>
public sealed partial class BotActorPublishService(
    BotPopulationService bots,
    BotSimulationService simulation,
    Gameplay.PlayerPositionService positions,
    Gameplay.PlayerEquipmentService equipment,
    Gameplay.PlayerVitalsService vitals,
    Gameplay.PlayerSpawnProtectionService spawnProtection,
    Rooms.LobbySlotService lobbySlots,
    MatchRoundStateService roundState,
    MatchSettingsService matchSettings,
    RoomRosterService roster,
    MatchScoreService score,
    ScoreboardPublishService scoreboard,
    MatchResultService results,
    MatchStartRunService matchStart,
    Rooms.TeamArrayService teamArrays,
    Rooms.BotSeatAnnouncementService seats,
    MatchRecordSequenceService sequences,
    Rules.RuleEngineService rules,
    GameTickService ticks,
    BotAdaptiveDifficultyService adaptiveDifficulty,
    BotTrapService traps,
    PlayerSkillLevelService skillLevels,
    Rules.WakeService wakes,
    ILogger<BotActorPublishService> logger)
{
    /// <summary>Milliseconds between bot actor frames on the match beat.</summary>
    public const int TickMilliseconds = MatchRecordFramesUtils.FramePeriodMilliseconds;

    private readonly HashSet<PeerSession> writing = [];

    /// <summary>
    /// Starts the bot blocks for a peer, once, and returns before the first tick.
    /// </summary>
    /// <param name="context">Context of the pass the peer's report arrived through.</param>
    public void Start(PeerContext context)
    {
        if (!writing.Add(context.Session))
        {
            return;
        }

        logger.LogDebug(
            "UDP {LocalPort}: writing the room's bot actors to {RemoteAddress} while its rounds play",
            context.LocalPort,
            context.Remote);
        seats.NoteIfUntracked(context.Session);
        _ = RunAsync(context);
    }

    /// <summary>
    /// Writes a peer's bot blocks for every round the room opens, for as long as
    /// the peer is there.
    /// </summary>
    /// <param name="context">Context the records are written through.</param>
    private async Task RunAsync(PeerContext context)
    {
        var session = context.Session;

        try
        {
            while (MatchRecordPeerUtils.IsAlive(session))
            {
                await roundState.WaitForOpenAsync(session, MatchRoundStateService.WaitWhilePeerIsThere);

                // The round's open is not the client's. A room opens the round
                // before a peer has been served its opening run — the live freeze of
                // 2026-11-09 12:45 is exactly that: the round was open at 12:45:21,
                // the bots were named and their blocks streamed from that second,
                // and the client never left the briefing because its own run only
                // went out at 12:45:31. The run is the boundary the reference's
                // append and blocks follow (`pcapng1` t+485.7, six seconds before
                // its run at t+491.58), so the writer waits for it and not for the
                // open.
                if (roundState.IsOpen)
                {
                    await roundState.WaitForRunWrittenAsync(
                        session,
                        MatchRoundStateService.OpenWaitMilliseconds);
                }

                if (!roundState.IsOpen || !roundState.HasRunWritten(session))
                {
                    // The waits are bounded, so a round without a run yet is not the
                    // end of the writer: the room's next one is still ahead of it and
                    // its bots belong in that one.
                    await ticks.DelayAsync(MatchRoundStateService.BriefingRunPollMilliseconds);
                    continue;
                }

                // The closed round's feeds are not this round's. A death that waited
                // out the result screens would otherwise be announced in the round
                // that follows them, and every client's kill count would step once
                // more for a kill it already read. Once for the room, not per writer.
                ResetRoundFeedsOnce(roundState.RoundNumber, combat: true);

                // The round's own identity is held for the screens that follow it:
                // the state moves to the next briefing as soon as the round closes,
                // and a frame written on that set would put the played round's
                // actors and feeds on the next briefing's stream.
                var roundGeneration = roundState.Generation;
                var roundNumber = roundState.RoundNumber;
                var map = roundState.RoundSettings?.Map ?? matchSettings.Map;
                var rule = roundState.RoundSettings?.Rule ?? matchSettings.CurrentRule;

                // The bots are not named again here. The recorded host appends a
                // fill's bot entries and loadouts when the fill *seats* them, and
                // this host does that on the report that seats them; writing the
                // same append at every round start is what froze the client of
                // 2026-11-09 12:48 — it was sent the round's entries, the close, the
                // count and eight loadouts it had already read, then stopped drawing
                // frames and never reported again. The actor blocks below are the
                // only thing the round itself adds.
                // A bot's own round state goes out once, before its blocks: a
                // player in the round has told the host the settings it plays
                // with, and a bot has no client to do it. `pcapng1` t+485.74
                // writes one per occupied key six seconds before its run.
                // The round's player list is not written here. The working-server
                // capture writes no 0x1a58 in the four seconds around its round start
                // and only twenty-nine in ten minutes, in shapes this host never built
                // (`02 08 00 02`, `00 0f`); the one this host wrote — a two-byte
                // `00 <slot>` per member, ordinal in the flags — took every player off
                // the client's screen the moment the round opened.
                await seats.AnnounceAsync(context);
                await AnnounceRoundStateAsync(context);

                using var period = ticks.CreateTimer(TickMilliseconds);
                var faultLogged = false;
                var closed = false;

                // The round's result screens are not a briefing: the actors keep
                // moving and the scoreboard keeps repeating while the client reads
                // them, but no shot is fired and no feed is drained. The round's own
                // generation is held for as long as that takes, because the next
                // round's set is the briefing's and a record written on it would
                // remove the played round from the client.
                while (MatchRecordPeerUtils.IsAlive(session)
                    && roundState.RoundNumber == roundNumber
                    && (roundState.IsOpen || roundState.IsRoundEnding || roundState.IsStageEnding))
                {
                    var open = roundState.IsOpen;
                    if (!open && !closed)
                    {
                        closed = true;
                        ResetRoundFeedsOnce(roundNumber, combat: false);
                    }

                    try
                    {
                        await PublishAsync(context, roundGeneration, roundNumber, map, rule, allowCombat: open);
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        // One bad beat must not take the round's bodies with it: the
                        // writer keeps its beat and the actors keep being written. Only
                        // the first failure is logged, so a fault that repeats every
                        // 33 ms cannot bury the log it needs to be read in.
                        if (!faultLogged)
                        {
                            faultLogged = true;
                            logger.LogWarning(
                                exception,
                                "UDP {LocalPort}: a bot actor beat for {RemoteAddress} failed; the writer "
                                + "keeps its beat",
                                context.LocalPort,
                                context.Remote);
                        }
                    }

                    await period.WaitForNextTickAsync();
                }

                // A writer that leaves through the peer's idle window still owes
                // the closing round its queue no feed; the next round starts clean.
                ResetRoundFeedsOnce(roundNumber, combat: false);
            }
        }
        catch (Exception exception)
        {
            // A writer that ends takes every bot off the client's screen with it, so
            // this is not a Debug line: the run that has no bots in it needs the
            // reason it has none.
            logger.LogWarning(
                exception,
                "UDP {LocalPort}: the bot actors to {RemoteAddress} ended",
                context.LocalPort,
                session.RemoteAddress);
        }
        finally
        {
            writing.Remove(session);

            await ForgetBeatCursorAsync(session);
            seats.Forget(session);
        }
    }

    /// <summary>
    /// Writes each bot's own round-start settings body, one per bot, as the
    /// recorded host writes it for every player of its room.
    /// </summary>
    /// <param name="context">Context the records are written through.</param>
    private async Task AnnounceRoundStateAsync(PeerContext context)
    {
        var seated = bots.Bots.OrderBy(bot => bot.SessionSlot).ToList();
        if (seated.Count == 0)
        {
            return;
        }

        var run = new List<RosterRecord>(seated.Count);
        foreach (var bot in seated)
        {
            // The value is taken here, from the profile stream the announcement travels
            // on, and travels with the record.
            run.Add(new RosterRecord(
                UdpCommandConstants.RoomRecord,
                BotRoundStateBodiesUtils.Build(bot.SessionSlot),
                sequences.Take(UdpCommandConstants.RoomRecord)));
        }

        await RosterRunSendUtils.SendAsync(context, run);
        logger.LogDebug(
            "UDP {LocalPort}: wrote {BotCount} bot round state(s) to {RemoteAddress}",
            context.LocalPort,
            seated.Count,
            context.Remote);
    }

    /// <summary>
    /// Writes every bot's actor block to the peer as one frame.
    /// </summary>
    /// <param name="context">Context the records are written through.</param>
    private async Task PublishAsync(
        PeerContext context,
        MatchRecordGenerationUtils generation,
        int roundNumber,
        int map,
        int rule,
        bool allowCombat)
    {
        // Every bot is advanced before its block is built: the body the simulation
        // leaves is what the position, aim, state and vitals records carry, and a
        // hit it lands this tick is written under its victim's damage identifier.
        // The beat is the room's, built once and written to every peer
        // (`BotActorPublishService.Beats.cs`).
        var (records, built) = await TakeBeatAsync(
            context,
            generation,
            roundNumber,
            map,
            rule,
            allowCombat);

        if (records.Count > 0)
        {
            if (context.SendRecords is { } sendRecords)
            {
                await sendRecords(records);
            }
            else
            {
                foreach (var record in records)
                {
                    await context.Send(record.Type, record.Body, record.Flags);
                }
            }
        }

        // The room's side assignment rides the same beat, on its own slower clock:
        // the reference republishes the pair about every two thirds of a second
        // while a round plays (`TeamArrayService.RepublishAsync`). It is written
        // behind the frame rather than inside it so a pair never splits an actor
        // block.
        if (allowCombat)
        {
            await teamArrays.RepublishAsync(context);
        }

        // The scoreboard rides behind the frame the death was announced in: the
        // capture writes the feed first and the side's ticket, the victim's delta
        // and the killer's behind it (`BotActorPublishService.Kills.cs`).
        // The scoreboard publisher writes to the whole room itself, so it runs
        // once, behind the beat that carried the feed, and not once per writer.
        // A slot that changed hands has its zeros to state as well.
        if (built && (scoreboardDue || score.SeatResetPending))
        {
            scoreboardDue = false;
            await scoreboard.PublishAsync(context);

            // A bot's kill is counted in this writer and has no player handler
            // behind it, so the ticket check the two peer paths make after their
            // own death runs here, behind the ticket record just written.
            if (await results.TicketsReachedAsync() is { } reached)
            {
                logger.LogInformation(
                    "Team {Team}'s tickets have reached zero at the round's {Tickets}-ticket limit, so "
                    + "team {WinnerTeam} takes it",
                    reached.Team,
                    reached.Tickets,
                    reached.WinningTeam);
                matchStart.End(
                    $"team {reached.Team}'s tickets reached zero at the round's {reached.Tickets}-ticket limit",
                    reached.ResultCode,
                    RoundOverReason.Tickets);
            }
        }

        await scoreboard.PublishRepeatsAsync(context);
    }
}
