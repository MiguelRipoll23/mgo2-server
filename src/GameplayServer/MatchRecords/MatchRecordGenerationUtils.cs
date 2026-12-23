namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The identifier set one round's stream uses. The recorded host plays a round
/// with one set and the next round with the same set a <c>0x800</c> bit along,
/// so the two generations are one bit apart throughout the stream.
/// </summary>
/// <remarks>
/// <para>
/// Measured from the two rounds of <c>mgo2-game1.pcapng</c>. Its first round's
/// run (t+46.4 s, counter 0x8019) carries the operations record <c>0x1a54</c>,
/// the payload <c>0x1ade</c>, the rules-roster record <c>0x0a61</c>, the
/// match-start marker <c>0x5ade</c>, the beat's vitals record <c>0x090c</c> and
/// the item-box group <c>0x1a50</c>/<c>0x1a5a</c>; its second round's run
/// (t+194.0 s, counter 0x9023) carries <c>0x1254</c>, <c>0x12de</c>, <c>0x0261</c>,
/// <c>0x52de</c>, <c>0x010c</c> and the item-box group <c>0x1250</c>/<c>0x125a</c>,
/// each the first round's identifier with bit <see cref="SiblingBit"/> set.
/// </para>
/// <para>
/// <b>The set follows the round, item boxes included.</b> The item-box group is
/// generation-bound like the rest, and the two forms do not mix inside a round:
/// over the 106 s of game1's first round that follow its run the recorded host
/// writes <c>0x1a50</c> and <c>0x1a5a</c> and not one <c>0x1250</c> or
/// <c>0x125a</c>, while its second round writes <c>0x1250</c>/<c>0x125a</c> and
/// none of the first form. game2 is the same across its two rounds — its first
/// is the sibling one, its client having reported <c>0x12de</c>, and carries
/// <c>0x1250</c>/<c>0x125a</c>; its second carries <c>0x1a50</c>/<c>0x1a5a</c>,
/// and its third, the sibling again, carries the sibling pair back.
/// Replaying the group under one pair for every round sends the wrong pair in
/// half of them.
/// </para>
/// <para>
/// The switch is a <em>round</em> boundary, not a join: the second player's
/// records between t+154 s and t+185 s still use the first generation. This
/// file carries the identifiers alone; the second round's extra state group
/// (<c>0x00d9</c>–<c>0x00df</c>), its member-bearing rules body
/// (<c>ff 0f fe fe</c>) and its 25-byte roster entry are the live round's own
/// and are not replayed.
/// </para>
/// </remarks>
/// <param name="Vitals">
/// Beat-frame vitals record identifier: the recorded peer's own, since the
/// record is written under the player's key in the room's player table
/// (<see cref="PlayerVitalsFramesUtils"/>). A beat written to a peer that holds a
/// slot replaces it with that slot's value and leaves this one for a peer whose
/// slot is not registrable yet, so this and the sibling are one room's values and
/// not a rule (<see cref="MatchRecordService"/>).
/// </param>
/// <param name="RulesRoster">Beat-frame rules-roster record identifier.</param>
/// <param name="Operations">
/// Operations stream identifier: the family that carries the round's clock, its
/// state block, its outcome and the kill feed, each told apart by the first byte
/// of its body rather than by its identifier.
/// </param>
/// <param name="OperationsClassBit">The same stream with the payload class bit set.</param>
/// <param name="MatchStartMarker">Record that opens the round.</param>
/// <param name="MatchStartPayload">Payload record inside the run.</param>
/// <param name="ItemBox">First identifier of the beat's item-box group.</param>
/// <param name="ItemBoxState">Second identifier of the beat's item-box group.</param>
/// <param name="JoinState">
/// The join state record: a one-byte record the client sends in the same
/// datagram as its synced-table request, carrying its own lobby slot — and answered
/// by the host with the room's players in a bit mask.
/// </param>
/// <param name="RoomCount">
/// The room's own count: a two-byte record carrying how many players the room
/// holds, written when a peer is answered and again when that count moves
/// (<c>docs/protocol/DATA_PHASE_DELIVERY.md</c> §"The two records a briefing is
/// sent"). Its second byte is the room's    /// population and not its limit, which the lobby's own details settle:
    /// <c>mgo2-game-started-on-briefing</c> joins a room whose <c>0x4313</c> says one
    /// player of a limit of seventeen, and the host writes <c>00 01</c> beside the
    /// join and <c>00 02</c> once a second player arrives.
    /// <para>
    /// <b>The same identifier carries a different four-byte body.</b> A chat macro
    /// is <c>[kind, slot, macro, 0x02]</c> under <c>0x1a58</c>: a client sends kind
    /// <c>0x01</c>, the host broadcasts the same slot and macro as kind <c>0x02</c>,
    /// and macro <c>0x00</c> is idle (<c>sending-chat-macros.pcapng</c>). Only the
    /// two-byte body is the room count; a reader must check the length before
    /// reading the population.
    /// </para>
    /// </param>
