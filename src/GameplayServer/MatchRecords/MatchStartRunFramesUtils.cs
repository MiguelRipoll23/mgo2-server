using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The records the recorded host writes when a round opens: the marker, the
/// thirteen records behind it, and the join state record's answer inside them.
/// </summary>
/// <remarks>
/// <para>
/// The pairing is measured and the bytes are named individually in
/// <c>docs/protocol/UDP_GAME_CAPTURE.md</c> §3.2 and
/// <c>docs/protocol/DATA_PHASE_DELIVERY.md</c>: the marker is the reporting
/// client's own record identifier with the answer bit set (<c>0x5ade</c> for
/// <c>0x1ade</c>, <c>0x52de</c> for <c>0x12de</c>), and the payload behind it
/// is <see cref="MatchStartBodiesUtils.MatchStartPayload"/> — the opcode
/// <c>e0</c> and the byte the client reported, echoed back. Nothing here can be
/// written before a report arrives, because there is no byte to echo.
/// </para>
/// <para>
/// <b>The order below is measured, and it settles the open point this file used
/// to carry.</b> The run is a compressed frame, so its records are only legible
/// after decompression; decompressed, the run is <b>thirteen records</b> and the
/// marker is a record of its own beside them — the marker's own datagram in
/// <c>mgo2-game1.pcapng</c> (t+46.415, counter 24) and the run behind it in one
/// frame (counter 32793), and both inside one frame in
/// <c>mgo2-game-started-on-briefing.pcapng</c> (t+198.371, counter 655). The two
/// captures write the same thirteen, in the same order:
/// </para>
/// <code>
/// &lt;ops&gt;   len 90           the state block
/// &lt;ops&gt;   len 2            0f 00
/// 0x1001  len 26          the team array      (index)
/// 0x1001  len 26          the occupancy array (index)
/// 0x1001  len 20          the close pair
/// 0x1001  len 20
/// 0x1001  len 7           07 00 00 00 00 00 03 — the roster close
/// &lt;ops&gt;   len 3            the round clock
/// &lt;payload&gt; len 6          the answer to the report
/// 0x0a61  len 1           the empty rules list, under each class
/// 0x0a61  len 1
/// </code>
/// <para>
/// The run opens on the state block and not on the two empty <c>0x5001</c> heads
/// this file used to write there. Those records are on the wire, but they are the
/// record-level answers to the peer's own <c>0x1001</c> records and carry that
/// peer's fourth bytes — <c>03</c>/<c>04</c> at `briefing-then-solo-game` t+9.780
/// behind the peer's pair, <c>22</c>/<c>23</c> at t+147.650, and one behind each
/// poll at <c>05</c>…<c>18</c> — so they belong to the run's <em>opening answer</em>
/// and not to its numbered set: they spend nothing on the exchange's
/// counter and are only written when the peer sent the records they answer. A
/// builder that pinned them at zero wrote two records whose byte the stream had
/// already carried, which the peer refuses and never advances past.
/// </para>
/// <para>
/// One thing in that shape was missing here before it was measured: the roster
/// close that ends the run's <c>0x1001</c> tail
/// (<c>PlayerProfileRecordUtility.BuildRosterClose()</c>, the same seven-byte
/// record a join's roster run closes on). The close pair is therefore a close
/// <em>triple</em>.
/// </para>
/// <para>
/// The companion's answer is not in either capture's run — both write it beside
/// the report, within half a second of it — so its place here is the one
/// <c>DATA_PHASE_DELIVERY.md</c> measures and keeps: behind the two arrays, so
/// the client's <c>82 NN</c> answer names the sequence the run published. The
/// state block and the clock are placed where the captures place them, which is
/// not where this file used to: the block comes before the arrays, the clock
/// after both closes, and the payload behind the clock rather than in front of
/// everything.
/// </para>
/// </remarks>
public static partial class MatchStartRunFramesUtils
{
    // The run is built once and written once, and then written again whole one
    // tick later: the captures' repeats are whole record sets seconds apart on a
    // later tick and never the same frame twice, which is what a number of copies
    // stamped inside the pass that built the run got wrong — those stood or fell
    // with one datagram. The repeat's own shape is RepeatOf below.

