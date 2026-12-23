using Mgo2Server.Shared.Constants;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// Assembles one beat frame: which insertion and item-box group it carries, and
/// whether the vitals record has joined yet.
/// </summary>
/// <remarks>
/// <para>
/// Split out of <see cref="MatchRecordService"/> so neither file exceeds the
/// repository's size limit. The periods and phases this applies are measured in
/// <see cref="MatchRecordFramesUtils"/>; this file only decides a single frame
/// from its index and the round's running counters.
/// </para>
/// <para>
/// The two counters are arguments rather than derived from the frame index
/// because the capture's counts are not arithmetic in the index: the
/// session-flags2 byte advances once per <em>insertion</em> and the blob
/// alternation once per <em>blob</em>, so a frame index cannot stand in for
/// either.
/// </para>
/// </remarks>
/// <param name="FrameIndex">Beat frames written in the round so far.</param>
/// <param name="Generation">Identifier set of the round being played.</param>
/// <param name="RoundClockUnits">
/// Units of the round clock still to run, in the stream's own 125 ms ticks. It is
/// read from the round on each frame rather than captured once, so the clock the
/// beat writes counts down with the round (
/// <see cref="MatchRoundStateService.RemainingUnits"/>).
/// </param>
/// <param name="ActorStreamActive">
/// Whether the round's actor stream is live: the round is open, or it has closed
/// and its result screens still hold the field. A briefing's beat serves a round
/// that has not opened, and no capture writes a player's health before the round
/// it plays is open (<see cref="IncludeVitals"/>).
/// </param>