/// <param name="ReportedByte">
/// Byte the capture's round start carried — the one the client carried in its
/// synced-table request and the one the run's payload record hands back. It is the
/// recorded host's own round's value; a run written for a report carries that
/// report's byte instead (see <see cref="Next(byte)"/>).
/// </param>
public sealed record MatchRecordGenerationUtils(
    ushort Vitals,
    ushort RulesRoster,
    ushort Operations,
    ushort OperationsClassBit,
    ushort MatchStartMarker,
    ushort MatchStartPayload,
    ushort ItemBox,
    ushort ItemBoxState,
    ushort JoinState,
    ushort RoomCount,
    byte ReportedByte)
{
    /// <summary>The bit one round's identifiers differ from the next round's by.</summary>
    public const ushort SiblingBit = 0x0800;

    /// <summary>
    /// The streams a round opens: the operations stream its run and beat write, and
    /// the two item-box streams its beat inserts into.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>They open together, because the item-box pair is one publication.</b> A group
    /// carries two records under <see cref="ItemBox"/> and one under
    /// <see cref="ItemBoxState"/> for each box, built as one act
    /// (<see cref="ItemBoxFramesUtils.ItemBoxGroup"/>), so the two streams are numbered
    /// from zero in the same breath.
    /// </para>
    /// <para>
    /// <b>Measured on the largest capture</b> (<c>.pcapngs/pcapng2/pcapng2.pcapng</c>:
    /// 526 s, 384 890 datagrams). Its session restarts once, at t+378.03 — <c>0xa50</c>
    /// <c>0x17 → 0x00</c> and <c>0xa54</c> <c>0x01 → 0x00</c> ten milliseconds apart.
    /// <c>0xa5a</c> is absent there because that boundary wrote no item-box state
    /// record: a boundary where a stream is missing is a boundary with no publication
    /// of it, not a stream that keeps counting. The round-end capture pairs them where
    /// both publish — <c>0xa54</c> and <c>0xa5a</c> restart together at t+208.389 of
    /// <c>rounded-ended-by-reaching-tickets-limit.pcapng</c>.
    /// </para>
    /// <para>
    /// <b>Resetting a stream the reference is still counting is worse than resetting
    /// one it is not.</b> The peer holds the value it is waiting on, so a byte taken back
    /// to zero is refused until the stream has turned all the way round to it again —
    /// which is why this is the set read off boundaries that publish a group, and not
    /// every stream a run touches.
    /// </para>
    /// <para>
    /// <b>The rules' objects are the round's too:</b> the two carried targets at
    /// <c>+2</c>/<c>+3</c>, Base's main bases and gauges at <c>+0x11</c>…<c>+0x17</c> of the
    /// operations identifier (<c>Rules.RuleRecordBodiesUtils</c>) open and close with it.
    /// </para>
    /// </remarks>
    public IReadOnlyList<ushort> OpenedStreams =>
    [
        Operations, ItemBox, ItemBoxState,
        .. Enumerable.Range(0x02, 2).Select(step => (ushort)(Operations + step)),
        .. Enumerable.Range(0x11, 7).Select(step => (ushort)(Operations + step)),
    ];

    /// <summary>The streams a report into this set is answered on, which a client opens
    /// at zero each time it enters the set (<see cref="MatchRecordSequenceService.ForgetReports"/>).</summary>
    public IReadOnlyList<ushort> ReportStreams => [MatchStartPayload, ReadyState, RoomCount, .. StageObjects.StageObjectIdentifiersUtils.StreamsOf(Operations)];

    /// <summary>
    /// The first round's set, as the capture's own first run and beat frames
    /// carry it.
    /// </summary>
    public static MatchRecordGenerationUtils First { get; } =
        new(0x090c, 0x0a61, 0x1a54, 0x9a54, 0x5ade, 0x1ade, 0x1a50, 0x1a5a, 0x0a5c, 0x1a58, 0x00);

    /// <summary>
    /// The set the next round uses: every identifier of this one with
    /// <see cref="SiblingBit"/> flipped. The byte a round is opened on is the
    /// reporting client's own, so it stays out of the identifier set and this
    /// keeps whatever byte it already carried.
    /// </summary>
    public MatchRecordGenerationUtils Sibling =>
        new(
            (ushort)(Vitals ^ SiblingBit),
            (ushort)(RulesRoster ^ SiblingBit),
            (ushort)(Operations ^ SiblingBit),
            (ushort)(OperationsClassBit ^ SiblingBit),
            (ushort)(MatchStartMarker ^ SiblingBit),
            (ushort)(MatchStartPayload ^ SiblingBit),
            (ushort)(ItemBox ^ SiblingBit),
            (ushort)(ItemBoxState ^ SiblingBit),
            (ushort)(JoinState ^ SiblingBit),
            (ushort)(RoomCount ^ SiblingBit),
            ReportedByte);

    /// <summary>
    /// The set the next round uses, carrying the byte a client is opening it
    /// with. It is the older per-peer form of <see cref="Sibling"/>; a room that
    /// opens one round for several peers derives the identifiers once and echoes
    /// each report's own byte, so it uses <see cref="Sibling"/> instead.
    /// </summary>
    /// <param name="reported">Byte the client's synced-table request carried.</param>
    /// <returns>The next round's generation.</returns>
    public MatchRecordGenerationUtils Next(byte reported) => Sibling with { ReportedByte = reported };

    /// <summary>
    /// The briefing's player-state record: the payload record
    /// <see cref="ReadyStateDelta"/> bytes along.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Measured once, on a working server's own briefing.</b>
    /// <c>.pcapngs/briefing/working server/working-server-log.pcapng</c> writes
    /// <c>0x1b06</c> beside each of its <c>0x1ade</c> ready-state publications, at
    /// the same fourth byte, eleven times between t+508.7 and t+513.5
    /// (its own capture, `working-server-log.pcapng`). No other capture in
    /// this repository holds the family, so the delta is one measurement and not a
    /// rule; it is written as a delta because the sibling set follows from it
    /// without a second value — <c>0x12de</c> + <c>0x28</c> is <c>0x1306</c>, which
    /// is <c>0x1b06</c> with <see cref="SiblingBit"/> flipped.
    /// </para>
    /// <para>
    /// **[I]** the sibling's record, for that reason: the measurement names the
    /// first set's only. A capture of the other set's briefing is what would
    /// confirm it.
    /// </para>
    /// </remarks>
    public ushort ReadyState => (ushort)(MatchStartPayload + ReadyStateDelta);

    /// <summary>
    /// Distance from a round's payload record to the briefing's player-state
    /// record that travels beside it, as the one capture holding both writes it.
    /// </summary>
    public const ushort ReadyStateDelta = 0x28;

    /// <summary>
    /// The identifiers the briefing's player-state record arrives under: the ready
    /// publication's identifier with the payload class bit, which is the shape a
    /// live client writes its own ready record in — <c>0x9b06 02 &lt;slot&gt;</c>
    /// beside its <c>0x1ade</c> report, measured at t+512.01 of
    /// <c>working-server-log.pcapng</c>.
    /// </summary>
    public static IReadOnlyList<ushort> ReadyStateIdentifiers { get; } =
    [
        First.ReadyState,
        (ushort)(First.ReadyState | PeerAcknowledgementUtils.PayloadClassBit),
        First.Sibling.ReadyState,
        (ushort)(First.Sibling.ReadyState | PeerAcknowledgementUtils.PayloadClassBit),
    ];

    /// <summary>
    /// The identifier set a round plays under when its synced-table request arrived
    /// on this identifier: the generation the reporting client is on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The first round's set is not a function of the round number.</b>
    /// <c>mgo2-game1.pcapng</c> opens its first round under
    /// <see cref="First"/> — the report at t+44.76 s is <c>0x1ade</c> and the
    /// run at t+46.42 s carries <c>0x1a54</c> — while <c>mgo2-game2.pcapng</c>
    /// opens its first under the sibling, its report at t+56.72 s being
    /// <c>0x12de</c> and its run at t+62.18 s carrying <c>0x1254</c>. A room
    /// that opened every first round as <see cref="First"/> would answer that
    /// client's own report with a <c>0x5ade</c> marker where it asked under
    /// <c>0x12de</c>, and would stream the round under a set its client is not
    /// on.
    /// </para>
    /// <para>
    /// The report names the round's set in all five rounds of the two captures
    /// that carry a report, and the eight rounds the two captures open alternate
    /// without a break — game1's five are <c>0x1a54</c>, <c>0x1254</c>,
    /// <c>0x1a54</c>, <c>0x1254</c>, <c>0x1a54</c> (t+46.4 s to t+765.8 s) and
    /// game2's three are <c>0x1254</c>, <c>0x1a54</c>, <c>0x1254</c> — so the
    /// parity is carried from the rounds the client has already played rather
    /// than reset with the match. That is the reading **[I]**; the measurement
/// is that the set a round plays under is the one its own report arrived
/// under, which is what <see cref="OfSyncedTableRequest"/> reads:
/// <see cref="MatchStartRunService"/> takes each round's set from the report that
/// asked for it.
    /// </para>
    /// </remarks>
    /// <param name="identifier">Identifier the report arrived on, class bit included.</param>
    /// <returns>The generation the round the report opens plays under.</returns>
    public static MatchRecordGenerationUtils OfSyncedTableRequest(ushort identifier) =>
        (identifier & ~PeerAcknowledgementUtils.PayloadClassBit) == First.MatchStartPayload
            ? First
            : First.Sibling;

    /// <summary>
    /// The identifiers a synced-table request can arrive under: each round's
    /// payload record, and the same record with the payload-class bit set.
    /// </summary>
    /// <remarks>
    /// Both rounds' sets are listed because the report does not stay on one —
    /// the first round reports under <c>0x1ade</c> and the next under
    /// <c>0x12de</c> — and both plain and class-bit forms because a live client
    /// sends <c>0x9ade</c> (<c>0x1ade | 0x8000</c>) twenty-three times where the
    /// captures show <c>0x1ade</c> alone. Registering the four covers both
    /// observations without guessing which one a given build will send.
    /// </remarks>
    public static IReadOnlyList<ushort> SyncedTableRequestIdentifiers { get; } =
    [
        First.MatchStartPayload,
        (ushort)(First.MatchStartPayload | PeerAcknowledgementUtils.PayloadClassBit),
        First.Next(0).MatchStartPayload,
        (ushort)(First.Next(0).MatchStartPayload | PeerAcknowledgementUtils.PayloadClassBit),
    ];

    /// <summary>
    /// The identifiers the operations stream arrives under: each round's own
    /// record, and the same record with the payload class bit set.
    /// </summary>
    /// <remarks>
    /// The stream carries the round clock, the state block, the kill feed and a
    /// client's briefing report, and it switches between the two rounds' sets as
    /// they succeed each other. Both forms of both sets are listed so a handler
    /// bound to the stream reads whichever one a peer is writing on.
    /// </remarks>
    public static IReadOnlyList<ushort> OperationsIdentifiers { get; } =
    [
        First.Operations,
        First.OperationsClassBit,
        First.Sibling.Operations,
        First.Sibling.OperationsClassBit,
    ];

    /// <summary>
    /// Identifiers that carry both the room count and a four-byte chat macro.
    /// </summary>
    /// <remarks>
    /// <b>The body length tells them apart.</b> A two-byte <c>00 &lt;count&gt;</c>
    /// body is the room count; a four-byte
    /// <c>[kind, slot, macro, 0x02]</c> body is a chat macro
    /// (<see cref="ChatMacroBodiesUtils"/>). Both round generations are listed,
    /// and both class-bit forms with them: the first macro of
    /// <c>sending-chat-macros.pcapng</c> arrives under <c>0x1a58</c> and every
    /// later one under <c>0x9a58</c>. A handler registered on the base alone
    /// answers the first and never sees the rest.
    /// </remarks>
    public static IReadOnlyList<ushort> ChatMacroIdentifiers { get; } =
    [
        First.RoomCount,
        (ushort)(First.RoomCount | PeerAcknowledgementUtils.PayloadClassBit),
        First.Sibling.RoomCount,
        (ushort)(First.Sibling.RoomCount | PeerAcknowledgementUtils.PayloadClassBit),
    ];


    /// <summary>
    /// Whether a record identifier is one a client's synced-table request arrives
    /// under.
    /// </summary>
    /// <remarks>
/// Read by the registration that binds the report to its handler, which
/// recognises it and opens the round the captures show it opening
/// (<see cref="MatchStartRunService"/>) — see
/// <c>docs/protocol/DATA_PHASE_DELIVERY.md</c>.
    /// </remarks>
    /// <param name="identifier">Record identifier to test.</param>
    /// <returns><c>true</c> when the identifier is one a report arrives under.</returns>
    public static bool IsSyncedTableRequestIdentifier(ushort identifier) =>
        SyncedTableRequestIdentifiers.Contains(identifier);

    /// <summary>
    /// The identifiers the join state record arrives under: the same four shapes
    /// the synced-table request itself does, on its own identifier.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The record is a one byte the client sends in the same datagram as its
    /// report — <c>0x0a5c 14</c> beside <c>0x1ade e1 14</c>, <c>0x025c 01</c>
    /// beside <c>0x12de e1 01</c> — and the byte is the reporting player's own
    /// lobby slot, which the slot the run's payload echoes agrees with in every
    /// report of both captures. **[V]** the pairing; **[I]** the slot reading.
    /// </para>
    /// <para>
    /// <b>The host answers it with the room's players.</b> Four bytes under
    /// class 6, whose first is a bit set that grows as the room's players
    /// report: <c>mgo2-game-started-on-briefing</c> answers <c>02</c>, then
    /// <c>06</c>, <c>0e</c> and <c>1e</c> as its four players report, and
    /// <c>mgo2-game-joined-when-red-team-then-briefing</c> answers <c>2a</c>
    /// — bits 1, 3 and 5, the slots its three reporting players hold. The answer
    /// is therefore the room's own set rather than an echo of the record's byte,
    /// and it is rewritten whenever the set changes. **[V]** the growth; **[I]**
    /// the bits as slots.
    /// </para>
    /// <para>
    /// <b>Both identifiers decompose to the same stream.</b> The replay parser
    /// reads a record's low eleven bits as its stream and names that family:
    /// <c>0x254</c> the operations stream (the round clock <c>0x1a54</c> and its
    /// sibling <c>0x1254</c>), <c>0x250</c>/<c>0x25a</c> the world objects, and
    /// <c>0x261</c> the rules (which is why <c>0x0a61</c> and <c>0x0261</c> are
    /// one pair). The companion's two identifiers are <c>0x25c</c> under both —
    /// the <c>0x0800</c> bit is the round's generation, exactly as it is on the
    /// report. The parser has no branch for <c>0x25c</c>, so it names no
    /// operation on it. **[U]** what it means.
    /// </para>
    /// <para>
    /// A whole-value scan of <c>MGO2.ELF</c> finds no site constructing either
    /// identifier: the record ids are read from a table rather than built as
    /// immediates, so the sender cannot be found that way. The three
    /// <c>li … 0x25c</c> sites that do exist (<c>0x000a3e44</c>,
    /// <c>0x000a412c</c>, <c>0x000a4e5c</c>) are byte-identical argument
    /// setups for one call — <c>r6 = 0</c>, <c>r7 = 0xff</c>, <c>r4 = 0x25c</c>,
    /// <c>r5 = 0</c>, <c>bl 0x2792f8</c> — and 0xff beside 0x25c is a render
    /// setup, not a record id.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<ushort> JoinStateIdentifiers { get; } =
    [
        First.JoinState,
        (ushort)(First.JoinState | PeerAcknowledgementUtils.PayloadClassBit),
        First.Next(0).JoinState,
        (ushort)(First.Next(0).JoinState | PeerAcknowledgementUtils.PayloadClassBit),
    ];
}
