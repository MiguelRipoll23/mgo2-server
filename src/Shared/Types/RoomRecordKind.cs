namespace Mgo2Server.Shared.Types;

/// <summary>
/// The kind byte at offset <c>0x03</c> of a <c>0x1001</c> / <c>0x9001</c> record: which of
/// the client's stage object nodes consumes the record's payload.
/// </summary>
/// <remarks>
/// <para>
/// The client's handler for the family (<c>0x282D80</c> in <c>MGO2.ELF</c>) reads the byte
/// and uses it to index a node table on the stage object, handing each record's payload to
/// that node's first vtable slot — so the kind is the record's <em>type</em>, not a
/// sub-type of a roster entry. A roster entry is kind <see cref="RosterEntry"/> and the
/// four shapes beside it are the stage's own records. The mapping is
/// <c>docs/analysis/roster-record-kinds.md</c> §§3–4 and the lengths each kind was measured
/// at are <c>docs/protocol/UDP_COMMANDS.md</c>, "Kinds <c>0x01</c>–<c>0x04</c>".
/// </para>
/// <para>
/// <b>The header is the node's.</b> After the version byte the client reads a sixteen-bit
/// payload length, the kind, a sixteen-bit node id and a phase byte
/// (<c>P2P_RoomRecord_Dispatch</c>). A host-made node's id is the kind's running counter in
/// its low byte and the owner's slot in its high byte (<c>P2P_RoomRecord_AllocateNode</c>,
/// <c>0x282C88</c>), which is why a joining player's entry reads <c>0xe2 + index</c> at
/// <c>0x04</c>. Phase <c>0</c> creates the node from the payload, <c>1</c> and <c>2</c> give an
/// existing node the new id in their two payload bytes (<c>1</c> also opens a run), and
/// <c>3</c> closes the run (<c>0x282F30</c>, the host's sender).
/// </para>
/// <para>
/// <b>Kinds 1 and 2 are areas.</b> Both payloads are an index, one or three bytes of settings,
/// a packed centre (three signed 21-bit values in eight bytes, <c>0x7505B0</c>), a sixteen-bit
/// yaw and a counted outline of packed points. A <see cref="BaseArea"/> builds a type
/// <c>0xC2</c> object (<c>0x73F3D8</c>) whose gauge travels on <c>0x267 + index</c> — the Base
/// mode gauge — and a <see cref="TeamArea"/> a type <c>0xC1</c> one (<c>0x7427C0</c>) on
/// <c>0x265 + index</c>.
/// </para>
/// </remarks>
public enum RoomRecordKind : byte
{
    /// <summary>A roster entry, or the close that ends the run: the player's own record.</summary>
    RosterEntry = 0x00,

    /// <summary>
    /// One of Base mode's bases: index, <c>0x26</c>, the outline kind (<c>3</c>), the starting
    /// owner, the centre, the yaw, and the outline's points. Read by <c>0x78A3D0</c>; the base's
    /// gauge is <c>0x1A67 + index</c>.
    /// </summary>
    BaseArea = 0x01,

    /// <summary>
    /// One of the stage's two team areas: index, the outline kind (<c>2</c> a centre alone,
    /// <c>3</c> a four-point outline), the centre, the yaw and the outline's points. Read by
    /// <c>0x78AF50</c>. Every match-start run ends with the pair.
    /// </summary>
    TeamArea = 0x02,

    /// <summary>
    /// One objective point of the round's stage: a tag carrying the mode's task and the
    /// point's index, the point twice, and a sixteen-bit tail. A rule that places no target
    /// is written none — see <c>CustomPointUtils</c> and <c>docs/analysis/custom-points.md</c>.
    /// </summary>
    CustomPoint = 0x03,

    /// <summary>
    /// One respawn point per player slot: the slot (twice), the team, a sixteen-bit
    /// direction and three thirty-two-bit coordinates, then an action byte. The client's
    /// setter is <c>PL_NetSetRespawn</c>, and the supervisor fills it from
    /// <c>SV_GetInitialPosDir</c>, which lifts y by 800.
    /// </summary>
    RespawnPoint = 0x04,
}
