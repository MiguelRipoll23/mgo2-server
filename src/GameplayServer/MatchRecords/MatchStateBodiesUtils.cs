namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The operations state block — the body that carries a round's state rather than
/// its roster — as measured from the solo window of <c>mgo2-game1.pcapng</c>. The
/// <c>0x0002</c> slot state transfer is <see cref="SlotLinkQualityBodiesUtils"/>.
/// </summary>
/// <remarks>
/// Split out of <see cref="MatchRecordBodiesUtils"/> so neither file exceeds the
/// repository's size limit. The body is built here and consumed there; the
/// field names and offsets are the replay parser's, mapped in
/// <c>docs/protocol/RPDT_REPLAY_RECORDS.md</c>.
/// </remarks>
public static class MatchStateBodiesUtils
{
    /// <summary>Length of the state vector the state block's opcode introduces.</summary>
    public const int StateVectorLength = 89;

    /// <summary>Length of an operations state block: the opcode and the vector.</summary>
    public const int StateBlockLength = 1 + StateVectorLength;

    /// <summary>
    /// Result the round ended on: 2 for raw team 0, 3 for raw team 2, 1 for a
    /// draw and 6 for no result.
    /// </summary>
    public const int StateRoundResultIndex = 2;

    /// <summary>Result of the last round, in the same coding as <see cref="StateRoundResultIndex"/>.</summary>
    public const int StateLastRoundResultIndex = 3;

    /// <summary>
    /// The twenty-four a capture carries in the seven bytes at
    /// <see cref="StateSecondCountdownIndex"/> and
    /// <c>state[45..48]</c>. Two of the seven are constants of the layout; this
    /// one is at an offset a capture moves, so it is written here.
    /// </summary>
    /// <remarks>Twenty-four is the room's session slot count
    /// (<c>RoomRosterService.SessionSlotCount</c>, the table the client's lookup
    /// <c>0x26d5a8</c> walks); see <c>docs/protocol/STATE_VECTOR.md</c> §5.</remarks>
    public const byte StateSessionSlotCount = 0x18;

    /// <summary>
    /// The 0xfe the four bytes at <c>state[53..56]</c> carry, and which the
    /// destabilizer coding also reads as "lost". Nothing on this channel moves
    /// them, so nothing on this channel names them either.
    /// </summary>
    public const byte StateSentinel = 0xfe;

    /// <summary>
    /// The briefing's seconds limit at <c>state[57..60]</c>.
    /// </summary>
    /// <remarks>
    /// <b>The limit, not the run's length.</b> A working server writes 0x3c (60)
    /// here in five of six captures and 0x28 (40) in the sixth, and in the one
    /// that runs a thirty-minute round it writes it across <c>state[57..84]</c>
    /// rather than four bytes — so the length is a property of the room and the
    /// limit is not. Whether the byte is exactly a seconds count is <b>[U]</b>.
    /// </remarks>
    public const byte BriefingSecondsLimit = 0x3c;

    /// <summary>First offset of the briefing seconds limit this host writes with <see cref="BriefingSecondsLimit"/>.</summary>
    public const int BriefingSecondsLimitFirstIndex = 57;

    /// <summary>Last offset of the four-byte briefing seconds limit, matching a capture of a seven-minute room.</summary>
    public const int BriefingSecondsLimitLastIndex = 60;

    /// <summary>
    /// The twenty-four at <c>state[44]</c>, the offset just before the
    /// twenty-four run. A capture moves it to 1 and sets the briefing seconds
    /// limit to forty in the same room, so the two are read together and neither is
    /// written as a constant of the layout.
    /// </summary>
    public const int StateSecondCountdownIndex = 44;

    /// <summary>First of the two objective-holder bytes the parser reads.</summary>
    public const int StateObjectiveHolderFirstIndex = 40;

    /// <summary>Second of the two objective-holder bytes the parser reads.</summary>
    public const int StateObjectiveHolderSecondIndex = 41;