    /// <summary>
    /// Operations records the run writes — its state block, the short record behind
    /// it and the round's clock — and so the values it takes from the operations
    /// stream. The capture's run takes <c>00 01 02</c> and its beat's clocks go on
    /// from <c>03</c>, which is what makes the run the opener of that stream rather
    /// than a record in the middle of one.
    /// </summary>
    public const int OperationsRecordCount = 3;

    /// <summary>
    /// Values the run's own <c>0x1001</c>-family records take from the roster
    /// exchange's counter, in send order: the two lobby-slot arrays, the close pair
    /// behind them, one record per objective point the round's rule places, the
    /// roster close that ends the tail and the pair the run writes again behind its
    /// payload.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The values are consecutive because one counter hands them out:
    /// `briefing-then-solo-game`'s round numbers its family <c>19</c>…<c>21</c>.
    /// </para>
    /// <para>
    /// <b>Three of the values are not fixed, because the stage's points are not.</b>
    /// A rule with no objectives carries none of them and its roster close sits
    /// where the captured pair did; Capture carries two and sits where the capture
    /// puts it; Bomb and Sneaking Capture carry one and Race two. The count is
    /// therefore the five before the points, the points, and the two behind them
    /// (<see cref="CustomPointOrdinalOffset"/>).
    /// </para>
    /// </remarks>
    /// <param name="customPointCount">Objective points the round's rule places.</param>
    /// <returns>Values the run takes from the roster exchange's counter.</returns>
    public static int RosterOrdinalCount(int customPointCount) =>
        CustomPointOrdinalOffset + customPointCount + 3;

    /// <summary>
    /// Ordinal the run's first objective point takes: the two lobby-slot arrays and
    /// the close pair come before it.
    /// </summary>
    public const int CustomPointOrdinalOffset = 4;

    /// <summary>
    /// Operations records a fresh room's briefing run writes: its state block and
    /// the short record behind it. The round's clock is the third, and a briefing
    /// of a room that has not played a round has no round to carry one for.
    /// </summary>
    public const int BriefingOperationsRecordCount = 2;

    /// <summary>
    /// Values a fresh room's briefing run takes from the roster exchange's counter:
    /// the two arrays, the close pair, the round's objective points and the roster
    /// close. It is two fewer than <see cref="RosterOrdinalCount"/> because the run
    /// carries no payload and so no second array pair, which is what puts the
    /// reference's roster close on <c>0d</c> (`briefing-then-solo-game` t+9.780,
    /// whose two points are Blood Bath's Capture pair).
    /// </summary>
    /// <param name="customPointCount">Objective points the round's rule places.</param>
    /// <returns>Values the briefing's run takes from the roster exchange's counter.</returns>
    public static int BriefingRosterOrdinalCount(int customPointCount) =>
        CustomPointOrdinalOffset + customPointCount + 1;

    /// <summary>
    /// Records a run that answers the report opens on and its repeat leaves out:
    /// the marker alone, which is the answer to the peer's report.
    /// </summary>
    /// <remarks>
    /// The marker is the run's only opening. The pair that used to be counted
    /// here was two empty <c>0x5001</c> heads the builder synthesized, and the
    /// captures' pair is the answer to the peer's own entry echo — prepended at
    /// write by <see cref="MatchStartRunService.WithEntryAnswers"/> and not part
    /// of the built set, so the repeat never held one.
    /// </remarks>
    public const int RunOpeningCount = 1;

    /// <summary>
    /// Records a briefing's run opens on and its repeat leaves out: none, because
    /// its report was already answered beside the publication it drew, so the run
    /// carries no marker to drop.
    /// </summary>
    public const int BriefingRunOpeningCount = 0;

