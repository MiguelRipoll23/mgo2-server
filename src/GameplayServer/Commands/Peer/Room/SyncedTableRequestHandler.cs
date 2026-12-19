using Mgo2Server.GameplayServer.Bots;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Commands.Peer.Room;

/// <summary>
/// Takes a client's **synced-table request** (<c>e1 &lt;slot&gt;</c> on <c>0x?2de</c>/<c>0x?ade</c>),
/// which asks the host for the whole of the synced value table; records it against the player that sent it,
/// publishes the room's states, and hands it to the round opener, which answers
/// the briefing before it opens a round: the first report names the set the
/// briefing is written under and the next, on the other set, opens it once the
/// room has readied (<see cref="MatchStartRunService.OnSyncedTableRequest"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>What the record is, from the client's code.</b> Vid <c>0x2de</c> is the reliable
/// channel of the synced value table (<c>SyncedValueTable_GetOrCreate</c>, 0x7382b8).
/// Up to 0xe0 bit-packed fields register in it (<c>SyncedValueField_Construct</c>,
/// 0x738cb0), and <c>[index &lt; 0xe0][value]</c> sets one field. A client whose own bit
/// in the table's mask (<c>+0x474</c>) is clear sends <c>e1 &lt;P2P_GetLocalSlot&gt;</c>
/// on a timer until a snapshot carrying its slot arrives (<c>SyncedValueTable_Tick</c>,
/// 0x739578). The host answers <c>e0 &lt;slot&gt;</c> followed by every field's bits, and
/// only once per slot. The client takes the first snapshot that names its own slot and
/// ignores any later ones.
/// The table is destroyed and created again with the set the client enters
/// (<c>SyncedValueTable_Destruct</c>, 0x7376f0, closes the channel), so each
/// new table writes its first request at ordinal <c>00</c> and reads its snapshot from
/// <c>00</c> (<c>GameplayServerService.RestartReopenedReportStream</c>).
/// </para>
/// <para>
/// <b>It is not a readiness.</b> Nothing here is the player pressing
/// ready: that record is <c>1f &lt;slot&gt; 01</c> on the operations stream and it
/// is taken elsewhere (<see cref="Gameplay.OperationsStreamHandler"/>,
/// <see cref="Rooms.BriefingStateService.NoteBriefingReady"/>). A room gated on
/// this report's own record would open its round on the wrong packet — a client's
/// report and its ready are up to half a minute apart, and in the reference's
/// second briefing the ready comes *first* (`mgo2-game-joined-when-red-team-then-briefing`
/// reports at t+57.656 and readies at t+112.750, and reports at t+870.222 behind a
/// ready at t+844.858).
/// </para>
/// <para>
/// <b>The report and the host's reply are one record read in two directions.</b>
/// The body begins <c>e1</c> from the client and <c>e0</c> from the host, and
/// the byte after that opcode is the client's own — <c>e1 14</c> is answered
/// <c>e0 14 …</c>, <c>e1 01</c> is answered <c>e0 01 …</c>. The byte is the requester's
/// own slot (<c>P2P_GetLocalSlot</c>, 0x26d588: the local player entry's byte
/// <c>+200</c>), and the client accepts a snapshot only when that byte equals its own
/// slot. The bytes after it are the table's packed fields.
/// </para>
/// <para>
/// <b>The publication, and the report's own answer, are why the round does
/// not have to open yet.</b> Only the report that opens the round is answered by
/// the round's marker; every other one draws the same record with the answer bit
/// set — one body byte when the report carries the payload-class bit, none
/// otherwise — which is what the reference host writes while its briefing
/// waits (<c>docs/analysis/connection-not-stable-disconnect.md</c> §2). A client
/// that readied first in a room of six is answered by the host's publication of
/// the set — its own state in it — and not by the round,
/// which is still minutes away
/// (<c>docs/protocol/BRIEFING_FLOW.md</c>: the report at t+55.8 s, a second
/// player's at t+112.6 s, the round at t+193.6 s). A host that answered only by
/// opening the round would leave five of its six clients re-reporting for two
/// minutes, which is the shape of the failure this project already made once on
/// a clock.
/// </para>
/// <para>
/// The identifier alternates with the round's own set (<c>0x1ade</c>, then
/// <c>0x12de</c> a <c>0x800</c> bit along), so it is recognised from the body
/// rather than bound to one value: the join opcode in the first byte, at
/// the length every capture sends. The identifier also carries the round's other
/// payloads, which belong on the relay and not to a round; a record on it that
/// is not a report is still broadcast to the room's other peers.
/// </para>
/// </remarks>
/// <param name="briefingStates">The room's briefing states, which this report is recorded in.</param>
/// <param name="matchStart">Writer of the round a room's last report opens.</param>
/// <param name="scoreboard">
/// Publisher of the round's scoreboard, which writes the reset a newly opened
/// round leaves queued.
/// </param>
/// <param name="snapshots">Slots already sent the table's snapshot, one per opening.</param>
/// <param name="logger">Logger of this handler.</param>
public sealed partial class SyncedTableRequestHandler(
    BriefingStateService briefingStates,
    MatchStartRunService matchStart,
    MatchRoundStateService roundState,
    ScoreboardPublishService scoreboard,
    PeerControlByteService controlBytes,
    BotPopulationService bots,
    BotRosterPublishService botPublication,
    BotActorPublishService botActors,
    RoomRosterService roster,
    SyncedTableSnapshotService snapshots,
    ILogger<SyncedTableRequestHandler> logger) : IPeerCommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(PeerContext context)
    {
        var body = context.Message.Body;
        if (!MatchStartBodiesUtils.IsSyncedTableRequest(body))
        {
            // The same identifier carries the round's other payloads, which the
            // dispatcher relays to the room's other peers. A report is not one of
            // them: it is the reporting client's own and goes no further.
            logger.LogDebug(
                "UDP {LocalPort}: 0x{MessageType:x4} of {BodyLength} bytes from {RemoteAddress} is not a "
                + "synced-table request; left to the relay",
                context.LocalPort,
                context.Message.Type,
                body.Length,
                context.Remote);

            // Relayed rather than broadcast: the record is the peer's own and this
            // host only passes it on, which is what keeps the replay console from
            // reading it as a record this server builds.
            var relay = context.Relay ?? context.Broadcast;
            await relay(context.Message.Type, body, context.Message.Flags);
            return;
        }

        var player = context.Remote.ToString();
        var reported = body[MatchStartBodiesUtils.SyncedTableRequestValueIndex];

        // A report on the set the room has left, while its stage-end briefing waits
        // on the sibling, is answered with its bare acknowledgement alone, as the
        // reference answers the reports it does not take up (`0xd2de`, t+10.4 to
        // t+14.5 of `rounded-ended-by-reaching-tickets-limit`). A publication or a
        // payload on the left set is a stream the client is no longer reading.
        if (matchStart.IsOutsideStageBriefing(context.Message.Type))
        {
            var bare = PeerAcknowledgementUtils.AcknowledgementOf(
                context.Message,
                (context.Message.Type & PeerAcknowledgementUtils.PayloadClassBit) != 0
                    ? controlBytes.Next()
                    : controlBytes.Current());
            await context.Send(bare.Type, bare.Body, bare.Flags);
            matchStart.OnSyncedTableRequest(context.Message.Type, player);
            return;
        }

        briefingStates.NoteSyncedTableRequest(context.Session.CharacterId, reported);

        context.Session.HasReportedLoadedMap = true;

        // **The join state is answered by the run and not beside the report.** Every
        // reference capture answers the report with its bare acknowledgement and
        // writes the join state answer once, inside the run that follows 0.24 to
        // 1.1 s later (`briefing-then-solo-game` t+9.780, `pcapng1` t+9.984,
        // `rounded-ended-by-reaching-tickets-limit` t+9.485, t+15.975 and t+97.516).
        // A second answer is a second "you have joined" on the record the client's
        // join path starts from: a briefing answered here and again in its run
        // faded the map out and back in before its rules screen (live session of
        // 2026-12-16). Only the result screens, which no run follows, are answered here.
        var generation = MatchRecordGenerationUtils.OfSyncedTableRequest(context.Message.Type);

        // The fill seated its bots in the pass that answered this player's profile,
        // so the roster it holds already names them and this pass has nothing to
        // append: the reconcile below changes nothing and publishes nothing. It
        // stays because a report that does move the room — a human taking a bot's
        // seat, a fill whose player has arrived — is owed to the client before it is
        // answered.
        // A bot is on the briefing's roster from the publication above; what puts
        // it in the map is its own actor block, which the round's writer sends for
        // as long as a round is open (BotActorPublishService). Started here because
        // this is the pass a peer's report arrives on, once per report and once per
        // room.
        botActors.Start(context);

        // A report that arrives on the result screens is the client still on
        // them. The join state above and the bare answer below are its reply;
        // the briefing's run belongs to the screens' end, not over them.
        if (!roundState.IsRoundEnding && !roundState.IsStageEnding)
        {
            await AnnounceBotsAsync(context);

            // **A report inside a round is not a briefing's, and this publication
            // is the briefing's.** It is the `0x1b06` player state per reporter and
            // per bot — the row a client's briefing list is filled from — plus a
            // `0x1ade` round payload behind them, carrying the round clock the
            // briefing is held on (`BriefingRoundUnits`, which is the played round's
            // stopped clock once one has ended). A round's boundary is not where
            // that set goes out: the capture that plays two rounds back to back
            // writes **no** `0x1b06` at all and exactly two `0x1ade` records over its
            // whole 210 s — the report's own `e1` echo and the round's start
            // (`rounded-ended-by-reaching-tickets-limit.pcapng`, t+97.610 to
            // t+99.364). **[I]** a client handed the briefing's rows again as the
            // second round opens is one the briefing its own flow built can claim,
            // which is the screen this host writes them for; the capture refuses the
            // records either way, so the set waits for the next briefing. The
            // report's answer while a round plays is the join state above and the
            // bare acknowledgement below, which are records of the round's own.
            if (!roundState.IsOpen)
            {

                // Nothing is published: no reference writes a `0x1b06` row in a briefing
                // (`briefing-then-solo-game` t+0–150), and the report's answer is its
                // acknowledgement alone.
            }
            else
            {
                // **A report while a round plays is the client in the map for that
                // round, and it is answered in this pass.** The capture answers the
                // report itself before anything else — `e0 02 00 00 00` at t+99.364 —
                // and the room's entries follow the run (t+99.547), never in front of
                // it.
                //
                // **The entries are not written here.** They are the placement, and
                // the client's phase is opened by the run: an opening set that lands
                // after the entries is refused outright while the phase flag is set
                // (`P2P_RunOpener_BuildAndSend`, `+0xc0`, MGO2.ELF), which is a round
                // heard playing under a black screen with no body in it (live session
                // of 2026-11-28, round 2). The run places the peer behind itself.
                await SendSnapshotAsync(context, generation, reported, player);
            }
        }
        else
        {
            // The result screens have no run to carry the join state answer.
            await context.Send(
                generation.JoinState,
                MatchStartBodiesUtils.JoinStateAnswer(briefingStates.JoinedMask),
                MatchStartBodiesUtils.JoinStateAnswerClass);

            // **The report on the result screens is answered with the round's own
            // record, and that answer is what the client's fade waits on.** A client
            // that has finished its result screens sends the same synced-table request again
            // — it is leaving them for the weapon select and the spawn — and the
            // capture answers each one where it lands, before any round opens:
            // `rounded-ended-by-reaching-tickets-limit` writes one `0xe0` per
            // reporting player at t+214.231 and opens the next round at t+215.632
            // (`docs/analysis/join-stall-after-mode2.md` §57's cadence). This host
            // used to answer the screens' report with the join state and the bare
            // acknowledgement only, and the round's own record waited for the run
            // behind the open: a client that reported before the open sat in the
            // fade until its own deadline, then faded in on a round already playing
            // (live session of 2026-11-28 00:50:54).
            await SendSnapshotAsync(context, generation, reported, player);
        }

        if (!matchStart.OnSyncedTableRequest(context.Message.Type, player))
        {
            // The report that does not open the round is still answered on its
            // own record, and the marker is only the answer of the report that
            // does open it. The reference host writes the bare answer beside
            // its publication while the briefing waits: in
            // `mgo2-game-joined-when-red-team-then-briefing` the client reports
            // `0x12de e1 05` at t+57.7 and the host writes `0x52de` at t+60.3 in
            // the same datagram as its `0x12de e0 05`, with the round still
            // forty seconds out (`docs/protocol/DATA_PHASE_DELIVERY.md` §2).
            //
            // Withholding it is what leaves the client waiting on itself: a
            // live solo briefing whose report was answered only by the
            // publication (`myserver17.pcapng`, t+68.5) had the client
            // retransmit the same record as `0x92de e1 01` eight times over
            // 24 s, and give up at its own deadline 64 s after reporting, which
            // is the `CONNECTION NOT STABLE` modal
            // (`docs/analysis/connection-not-stable-disconnect.md`).
            //
            // **Both forms of the report are answered, each in its own shape.**
            // The answer to a record carrying the payload-class bit carries one
            // body byte and the answer to the plain one none
            // (<see cref="PeerAcknowledgementUtils"/>), and the reference host
            // writes one answer per form in `briefing-then-solo-game`: 77
            // `0xd2de` with a byte, from t+13.5 to t+145.6, beside 55 empty
            // `0x52de`. A live client sends the class-bit form on its own — 91
            // `0x92de e1 0a` against 65 plain reports in that same capture — so
            // a host that answered only the plain form would leave every one of
            // those records at the far end of the client's 24-deep window, and
            // the client would raise the modal 60 s after the first of them.
            // Answering the class-bit record does not stop the plain one being
            // answered as well: they are two records, numbered separately.
            // The control byte reaches the wire only on the class-bit answer,
            // so it is read through the ladder's advancing form only there, and
            // through the phase's own value otherwise: reading the advancing one
            // for a record answered with no body would spend one of the round's
            // answers on a value nothing sees
            // (<see cref="Rooms.PeerControlByteService.Next"/>).
            var controlByte = (context.Message.Type & PeerAcknowledgementUtils.PayloadClassBit) != 0
                ? controlBytes.Next()
                : controlBytes.Current();
            var answer = PeerAcknowledgementUtils.AcknowledgementOf(context.Message, controlByte);
            await context.Send(answer.Type, answer.Body, answer.Flags);

            logger.LogDebug(
                "UDP {LocalPort}: {RemoteAddress} has joined with {Value}; {JoinedCount} of {PlayerCount} "
                + "player(s) in the room have joined, and the round waits for the room's readies",
                context.LocalPort,
                context.Remote,
                reported,
                briefingStates.JoinedCount,
                briefingStates.PlayerCount);
            return;
        }

        // The round's score starts empty, and the reset is published here rather
        // than left until the first kill: the reference writes `{152: 0, 153: 0}`
        // for every slot as the next round opens (`pcapng2` t+376.224), which is
        // what keeps a client's kill streak from carrying the last round's value
        // into this one. The reset is queued by `MatchScoreService.Reset` and this
        // is the first moment after the round has been opened on this peer.
        await scoreboard.PublishAsync(context);
    }

    /// <summary>
    /// Seats the fill's bots on the report and names them to the client.
    /// </summary>
    /// <remarks>
    /// <b>The bots ride the join answer, and only a change is appended.</b> A fill
    /// seats the room's bots in the pass that answers the profile
    /// (<see cref="Bots.BotPopulationService.MakeRoomForPlayerAsync"/>), so the roster
    /// the client holds already names them and this pass finds nothing added. What
    /// it still writes is a seat that changed hands on the report: each bot's entry,
    /// the close, the room's count and the bot's loadout, numbered from the
    /// exchange's counter and never as a second roster run restarting at zero
    /// (<see cref="BotRosterPublishService"/>).
    /// </remarks>
    /// <param name="context">Context the report arrived through.</param>
    private async Task AnnounceBotsAsync(PeerContext context)
    {
        var seated = roster.Snapshot()
            .Where(member => member.IsBot)
            .Select(member => member.RemoteAddress)
            .ToHashSet(StringComparer.Ordinal);

        if (!await bots.ReconcileNowAsync(CancellationToken.None))
        {
            return;
        }

        var added = roster.Snapshot()
            .Where(member => member.IsBot && !seated.Contains(member.RemoteAddress))
            .OrderBy(member => member.RosterIndex)
            .ToList();
        if (added.Count == 0)
        {
            return;
        }

        var run = await botPublication.BuildAsync(added, CancellationToken.None);
        await RosterRunSendUtils.SendAsync(context, run);
        logger.LogDebug(
            "UDP {LocalPort}: {BotCount} bot(s) joined the room on {RemoteAddress}'s report; {RecordCount} "
            + "record(s) name them",
            context.LocalPort,
            added.Count,
            context.Remote,
            run.Count);
    }

    /// <summary>
    /// Writes the room's join states: the reporting peer gets them as one frame, and
    /// the rest of the room gets the same records, so every client can see who has
    /// joined. It is not the ready set — that one is
    /// <see cref="MatchRecords.BriefingReadyPublishService"/>'s, out of the ready
    /// records.
    /// </summary>
    /// <param name="context">Context the report arrived through.</param>
    /// <param name="generation">
    /// Identifier set the report arrived on, which is the generation that client is
    /// on: a round's payload record is the same record in both directions.
    /// </param>
    /// <param name="snapshotSlot">Slot whose snapshot rides the publication, if one is owed.</param>
    private async Task PublishAsync(
        PeerContext context,
        MatchRecordGenerationUtils generation,
        byte? snapshotSlot)
    {
        var publication = briefingStates.BuildPublication(
            generation,
            matchStart.BriefingRoundUnits,
            snapshotSlot);
        if (publication.Count == 0)
        {
            return;
        }

        logger.LogDebug(
            "UDP {LocalPort}: publishing {RecordCount} join state(s) to {RemoteAddress} and the room",
            context.LocalPort,
            publication.Count,
            context.Remote);

        await RosterRunSendUtils.SendAsync(context, publication);

        foreach (var record in publication)
        {
            await context.Broadcast(record.Type, record.Body, record.Ordinal);
        }
    }
}