    /// <summary>First of the two capture-clock bytes, which only the Capture mode reads.</summary>
    public const int StateCaptureClockFirstIndex = 42;

    /// <summary>Second of the two capture-clock bytes.</summary>
    public const int StateCaptureClockSecondIndex = 43;

    /// <summary>Low byte of the round clock the state vector carries, in 125 ms units.</summary>
    public const int StateClockLowIndex = 87;

    /// <summary>High byte of the round clock the state vector carries.</summary>
    public const int StateClockHighIndex = 88;

    /// <summary>
    /// Value the two objective holders and the two capture clocks carry while
    /// nothing has claimed them: <c>0xff</c>, the parser's <c>HOLDER_NONE</c>, which
    /// a live working server writes. `briefing-then-solo-game` had <c>0x1e</c> —
    /// slot 30 of a 24-slot table, naming nobody.
    /// </summary>
    public const byte StateUnclaimed = 0xff;

    /// <summary>
    /// Value a state field carries before the host writes it, which the parser
    /// reads as nothing written.
    /// </summary>
    public const byte StateUnwritten = 0xff;

    /// <summary>
    /// The runs of <see cref="StateVectorLength"/> bytes that carry one value in
    /// every capture of a working server and in every round of each.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Forty-nine of the eighty-nine bytes are constants of the layout, not
    /// facts about a match.</b> Measured over the six captures of a working
    /// dedicated server — <c>mgo2-game1/2/3</c>,
    /// <c>mgo2-game-started-on-briefing</c>,
    /// <c>mgo2-game-started-team-selection-selected-blue-then-game</c> and
    /// <c>mgo2-game-joined-when-red-team-then-briefing</c> — these runs hold one
    /// value in all six, in each capture's opening vector and through every round
    /// of it. They are written as runs rather than kept as one recorded blob,
    /// because a byte that has never moved in six matches is not the recording of
    /// one of them. The measurement is <c>tools/udp_state_vector.py</c> and the
    /// reading is <c>docs/protocol/STATE_VECTOR.md</c>.
    /// </para>
    /// <para>
    /// What the runs do <b>not</b> claim is what any of them means. The sevens
    /// twenty-fours and the four sixties are the values every capture carries,
    /// not a length or a duration read out of them; nothing on this channel names
    /// them, and this host has no better source for them than the captures do.
    /// </para>
    /// </remarks>
    private static (int Offset, int Length, byte Value)[] ConstantRuns =>
    [
        // state[5..10], behind the three result bytes and before the pair the
        // survival replays move at state[11..13].
        (5, 6, 0x00),
        // state[14..37], the long zero run up to the first twenty-four.
        (14, 24, 0x00),
        // state[38..39], twenty-four.
        (38, 2, StateSessionSlotCount),
        // state[45..48], the other five twenty-fours.
        (45, 4, StateSessionSlotCount),
        // state[49..52], zero again, between the twenty-fours and the sentinels.
        (49, 4, 0x00),
        // state[53..56], the sentinel run — the same byte the destabilizer coding
        // reads as "lost", and never moved by any capture of a working server.
        (53, 4, StateSentinel),
        // state[61..85], the twenty-five zero bytes behind the sixty briefing seconds limit.
        (61, 25, 0x00),
        // state[86], the last unnamed byte before the clock.
        (86, 1, StateUnwritten),
    ];