/// <param name="BlobsWritten">State blobs the round has written so far.</param>
/// <param name="ItemBoxSequence">
/// Fourth byte the frame's first item-box record carries, when the frame carries
/// the group.
/// </param>
/// <param name="ItemBoxStateSequence">
/// Fourth byte the frame's first item-box state record carries, when the frame
/// carries the group.
/// </param>
/// <param name="SopLinks">
/// The round's SOP link list, encoded (<see cref="Rules.SopLinkBodiesUtils"/>).
/// </param>
/// <param name="WritesItemBoxes">
/// Whether the beat serves a playing round and so writes the item-box group
/// (<see cref="CarriesItemBoxes"/>). A briefing's beat serves no round and
/// writes none, because the filler is what keeps a client's boxes alive.
/// </param>
/// <param name="ItemBoxPlacement">
/// Where the round's boxes stand, which the round's opening item-box events state;
/// <c>null</c> on a stage that sets out none, whose groups carry the filler alone.
/// </param>
/// <param name="SopLinksDue">
/// Whether the links changed within the last few frames, which writes their class of
/// the pair ahead of its second.
/// </param>
/// <param name="SopHacks">The round's hacked SOP links, encoded, or <c>null</c> for none.</param>
/// <param name="SopHacksDue">The same as <paramref name="SopLinksDue"/> for the hacked links' class.</param>
public sealed record BeatFramePlan(
    int FrameIndex,
    MatchRecordGenerationUtils Generation,
    int RoundClockUnits,
    bool ActorStreamActive,
    int BlobsWritten,
    byte ItemBoxSequence,
    byte ItemBoxStateSequence,
    byte[] SopLinks,
    bool WritesItemBoxes,
    byte[]? VitalsBody = null,
    Match.ItemBoxPlacement? ItemBoxPlacement = null,
    bool SopLinksDue = false,
    byte[]? SopHacks = null,
    bool SopHacksDue = false)
{
    /// <summary>
    /// Which insertion this frame carries, decided from its index alone.
    /// </summary>
    private BeatInsertion InsertionKind
    {
        get
        {
            if (FrameIndex % MatchRecordFramesUtils.OperationsPeriodFrames == 0)
            {
                return BeatInsertion.Operations;
            }

            // The class-bit clock is the playing round's, like the item boxes:
            // `rounded-ended-by-reaching-tickets-limit` writes none of them through its
            // result and stage screens — every clock it writes there is under the plain
            // operations identifier — so a closed round's screens carry none. A briefing
            // has no screens and keeps the form the solo capture measured.
            if (IsLiveRound
                && FrameIndex % MatchRecordFramesUtils.OperationsClassBitPeriodFrames
                    == MatchRecordFramesUtils.OperationsClassBitPhaseFrames)
            {
                return BeatInsertion.OperationsClassBit;
            }

            if (FrameIndex % MatchRecordFramesUtils.StateBlobPeriodFrames == 0)
            {
                return BeatInsertion.StateBlob;
            }

            return FrameIndex % MatchRecordFramesUtils.ControlPeriodFrames == 0
                ? BeatInsertion.Control
                : BeatInsertion.None;
        }
    }

    /// <summary>
    /// Whether this frame serves a live round rather than its result screens: a playing
    /// round writes the item boxes, and a briefing has no actor stream. Both keep the
    /// class-bit clock; the screens between them do not.
    /// </summary>
    private bool IsLiveRound => WritesItemBoxes || !ActorStreamActive;

    /// <summary>The insertion kinds a beat frame can open on.</summary>
    private enum BeatInsertion
    {
        /// <summary>The frame opens on the rules pair alone.</summary>
        None,

        /// <summary>The round's clock, under the operations identifier.</summary>
        Operations,

        /// <summary>The round's clock, under the class-bit form.</summary>
        OperationsClassBit,

        /// <summary>A state blob, under its own identifier and attribute class.</summary>
        StateBlob,

        /// <summary>A control byte, under the room's own control identifier.</summary>
        Control,
    }

    /// <summary>
    /// The head insertion for this frame, or <c>null</c> when the capture shows
    /// none at this index.
    /// </summary>
    /// <remarks>
    /// <b>The fourth byte is taken here, where the record is built.</b> A clock record and
    /// a control record are numbered on different streams — the round's operations id and
    /// the room's exchange id — and the image's builders stamp the value into the record
    /// before the send path ever sees it (<c>docs/GHIDRA.md</c>, <c>P2P_SendRecord</c>).
    /// </remarks>
    /// <param name="sequences">The room's streams, which the insertions' values are taken from.</param>
    /// <returns>The insertion record, or <c>null</c>.</returns>
    public MatchRecordFramesUtils.RecordMessage? Insertion(MatchRecordSequenceService sequences) =>
        InsertionKind switch
        {
            // The insertion is marked for numbering, not handed a value: the frame
            // that carries it is the one that spends it, and a frame the beat skips
            // spends nothing.
            BeatInsertion.Operations => MatchRecordFramesUtils.OperationsInsertion(
                Generation,
                alternate: false,
                sequences.Take(Generation.Operations),
                RoundClockUnits),
            BeatInsertion.OperationsClassBit => MatchRecordFramesUtils.OperationsInsertion(
                Generation,
                alternate: true,
                sequences.Take(Generation.OperationsClassBit),
                RoundClockUnits),

            // The first recorded insertion is the zero-valued 40-byte frame
            // (hdr 0x8648), followed by the 100-valued 41-byte frame; preserve
            // that measured alternation.
            BeatInsertion.StateBlob => MatchRecordFramesUtils.StateBlobInsertion(live: BlobsWritten % 2 != 0),

            // The control takes the room's exchange counter, not the clock's: the
            // capture's controls sit inside the id-1 sequence, between the roster
            // records that share it.
            BeatInsertion.Control => MatchRecordFramesUtils.ControlInsertion(
                MatchRecordFramesUtils.SteadyControlBody(),
                sequences),

            _ => null,
        };

    /// <summary>
    /// Beat frames through which the round's item-box group rides: 303, the
    /// round's first ten seconds at the beat's own 33 ms frame.
    /// </summary>
    /// <remarks>
    /// <b>The group is the round's opening, not a cadence of the beat.</b> Every
    /// capture writes it in bursts inside the round's first seconds and then
    /// leaves the beat quiet until the round's next item-box event — the events
    /// themselves being the live round's own, which this host does not simulate
    /// (<see cref="ItemBoxFramesUtils.ItemBoxGroup"/>):
    /// <c>mgo2-game-started-on-briefing</c> writes 90 of its 244 round-one
    /// records inside ten seconds of the run (9 a second, in two bursts) and then
    /// none at all in the forty-five seconds that follow;
    /// <c>mgo2-started-briefing-then-solo-game</c> writes four bursts inside 8.4 s
    /// and none until its round's end; <c>mgo2-game1</c> five bursts over 12.5 s.
    /// A beat that carried the group for the whole round wrote 418 of them in a
    /// minute against the 59 the same window of that capture holds, and 780 over
    /// the live round's 112 s against this one's 90
    /// (<c>docs/analysis/join-stall-after-mode2.md</c> §8 and §9).
    /// </remarks>
    public const int ItemBoxOpeningFrames = 303;

    /// <summary>
    /// Whether the item-box group rides in this frame, behind the rules pair. It
    /// rides in one frame in every eight, the same frame the capture groups, and
    /// only inside the round's own opening (<see cref="ItemBoxOpeningFrames"/>).
    /// Every playing round writes it, Team Deathmatch included: the reference's
    /// ticket round writes the same 0x1a50/0x1a5a pair, and a round sent no group
    /// keeps the stage's own RES props standing. A briefing has no round, so its
    /// beat writes none.
    /// </summary>
    public bool CarriesItemBoxes =>
        WritesItemBoxes
        && FrameIndex <= ItemBoxOpeningFrames
        && FrameIndex % ItemBoxFramesUtils.ItemBoxPeriodFrames == ItemBoxFramesUtils.ItemBoxPhaseFrames;

    /// <summary>
    /// Which group of the round this frame carries, from zero, when it carries
    /// one at all.
    /// </summary>
    public int ItemBoxGroupIndex => ItemBoxFramesUtils.GroupIndex(FrameIndex);

    /// <summary>
    /// Fourth byte the next item-box record of this family will carry once this
    /// frame has been written, so a round that carried the group keeps numbering
    /// it by the records it wrote: four on a group that carries the round's own
    /// box event, two on the filler groups after them. Unchanged on a frame that
    /// carries none, which leaves the counter alone.
    /// </summary>
    public byte ItemBoxSequenceAfter => CarriesItemBoxes
        ? (byte)(ItemBoxSequence + ItemBoxFramesUtils.ItemBoxRecordsFor(ItemBoxGroupIndex, ItemBoxPlacement is not null))
        : ItemBoxSequence;

    /// <summary>
    /// Fourth byte the next item-box state record will carry once this frame has
    /// been written. Unchanged on a frame that carries none.
    /// </summary>
    public byte ItemBoxStateSequenceAfter => CarriesItemBoxes
        ? (byte)(ItemBoxStateSequence + ItemBoxFramesUtils.ItemBoxStateRecords)
        : ItemBoxStateSequence;

    /// <summary>
    /// Whether the vitals record rides in this frame.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The onset is the round's, and a briefing is served none.</b> A
    /// briefing's beat starts on that briefing's own run, which is written up to a
    /// minute before the round it precedes, so an onset counted from the run alone
    /// comes due while the client is still being briefed: `myserver11` wrote
    /// `0x084e fa fa` 2 516 times through one briefing where neither reference
    /// host writes a single `0x08xx` record before its round opens
    /// (`docs/analysis/join-stall-after-mode2.md` §14). Measured against each
    /// round's own open, the onset is +4.9 s (`joined-when-red-team`), +6.1 s
    /// (`started-briefing-then-solo`) and +27.0 s (`game1`), which is inside a
    /// range no briefing has: the record belongs to a round that is playing.
    /// </para>
    /// <para>
    /// <b>The onset is the spawn, and the round's open is the spawn.</b> The
    /// recorded host's first vitals record lands on the frame that carries the
    /// round's spawn entries: `briefing-then-solo-game` writes its 25-byte entry
    /// at t+148.490 and `0x08a8 fa fa` from that same frame on. The offsets other
    /// captures show between their run and their first vitals — +4.9 s, +6.1 s and
    /// +27.0 s — are those captures' run-to-spawn gaps, not a delay the record
    /// waits out. This host's round opens on the report the spawn follows, so the
    /// round's own open states the onset and nothing else is needed.
    /// </para>
    /// <para>
    /// <b>It outlives the round by its result screens, and that is what keeps the
    /// body drawn.</b> The reference holds the field after the whistle and goes on
    /// writing the player's own record through it, so the record is the actor's
    /// presence as well as its bar: a beat that stopped it at the close made the
    /// character disappear until the next round. The player being invincible
    /// while those screens are up is the client's own behaviour and is not
    /// changed by this record.
    /// </para>
    /// </remarks>
    /// <remarks>
    /// <b>It rides only when the beat has a body to carry</b>, which is the burst a
    /// change gets and the once-a-second repeat behind it. The round being open is
    /// not enough: this host wrote the record on every open-round frame, so a hit's
    /// <c>200</c> stood for one frame and the constant <c>fa fa</c> put the bar back
    /// to <c>250</c> on the next — the bar that dropped and came back of 2026-11-11,
    /// and the collision at <c>0x10224D7B</c> thirty seconds into it.
    /// </remarks>
    public bool IncludeVitals => ActorStreamActive && VitalsBody is not null;

    /// <summary>
    /// Whether this frame's insertion is a state blob, which is what advances
    /// the round's blob count and so its zero/live alternation.
    /// </summary>
    public bool CarriesStateBlob => InsertionKind == BeatInsertion.StateBlob;

    /// <summary>
    /// The records of this frame, in send order.
    /// </summary>
    /// <param name="sequences">The room's streams, which the insertions' values are taken from.</param>
    /// <remarks>
    /// <b>The item-box group rides behind the rules pair.</b> game1's round-1
    /// item-box frames read <c>0a61 0a61 1a50 … 1a5a …</c> with the pair first,
    /// and <c>090c 0a61 0a61 1a50 … 1a5a …</c> once the vitals record has joined,
    /// so the group is the frame's last records and the clock/blob/control
    /// insertion stays at the head. The capture's order is not uniform across the
    /// match (a round-2 frame with a blob reads <c>1a50 … 1a5a … 0002 090c 0a61
    /// 0a61</c>), so this follows the opening round, whose frames the client
    /// answers first; see <see cref="MatchRecordFramesUtils.BeatFrame"/>.
    /// </remarks>
    /// <returns>The frame's records.</returns>
    public List<MatchRecordFramesUtils.RecordMessage> Records(MatchRecordSequenceService sequences)
    {
        var insertions = new List<MatchRecordFramesUtils.RecordMessage>();
        if (Insertion(sequences) is { } insertion)
        {
            insertions.Add(insertion);
        }

        var itemBoxes = CarriesItemBoxes
            ? ItemBoxFramesUtils.ItemBoxGroup(
                Generation,
                ItemBoxGroupIndex,
                ItemBoxSequence,
                ItemBoxStateSequence,
                ItemBoxPlacement)
            : null;

        var frame = MatchRecordFramesUtils.BeatFrame(
            Generation, insertions, IncludeVitals, itemBoxes, SopLinks, VitalsBody, SopHacks);
        frame.RemoveAll(record => record.Type == Generation.RulesRoster && !RulesPairClassDue(record.FourthByte));
        return frame;
    }

    /// <summary>
    /// Beat frames between two writes of one class of the rules pair: a second.
    /// </summary>
    public const int RulesPairPeriodFrames = 30;

    /// <summary>
    /// Frames the hacked-links class, empty in every capture, trails the member-list class
    /// by: half a second.
    /// </summary>
    public const int RulesPairEmptyListPhaseFrames = 15;

    /// <summary>
    /// Whether this frame writes the rules pair's record of the given class.
    /// </summary>
    /// <remarks>
    /// <b>Measured: once a second per class, in a briefing and in a round alike.</b>
    /// <c>rounded-ended-by-reaching-tickets-limit</c>, <c>fix-spawn-point-midtown</c>
    /// and <c>briefing-then-solo-game</c> write the member-list class 1.0 to 1.35
    /// times a second — the extra being the list changing — and the empty-list class
    /// 1.0 times, each about half a second off the other (t+120.166 class <c>01</c>,
    /// t+120.750 class <c>00</c>). This host wrote both classes on every beat frame,
    /// sixty records a second, the member list twenty-three bytes long in a full room.
    /// </remarks>
    /// <param name="recordClass">The record's class: member list or empty list.</param>
    /// <returns><c>true</c> when the record rides this frame.</returns>
    private bool RulesPairClassDue(byte recordClass) =>
        recordClass == MatchRecordFramesUtils.RulesRosterMemberListClass
            ? SopLinksDue || FrameIndex % RulesPairPeriodFrames == 0
            : SopHacksDue || FrameIndex % RulesPairPeriodFrames == RulesPairEmptyListPhaseFrames;
}