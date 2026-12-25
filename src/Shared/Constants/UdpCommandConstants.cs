namespace Mgo2Server.Shared.Constants;

/// <summary>
/// Message types carried in the content region of a peer-to-peer frame.
/// </summary>
public static class UdpCommandConstants
{
    /// <summary>Handshake message; also the base of the reliable class.</summary>
    public const ushort Handshake = 0x1000;

    /// <summary>
    /// Zero-length record a client sends when it leaves the game: the last thing
    /// it writes before it goes quiet.
    /// </summary>
    /// <remarks>
    /// <b>It is the only notice a departure gets, and the room waits thirty
    /// seconds for it today.</b> <c>player-leaves-game-at-briefing-t-45.pcapng</c>
    /// holds the whole departure: the client is in its briefing, writes
    /// <c>00 01</c> with no body at t+29.147, and sends nothing after it — one copy
    /// of the type in the capture, and the last record of the flow. The reap
    /// window is measured for a peer that is still there and loading (30 s), so a
    /// player who has said it is leaving keeps a roster entry, a briefing state and
    /// a session for the whole of it, and cannot rejoin until it expires.
    /// </remarks>
    public const ushort LeaveGame = 0x0001;

    /// <summary>
    /// The value a host writes in the ordinal's place of <see cref="LeaveGame"/> when an
    /// event game is over. A client that reads it returns to the lobby with no error;
    /// <c>0x01</c> from the host raises error <c>0x2005</c> instead.
    /// </summary>
    public const byte EventGameEndedValue = 0x09;

    /// <summary>
    /// The same leave notice with the <c>0x8000</c> class bit set, which is how a client
    /// leaving mid-round writes it.
    /// </summary>
    /// <remarks>
    /// <b>Relaying it ends the game for everyone else.</b> The wire type is a twelve-bit
    /// id plus flag-derived class bits (<c>flags &amp; 0x20</c> → <c>0x8000</c>), so this
    /// is id 1 like <see cref="LeaveGame"/>, not a record of the <c>0x1001</c> exchange. On
    /// 2026-12-08 a joiner leaving mid-round wrote it with no body; this host had no handler
    /// for <c>0x8001</c> and forwarded it to the other player. That client reads everything
    /// it receives as coming from its host, files the notice on the supervisor's leave key
    /// (<c>Supervisor_OnHostClosedSession</c>, <c>0x0077E510</c>: error <c>0x2005</c>), and
    /// dropped out with "the host has ended the game".
    /// </remarks>
    public const ushort LeaveGameCompressed = 0x8001;

    /// <summary>
    /// Keep-alive message mirrored back to the peer. It is id 0 in the
    /// keep-alive class: the serializer builds a wire type from a twelve-bit
    /// id plus flag-derived class bits, so this value is `0 | 0x5000`.
    /// </summary>
    public const ushort KeepAlive = 0x5000;

    /// <summary>
    /// The room's record exchange: every record whose body opens with the
    /// family's version byte, and whose own kind byte at <c>0x03</c> selects what
    /// the client's stage object does with it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The identifier names a family, not a player profile.</b> A client sends
    /// its own roster entry under it, which is the one body that is a profile —
    /// the joining peer's name, character and clan. The host writes the same
    /// identifier for the team and occupancy arrays, the close pair, the stage's
    /// objective points, the spawn points and the scoreboard, and each of those is
    /// a different <see cref="Mgo2Server.Shared.Types.RoomRecordKind"/> consumed by
    /// a different node of the client's stage object
    /// (<c>docs/analysis/roster-record-kinds.md</c> §§3–4). The kind byte is the
    /// sub-command; the identifier is only the exchange it travels in.
    /// </para>
    /// <para>
    /// The exchange is answered under its owner's tag: a joiner opens with
    /// <see cref="JoinRequest"/> and the host writes its answers under this one,
    /// because <c>0x8000</c> is the bit a client sets on its own records. The
    /// profile itself is read by <c>PlayerProfileRecordParseUtils</c> and written
    /// by <c>PlayerProfileRecordUtility</c>, both of which name the kind
    /// <see cref="Mgo2Server.Shared.Types.RoomRecordKind.RosterEntry"/> body they
    /// handle rather than the whole family.
    /// </para>
    /// </remarks>
    public const ushort RoomRecord = 0x1001;

    /// <summary>
    /// Join request the joiner opens the exchange with. It carries the same
    /// player record as <see cref="PlayerProfile"/> under a different tag, and
    /// it is the one a live console actually sends first (hdr 0x8003, 149-byte
    /// body opening with 0x02). §6.4 describes the roster record that answers
    /// it, not this one. The recorded host also sends its own roster entry under
    /// this tag, so it is both what a joiner opens with and what a host answers
    /// its own entry with.
    /// </summary>
    public const ushort JoinRequest = 0x9001;

