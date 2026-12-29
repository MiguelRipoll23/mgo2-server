namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// The twenty-four-byte settings header the recorded host writes for a player in
/// the answer to a request to be placed in the room.
/// </summary>
/// <remarks>
/// <para>
/// <b>What it is.</b> The settings payload type (<c>0x0b</c>, the byte the burst's
/// rotation and loadout records open with), the player's slot, and then a
/// <b>state transfer</b> of that player's own slot state: a twenty-one-byte
/// presence map and the single byte of the one field whose bit is set.
/// `mgo2-game-started-on-briefing` t+93.127, `mgo2-game2` t+78.987 and
/// `mgo2-started-on-solo-game` t+101.405 write <c>0b SS 02 00 …</c> as the last
/// record of the answer.
/// </para>
/// <para>
/// <b><c>SS</c> is the player's key plus one</b>, the slot byte the burst's loadout
/// records carry (<see cref="LoadoutBodiesUtils"/>) and not the raw table key the
/// entry writes: `started-on-solo-game`'s request is answered for the player in
/// table key <c>03</c>, whose entry reads <c>07 12 00 04 … 03 …</c> and whose
/// header opens <c>0b 04</c>.
/// </para>
/// <para>
/// <b>The <c>0x02</c> behind the slot is a presence bit, not a phase.</b> The
/// twenty-two bytes behind the slot are a state transfer of the same kind the
/// <c>0x0002</c> blob carries (`SlotLinkQualityBodiesUtils.Body`, and
/// `docs/analysis/join-stall-after-mode2.md` §28.7 for the parse): twenty-one bytes
/// of map, then the byte of the field the map names, and the map is read low bit
/// first. <c>0x02</c> in the map's first byte is therefore field **1**, which is one
/// byte at slot-state offset 1 — and the byte the tail of the body carries is that
/// field's value. Every copy measured through a briefing sets that field and nothing
/// else.
/// </para>
/// <para>
/// <b>The value is the slot's team byte.</b> The client stores it with
/// <c>PlayerEntry_SetTeamByte</c> (<c>0x275050</c>): <c>0</c>, <c>1</c> or <c>2</c> is a
/// side, <c>0xE0</c> a player still waiting for one and <c>0xFE</c> a spectator, the
/// values the team array carries too. The briefing header writes it zero, and
/// <see cref="BuildTeam"/> and <see cref="BuildJoin"/> state the side.
/// </para>
/// <para>
/// <b>There is a second family, and it carries a different field.</b> The copies whose
/// tail is <c>… 01 00 02</c> set the map's bit in byte nineteen, which is field
/// **152** — one byte at slot-state offset 289 — with the value <c>0x02</c>
/// (`mgo2-game-joined-when-red-team-then-briefing` t+307.917). So the two families
/// are one record answered with two different fields, not a phase byte; this builder
/// writes the first family's shape.
/// </para>
/// <para>
/// <b>It is written in a briefing's answer and not in a round's.</b> A round's
/// answer carries the player's entry and the roster close, and the reference writes
/// the header beside them in one of its three (`started-on-solo-game` t+101.405)
/// and not the other two; a briefing's answer carries it in both captures that hold
/// one. See the analysis file's "what is not written" section for the rest.
/// </para>
/// </remarks>
public static class SettingsHeaderBodiesUtils
{
    /// <summary>Body length of the settings header, as measured.</summary>
    public const int PayloadLength = 24;

    /// <summary>Type byte the body opens with: the settings payload type.</summary>
    public const byte SettingsPayloadType = PlayerSettingsBurstService.SettingsPayloadType;

    /// <summary>Offset of the player's slot byte.</summary>
    public const int SlotIndex = 1;

    /// <summary>Offset of the carried slot state's presence map.</summary>
    public const int MapOffset = 2;

    /// <summary>Length of that map: one bit per field, <c>ceil(164 / 8)</c> bytes.</summary>
    public const int MapLength = 21;

    /// <summary>
    /// The slot-state field every briefing copy carries: one byte at state offset 1,
    /// whose map bit is the <c>0x02</c> at <see cref="MapOffset"/>.
    /// </summary>
    public const int CarriedFieldIndex = 1;

    /// <summary>Offset of the carried field's byte, behind the map.</summary>
    public const int ValueOffset = MapOffset + MapLength;

    /// <summary>
    /// A player's settings header: the settings payload type, the player's slot, and
    /// a state transfer carrying field 1 at zero.
    /// </summary>
    /// <param name="slot">
    /// The player's key plus one, the slot byte the burst's loadout records carry
    /// (the room's table is zero-based, <see cref="RoomRosterService.SessionSlotCount"/>).
    /// </param>
    /// <returns>The record body.</returns>
    public static byte[] Build(byte slot)
    {
        var body = new byte[PayloadLength];
        body[0] = SettingsPayloadType;
        body[SlotIndex] = slot;
        body[MapOffset + (CarriedFieldIndex / 8)] = (byte)(1 << (CarriedFieldIndex % 8));
        return body;
    }

