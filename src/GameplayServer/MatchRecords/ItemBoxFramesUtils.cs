namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The item-box group the dedicated host appends to its beat frame, behind the
/// rules pair, as measured
/// from the solo window of <c>mgo2-game1.pcapng</c>. Split out of
/// <see cref="MatchRecordFramesUtils"/> so neither file exceeds the repository's
/// size limit; the bodies are <see cref="ItemBoxRecordBodiesUtils"/>'.
/// </summary>
public static class ItemBoxFramesUtils
{
    /// <summary>
    /// Beat frames between one item-box group and the next: eight, measured. The
    /// solo window carries the group in 38 frames and all but four of the gaps
    /// between them are eight frames (0.26 s), with the group's content rotating
    /// between the two boxes' state and the round's spawn bodies.
    /// </summary>
    public const int ItemBoxPeriodFrames = 8;

    /// <summary>
    /// Offset of the first item-box group within its period: the group first
    /// appears six frames (0.2 s) after the match-start run.
    /// </summary>
    public const int ItemBoxPhaseFrames = 6;

    /// <summary>
    /// Records a settling group writes under
    /// <see cref="MatchRecordGenerationUtils.ItemBox"/>: the two boxes' filler
    /// pair.
    /// </summary>
    public const int ItemBoxRecords = 2;

    /// <summary>
    /// Item-box groups a fresh briefing's run writes: three, the first in the run's
    /// own datagram and the next two in datagrams of their own.
    /// </summary>
    /// <remarks>
    /// <c>mgo2-game-started-on-briefing</c> t+58.255 carries the first group at the
    /// end of its run and the next two in the frames immediately behind it — the
    /// same capture second — under the ordinals <c>0</c>/<c>1</c>, <c>2</c>/<c>3</c>
    /// and <c>4</c>/<c>5</c>, and its repeat two seconds later goes on from <c>6</c>.
    /// All three carry the filler pair, because a room that has started no round has
    /// spawned no box.
    /// </remarks>
    public const int BriefingGroupCount = 3;

    /// <summary>
    /// Item-box groups a fresh briefing writes after its run and its repeat:
    /// thirty, one every <see cref="BriefingContinuationPeriodMilliseconds"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The group does not stop with the repeat.</b> A fresh briefing's run is
    /// followed by a stretch in which the pair keeps going at the beat's own
    /// spacing: `mgo2-started-briefing-then-solo-game` writes its run at t+57.626
    /// and the pair at t+59.993, t+62.244, t+64.71, t+65.04 and t+67.37 — 61
    /// records, thirty groups, 7.9 s — and nothing of it afterwards for the rest of
    /// its briefing; `mgo2-game-started-on-briefing` writes its run at t+58.25 and
    /// the pair through t+65.12, then not again until another player reports.
    /// </para>
    /// <para>
    /// <b>The client answers every record of it, which is what makes the silence
    /// ours measurable.</b> It acknowledges one <c>0x5250</c>/<c>0x525a</c> per
    /// record received: 164 of each over the same window of
    /// `mgo2-game-started-on-briefing`, against this host's twelve in each — the
    /// run's three groups and its repeat's — after which its client goes quiet on
    /// that exchange for the whole briefing (`myserver28`, t+59.21 to t+60.97).
    /// </para>
    /// <para>
    /// What the stretch is not: a cadence of the briefing. It follows a run and
    /// not the room's tick, and the same captures write none of it in the quiet
    /// middle of a briefing — `mgo2-game-started-on-briefing` t+70 to t+110 holds
    /// no item-box record at all. The round's own opener keeps its measured ten
    /// seconds (<see cref="BeatFramePlan.ItemBoxOpeningFrames"/>), which is the
    /// same window seen from the round's side.
    /// </para>
    /// </remarks>
    public const int BriefingContinuationGroups = 30;

    /// <summary>
    /// Spacing of those groups: <see cref="ItemBoxPeriodFrames"/> beat frames,
    /// which is 264 ms at the beat's measured 33 ms frame.
    /// </summary>
    public const int BriefingContinuationPeriodMilliseconds =
        ItemBoxPeriodFrames * MatchRecordFramesUtils.FramePeriodMilliseconds;

    /// <summary>
    /// Records the group writes under
    /// <see cref="MatchRecordGenerationUtils.ItemBoxState"/>: one per box.
    /// </summary>
    public const int ItemBoxStateRecords = 2;

