using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The fourth byte of a session record: one counter per twelve-bit identifier,
/// handed out to the writers as the records are written.
/// </summary>
/// <remarks>
/// <para>
/// <b>The counter belongs to the identifier's low twelve bits, and the class bits
/// do not get counters of their own.</b> Measured on <c>mgo2-game1</c>'s host flow
/// with <c>tools/udp_session_records.py</c>: the records one frame writes under
/// <c>0x9001</c> and <c>0x1001</c> take consecutive values — <c>0x9001</c> takes
/// <c>0x07</c> and the four <c>0x1001</c> records take <c>0x08 09 0a 0b</c> at
/// t+44.747, and a frame at t+5.019 takes <c>0xd001</c> <c>01</c>, <c>0x9001</c>
/// <c>03</c> and three <c>0x1001</c> <c>04 05 06</c> — and over the session the
/// id-<c>1</c> family (<c>0x1001</c>, <c>0x5001</c>, <c>0x9001</c>, <c>0xd001</c>)
/// writes 576 records whose fourth bytes take 193 distinct values spanning
/// <c>00</c>–<c>c9</c> with nine holes in <c>01</c>–<c>c9</c> and 475 of 575
/// ascending steps. Four private counters would number each stream <c>00 01 02 …</c>
/// and leave the other three's values unwritten
/// (<c>docs/analysis/replay-findings.md</c> §5.7).
/// </para>
/// <para>
/// <b>A record's fourth byte is a sequence byte only where the identifier is a
/// session record.</b> A tick record — an identifier below <c>0x1000</c>, the
/// state blob <c>0x0002</c>, the vitals <c>0x090c</c>, the rules pair
/// <c>0x0a61</c> — carries its attribute class in that byte and takes no value
/// here; a caller that stamped one would be writing a class the client reads.
/// The countdown and the join publication read the same rule from the other
/// side, which is why neither takes a counter: they are the operations clock and
/// the payload record, and their fourth bytes are a clock and a per-player place.
/// </para>
/// <para>
/// <b>What is keyed, and for how long.</b> A stream is keyed by the identifier's
/// low twelve bits. The room's own exchange (id <c>0x001</c>) counts for the
/// current room: the join's records, its burst, the round's arrays and the
/// controls the beat and the sparse phase insert are one ascending sequence.
/// It is never cleared, because the reference host keeps counting across a room
/// that empties and rejoins. A round's operations stream is keyed by its own generation's
/// id and is restarted where the round opens, because the recorded host's run
/// opens the operations stream on <c>00 01 02</c> and its beat's clocks go on
/// from <c>03</c> (game1's round-1 run and beat, in
/// <c>docs/analysis/replay-findings.md</c> §5.7).
/// </para>
/// <para>
/// The two generations sit a <c>0x800</c> bit apart, and that bit is <em>inside</em>
/// the twelve keyed bits: <c>0x1a54</c> is id <c>0xa54</c> and <c>0x1254</c> is id
/// <c>0x254</c>. So a room that alternates its rounds between the two sets numbers
/// each set from where that set was left, which is what the captures show and is
/// why the restart at a round's open is a restart of one generation's stream and
/// not of both.
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class MatchRecordSequenceService(ILogger<MatchRecordSequenceService> logger)
{
    /// <summary>
    /// Bits of an identifier that key its stream: the low twelve. The class bits
    /// (<c>0x1000</c>, <c>0x4000</c>, <c>0x8000</c>) are above them.
    /// </summary>
    public const ushort IdentifierMask = 0x0FFF;

    private readonly Dictionary<ushort, byte> nextOrdinals = [];
    private readonly Dictionary<ushort, int> epochs = [];
    private readonly Dictionary<ushort, int> generationEpochs = [];

    /// <summary>The streams this host restarts one by one, in both sets.</summary>
    private static readonly HashSet<ushort> RestartedStreams =
    [
        .. new[] { MatchRecordGenerationUtils.First, MatchRecordGenerationUtils.First.Sibling }
            .SelectMany(generation => generation.OpenedStreams.Concat(generation.ReportStreams))
            .Select(StreamOf),
    ];

    /// <summary>
    /// How many times a stream has been forgotten, so a session numbering the stream
    /// for itself knows when the room restarted it.
    /// </summary>
    /// <param name="identifier">Identifier the stream's records travel under.</param>
    /// <returns>The stream's restart count.</returns>
    public int EpochOf(ushort identifier)
    {
        return epochs.GetValueOrDefault(StreamOf(identifier));
    }

    /// <summary>
    /// How many times the stream of a relayed record has been restarted.
    /// </summary>
    /// <remarks>
    /// A stream this host also writes keeps the count of <see cref="EpochOf"/>, so the two
    /// kinds of record share one sequence. Any other is one only the clients know: they
    /// create its channel again with every round of its set
    /// (<c>P2P_SetChannelGeneration</c>, <c>0x262960</c>), so it restarts when the set does.
    /// </remarks>
    /// <param name="identifier">Identifier the relayed record travels under.</param>
    /// <returns>The stream's restart count.</returns>
    public int RelayEpochOf(ushort identifier) =>
        RestartedStreams.Contains(StreamOf(identifier))
            ? EpochOf(identifier)
            : generationEpochs.GetValueOrDefault(GenerationOf(identifier));

    private static ushort GenerationOf(ushort identifier) =>
        (ushort)(identifier & MatchRecordGenerationUtils.SiblingBit);

    /// <summary>
    /// The stream an identifier's records are numbered on: its low twelve bits.
    /// </summary>
    /// <param name="identifier">Identifier a record travels under.</param>
    /// <returns>The key its counter is held under.</returns>
    public static ushort StreamOf(ushort identifier) => (ushort)(identifier & IdentifierMask);

    /// <summary>
    /// Takes the fourth byte the next record of an identifier's stream carries,
    /// and advances the stream past it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// There is a take and no way to read a value without taking one, as in
    /// <see cref="Rooms.RoomRosterService"/>: a caller that read the counter and
    /// then wrote would write a value the record before it has already taken.
    /// </para>
    /// <para>
    /// <b>The turn at <c>0xff → 0x00</c> is a plain wrap, with no repeat in front of
    /// it.</b> A repeat looks like the way across and does the opposite: the client takes
    /// an <c>0xff</c> only while it expects one — the reader compares the record's byte
    /// to the stream's expected byte for equality — so a second repeat is refused and the
    /// stream stops, and a guard that hands the repeat out again without clearing itself
    /// emits <c>0xff</c> for the rest of the session.
    /// `docs/analysis/ordinal-turn-repeat-deadlock.md` has the reader and the run that
    /// measured it.
    /// </para>
    /// </remarks>
    /// <param name="identifier">Identifier the record travels under.</param>
    /// <returns>The fourth byte the record takes.</returns>
    public byte Take(ushort identifier)
    {
        var stream = StreamOf(identifier);
        nextOrdinals.TryGetValue(stream, out var value);
        nextOrdinals[stream] = unchecked((byte)(value + 1));
        return value;
    }

    /// <summary>
    /// Takes the next values of an identifier's stream, in order, for a caller
    /// about to write several records under it.
    /// </summary>
    /// <param name="identifier">Identifier the records travel under.</param>
    /// <param name="count">How many records the caller is about to write.</param>
    /// <returns>The values, in the order the records take them.</returns>
    public byte[] Take(ushort identifier, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var values = new byte[count];
        for (var index = 0; index < count; index++)
        {
            values[index] = Take(identifier);
        }

        return values;
    }

    /// <summary>
    /// Opens a stream at zero, and only one that has not handed a value out yet.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Called where the recorded host opens a stream of its own rather than continuing
    /// one — a round opening its operations stream on the values its run takes, a
    /// briefing opening the clock its peers are sent, or an empty room starting a fresh
    /// roster exchange for its next join.
    /// </para>
    /// <para>
    /// <b>A stream already counting is left counting, and that guard is not an
    /// optimisation.</b> The peer's expectation only ever advances: it takes a stream's
    /// records one after another and has no way to be told to go back
    /// (<c>read_queued_p2p_message</c> drops on a mismatch). Measured on
    /// <c>myserver.pcapng</c> — where this method rewound streams a live client was still
    /// reading — the operations stream <c>0xa54</c> runs <c>00 01 02 03 02 03 03 01</c>,
    /// only 14.3% of whose steps are +1, and <c>0x250</c> runs
    /// <c>00 01 02 03 04 05 01 02</c> at 76.5% against the working capture's 98.2%. Every
    /// value written after such a rewind is refused until the byte-wide counter comes
    /// round again. A round that genuinely wants a fresh stream gets one from its
    /// generation's identifier, whose low twelve bits differ and whose expectation on the
    /// peer therefore starts at zero without this call.
    /// </para>
    /// </remarks>
    /// <param name="identifier">Identifier whose stream is opened at zero.</param>
    public void Restart(ushort identifier)
    {
        var stream = StreamOf(identifier);
        if (nextOrdinals.ContainsKey(stream))
        {
            logger.LogDebug(
                "The 0x{Stream:x3} record stream is already at 0x{Value:x2}; it keeps counting, because "
                + "the peer's expectation cannot be rewound",
                stream,
                nextOrdinals[stream]);
            return;
        }

        logger.LogDebug(
            "The 0x{Stream:x3} record stream opens; its first record takes 0x00",
            stream);
    }

    /// <summary>
    /// Restarts the streams a round opens, so each of them takes zero next.
    /// </summary>
    /// <remarks>
    /// <b>The set restarts together, which is what the working host does.</b>
    /// <see cref="MatchRecordGenerationUtils.OpenedStreams"/> is the operations stream
    /// and the two item-box streams. Restarting only the operations stream leaves the
    /// item boxes counting the previous round's values into this one, and a peer that
    /// reads them by stream has no way to be told which round a value belongs to.
    /// </remarks>
    /// <param name="generation">The set the round or briefing opens.</param>
    public void Restart(MatchRecordGenerationUtils generation)
    {
        ArgumentNullException.ThrowIfNull(generation);
        foreach (var identifier in generation.OpenedStreams)
        {
            Restart(identifier);
        }
    }

    /// <summary>
    /// Drops a generation's own streams so the round that opens them starts at
    /// <c>0x00</c>, whatever the briefing or the sibling round left them at.
    /// </summary>
    /// <remarks>
    /// <b>A round's streams do rewind at its open: the peer's handle for the round is
    /// new, so its expectation is zero.</b> <c>rounded-ended-by-reaching-tickets-limit</c>
    /// runs the item-box stream <c>0x1250</c> through <c>0x00</c>…<c>0x17</c> in round 1
    /// and opens round 2 with <c>0x00</c> again at t+97.960, and the round-2 run's
    /// <c>0x1254</c> starts at <c>0x00</c> at t+99.364. A counter kept counting because
    /// the stream was already known writes <c>0x12</c>… while the peer waits for
    /// <c>0x00</c>, and the round's opening set is refused with everything behind it —
    /// the 2026-11-28 01:16 live session, whose stream <c>0xa50</c> the client never
    /// took past <c>0x11</c>. The roster is not one of these streams and keeps counting
    /// across the boundary (<c>0x33</c>…<c>0x43</c> in the same capture).
    /// </remarks>
    /// <param name="generation">Generation whose streams the round opens.</param>
    public void Forget(MatchRecordGenerationUtils generation)
    {
        ArgumentNullException.ThrowIfNull(generation);
        var set = GenerationOf(generation.Operations);
        generationEpochs[set] = generationEpochs.GetValueOrDefault(set) + 1;
        foreach (var identifier in generation.OpenedStreams)
        {
            Forget(identifier);
        }
    }

    /// <summary>
    /// Drops the streams a set's reports are answered on, so the next entry into
    /// that set answers its first report at <c>0x00</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The client opens these again every time it enters the set, and so must the
    /// host.</b> The reference answers the stage-end briefing's report with
    /// <c>0x1ade e0 02</c> at fourth byte <c>00</c> (t+211.359 of
    /// <c>rounded-ended-by-reaching-tickets-limit</c>), though it had already
    /// written <c>0x1ade</c> <c>00</c> in the first briefing (t+15.975). The live run
    /// of 2026-12-05 15:28 answered round 2's report at <c>0x1ade/04</c>, the count
    /// its first briefing had left; the client acknowledged it, never took it, and
    /// re-sent its report every second for the rest of the game, where round 1's
    /// report, answered at <c>0x12de/00</c>, was sent once.
    /// </para>
    /// <para>
    /// <b>Called when the set is about to be entered and not while it is read.</b> A
    /// round's close forgets its sibling's streams, because the next round or briefing
    /// is entered there; the client is still on the closed round's set while its
    /// screens run, and that set is left counting.
    /// </para>
    /// </remarks>
    /// <param name="generation">Set whose report streams are forgotten.</param>
    public void ForgetReports(MatchRecordGenerationUtils generation)
    {
        ArgumentNullException.ThrowIfNull(generation);
        foreach (var identifier in generation.ReportStreams)
        {
            Forget(identifier);
        }
    }

    /// <summary>
    /// Drops a stream's counter, because the room it belonged to has emptied.
    /// </summary>
    /// <remarks>
    /// <b>Only an empty room may forget a stream.</b> The expectation a value is
    /// compared against lives on the peer that read it, so dropping a stream a peer
    /// is still reading hands that peer a value it has already passed. With every
    /// member gone there is no such peer, and the next join opens the exchange at
    /// zero rather than continuing a count nobody is waiting on.
    /// </remarks>
    /// <param name="identifier">Identifier whose stream is forgotten.</param>
    public void Forget(ushort identifier)
    {
        var stream = StreamOf(identifier);
        nextOrdinals.Remove(stream);
        epochs[stream] = epochs.GetValueOrDefault(stream) + 1;

        logger.LogDebug(
            "The 0x{Stream:x3} record stream is forgotten; the next room opens it at 0x00",
            stream);
    }

    /// <summary>
    /// Opens a stream at a value, when nothing has taken from it yet.
    /// </summary>
    /// <remarks>
    /// <b>A stream already in use keeps counting.</b> The roster opens the room's
    /// exchange at the value the join's own records leave behind
    /// (<see cref="Rooms.RoomRosterService.Register"/>), which is a seed of a
    /// stream nothing has written yet. A second player's registration seeds the
    /// same stream again, and there the seed must not take the counter backwards:
    /// by then the join's run, the burst and possibly a round's controls have taken
    /// values from it, and a counter moved back would hand a peer a number its
    /// stream has already carried.
    /// </remarks>
    /// <param name="identifier">Identifier whose stream is opened.</param>
    /// <param name="value">Value its next record should take.</param>
    /// <summary>
    /// Forgets every stream, so the next room opens each one at <c>0x00</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Only for a room no session is reading any more.</b> A live reader must never
    /// see a stream go backwards (<c>docs/analysis/stream-sequencing.md</c>, D5): the
    /// reference counts straight on across a room that empties and fills under the
    /// same session. A client that has left has no reader left to protect, and the
    /// one that comes back is a new session that expects every stream from
    /// <c>0x00</c>, the way its first join had it.
    /// </para>
    /// <para>
    /// <b>Measured on a live rejoin, 2026-11-30 18:45–18:47.</b> The client left
    /// (<c>0x0001</c>) mid-round and joined again with a new counter base; the room's
    /// streams carried on at <c>0x09</c> and <c>0x12</c>, and the client sat on its
    /// briefing for good, where the same streams opened at <c>0x00</c> on its first
    /// join and the round ran.
    /// </para>
    /// </remarks>
    public void Reset()
    {
        nextOrdinals.Clear();
        foreach (var stream in epochs.Keys.ToList())
        {
            epochs[stream]++;
        }

        logger.LogDebug("Every record stream is forgotten; the next room opens each at 0x00");
    }

    public void Seed(ushort identifier, byte value)
    {
        var stream = StreamOf(identifier);
        if (nextOrdinals.ContainsKey(stream))
        {
            logger.LogDebug(
                "The 0x{Stream:x3} record stream is already at 0x{Value:x2}; the seed of 0x{Seed:x2} "
                + "is left alone so no value is handed out twice",
                stream,
                nextOrdinals[stream],
                value);
            return;
        }

        nextOrdinals[stream] = value;
    }
}