    /// <summary>
    /// Zero-length record the recorded host puts at the head of its roster
    /// answer, ahead of its own entry and the joining players'.
    /// </summary>
    /// <remarks>
    /// The live capture puts this type first in every roster frame, and shows
    /// it arriving from a peer 481 times over a round with a fourth byte that
    /// climbs monotonically to 194 rather than resetting. What it says is
    /// **[U]**, and in particular it is <em>not</em> the acknowledgement: its
    /// identifier never varies, so it names no sequence to acknowledge. See
    /// docs/protocol/UDP_GAME_CAPTURE.md §3. It is sent at the head of a roster
    /// because the live server sends it there and this server does not invent
    /// records a peer never wrote, not because its meaning is known, and it is
    /// not answered when it arrives.
    /// </remarks>
    public const ushort RosterHead = 0x5001;

    /// <summary>
    /// One-byte in-game control record. The live host writes nearly all of them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The capture holds 181 of these, <b>176 from the server to the client</b>
    /// and 5 the other way, so this is predominantly a record the host emits
    /// rather than one it only receives. Two go out inside the post-join burst,
    /// with bodies <c>0x24</c> and <c>0x02</c>.
    /// </para>
    /// <para>
    /// The body is a small counter rather than an identifier — sixteen distinct
    /// values across the round — and it arrives with the same fourth-byte
    /// counter <see cref="RosterHead"/> carries. What any of them *means* is
    /// **[U]**. The server recognises the type so it is not logged as an unknown
    /// command, and an inbound one is not answered: answering a record this
    /// server cannot read is how <c>0x43CA</c>/<c>0x43CB</c> and <c>0x4442</c>
    /// went wrong in this project.
    /// </para>
    /// </remarks>
    public const ushort InGameControl = 0xd001;

    /// <summary>
    /// Join-probe record the client sends on reconnection attempts after a
    /// stalled join. Carried in both the keep-alive class (0x5000) and the
    /// in-game control class (0xd000) with the same twelve-bit id, on the
    /// second and third handshake attempts of a join that the server answered
    /// but the client did not accept.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The type is recognised rather than dropped as an unknown command, because
    /// dropping it leaves the rest of the frame's messages unprocessed and
    /// because the recorded host answers every record the client sends. What the
    /// body — when present — means is **[U]**, and the server does not answer:
    /// answering a record this server cannot read is how <c>0x43CA</c>/<c>0x43CB</c>
    /// and <c>0x4442</c> went wrong.
    /// </para>
    /// </remarks>
    public const ushort JoinProbe = 0x0709;

    /// <summary>
    /// Slot state transfer: the class byte names a slot state (slot key + 1), the
    /// body is a 21-byte presence map over that state's 164 fields and the bytes of
    /// each field it sets.
    /// </summary>
    /// <remarks>
    /// Only the host sends it, and every captured copy (3325) sets field 150 alone:
    /// the slot's link quality, 0–100. The client's reader is
    /// <c>apply_state_transfer_record</c> (<c>0x27E8B0</c>); the body is built by
    /// <c>SlotLinkQualityBodiesUtils</c> in the gameplay server.
    /// </remarks>
    public const ushort SlotStateTransfer = 0x0002;

    /// <summary>Reliable-class base: an acknowledgement of frame sequence N travels as this value ORed with N.</summary>
    public const ushort AcknowledgementClass = 0x1000;

    /// <summary>
    /// Mask applied to the acknowledged frame sequence, and the width of the
    /// field an acknowledgement can actually name.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An acknowledgement is a one-byte record whose type is
    /// <c>0x1000 | (sequence &amp; 0x0fff)</c>. The frame header's own counter is
    /// <b>sixteen</b> bits wide (<see cref="Mgo2Server.Shared.Utils.FrameCounterUtility"/>), so the two
    /// widths do not agree and an acknowledgement
    /// cannot identify every frame: sequence <c>1</c> also names sequences 4 097,
    /// 8 193, 12 289 and 16 385.
    /// </para>
    /// <para>
    /// This is not a defect in the reading. In a live round the outbound counter
    /// reached 18 665 — four full wrap cycles past the twelve-bit field — and
    /// every acknowledgement in the round named sequence <c>1</c>, with the
    /// server itself sending none. See docs/protocol/UDP_GAME_CAPTURE.md §3.
    /// </para>
    /// </remarks>
    public const ushort AcknowledgementIdentifierMask = 0x0fff;

    /// <summary>Size of the frame header in bytes.</summary>
    public const int HeaderSize = 2;

    /// <summary>Size of the frame tail digest in bytes.</summary>
    public const int TailSize = 10;

    /// <summary>Size of a message header in bytes: type, length and flags.</summary>
    public const int MessageHeaderSize = 4;

    /// <summary>Total frame overhead added around the content region.</summary>
    public const int FrameOverhead = HeaderSize + TailSize;