    /// <summary>
    /// Groups the round opens with, one per box, each carrying that box's own
    /// event rather than the filler pair.
    /// </summary>
    public const int OpeningEventGroups = ItemBoxRecordBodiesUtils.OpeningEventCount;

    /// <summary>
    /// Which group of the round a beat frame carries: 0 for the round's first
    /// group, 1 for the next, and so on. The capture writes one group per
    /// <see cref="ItemBoxPeriodFrames"/> frames, so the group's ordinal is the
    /// frame's, divided.
    /// </summary>
    /// <param name="frameIndex">Beat frames written in the round so far.</param>
    /// <returns>The group's ordinal within the round, from zero.</returns>
    public static int GroupIndex(int frameIndex) =>
        (frameIndex - ItemBoxPhaseFrames) / ItemBoxPeriodFrames;

    /// <summary>
    /// Records a group writes under
    /// <see cref="MatchRecordGenerationUtils.ItemBox"/>: the four the opening
    /// events carry, and the filler pair for every group after them.
    /// </summary>
    /// <param name="groupIndex">Group's ordinal within the round, from zero.</param>
    /// <param name="setsOutBoxes">
    /// Whether the round's stage sets out boxes; a stage that sets out none writes the
    /// filler pair from its first group on.
    /// </param>
    /// <returns>Records this group writes under that identifier.</returns>
    public static int ItemBoxRecordsFor(int groupIndex, bool setsOutBoxes = true) =>
        setsOutBoxes && groupIndex < OpeningEventGroups
            ? ItemBoxRecordBodiesUtils.ItemBoxEventRecords
            : ItemBoxRecords;

    /// <summary>
    /// The item-box records a round's opening run carries at its tail.
    /// </summary>
    /// <remarks>
    /// <b>Four, and they are the first box's event head and item.</b>
    /// `briefing-then-solo-game`'s round ends its run with
    /// <c>0x1a50 00 74 01 00 00 00</c>, <c>0x1a50 01 8c 00 01 00 00</c> and the
    /// two six-byte state bodies (t+147.650), which are the first two records of
    /// <see cref="ItemBoxRecordBodiesUtils.ItemBoxEvent"/>'s first event and the
    /// filler pair — the event's other two records went out 2 s earlier, and the
    /// second box's event is the next group's. A run that carried none told the
    /// client nothing about the boxes the round had spawned, and a run that carried
    /// the whole six-record group is not what the capture writes.
    /// </remarks>
    /// <param name="generation">Identifier set of the round being opened.</param>
    /// <param name="itemBoxSequence">
    /// Fourth byte of the first record under <see cref="MatchRecordGenerationUtils.ItemBox"/>;
    /// each later record of the pair carries the next value.
    /// </param>
    /// <param name="itemBoxStateSequence">
    /// Fourth byte of the first record under <see cref="MatchRecordGenerationUtils.ItemBoxState"/>.
    /// </param>
    /// <param name="setsOutBoxes">
    /// Whether the round's stage sets out boxes. A stage that sets out none writes the
    /// filler pair where the first box's head and item would be, the same two records
    /// a briefing's run carries, so the counters advance as they do on every stage.
    /// </param>
    /// <returns>The records of the run's tail, in the captured order.</returns>
    public static List<MatchRecordFramesUtils.RecordMessage> RunOpeningGroup(
        MatchRecordGenerationUtils generation,
        byte itemBoxSequence,
        byte itemBoxStateSequence,
        bool setsOutBoxes = true)
    {
        var records = new List<MatchRecordFramesUtils.RecordMessage>(4);

        for (var index = 0; index < OpeningEventRunRecords; index++)
        {
            records.Add(new(
                generation.ItemBox,
                setsOutBoxes
                    ? ItemBoxRecordBodiesUtils.ItemBoxEventPreamble(0, index)
                    : ItemBoxRecordBodiesUtils.ItemBoxState((byte)index),
                (byte)(itemBoxSequence + index)));
        }

        for (var index = 0; index < ItemBoxStateRecords; index++)
        {
            records.Add(new(
                generation.ItemBoxState,
                ItemBoxRecordBodiesUtils.ItemBoxState((byte)index),
                (byte)(itemBoxStateSequence + index)));
        }

        return records;
    }

    /// <summary>
    /// Records of the opening event a round's run carries: the head and the item,
    /// the event's other two following in the group behind it.
    /// </summary>
    public const int OpeningEventRunRecords = 2;

