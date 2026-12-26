using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The answer half of the keyed pipeline: which records of an inbound frame this
/// host answers at the record level, and which three kinds of record it leaves to
/// their handler or to nobody.
/// </summary>
/// <remarks>
/// It lives apart from the dispatch that calls it so the measurement behind the
/// three exceptions can be read as one piece, and because the dispatch half was
/// past the length a file is allowed.
/// </remarks>
public sealed partial class GameplayServerService
{
    /// <summary>
    /// Whether a record is the client's one-byte <c>00</c> poll on the roster
    /// identifier, heard before it has reported the map it loaded.
    /// </summary>
    /// <remarks>
    /// The answer's control byte is a one-shot "advance" for the screen the client is
    /// on (<see cref="PeerControlByteService"/>), and the poll arrives while it is
    /// still on its loading screen. `briefing-then-solo-game` leaves it unanswered:
    /// the client sends it at t+5.867 and again at t+8.661, reports at t+8.696, and
    /// is answered <c>08</c> at t+9.496. Answering the first copy at once moved the
    /// loading screen on, and the map faded out and in ahead of the rules screen on
    /// every join of 2026-12-16. The client re-sends it until it is answered.
    /// <para>
    /// <b>Only the join's loading screen holds it.</b> A round's end clears the briefing's
    /// reports, and reading that as "not joined" withheld every poll of the result screen:
    /// `my-server-disconnected-after-round-end-in-capture-rule` re-sends ordinals 23 to 26
    /// from t+80.2, unanswered until its next report at t+98.2, and the client drops the
    /// host at t+99.5. The reference answers each within 0.2 s
    /// (`base-enemy-won-first-round` t+265.842 → t+266.035). Once a session has reported,
    /// <see cref="PeerSession.HasReportedLoadedMap"/> stays set.
    /// </para>
    /// </remarks>
    /// <param name="message">Record that waits for an answer.</param>
    /// <param name="session">Session it arrived on.</param>
    /// <returns><c>true</c> when the answer is withheld for now.</returns>
    private bool IsEarlyPoll(UdpMessage message, PeerSession session)
    {
        if (!session.HasReportedLoadedMap && briefingStates.HasJoined(session.CharacterId))
        {
            session.HasReportedLoadedMap = true;
        }

        return (message.Type & 0x7fff) == UdpCommandConstants.RoomRecord
            && message.Body.Length == 1
            && message.Body[0] == 0
            && !session.HasReportedLoadedMap;
    }