    /// <summary>
    /// Largest peer-to-peer datagram a peer accepts, header and digest included.
    /// </summary>
    /// <remarks>
    /// <b>A datagram past this size is dropped whole, and every record on it with
    /// it.</b> Measured on the working host's ten-minute capture: across 23 820
    /// datagrams the largest is exactly 512 bytes on the wire and the largest
    /// content region exactly 500, which is this value less <see cref="FrameOverhead"/>,
    /// and the host spreads a roster run over several frames to stay inside it.
    /// This host of 2026-11-10 wrote twenty-three records as one 1 402-byte
    /// datagram and the client answered none of them, while answering every
    /// frame before it — see <see cref="MaximumContentSize"/>.
    /// </remarks>
    public const int MaximumDatagramSize = 0x200;

    /// <summary>
    /// Largest content region a datagram carries: <see cref="MaximumDatagramSize"/>
    /// less the frame's own header and tail digest.
    /// </summary>
    public const int MaximumContentSize = MaximumDatagramSize - FrameOverhead;

    /// <summary>
    /// Header bit a compressed frame toggles.
    /// </summary>
    /// <remarks>
    /// <b>A toggle, not a flag beside a fifteen-bit counter.</b> The counter is sixteen
    /// bits; <c>build_p2p_frame</c> (<c>0x264c78</c>) XORs this bit into the header of a
    /// compressed frame, and <c>decode_p2p_datagram</c> (<c>0x2666c8</c>) reads it as set
    /// only when the header is <c>0x4000</c> or more away from the counter it expects.
    /// A round's counter stays below <c>0x8000</c>, which is why the capture reads as if
    /// the bit were a fixed flag (docs/protocol/UDP_GAME_CAPTURE.md §2); a session
    /// longer than 32 768 frames does not. See <see cref="Mgo2Server.Shared.Utils.FrameCounterUtility"/>.
    /// </remarks>
    public const ushort CompressionMarker = 0x8000;

    /// <summary>
    /// The counter bits the frame cipher's keystream reads.
    /// </summary>
    /// <remarks>
    /// Both the image's encoder and decoder seed the chain from
    /// <c>(header &amp; 0x7fff) * 0x5d588b65 + 1</c>, so bit 15 never reaches the
    /// keystream. It is not the counter's width: that is sixteen bits
    /// (<see cref="Mgo2Server.Shared.Utils.FrameCounterUtility"/>).
    /// </remarks>
    public const ushort CounterMask = 0x7fff;

    /// <summary>
    /// Boundary between the game's own tick traffic and this host's session
    /// records, used to decide what is relayed and what is answered.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>This is not the codec's framing rule any more.</b>
    /// <c>MessageCodecUtility.ReadBodyLength</c> reads the identifier's class bits
    /// (<c>RecordClassBits.Sequenced</c> and <c>RecordClassBits.ExtendedLength</c>),
    /// because the threshold is wrong for records it would step one byte too far through:
    /// on thirty working captures (354 455 frames, 408 identifiers, 2 854 346 records)
    /// eighteen identifiers at or above this value carry no <c>0x10</c> bit — 0x889f,
    /// 0x88e5, 0x8859, 0x8863 and fourteen others — and 0x68bd and 0xe702 declare the
    /// sixteen-bit length, which a threshold cannot express.
    /// </para>
    /// <para>
    /// The value is kept for the gameplay decisions that partition the same way: the
    /// relay branch in <c>GameplayServerService.FrameDispatch</c> and the acknowledgement
    /// rule in <c>PeerAcknowledgementUtils</c>. It was established from a live
    /// dedicated-server game (docs/protocol/UDP_GAME_CAPTURE.md §2): reading every length
    /// as a body length walks 291 of 19018 frames to their last byte, reading every length
    /// as body+1 walks 17423, and partitioning on this threshold walks 18728.
    /// </para>
    /// </remarks>
    public const int TickRecordThreshold = 0x1000;

    /// <summary>Body of an acknowledgement message.</summary>
    public static ReadOnlySpan<byte> AcknowledgementBody => [0x00];

    /// <summary>Value of the send-attempt field on a first acknowledgement.</summary>
    public const byte AcknowledgementFirstAttempt = 1;

    /// <summary>Ring buffer size of the LZSS decompressor.</summary>
    public const int LzssRingSize = 0x200;

    /// <summary>Maximum output size of the LZSS decompressor.</summary>
    public const int LzssMaximumOutput = 0x800;

    /// <summary>Wire type of the acknowledgement covering the frame with sequence <paramref name="sequence"/>.</summary>
    /// <param name="sequence">Sequence of the acknowledged frame.</param>
    public static ushort AcknowledgementTypeOf(ushort sequence) =>
        (ushort)(AcknowledgementClass | (sequence & AcknowledgementIdentifierMask));
}