    /// <summary>
    /// The operations state block the match-start run carries: the state opcode,
    /// then the state vector with the fields this host knows written into it — the
    /// two results, the two objective holders, the two capture clocks, the
    /// briefing seconds limit and the round clock.
    /// </summary>
    /// <remarks>
    /// The reference run's body opens `00 00 00 ff 00`: the opcode, then
    /// <c>state[0..1]</c>, then the round's result at <c>state[2]</c> as the
    /// sentinel and the match's at <c>state[3]</c> as zero — in every capture of a
    /// working server (`docs/protocol/STATE_VECTOR.md` §3). The opcode is the
    /// body's first byte and not the vector's, so the sentinel is <c>state[2]</c>;
    /// counting it into the vector put the sentinel on the match's result and a
    /// zero round result in front of it, which faded a joining client's map out and
    /// back in before its briefing (live session of 2026-12-16). Both are written
    /// together when a round decides the match
    /// (<see cref="MatchRecordBodiesUtils.StateMatchResultIndex"/>).
    /// </remarks>
    /// <param name="stateOpcode">Opcode the operations stream uses for its state block.</param>
    /// <param name="roundClockUnits">Round clock the vector carries, in 125 ms units.</param>
    /// <returns>The record body.</returns>
    public static byte[] MatchStartStateBlock(byte stateOpcode, int roundClockUnits)
    {
        var vector = new byte[StateVectorLength];
        foreach (var (offset, length, value) in ConstantRuns)
        {
            Array.Fill(vector, value, offset, length);
        }

        vector[StateRoundResultIndex] = StateUnwritten;
        vector[StateLastRoundResultIndex] = 0;
        vector[StateObjectiveHolderFirstIndex] = StateUnclaimed;
        vector[StateObjectiveHolderSecondIndex] = StateUnclaimed;
        vector[StateCaptureClockFirstIndex] = StateUnclaimed;
        vector[StateCaptureClockSecondIndex] = StateUnclaimed;
        vector[StateSecondCountdownIndex] = StateSessionSlotCount;
        for (var index = BriefingSecondsLimitFirstIndex; index <= BriefingSecondsLimitLastIndex; index++)
        {
            vector[index] = BriefingSecondsLimit;
        }

        vector[StateClockLowIndex] = (byte)(roundClockUnits & 0xff);
        vector[StateClockHighIndex] = (byte)((roundClockUnits >> 8) & 0xff);
        return [stateOpcode, .. vector];
    }

    /// <summary>
    /// Offset the round's opening state write starts at: <c>0x2a</c>, which is
    /// <see cref="StateObjectiveHolderFirstIndex"/> in the write's own frame.
    /// </summary>
    public const int RoundStartStateOffset = 0x2a;

    /// <summary>Number of values it carries: the two holders and two clocks, four.</summary>
    public const int RoundStartStateCount = 4;

    /// <summary>
    /// The state write a round's open carries: the two objective holders and the two
    /// capture clocks, all four still unclaimed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Measured at the open and nowhere else.</b> <c>briefing-then-solo-game</c>
    /// writes <c>02 2a 04 1e 1e 1e 1e</c> at t+146.007, 1.62 s before the run that
    /// opens the round at t+147.650, and writes no <c>0x02</c> record at all
    /// through the briefing before it.
    /// </para>
    /// <para>
    /// <b>The offset counts from the state base, two bytes before the block's own
    /// vector.</b> The port's builder appends the count bytes at
    /// <c>[this+0x84] + offset</c> (<c>0x101ef999</c>–<c>0x101efa0b</c>) while the
    /// <c>0x00</c> builder reads its vector from <c>[this+0x84] + 2</c>
    /// (<c>0x101f0b41</c>–<c>0x101f0b63</c>); the captures agree, because the write
    /// at <c>0x28</c> in <c>failed-memoryviolation</c> moved exactly
    /// <c>state[38..39]</c> of the next block (t+77.235 against t+82.229). So
    /// <c>0x2a</c> names <c>state[40]</c>, and the four bytes are the two objective
    /// holders and the two capture clocks — the same four bytes
    /// <see cref="MatchStartStateBlock"/> seeds with <see cref="StateUnclaimed"/>.
    /// </para>
    /// </remarks>
    /// <returns>The record body.</returns>
    public static byte[] RoundStartStateWrite()
    {
        var values = new byte[RoundStartStateCount];
        Array.Fill(values, StateUnclaimed);
        return MatchRecordBodiesUtils.StateWrite(RoundStartStateOffset, values);
    }
}