    /// <summary>
    /// Answers the reliable records of a keyed frame, before they reach their
    /// handlers.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every numbered record without the answer bit is answered, a one-byte zero
    /// <c>0x1001</c> included (<see cref="PeerAcknowledgementUtils.WaitsForAcknowledgement"/>),
    /// and a valid profile is the exception because its roster response starts with the same 0x5001
    /// record-level answer.
    /// </para>
    /// <para>
    /// The synced-table request is the other exception, and it is the handler that answers
    /// it: the report that opens the round is answered by the round's marker, and
    /// only the report that does not open it draws an answer of its own — one body
    /// byte when the report carries the payload-class bit, none otherwise
    /// (<c>SyncedTableRequestHandler</c>). The recorded host answers `e1 NN` with the
    /// marker — `0x5ade`, and `0x52de` a 0x800 bit along — when its round opens
    /// on that report, and with the bare same record, empty, while the briefing
    /// still waits. Answering every report here would put a second marker on the
    /// wire in the same second as the run, ahead of the `0xd001` the capture
    /// writes first. `docs/protocol/DATA_PHASE_DELIVERY.md` carries both rules
    /// and `docs/protocol/UDP_GAME_CAPTURE.md` §3.2 the pairing.
    /// </para>
    /// <para>
    /// An earlier reading of this host's answers was that they cannot be what the
    /// peer waits for, because a live join was served them and still stalled. The
    /// measurement says otherwise once the answers are read beside the capture's:
    /// the answers served then carried an empty body, and every answer a
    /// 0x8000-class record draws in either capture carries one byte. The peer went
    /// on building records — eighteen of them, its sequence climbing a step each
    /// time — while the window's base stood still, which is what a window whose
    /// base is never moved does. <see cref="PeerAcknowledgementUtils"/> carries
    /// the rule and `docs/protocol/P2P_CONNECT_FSM.md` §7.1c the measurement,
    /// including what the object at `[0xc]` — the base the window advances from —
    /// is written by.
    /// </para>
    /// <para>
    /// The lobby-slot echo is the third exception, and it is measured the way the
    /// other two are: no capture answers `82 NN` · `84 NN`. Both reference
    /// briefings write nothing at all in the pass that receives the pair —
    /// `started-on-briefing` takes it at t+56.360 and its next datagram is its run
    /// 1.9 s later, `started-briefing-then-solo` at t+55.312 and its run 2.3 s
    /// later — and the client answered in that pass is the one that stops there
    /// (`myserver20.pcapng`; the confirmation the old entry pass wrote was removed
    /// for the same reason and this is what is left of it: the two record-level
    /// answers the echo draws, `0xd001` and `0x5001`). <c>RoomRecordHandler</c>
    /// reads the echo and returns without writing anything, so suppressing the
    /// answers here is what makes the entry's pass silent as every capture's is.
    /// They are held, though, and not dropped: the briefing's run opens on them,
    /// which is the 2.3 s behind the echo the captures put the answer at
    /// (<see cref="MatchStartRunService.NoteEntryAnswers"/>). A pair no run will carry —
    /// one a newer pair displaced, or one heard after the open round's run went out —
    /// is answered in the pass that hears it.
    /// </para>
    /// </remarks>
    /// <param name="frame">Frame as it decoded.</param>
    /// <param name="session">Session the frame arrived on.</param>
    private void AnswerReliableRecords(UdpFrame frame, PeerSession session)
    {
        // The control byte an answer carries is the phase this host is in, which
        // is what the reference hosts write: their joining pass carries one value,
        // a waiting briefing another and a playing round a third
        // (PeerControlByteService). It is read once per pass so two answers
        // written together cannot disagree, and the read is the one that counts
        // the round's answers: a round's first pass answers its code and every
        // pass after it answers that code flagged.
        var controlByte = controlBytes.Next();

        // **A result screen is answered, but not advanced.** The answer is what retires
        // the peer's record; withholding it fills the peer's window, and its own re-send
        // bound is 30 s while a stage's result screens run 44.8 s (2026-11-26: the client
        // went quiet five seconds after round 2's result, before the stage result). The
        // byte must not move the screen: the client's two readers return on 0xff and step
        // to 12 on any other value (`PeerControlByteService`), so the screens are answered
        // with that one byte.
        var answerByte = roundStates.IsRoundEnding || roundStates.IsStageEnding
            ? PeerControlByteService.NoAdvanceByte
            : controlByte;

        // The lobby-slot echo's answer is the briefing's run and not a record
        // written into this pass: the run opens on the pair, carrying the echo's
        // own fourth bytes (MatchStartRunService.NoteEntryAnswers). The answers
        // are read here rather than in the handler because the handler sees one
        // record of the pair and the run opens on both.
        var entryAnswers = frame.Messages
            .Where(PeerAcknowledgementUtils.WaitsForAcknowledgement)
            .Where(message => TeamArrayFramesUtils.IsArrayEcho(message.Body))
            .Select(message => PeerAcknowledgementUtils.AcknowledgementOf(message, controlByte))
            .ToList();
        if (entryAnswers.Count > 0)
        {
            // What the hold gives back has no run left to carry it: a pair a newer one
            // displaced, or a pair heard once the open round's run has gone out.
            var answeredNow = matchStart.NoteEntryAnswers(session, entryAnswers);
            if (answeredNow.Count > 0)
            {
                if (logger.IsEnabled(LogLevel.Debug))
                {
                    logger.LogDebug(
                        "[{LogPrefix}] OUT {RemoteAddress} answering {AnswerCount} lobby-slot echo record(s) no run will carry: {MessageTypes}",
                        LogPrefix,
                        session.DialBack,
                        answeredNow.Count,
                        string.Join(", ", answeredNow.Select(message => $"0x{message.Type:x4}/{message.Flags:x2}")));
                }

                WriteMessages(session, answeredNow);
            }
        }

        // **Every other record is answered, including a re-sent profile or join
        // report.** A client whose window base is one of those records re-sends it
        // and cannot move until it is answered; the handler's own reply is not an
        // answer when it writes nothing (`0x9001` ordinal 49 of the live session of
        // 2026-11-28 03:28:52), and the three filters that stood here let that copy
        // go unanswered. The client then stopped acknowledging this host's
        // operations stream at `0x1a54/24` and went quiet thirty seconds later.
        // The array echo is the one exception: its answer is the run's opening pair
        // and is held for it (`MatchStartRunService.NoteEntryAnswers`).
        var answers = frame.Messages
            .Where(PeerAcknowledgementUtils.WaitsForAcknowledgement)
            .Where(message => !TeamArrayFramesUtils.IsArrayEcho(message.Body))
            .Where(message => !IsSyncedTableRequest(message))
            .Where(message => !IsEarlyPoll(message, session))
            .Select(message => PeerAcknowledgementUtils.AcknowledgementOf(message, answerByte))
            .ToList();
        if (answers.Count == 0)
        {
            return;
        }

        // Most inbound frames carry a record to answer, so the list is only rendered
        // when Debug is on.
        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug(
                "[{LogPrefix}] OUT {RemoteAddress} answering {AnswerCount} reliable records: {MessageTypes}",
                LogPrefix,
                session.DialBack,
                answers.Count,
                string.Join(", ", answers.Select(message => $"0x{message.Type:x4}")));
        }

        // Written in this pass, not scheduled off it: the answers carry the same
        // fourth byte as the records they answer, so a peer matches them against
        // the bookkeeping of the frame it has just sent.
        WriteMessages(session, answers);
    }

}
