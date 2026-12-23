namespace Mgo2Server.Shared.Types;

/// <summary>
/// The operation an operations-stream body carries, in the body's first byte.
/// </summary>
/// <remarks>
/// <para>
/// <b>The stream is told apart by its opcode, not by its identifier.</b> Every operations
/// record travels under the same identifier pair (<c>0x1a54</c> and its <c>0x800</c>
/// sibling, <c>0x1254</c>), so the identifier says nothing about the body: the first byte
/// does. The mapping is the replay parser's, measured over its replays
/// (<c>docs/analysis/replay-console/rpdt.js</c>, "operation opcodes"), and the bodies are
/// mapped in <c>docs/protocol/RPDT_REPLAY_RECORDS.md</c>.
/// </para>
/// <para>
/// <b>Which of these this host writes, and which it only reads.</b> A dedicated host
/// writes <see cref="StateBlock"/>, <see cref="RoundClock"/>, <see cref="StateWrite"/>,
/// <see cref="RoundOver"/>, <see cref="BriefingCountdown"/> and
/// <see cref="OwnerIdentifier"/>; a client writes <see cref="KillFeed"/> and
/// <see cref="BriefingReady"/>. <see cref="ObjectiveFeed"/>, <see cref="SlotRecord"/>,
/// <see cref="RaceGoal"/> and <see cref="Rating"/> are the parser's readings of
/// records this host has no measured body for, so they are named here and written
/// nowhere — the capture's own rounds carry them.
/// </para>
/// <para>
/// <b>Seven more come from the image and the captures rather than from the parser.</b>
/// <see cref="PointsAward"/> and <see cref="VoteYes"/> have their bodies read out of the
/// builders that write them (<c>0x7548F0</c>, <c>0x754A90</c>); <see cref="VoteBegin"/>
/// and <see cref="VoteEnd"/> are the host's vote records, and
/// <see cref="TwoBytePair"/> an opcode the image builds and no capture carries;
/// <see cref="JoinerRecord"/> and <see cref="JoinerTail"/> are the joiner's own, identical
/// in all eleven captures that carry them. The reading is
/// <c>docs/analysis/supervisor-opcode-builders.md</c>.
/// </para>
/// </remarks>
public enum OperationsOpcode : byte
{
    /// <summary>
    /// The round's state block: eighty-nine state bytes behind the opcode, two of which
    /// are the round's and the match's result.
    /// </summary>
    StateBlock = 0x00,

    /// <summary>The round's clock, a little-endian count of 125 ms units.</summary>
    RoundClock = 0x01,

    /// <summary>
    /// A write into the state block: the offset, the count and the values, so
    /// <c>02 02 01 02</c> is "state[2] = 2".
    /// </summary>
    StateWrite = 0x02,


    /// <summary>
    /// The objective feed: a two-byte body naming the slot that took or lost an
    /// objective. The parser reads it; this host does not write it.
    /// </summary>
    ObjectiveFeed = 0x04,

    /// <summary>
    /// A body naming one player's slot whose meaning is **[U]** — the parser keeps it
    /// so it can be tested and names nothing.
    /// </summary>
    SlotRecord = 0x05,

    /// <summary>
    /// The host's answer to a Base player's request for its side's destabilizer, <c>1e</c>:
    /// <c>0a &lt;slot | granted &lt;&lt; 7&gt;</c>.
    /// </summary>
    ItemRequestAnswer = 0x0a,

    /// <summary>
    /// The host starts a room vote: <c>07 &lt;kind&gt; &lt;slot&gt; &lt;value&gt;</c>, read by
    /// <c>Vote_Begin</c> (<c>0x778688</c>) on every peer. The slot asked for the vote and the
    /// value is the kind's: the slot to kick, or the team asked for (<c>0xfe</c> spectator).
    /// The vote shows a 15-second countdown the host writes into the state block. The request is <see cref="VoteRequest"/>.
    /// </summary>
    VoteBegin = 0x07,

    /// <summary>
    /// The host ends a room vote: <c>08 &lt;yes&gt; &lt;no&gt;</c>, each count clamped to a byte.
    /// Every peer decides the outcome from the counts (<c>Vote_End</c>, <c>0x777F10</c>): a kick
    /// passes when yes is more than twice no, any other kind when yes is more than no.
    /// </summary>
    VoteEnd = 0x08,

    /// <summary>The kill feed: the killer's slot and the victim's, three bytes in all.</summary>
    KillFeed = 0x09,

    /// <summary>
    /// The briefing's countdown: the seconds left, the room's ready set and two zeros.
    /// A briefing writes this where a round writes <see cref="RoundClock"/>.
    /// </summary>
    BriefingCountdown = 0x0b,

    /// <summary>
    /// The end of a round, with the verdict that ended it. The image's
    /// <c>P2P_PublishOpcode0E</c> (<c>0x754F18</c>) dispatches script event
    /// <c>0x160023</c> with the byte. That call belongs to a client host's own
    /// stage scripts; this dedicated host does not send the record, and the
    /// reference ticket-limit and swap-spawn captures have none. The codes are
    /// <see cref="MatchRecords.MatchRoundOverBodiesUtils"/>.
    /// </summary>
    RoundOver = 0x0e,

