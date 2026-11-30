using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// Runs the lobby-slot array handshake: it answers the sequence a client echoed
/// with the pair at that same sequence, then confirms it. The pair under the next
/// sequence is its own call (<see cref="PublishNextPairAsync"/>), written at the
/// moment the phase it opens puts it at.
/// </summary>
/// <remarks>
/// <para>
/// The loop is the client's, and the confirmation is the only thing that moves
/// it. A host that writes the pair and never confirms gets one answer and then
/// silence — the client only advances once the sequence it answered has been
/// confirmed — and a host that confirms and does not republish leaves the client
/// with nothing to answer next. The next sequence is named beside the
/// confirmation in the announcement group (<see cref="TeamArrayFramesUtils"/>),
/// and without it the client answers nothing after the confirmation. All three
/// are written here, in one pass, as the captures show them.
/// </para>
/// <para>
/// <b>The pair is per peer.</b> Each client answers under its own sequence and
/// is confirmed under it, so the pair is written back to the peer that answered
/// and not to the room. The captures hold one peer's side of the exchange and so
/// cannot show a room, but the sequence the answer names is the peer's own, and a
/// pair fanned out to the room would carry one peer's sequence to all of them.
/// </para>
/// <para>
/// The pair is the seventh and eighth records of the round's opening run
/// (<see cref="MatchStartRunFramesUtils"/>), which is where its first sequence
/// comes from, so the two stay in step: the run publishes <c>85 NN</c> and
/// <c>86 NN</c>, the client answers <c>82 NN</c> and <c>84 NN</c>, and this
/// confirms <c>81 NN</c> and publishes <c>85 NN+1</c>.
/// </para>
/// <para>
/// <b>What the pair says is the room's and is read again here.</b> The republish
/// names the room's own players and sides, and it is read per confirmation rather
/// than carried over from the run: a client that answers a pair twice over a
/// briefing in which someone changed sides is answered with the room as it now
/// is. The read is one query against the room's rows
/// (<see cref="LobbySlotService"/>) behind a client that has just answered a
/// record, so it adds no wait the client can see.
/// </para>
/// </remarks>
/// <param name="lobbySlots">Reader of the room's own players and their sides.</param>
/// <param name="roster">
/// The room's roster exchange, whose counter numbers the whole exchange: the
/// confirmation, the group and the pair take one consecutive range of it, so the
/// run reads in order on the wire and a pair republished a hundred times over a
/// briefing carries a hundred values and never repeats one the peer has already
/// seen.
/// </param>
/// <param name="countdowns">
/// The briefing's own clock, whose record an answer given before a round carries
/// (<see cref="BriefingCountdownService.AnswerRecord"/>).
/// </param>
/// <param name="logger">Logger of this service.</param>
public sealed partial class TeamArrayService(
    LobbySlotService lobbySlots,
    RoomRosterService roster,
    MatchSettingsService matchSettings,
    MatchRoundStateService roundState,
    MatchRecords.BriefingCountdownService countdowns,
    ILogger<TeamArrayService> logger)
{
    /// <summary>
    /// Confirmation runs already written, by the peer that answered. A client
    /// sends its two answers for one sequence together, so this handler runs twice
    /// for the same sequence and the second pass must repeat the first's records
    /// rather than number them again: every capture repeats them with the same
    /// ordinals (`mgo2-game1` and `mgo2-started-briefing-then-solo-game` both
    /// re-send the confirmation and group unchanged), and the live freeze that
    /// numbered the group twice is what this holds back.
    /// </summary>
    private readonly Dictionary<string, ConfirmationRun> confirmationRuns = [];

    /// <summary>Guards <see cref="confirmationRuns"/>, this service being a singleton.</summary>
    private readonly object confirmationGate = new();

    /// <summary>
    /// Echo sequences already answered, by peer and sequence: a client sends its
    /// two answers for one sequence together, and one pair is owed for the two.
    /// </summary>
    private readonly HashSet<string> answeredEchoes = [];

    /// <summary>
    /// The round each peer's player entries were last written for, by endpoint:
    /// the entries are the spawn, so a round writes them once and not again when
    /// the client's own placement request follows the round's own placement
    /// (<see cref="PlaceOnceForRound"/>).
    /// </summary>
    private readonly Dictionary<string, int> placedRounds = [];

    /// <summary>
    /// Answers a peer's re-sent lobby-slot echo with the pair under the sequence
    /// it named, and with nothing else.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A re-sent echo is a pair the client has not been given, and the pair
    /// under its own sequence is the whole of the answer.</b> Every reference host
    /// meets <c>82 NN</c>/<c>84 NN</c> with <c>85 NN</c>/<c>86 NN</c> — two records
    /// — and the client advances to <c>NN+1</c> when it reads them. The
    /// confirmation and the pair at the next sequence belong to the entry
    /// (<see cref="ConfirmAsync"/>), once, and not to every echo: written per
    /// echo they are six records for two, and the client answers each pair with
    /// the next echo. The live server of 2026-11-08 03:54 is that storm — 112
    /// confirmations through four sequence values in a second, the client
    /// reloading its stage every 1.1 s, and the session gone quiet 30 s later.
    /// </para>
    /// <para>
    /// <b>The same sequence answered twice is answered once.</b> A client sends
    /// its two answers for one sequence in one datagram, so this is reached twice
    /// for one echo; the second pass has nothing to add and would only number a
    /// second pair the client has already read.
    /// </para>
    /// </remarks>
    /// <param name="context">Context the echo arrived through.</param>
    /// <param name="answered">Sequence the echo named.</param>
    public async Task AnswerEchoAsync(PeerContext context, byte answered)
    {
        lock (confirmationGate)
        {
            if (!answeredEchoes.Add($"{context.Remote}:{answered:x2}"))
            {
                return;
            }
        }

        var (teams, occupancy) = TeamArrayFramesUtils.BuildPair(answered, await lobbySlots.ReadAsync());
        var ordinals = roster.TakeRunOrdinals(2);

        logger.LogDebug(
            "UDP {LocalPort}: answering the re-sent lobby-slot echo at sequence {Sequence:x2} to "
            + "{RemoteAddress}",
            context.LocalPort,
            answered,
            context.Remote);

        await RosterRunSendUtils.SendAsync(
            context,
            [
                new(UdpCommandConstants.RoomRecord, teams, ordinals[0]),
                new(UdpCommandConstants.RoomRecord, occupancy, ordinals[1]),
            ]);
    }

    /// <summary>
    /// Answers the sequence a client echoed and then confirms it, returning the
    /// sequence the pair is republished under.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The pair at the echoed sequence comes first, and it is what the
    /// captures answer an echo with.</b> A client's <c>82 NN</c>/<c>84 NN</c> is
    /// met by <c>85 NN</c>/<c>86 NN</c> — the pair at the very sequence it named —
    /// and only later by the confirmation: `mgo2-game-joined-when-red-team-then-briefing`
    /// echoes <c>82 02</c> at t+57.983 and is answered with the pair at <c>02</c> at
    /// t+62.666 and again at t+65.138, the confirmation <c>81 02</c> and the pair at
    /// <c>03</c> following at t+72.560. Until this change the echo was met with the
    /// confirmation alone, which is an answer to a sequence the client had not been
    /// given since it asked. `docs/analysis/udp-protocol-patterns.md` has the
    /// measured loop and the stall that is still unexplained.
    /// </para>
    /// <para>
    /// <b>The next sequence's pair is not written here.</b> A round's open puts it
    /// behind its two state transfers and not in front of them, because the
    /// reference releases the client from its hold before the pair it is to echo is
    /// published (<see cref="PublishNextPairAsync"/>); a briefing's opening writes
    /// it in the same pass as before. What the confirmation names is still the next
    /// sequence — the announcement group with it — so the caller has only the pair
    /// left to publish.
    /// </para>
    /// </remarks>
    /// <param name="context">Context of the answer being confirmed.</param>
    /// <param name="answered">Sequence the client answered.</param>
    /// <param name="writeAnsweredPair">
    /// Whether the pair at the answered sequence is written in front of the
    /// confirmation. A round's open passes <c>false</c>: its client never sees a
    /// pair at the sequence the confirmation names, and a pair written there is a
    /// stale one it echoes back instead of advancing
    /// (<see cref="PublishNextPairAsync"/>).
    /// </param>
    /// <param name="writeNextSequenceGroup">
    /// Whether the next-sequence group follows; a stage end confirms alone
    /// (<see cref="StageEndTransferBodiesUtils"/>).
    /// </param>
    /// <returns>The sequence the pair is republished under, which the client answers next.</returns>
    public async Task<byte> ConfirmAsync(
        PeerContext context,
        byte answered,
        bool writeAnsweredPair = true,
        bool writeNextSequenceGroup = true)
    {
        // The echo names the pair the client wants, and the pair is written under
        // that same sequence before anything advances it — except at a round's open,
        // where the capture's first record is the confirmation alone (`81 00` at
        // t+15.933 and `81 01` at t+97.610 of
        // `rounded-ended-by-reaching-tickets-limit`) and the next pair it shows a
        // client is the one behind the hold and the release.
        if (writeAnsweredPair)
        {
            var (answeredTeams, answeredOccupancy) =
                TeamArrayFramesUtils.BuildPair(answered, await lobbySlots.ReadAsync());
            var answeredOrdinals = roster.TakeRunOrdinals(2);
            await RosterRunSendUtils.SendAsync(
                context,
                [
                    new(UdpCommandConstants.RoomRecord, answeredTeams, answeredOrdinals[0]),
                    new(UdpCommandConstants.RoomRecord, answeredOccupancy, answeredOrdinals[1]),
                ]);
        }

        var next = TeamArrayFramesUtils.NextSequence(answered);
        var run = TakeConfirmationRun(context, answered, next, writeNextSequenceGroup);

        logger.LogDebug(
            "UDP {LocalPort}: confirming the lobby-slot arrays at sequence {Sequence:x2} to {RemoteAddress}",
            context.LocalPort,
            answered,
            context.Remote);

        await context.Send(
            UdpCommandConstants.RoomRecord,
            run.Confirmation.Body,
            run.Confirmation.Ordinal);

        await RosterRunSendUtils.SendAsync(context, run.Group);

        return next;
    }

    /// <summary>
    /// Publishes the lobby-slot pair at the sequence the client is to answer next,
    /// which is the one the confirmation it just read named.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>It is written at the phase's own moment and not inside the
    /// confirmation.</b> A round's open publishes it behind the two state transfers
    /// that hold and then release the client: the reference confirms the sequence
    /// the client answered (<c>81 01</c> at t+97.610), holds the room on field 0 at
    /// <c>7</c> (t+97.960), releases it with <c>0</c> and <c>1</c> (t+98.330) and only
    /// then writes <c>85 02</c>/<c>86 02</c> (t+98.345), which the client echoes at
    /// t+99.168 (`rounded-ended-by-reaching-tickets-limit.pcapng`). A pair written
    /// in the confirmation's own pass reaches a client the hold has not released yet.
    /// </para>
    /// <para>
    /// <b>The pair's two index bytes are the next two values of the roster
    /// exchange's counter</b>, not a restarted 0 and 1: the counter is what tells the
    /// replay parser the two records are one pair, and a pair that restarted would
    /// carry numbers records before it have already taken
    /// (docs/GAMEPLAY_SERVER.md §7).
    /// </para>
    /// </remarks>
    /// <param name="context">Context the pair is written to.</param>
    /// <param name="sequence">Sequence the pair carries, from <see cref="ConfirmAsync"/>.</param>
    public async Task PublishNextPairAsync(PeerContext context, byte sequence)
    {
        var (teams, occupancy) = TeamArrayFramesUtils.BuildPair(sequence, await lobbySlots.ReadAsync());
        var ordinals = roster.TakeRunOrdinals(2);
        var pair = new List<RosterRecord>
        {
            new(UdpCommandConstants.RoomRecord, teams, ordinals[0]),
            new(UdpCommandConstants.RoomRecord, occupancy, ordinals[1]),
        };

        logger.LogDebug(
            "UDP {LocalPort}: publishing the lobby-slot arrays again at sequence {Sequence:x2} to {RemoteAddress}",
            context.LocalPort,
            sequence,
            context.Remote);

        await RosterRunSendUtils.SendAsync(context, pair);
    }

    /// <summary>
    /// Returns the confirmation and the next-sequence group for a sequence,
    /// writing them once and repeating the same records for a second answer of
    /// the same sequence.
    /// </summary>
    /// <remarks>
    /// <b>The two records are one run and are written once.</b> The confirmation,
    /// the announcement and the two companions take one consecutive range of the
    /// roster counter and the confirmation takes its head, so the run reads in
    /// order on the wire and the client can advance it
    /// (<see cref="TeamArrayFramesUtils.BuildConfirmation"/>). A client sends its
    /// two answers for a sequence in one datagram, so this runs twice for the same
    /// sequence; the second pass repeats the first's records and ordinals, the way
    /// every capture repeats them, rather than number a second group.
    /// </remarks>
    /// <param name="context">Context of the answer being confirmed.</param>
    /// <param name="answered">Sequence the client answered.</param>
    /// <param name="next">Sequence the pair is republished under.</param>
    /// <param name="withGroup">Whether the group is taken; without it only the confirmation's ordinal is.</param>
    /// <returns>The confirmation and the group, in the order they are written.</returns>
    private ConfirmationRun TakeConfirmationRun(PeerContext context, byte answered, byte next, bool withGroup)
    {
        var key = context.Remote.ToString();
        lock (confirmationGate)
        {
            // Repeated only in the shape asked for: a stage end must not repeat a round open's group.
            if (confirmationRuns.TryGetValue(key, out var cached)
                && cached.Sequence == answered
                && cached.Group.Length > 0 == withGroup)
            {
                return cached;
            }

            if (!withGroup)
            {
                var confirmation = TeamArrayFramesUtils.BuildConfirmation(answered);
                var alone = new ConfirmationRun(
                    answered,
                    new RosterRecord(UdpCommandConstants.RoomRecord, confirmation, roster.TakeRunOrdinal()),
                    []);
                confirmationRuns[key] = alone;
                return alone;
            }

            var (announcement, firstCompanion, secondCompanion) =
                TeamArrayFramesUtils.BuildNextSequenceRecords(next);

            var ordinals = roster.TakeRunOrdinals(4);
            var run = new ConfirmationRun(
                answered,
                new RosterRecord(
                    UdpCommandConstants.RoomRecord,
                    TeamArrayFramesUtils.BuildConfirmation(answered),
                    ordinals[0]),
                [
                    new(RoomRosterService.HostEntryType, announcement, ordinals[1]),
                    new(UdpCommandConstants.RoomRecord, firstCompanion, ordinals[2]),
                    new(UdpCommandConstants.RoomRecord, secondCompanion, ordinals[3]),
                ]);

            confirmationRuns[key] = run;
            return run;
        }
    }

    /// <summary>Drops every held confirmation and answered sequence, because the room has emptied.</summary>
    public void Reset()
    {
        lock (confirmationGate)
        {
            confirmationRuns.Clear();
            answeredEchoes.Clear();
            placedRounds.Clear();
        }

        ResetRepublished();
    }

    /// <summary>
    /// Forgets the confirmation run held for a peer that is starting over.
    /// </summary>
    /// <remarks>
    /// <b>The held run belongs to one session.</b> Its ordinals are a position in
    /// the roster exchange's counter, and a peer that has re-handshaken expects
    /// the exchange to go on from where the run it is served leaves it — replaying
    /// a cached run would hand back ordinals the peer's own sequence has already
    /// passed, which is a pair it can only drop. The answer is the next run this
    /// service takes, not the last one it took.
    /// </remarks>
    /// <param name="remoteAddress">Endpoint the peer was filed under.</param>
    public void Forget(string remoteAddress)
    {
        lock (confirmationGate)
        {
            answeredEchoes.RemoveWhere(key => key.StartsWith($"{remoteAddress}:", StringComparison.Ordinal));
            placedRounds.Remove(remoteAddress);
            ForgetRepublished(remoteAddress);
            if (confirmationRuns.Remove(remoteAddress))
            {
                logger.LogDebug(
                    "UDP: dropped the held lobby-slot confirmation for {RemoteAddress}; it is joining again",
                    remoteAddress);
            }
        }
    }

    /// <summary>
    /// A confirmation and the next-sequence group written for one answered
    /// sequence, held so a second answer of the same sequence repeats them.
    /// </summary>
    /// <param name="Sequence">Sequence the records confirm.</param>
    /// <param name="Confirmation">The confirmation record.</param>
    /// <param name="Group">The announcement and its two companions, in order.</param>
    private sealed record ConfirmationRun(
        byte Sequence,
        RosterRecord Confirmation,
        RosterRecord[] Group);
}