    /// <summary>
    /// The run's records, in send order, built for the identifier set the round
    /// plays under.
    /// </summary>
    /// <param name="generation">Identifier set of the round being opened.</param>
    /// <param name="reported">Byte the reporting client carried.</param>
    /// <param name="teamArraySequence">
    /// Sequence the lobby-slot array pair opens on. The client answers it and
    /// <see cref="Rooms.TeamArrayService"/> confirms it and moves the pair on.
    /// </param>
    /// <param name="slots">
    /// The room's own players, by the slot each holds in its player table; a fresh
    /// briefing's run names none of them.
    /// </param>
    /// <param name="runOrdinals">
    /// The values the run's own <c>0x1001</c> identifiers take, in send order and
    /// <see cref="RosterOrdinalCount"/> of them, from the roster exchange's counter
    /// (<see cref="Rooms.RoomRosterService.TakeRunOrdinals"/>) rather than pinned:
    /// the two lobby-slot arrays, the close pair, one record per objective point
    /// and the roster close. The replay parser tells a pair by its two records
    /// being consecutive, and they are consecutive because they are the values one
    /// counter handed out — the recorded run carries 7 and 8 for the arrays and 9,
    /// 10 and 11 for the closes, which is where a join's own records leave the
    /// counter.
    /// </param>
    /// <param name="customPoints">
    /// The objective points the round's rule places on its stage, in send order
    /// (<see cref="CustomPointSet.For"/>). Empty for a rule with no objectives — and
    /// then the run carries none, which is the difference between a Capture round
    /// that spawns KEROTAN and GA-KO and a Team Deathmatch round that does not.
    /// </param>
    /// <param name="operationsOrdinals">
    /// The three values the run's operations records take, in send order
    /// (<see cref="OperationsRecordCount"/>): the state block, the short record
    /// behind it and the round's clock. They come from the round's own operations
    /// stream (<see cref="MatchRecordSequenceService"/>), which the run opens —
    /// the capture's run takes <c>00 01 02</c> and the beat's clocks behind it go
    /// on from <c>03</c>.
    /// </param>
    /// <param name="reportingSet">
    /// The room's reporting players as the join state answer's bit set, one bit per
    /// player in the order it reported (<see cref="Rooms.BriefingStateService.JoinedMask"/>).
    /// It is the room's own set and not a constant: a room of one writes the bit
    /// of its only reporter, and a room of four the run of bits the briefing
    /// capture writes as its players arrive. A fresh briefing's run writes zeros
    /// instead: nobody is placed in the room yet at `briefing-then-solo-game`'s
    /// t+9.780.
    /// </param>
    /// <param name="timeLimitUnits">
    /// Units of the round clock, in the stream's own 125 ms ticks: the round's own
    /// rule time × <see cref="MatchRecordBodiesUtils.ClockUnitsPerMinute"/>, which
    /// the room's settings state (<see cref="Match.MatchRotationEntry.TimeLimitUnits"/>).
    /// The clock is the only place on this channel a round's length is said, so a
    /// host that wrote its own default here would run a round neither the client
    /// nor the host could agree on.
    /// </param>
    /// <param name="carriesRoundState">
    /// Whether the run carries the round's own records — its clock, the report's
    /// answer and the rules pair. A briefing that precedes a room's first round
    /// carries none of them, which is the reference's fresh-room run: the records
    /// tell a client a round exists, and a client told that while it is still being
    /// briefed enters the game instead of showing the briefing screen. The room's
    /// stage and its close pair are not among them: the reference's fresh briefing
    /// writes both, the close pair at <c>09</c>/<c>0a</c>, the stage at
    /// <c>0b</c>/<c>0c</c> and the roster close at <c>0d</c>
    /// (`briefing-then-solo-game` t+9.780).
    /// </param>
    /// <param name="answersReport">
    /// Whether this run is the report's answer and so opens on the round's marker.
    /// A briefing's run is not: its report was answered beside the publication it
    /// drew, with the same marker, and writing it again here hands the peer a
    /// second round start three seconds after its entry — where the reference
    /// host's fresh-room run (t+58.255) carries none, its marker having gone out
    /// beside the report at t+56.123.
    /// </param>
    /// <returns>The records of the run.</returns>
    public static List<MatchRecordFramesUtils.RecordMessage> BuildRun(
        MatchRecordGenerationUtils generation,
        byte reported,
        byte teamArraySequence,
        IReadOnlyList<Rooms.LobbyTeamSlot> slots,
        IReadOnlyList<byte> runOrdinals,
        Match.CustomPointSet customPoints,
        IReadOnlyList<byte> operationsOrdinals,
        byte reportingSet,
        int timeLimitUnits,
        bool carriesRoundState = true,
        bool answersReport = true)
    {
        // The arrays name the room's own players once a round exists: the slot each
        // holds is marked taken and its side is named, which is what
        // `briefing-then-solo-game` publishes at t+147.650. A fresh briefing's run is
        // all free there and the mark arrives in the pair three seconds later
        // (t+12.887), so it belongs to the publications and not to this run.
        // The pair names whatever the room holds now, briefing or round. A briefing a
        // player is already seated in is a pair that marks that seat and its side —
        // `cqc` does it at t+9.347 and `auto-assign-teams-enabled` at t+9.210 — and a
        // fresh briefing whose seats are empty is the all-free pair of
        // `briefing-then-solo-game` because the list is empty, not because the run is a
        // briefing. Dropping the list here left every seat white until the next pair.
        var (teams, occupancy) = Rooms.TeamArrayFramesUtils.BuildPair(teamArraySequence, slots);

        // The run does not open on empty <c>0x5001</c> heads, because the reference
        // writes none: every empty <c>0x5001</c> on its wire is the record-level
        // answer to one of the peer's own <c>0x1001</c> records and carries that
        // record's fourth byte. `briefing-then-solo-game` writes two at t+9.780,
        // and the peer had just sent <c>0x1001</c> ordinals <c>03</c>/<c>04</c>;
        // two at t+147.650, behind ordinals <c>22</c>/<c>23</c>; and one 0.9 s
        // after each of the peer's polls at ordinals <c>05</c>…<c>18</c>.
        // `fix-spawn-point-midtown` and `rounded-ended-by-reaching-tickets-limit`
        // write the same pair behind <c>08</c>/<c>09</c> and <c>35</c>/<c>36</c>.
        // So those records are the echo's answers and not the run's positions
        // (<see cref="MatchStartRunService.WithEntryAnswers"/> prepends them), and
        // a run that invented them wrote two records the peer refuses — the same
        // byte the stream had already carried — which is what a pinned zero here
        // was.
        return
        [
        // The marker the round is opened with, for the run that is the report's
        // answer — behind the entry's answers, which is where the reference writes
        // it (`briefing-then-solo-game`'s run opens `0xd001`, the pair answering
        // `22`/`23` and then `0x5ade`, t+147.650). A fresh briefing's answer is the
        // publication written beside the report instead: its run carries no
        // payload, and its marker has already gone out there.
        .. (answersReport
            ? new MatchRecordFramesUtils.RecordMessage[] { new(generation.MatchStartMarker, []) }
            : []),

        // **A briefing's run has no clock to put the answer behind.** The
        // reference puts the stage-end briefing's report answer in front of its
        // state block (`rounded-ended-by-reaching-tickets-limit` t+211.359:
        // `1ade e0 02 00 00 00` then the 90-byte block). A round's run keeps its
        // answer behind the clock, where the captures write it.
        .. (answersReport && !carriesRoundState
            ? new MatchRecordFramesUtils.RecordMessage[]
            {
                new(generation.MatchStartPayload, MatchStartBodiesUtils.MatchStartPayload(reported)),
            }
            : []),

        // The operations stream's state block and the owner-identifier record
        // behind it, ahead of the arrays: the order both captures write them in.
        new(
            generation.Operations,
            MatchStateBodiesUtils.MatchStartStateBlock(
                MatchRecordBodiesUtils.OperationsStateOpcode,
                timeLimitUnits),
            operationsOrdinals[0]),
        new(generation.Operations, MatchRecordBodiesUtils.OperationsOwnerIdentifier(), operationsOrdinals[1]),

        // The lobby-slot pair. Its two index bytes are the next two values of the
        // roster exchange's counter, which is what the replay parser tells a pair
        // by: consecutive, because one counter handed both out. Both records travel
        // under the roster's own identifier and not under the joiner's opening tag:
        // `mgo2-started-on-game-round1`'s briefings, which are the port client's own,
        // write `0x1001 len 26` twice and never `0x9001` in twenty-three minutes of
        // host traffic — the only `0x9001` in that capture is the joiner's own
        // request, which the host leaves unanswered.
        new(UdpCommandConstants.RoomRecord, teams, runOrdinals[0]),
        new(UdpCommandConstants.RoomRecord, occupancy, runOrdinals[1]),

        // The join state record's answer, behind the arrays: the room's reporting
        // players as a bit set. A fresh briefing's run carries the four zero bytes
        // `briefing-then-solo-game` writes — nobody is placed yet — and this host
        // writes the same; the set rides the answer a report draws beside it.
        new(
            generation.JoinState,
            MatchStartBodiesUtils.JoinStateAnswer(carriesRoundState ? reportingSet : (byte)0),
            MatchStartBodiesUtils.JoinStateAnswerClass),

        // The close pair, then the round's objective points, then the seven-byte
        // roster close that ends a 0x1001 tail: the order `briefing-then-solo-game`
        // writes at t+9.780, where the twenty-byte pair takes ordinals 09 and 0a,
        // Blood Bath's two Capture targets 0b and 0c and the roster close 0d. The
        // points are written whether or not a round has played — the reference's
        // fresh briefing carries them — so the values follow the close pair in both
        // cases, and a rule with none leaves the close where the first would be.
        new(
            UdpCommandConstants.RoomRecord,
            MatchRecordBodiesUtils.MatchStartCloseFirst(),
            runOrdinals[2]),
        new(
            UdpCommandConstants.RoomRecord,
            MatchRecordBodiesUtils.MatchStartCloseSecond(),
            runOrdinals[3]),
        // The round's objective points: one kind-0x03 record per target the rule's
        // script places, behind the close pair. The recording writes them before
        // its first round exists — `briefing-then-solo-game` t+9.780 carries the
        // close pair at 09/0a, Blood Bath's two Capture targets at 0b/0c and the
        // roster close at 0d — and a run that dropped them is the join whose client
        // never sees the mode's targets. They are the round's rule's, not the
        // room's: a rule with no objectives writes none, and its roster close takes
        // the ordinal the first point would have (<see cref="CustomPointUtils"/>).
        .. CustomPointRunRecordsUtils.Build(customPoints, runOrdinals),
        new(
            UdpCommandConstants.RoomRecord,
            PlayerProfileRecordUtility.BuildRosterClose(),
            runOrdinals[CustomPointOrdinalOffset + customPoints.Count]),

        // The round's clock, the answer to the report and the rules pair belong
        // to a round. A fresh room's briefing carries none of them: the reference
        // host writes the answer beside the report instead, and the briefing's
        // own rules pair rides the publications that follow it.
        .. (carriesRoundState
            ? new MatchRecordFramesUtils.RecordMessage[]
            {
                // The round's clock, behind the closes rather than in front of
                // them. Both records that carry a round's length carry this
                // round's own.
                new(
                    generation.Operations,
                    MatchRecordBodiesUtils.RoundTimeLimitUnits(timeLimitUnits),
                    operationsOrdinals[2]),

                // The answer to the report, the byte it carried echoed back under it.
                new(generation.MatchStartPayload, MatchStartBodiesUtils.MatchStartPayload(reported)),

                // The lobby-slot pair once more, behind the payload: the same two
                // records on the next two values the counter hands out (t+147.650,
                // at `20` and `21`). The rules pair travels on the room's tick.
                new(
                    UdpCommandConstants.RoomRecord,
                    teams,
                    runOrdinals[CustomPointOrdinalOffset + customPoints.Count + 1]),
                new(
                    UdpCommandConstants.RoomRecord,
                    occupancy,
                    runOrdinals[CustomPointOrdinalOffset + customPoints.Count + 2]),
            }
            : []),
        ];
    }

}