    /// <summary>
    /// A two-byte record naming the writer's owner: the low byte of the four-byte
    /// owner identifier the client keeps at slot-state offset <c>0x128</c>.
    /// </summary>
    /// <remarks>
    /// <b>The builder and its only caller name the byte.</b>
    /// <c>P2P_PublishOpcode0F</c> (<c>0x754710</c>) appends the opcode and one
    /// single-byte argument; its only caller, <c>0x7A2F90</c>, passes the first
    /// word at <c>+0x128</c> of the entry <c>0x27B9F8</c> returns — the writer's
    /// own — truncated to that low byte. The word at <c>0x128</c> is the one
    /// <c>P2P_PublishPlayerRecord</c> (<c>0x2753C8</c>) writes from record
    /// <c>+0x0C</c> and compares across the room's entries to find the ones that
    /// share an owner, so the byte groups a peer's slots. The caller publishes it
    /// immediately before the two 24-byte per-slot tables on channels <c>0x85</c>
    /// and <c>0x86</c>. The replay parser's table still has no entry for the
    /// opcode, which is why its bodies stayed unnamed there.
    /// </remarks>
    OwnerIdentifier = 0x0f,

    /// <summary>
    /// A two-argument record, <c>11 a b</c>, built at <c>0x754570</c>; no capture carries one.
    /// </summary>
    /// <remarks>
    /// <b>The opcode exists in the image and the corpus's <c>11 …</c> bodies are not it.</b>
    /// The fifteen-byte bodies a low-byte filter reports on the operations identifier travel
    /// on <c>0x0854</c>, another player's **damage** slot — five below its position record,
    /// the role the replay grammar gives <c>VID_DAMAGE</c> — and are a damage payload
    /// (<c>docs/analysis/supervisor-opcode-builders.md</c> §3).
    /// </remarks>
    TwoBytePair = 0x11,

    /// <summary>
    /// A Race goal: the team's flags, the goal it now has and the spawn point it uses.
    /// The parser maps it; this host does not write it.
    /// </summary>
    RaceGoal = 0x12,

    /// <summary>
    /// One row of the per-player rating: an array of signed sixteens behind the count.
    /// The parser maps it; this host does not write it.
    /// </summary>
    Rating = 0x13,

    /// <summary>
    /// A peer's yes ballot in a room vote: <c>1b &lt;own slot&gt;</c> (<c>Vote_Cast</c>,
    /// <c>0x778428</c>, through the builder <c>0x754A90</c>). <c>0x1c</c> is the no ballot.
    /// Only the host reads it.
    /// </summary>
    VoteYes = 0x1b,

    /// <summary>A peer's no ballot in a room vote: <c>1c &lt;own slot&gt;</c>.</summary>
    VoteNo = 0x1c,

    /// <summary>
    /// A peer asks the host for a room vote: <c>1a &lt;kind&gt; &lt;own slot&gt; &lt;value&gt;</c>
    /// (<c>Vote_Request</c>, <c>0x77A938</c>). The host answers with <see cref="VoteBegin"/>.
    /// </summary>
    VoteRequest = 0x1a,

    /// <summary>
    /// A player's briefing state: the opcode, its slot and the state, so
    /// <c>1f 05 01</c> is slot 5 going ready.
    /// </summary>
    BriefingReady = 0x1f,

    /// <summary>
    /// The joiner's own block: five seven-byte records <c>1d slot index a b 00 00</c> whose
    /// index runs <c>0</c> to <c>4</c>, sent when the player enters its round's stream.
    /// </summary>
    /// <remarks>
    /// <b>Its bodies are the same in every capture, whatever the player.</b> Index <c>0</c>
    /// carries <c>01 03</c>, index <c>1</c> carries <c>02 01</c> and the three behind are
    /// zero, over eleven captures, four players and four stages — so the block states the
    /// client's own record set and not anything about the match. What each index means is
    /// **[U]**: the client's state table stops at <c>0x19</c> and the parser has no entry
    /// (<c>docs/protocol/STATE_VECTOR.md</c> §1, <c>udp-record-dispatch.md</c> §3.6).
    /// </remarks>
    JoinerRecord = 0x1d,

    /// <summary>
    /// The joiner's own twenty-two-byte record, sent with <see cref="JoinerRecord"/>:
    /// its slot and eighteen bytes that do not change across the captures.
    /// </summary>
    JoinerTail = 0x22,

    /// <summary>
    /// A points award: <c>26 &lt;slot&gt; &lt;signed amount&gt;</c>. The named slot adds the amount
    /// to its own total (capped at 65535) and shows it (<c>Points_ApplyAward</c>,
    /// <c>0x744208</c>), and only while the round's rule flag 2 is set. A host that receives one
    /// about another slot forwards it. That these are Drebin points is an inference.
    /// </summary>
    PointsAward = 0x26,
}