    /// <summary>
    /// The item-box group: the round's boxes under its first item-box identifier
    /// and the filler pair under its second.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The two identifiers come from the round's own generation rather than
    /// from <see cref="ItemBoxRecordBodiesUtils"/>, because the group is
    /// generation-bound: a round played under the sibling set writes
    /// <c>0x1250</c>/<c>0x125a</c> where the first round writes
    /// <c>0x1a50</c>/<c>0x1a5a</c>, and a round uses one pair only. game1 shows
    /// it from both ends — 106 s of its first round carry the first pair and no
    /// sibling form, its second carries the sibling pair and none of the
    /// first — and game2 the same way round, its client having opened that
    /// capture's first round with a <c>0x12de</c> report.
    /// </para>
    /// <para>
    /// <b>The group numbers its records, one sequence per identifier.</b> Its
    /// fourth byte is the stream's own counter, not a constant: the recorded host
    /// stamps the two <c>0x1a50</c> records and the two <c>0x1a5a</c> records with
    /// successive values, and each family's counter climbs with every group it
    /// writes. game1's first group carries <c>0x1a50</c> under <c>0</c> and
    /// <c>1</c> and <c>0x1a5a</c> under <c>0</c> and <c>1</c>, the next under
    /// <c>2</c>, <c>3</c> and <c>2</c>, <c>3</c>, and so on to <c>0x37</c>. It is
    /// what the client keys its answer on — the live client answers
    /// <c>0x5a50</c> with the same fourth byte it received, one answer per
    /// sequence — so a group that pins the byte to zero hands the client one
    /// record it can accept and a rank of duplicates behind it, and the family's
    /// window never drains. That is the shape a live client went black under.
    /// </para>
    /// <para>
    /// <b>The round's first two groups are the boxes' own events, not the
    /// filler.</b> A box is created by an event of four records — its head, its
    /// item, its position and the event's tail — and the six-byte filler pair is
    /// only the statement that a box is still there. The recorded host writes its
    /// two boxes' events in the round's first two groups (0.2 s and 0.46 s after
    /// the run) and the filler alone every group after that, so the group's
    /// content turns over once the round is open: the first two carry four
    /// <see cref="MatchRecordGenerationUtils.ItemBox"/> records each and the rest
    /// carry two, while the second identifier's pair does not change. Writing the
    /// filler from the first group on tells the client about boxes it was never
    /// told exist.
    /// </para>
    /// </remarks>
    /// <param name="generation">Identifier set of the round being played.</param>
    /// <param name="groupIndex">
    /// Group's ordinal within the round, from zero, from
    /// <see cref="GroupIndex"/>.
    /// </param>
    /// <param name="itemBoxSequence">
    /// Fourth byte of the group's first <see cref="MatchRecordGenerationUtils.ItemBox"/>
    /// record; each later record of the group carries the next value.
    /// </param>
    /// <param name="itemBoxStateSequence">
    /// Fourth byte of the group's first <see cref="MatchRecordGenerationUtils.ItemBoxState"/>
    /// record; the second carries the next value.
    /// </param>
    /// <param name="placement">
    /// Where the round's boxes stand, which the opening events' position records
    /// state; <c>null</c> when the group carries no event — a group past them, or any
    /// group of a stage that sets out no box — and so the filler alone.
    /// </param>
    /// <returns>The records of the group, in the captured order.</returns>
    public static List<MatchRecordFramesUtils.RecordMessage> ItemBoxGroup(
        MatchRecordGenerationUtils generation,
        int groupIndex,
        byte itemBoxSequence,
        byte itemBoxStateSequence,
        Match.ItemBoxPlacement? placement = null)
    {
        var itemBoxRecords = ItemBoxRecordsFor(groupIndex, placement is not null);
        var records = new List<MatchRecordFramesUtils.RecordMessage>(
            itemBoxRecords + ItemBoxStateRecords);

        var openingEvent = placement is not null && groupIndex < OpeningEventGroups
            ? groupIndex
            : -1;

        for (var index = 0; index < itemBoxRecords; index++)
        {
            records.Add(new(
                generation.ItemBox,
                openingEvent >= 0
                    ? ItemBoxRecordBodiesUtils.ItemBoxEvent(openingEvent, index, placement!.Value)
                    : ItemBoxRecordBodiesUtils.ItemBoxState((byte)index),
                (byte)(itemBoxSequence + index)));
        }

        for (var index = 0; index < ItemBoxStateRecords; index++)
        {
            records.Add(new(
                generation.ItemBoxState,
                ItemBoxRecordBodiesUtils.ItemBoxState((byte)index),
                (byte)(itemBoxStateSequence + index)));
        }

        return records;
    }
}
