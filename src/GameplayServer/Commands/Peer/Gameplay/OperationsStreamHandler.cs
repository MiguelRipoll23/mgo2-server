using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.GameplayServer.Votes;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Commands.Peer.Gameplay;

/// <summary>
/// Reads the records a client writes on the operations stream — the briefing ready
/// state it reports and the kill feed — and passes every record on to the room.
/// </summary>
/// <remarks>
/// <para>
/// <b>Two records, told apart by their first byte.</b> The stream carries the round
/// clock, the state block and this host's own insertions as well, and every one of
/// them travels under the same identifier pair, so the identifier cannot separate
/// them: the opcode and the length do. A body that is neither of the two this
/// handler knows is relayed exactly as it arrived.
/// </para>
/// <para>
/// <b>The kill feed says who killed whom.</b> The replay parser maps it as opcode
/// <c>0x09</c> of the operations stream — a three-byte body
/// <c>[0x09, killerSlot, victimSlot]</c> — and every captured kill feed travels
/// host → client, because the host is the side that knows
/// (<c>docs/protocol/RPDT_REPLAY_RECORDS.md</c>, and
/// <c>docs/protocol/GAME_SETTINGS_WIRE.md</c> §3). The slot the feed names as the
/// killer is owed the kill and the victim the death
/// (<see cref="MatchScoreService.NoteKill"/>), which queues the two scoreboard
/// deltas that are published behind it.
/// </para>
/// <para>
/// <b>The ready record is the player's briefing state, and it opens nothing.</b> A
/// client writes <c>1f &lt;slot&gt; 01</c> on this stream when the player in front of
/// it changes its briefing state to ready (<see cref="BriefingReadyBodiesUtils"/>),
/// and the record is kept as the room's ready set for the countdown. **A round does
/// not open on it**: the round opens on the report the client sends once it has left
/// its briefing screen for the weapon select and its spawn
/// (<see cref="MatchStartRunService.OnSyncedTableRequest"/>), and the reference capture of
/// that flow holds no ready record at all
/// (`working-server-4-sessions.pcapng`).
/// </para>
/// <para>
/// <b>The record is relayed rather than consumed.</b> The other clients in the room
/// are told the same ready the host was — which is also what its own countdown
/// carries as the room's ready set — and a host that swallowed the record would
/// show one client every event but the last. **[U]** whether the reference relays
/// this record to the room's other clients is not visible in a capture of one
/// flow; what is measured is that the room's ready set is published to every peer
/// on the countdown.
/// </para>
/// </remarks>
/// <param name="ready">The room's briefing states, which a ready record is recorded in.</param>
/// <param name="score">The host's own score, which the kill feed feeds.</param>
/// <param name="publisher">Publisher of the scoreboard a kill changes.</param>
/// <param name="matchStart">The room's round, which a kill can end on its tickets.</param>
/// <param name="results">The round's result, which the ticket end is read from.</param>
/// <param name="roundState">The room's round, whose countdown a ready wakes.</param>
/// <param name="roster">The room's members, which name a request's sender.</param>
/// <param name="rules">The round's rule, which answers a destabilizer request.</param>
/// <param name="votes">The room's votes, which a vote request and its ballots run.</param>
/// <param name="reportedLoadouts">The skills and gear each client reports for the round.</param>
/// <param name="adaptiveDifficulty">How well each bot does against the players, which a kill moves.</param>
/// <param name="logger">Logger of this handler.</param>
public sealed class OperationsStreamHandler(
    BriefingStateService briefingStates,
    MatchScoreService score,
    ScoreboardPublishService publisher,
    MatchStartRunService matchStart,
    MatchResultService results,
    MatchRoundStateService roundState,
    RoomRosterService roster,
    Rules.RuleEngineService rules,
    RoomVoteService votes,
    ReportedLoadoutService reportedLoadouts,
    Bots.BotAdaptiveDifficultyService adaptiveDifficulty,
    ILogger<OperationsStreamHandler> logger) : IPeerCommandHandler
{
    /// <summary>Opcode the operations stream uses for its kill feed.</summary>
    public const byte KillFeedOpcode = (byte)OperationsOpcode.KillFeed;

    /// <summary>Length of a kill-feed body: the opcode and the two slots.</summary>
    public const int KillFeedLength = 3;

    /// <summary>
    /// Whether a body is a kill-feed record: the opcode followed by the killer's
    /// slot and the victim's.
    /// </summary>
    /// <param name="body">Body of an inbound operations record.</param>
    /// <returns><c>true</c> when the body says who killed whom.</returns>
    public static bool IsKillFeed(ReadOnlySpan<byte> body) =>
        body.Length == KillFeedLength && body[0] == KillFeedOpcode;

    /// <inheritdoc />
    public async Task HandleAsync(PeerContext context)
    {
        var body = context.Message.Body;

        // The client's own set for the round (`1d` and `22`), which a briefing's run is
        // also spaced behind.
        if (body.Length > 0
            && body[0] is (byte)OperationsOpcode.EquippedSkill or (byte)OperationsOpcode.EquippedGear)
        {
            matchStart.OnOperationsRows(context.Session);
            await reportedLoadouts.NoteAsync(context);
        }

        if (IsKillFeed(body))
        {
            var killer = body[1];
            var victim = body[2];
            logger.LogDebug(
                "UDP {LocalPort}: {RemoteAddress} reports a kill feed entry: slot {KillerSlot} killed "
                + "slot {VictimSlot}",
                context.LocalPort,
                context.Remote,
                killer,
                victim);

            // The simulation can have counted this death already. A repeated
            // report is not a second kill, and relaying it would make every
            // client's own kill counter advance again for one death.
            //
            // The feed does not say whether the kill was a headshot, so a Headshots
            // Only round counts it rather than lose a real one. The game itself never
            // sends this: only a host writes the feed (`Supervisor_HostScoreKill`,
            // ELF `0x74CF80`).
            if (!score.NoteKill(killer, victim))
            {
                logger.LogDebug(
                    "UDP {LocalPort}: {RemoteAddress} repeated the kill feed entry for slot {VictimSlot} "
                    + "by slot {KillerSlot}; the death is already counted",
                    context.LocalPort,
                    context.Remote,
                    victim,
                    killer);
                return;
            }

            rules.NoteKill(killer, victim);
            adaptiveDifficulty.NoteKill(killer, victim);
            await publisher.PublishAsync(context);

            // A kill is one of the things that can reach a rule's ticket limit,
            // so the round is checked here rather than on the clock that would
            // otherwise be its only end.
            await EndOnTicketsAsync(context);
        }
        else if (BriefingReadyBodiesUtils.IsBriefingReady(body))
        {
            var slot = BriefingReadyBodiesUtils.SlotOf(body);
            var state = BriefingReadyBodiesUtils.StateOf(body);
            logger.LogDebug(
                "UDP {LocalPort}: {RemoteAddress} reports briefing state {State} for slot {Slot}",
                context.LocalPort,
                context.Remote,
                state,
                slot);

            if (briefingStates.NoteBriefingReady(context.Session.CharacterId, slot, state))
            {
                // The room's countdown is what carries the set, and this is the one
                // record that moves it: a countdown waiting out its tick writes the
                // new set at once instead of up to a tick later, which is what a
                // player who has just readied is watching for.
                roundState.NoteReadySetChanged();
            }
        }
        else if (ObjectiveFeedBodiesUtils.IsObjectiveFeed(body))
        {
            // 04 <kind> <lobby slot>: a rule's objective moved. The delivery
            // kinds are the checkpoint event -- a Capture put (0x02) or a Race
            // goal (0x12), whose carrier the paired 0x12 record does not name --
            // and the slot is the player who carried it. A take or a drop is
            // logged and relayed; it does not move the count.
            var kind = ObjectiveFeedBodiesUtils.KindOf(body);
            var slot = ObjectiveFeedBodiesUtils.SlotOf(body);
            logger.LogDebug(
                "UDP {LocalPort}: {RemoteAddress} reports objective kind 0x{Kind:x2} for slot {Slot}",
                context.LocalPort,
                context.Remote,
                kind,
                slot);

            if (slot > 0
                && ObjectiveFeedBodiesUtils.IsDelivery(body)
                && score.NoteCheckpoint(slot))
            {
                logger.LogInformation(
                    "UDP {LocalPort}: slot {Slot} delivered an objective (0x04 kind 0x{Kind:x2}); "
                    + "{Checkpoints} checkpoint(s) counted",
                    context.LocalPort,
                    slot,
                    kind,
                    score.Checkpoints(slot));
                await publisher.PublishAsync(context);
            }
        }
        else if (IsDestabilizerRequest(body))
        {
            // 1e <slot> <side>: a Base player asks to buy its side's SOP
            // destabilizer (Base_RequestDestabilizer, ELF 0x7758D0). The host
            // answers with the side's state byte to every peer and the request
            // itself goes no further.
            var member = roster.Find(context.Remote.ToString()) ?? roster.Find(context.Session.DialBackAddress);
            if (member is not null)
            {
                var answers = await rules.RequestDestabilizerAsync(roundState.Generation, member.SessionSlot, body[1], body[2]);
                foreach (var answer in answers)
                {
                    await context.Send(answer.Type, answer.Body, answer.Flags);
                    await context.Broadcast(answer.Type, answer.Body, answer.Flags);
                }
            }

            return;
        }
        else if (body.Length == 2 && body[0] == (byte)OperationsOpcode.AssistReport)
        {
            // Only the host reads this one: the room learns of the assist from the scoreboard.
            if (roster.Find(context.Remote.ToString())?.SessionSlot is { } reporter
                && rules.NoteReportedAssist(reporter, body[1]))
            {
                await publisher.PublishAsync(context);
            }

            return;
        }
        else if (VoteBodiesUtils.IsRequest(body))
        {
            // 1a <kind> <slot> <value>: only the host reads it; the room learns of the
            // vote from the host's 07.
            await votes.BeginAsync(context, body);
            return;
        }
        else if (VoteBodiesUtils.IsBallot(body))
        {
            await votes.CastAsync(body);
            return;
        }
        else if (RaceGoalBodiesUtils.IsRaceGoal(body))
        {
            // 12 <flags> <goal> <spawn>: the team's target moved. The scorer is
            // the objective feed's 0x12 record written in the same tick; this
            // record is decoded so the goal, spawn and team are in the log and
            // the body is not merely relayed as an unknown operation.
            logger.LogDebug(
                "UDP {LocalPort}: {RemoteAddress} reports a Race goal: team {Team}, goal {Goal}, "
                + "spawn {Spawn}, scored {Scored}",
                context.LocalPort,
                context.Remote,
                RaceGoalBodiesUtils.TeamOf(body),
                RaceGoalBodiesUtils.GoalOf(body),
                RaceGoalBodiesUtils.SpawnOf(body),
                RaceGoalBodiesUtils.ScoredOf(body));
        }
        else
        {
            // The stream's clock, state block and this host's own insertions share
            // the identifier, and so does a client's synced-table request. None of them
            // is a kill or a ready, and all of them are relayed unchanged.
            logger.LogDebug(
                "UDP {LocalPort}: 0x{MessageType:x4} of {BodyLength} bytes from {RemoteAddress} is neither "
                + "a kill feed nor a briefing ready; relayed unchanged",
                context.LocalPort,
                context.Message.Type,
                body.Length,
                context.Remote);
        }

        var relay = context.Relay ?? context.Broadcast;
        await relay(context.Message.Type, body, context.Message.Flags);
    }

    /// <summary>Whether a body is a destabilizer request: <c>1e &lt;slot&gt; &lt;side&gt;</c>.</summary>
    /// <param name="body">Body of an inbound operations record.</param>
    /// <returns><c>true</c> for a request.</returns>
    private static bool IsDestabilizerRequest(ReadOnlySpan<byte> body) =>
        body.Length == 3 && body[0] == DestabilizerRequestOpcode;

    /// <summary>Opcode of a peer's destabilizer request (<c>P2P_PublishOpcode1E</c>, ELF <c>0x755390</c>).</summary>
    private const byte DestabilizerRequestOpcode = 0x1e;

    /// <summary>
    /// Ends the round when the kill just recorded has taken a side to its rule's
    /// limit.
    /// </summary>
    /// <param name="context">Context the kill arrived through.</param>
    private async Task EndOnTicketsAsync(PeerContext context)
    {
        if (await results.TicketsReachedAsync() is not { } reached)
        {
            return;
        }

        logger.LogInformation(
            "UDP {LocalPort}: team {Team}'s tickets have reached zero at the round's {Tickets}-ticket "
            + "limit, so team {WinnerTeam} takes it",
            context.LocalPort,
            reached.Team,
            reached.Tickets,
            reached.WinningTeam);
        matchStart.End(
            $"team {reached.Team}'s tickets reached zero at the round's {reached.Tickets}-ticket limit",
            reached.ResultCode,
            RoundOverReason.Tickets);
    }
}