    /// <summary>
    /// A slot-state write of one player's team: the header with field 1, the slot's
    /// team byte, set to <paramref name="team"/>.
    /// </summary>
    /// <remarks>
    /// Field 1 is the byte <c>PlayerEntry_SetTeamByte</c> (<c>0x275050</c>) writes at
    /// offset 1 of the slot's state block, marking it for publishing. The client's host
    /// does that for every other slot when a team-change vote passes (<c>Vote_End</c>,
    /// <c>0x777F10</c>), so the room's copies of the slot's state carry the new side.
    /// </remarks>
    /// <param name="slot">The player's key plus one.</param>
    /// <param name="team">The side: <c>0</c>, <c>1</c>, <c>2</c>, or <c>0xFE</c> for none.</param>
    /// <returns>The record body.</returns>
    public static byte[] BuildTeam(byte slot, byte team)
    {
        var body = Build(slot);
        body[ValueOffset] = team;
        return body;
    }

    /// <summary>
    /// Body length of the header's join-time form, one byte longer than
    /// <see cref="PayloadLength"/> because it carries a second field.
    /// </summary>
    public const int JoinPayloadLength = 25;

    /// <summary>
    /// The second field the join-time form carries: one byte at slot-state offset
    /// 289, whose map bit is the <c>0x10</c> of the map's nineteenth byte.
    /// </summary>
    public const int JoinSecondFieldIndex = 156;

    /// <summary>
    /// The join-time form's field 1 value: <c>0xFE</c>, the byte the team array
    /// writes for a player the room puts on no side.
    /// </summary>
    public const byte JoinCarriedValue = 0xfe;

    /// <summary>The join-time form's second field value, <c>0xFF</c>, the empty value.</summary>
    public const byte JoinSecondValue = 0xff;

    /// <summary>
    /// The settings header a reference host writes for its own player at the join,
    /// before that peer reports: two fields, where <see cref="Build"/> carries one.
    /// </summary>
    /// <remarks>
    /// <b>Measured in every reference join of a room that has not played.</b>
    /// `mgo2-game-started-on-briefing` t+8.125 and t+10.379, `mgo2-game2` t+10.236
    /// (three copies) and t+12.361, and `mgo2-game-failed-memoryviolation` t+11.085
    /// and t+13.206 all write
    /// <c>0b 01 02 00 … 10 00 fe ff</c>: slot <c>01</c> — the host's own, key zero
    /// plus one — the map's bit 0 set for field 1 with the value <c>0xFE</c>, and
    /// the map's nineteenth byte <c>0x10</c> for field 156 with <c>0xFF</c>. The
    /// answer to a request to be placed in the room is the shorter
    /// <see cref="Build"/> instead (`started-on-briefing` t+93.127 and
    /// `game2` t+78.987), so the two forms are one record written at two moments
    /// (<c>docs/analysis/join-stall-after-mode2.md</c> §33).
    /// </remarks>
    /// <param name="slot">The player's key plus one, as <see cref="Build"/> takes it.</param>
    /// <param name="side">
    /// The player's side, or <c>null</c> for none. Field 1 is the slot's team byte
    /// (<c>PlayerEntry_SetTeamByte</c>, <c>0x275050</c>) and <c>0xFE</c> is a
    /// spectator's, so a seat with a side states it: <c>2</c> is a sneaker, orange.
    /// </param>
    /// <param name="isWaiting">
    /// Whether the player waits for the next round. Its client waits only while its team is
    /// <c>0xFF</c> (<c>0x75AC20</c>), so the seat must not state a spectator's <c>0xFE</c>.
    /// </param>
    /// <returns>The record body.</returns>
    public static byte[] BuildJoin(byte slot, short? side = null, bool isWaiting = false)
    {
        var body = new byte[JoinPayloadLength];
        body[0] = SettingsPayloadType;
        body[SlotIndex] = slot;
        body[MapOffset + (CarriedFieldIndex / 8)] = (byte)(1 << (CarriedFieldIndex % 8));
        body[MapOffset + (JoinSecondFieldIndex / 8)] = (byte)(1 << (JoinSecondFieldIndex % 8));
        body[ValueOffset] = RoomSideUtils.IsSide(side) ? (byte)side!.Value
            : isWaiting ? LoadoutFramesUtils.NoTeamValue : JoinCarriedValue;
        body[ValueOffset + 1] = JoinSecondValue;
        return body;
    }
}
