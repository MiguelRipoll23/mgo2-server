using Mgo2Server.Shared.Persistence.Entities;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// Writes a player's own fields into a loadout record: the slot byte, the
/// trailing appearance block and the skill pairs, at the offsets the replay
/// console's decoder reads them from (<c>rpdt.js</c>'s <c>appearanceRecord</c>
/// and <c>skillRecord</c>, mapped in <c>docs/protocol/UDP_SETTINGS_PAYLOAD.md</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Only the fields the decoder names are written; the rest of a body is a
/// recorded template's.</b> A loadout carries three regions nothing names: the
/// nineteen bytes at <c>0x03</c>, the four bytes at <c>0x12</c>, and the two
/// bytes between the skill list's end and the appearance block. Measured over the
/// twenty bodies the captures hold, the last two belong to the player and not to
/// the appearance — game1's slot 20 and game2's slot 1 carry the same appearance,
/// the same skills and the same four leading bytes and differ in that tail alone
/// (<c>05 78</c> against <c>05 7b</c>) — so they are per-player values this host
/// has no source for. They therefore stay as the recorded body has them, and the
/// claim this file makes is about the fields it writes rather than about a body
/// built from nothing. The template passed in must have the shape
/// (<see cref="SkillCountOf"/>) the player's own skills do.
/// </para>
/// <para>
/// <b>The slot byte is the room's own table key plus one.</b> The captured bodies
/// name the host's entry at <c>0x01</c> — the dedicated host holds key zero in its
/// own player table — and the joiners at <c>0x05</c>, <c>0x07</c>, <c>0x0c</c>,
/// <c>0x10</c> and <c>0x15</c>, which are exactly the keys §8.4 of
/// <c>UDP_GAME_CAPTURE.md</c> reads out of the same capture's roster records. So
/// the byte is the session slot and not a roster position, and a host that
/// numbered the players itself would name slots they were not given.
/// </para>
/// <para>
/// <b>Byte <c>0x02</c> is not a side: it is the first byte of the record's field
/// mask.</b> The body is the client's state-transfer record —
/// <c>[slot + 1][field bitmask][one value per set bit]</c>, applied by
/// <c>apply_state_transfer_record</c> (<c>0x27e8b0</c>) — the same codec
/// <see cref="MatchRecords.MatchScoreboardFramesUtils"/> writes. Byte <c>0x02</c>
/// is mask bits 0–7, and the template's <c>0x02</c> there is bit 1, whose one-byte
/// value is the <c>0xff</c>/<c>0xfe</c> the skill region was read as opening with.
/// An earlier reading took the byte for "twice the player's side" and wrote
/// <c>0x00</c> for the blue side, which cleared bit 1: the client then read that
/// <c>0xff</c> as the first skill's id, and every value behind it one field off
/// (2026-12-08: a player with CQC 3 and Assault Rifle 1 played with Assault Rifle at
/// level 3). Field 1 is the player's team: <see cref="TeamValueOf"/> writes it as
/// a value behind a set bit (<see cref="TeamValueOffset"/>).
/// </para>
/// </remarks>
public static class LoadoutFramesUtils
{
    /// <summary>Offset of the record's slot byte, which is the player's key plus one.</summary>
    public const int SlotByteOffset = 0x01;

    /// <summary>
    /// Offset of the byte the decoder reads as the region's size, which is the
    /// constant <c>2</c> in every body the captures hold — see
    /// <see cref="BodyLengthWithoutPairs"/> for why it is not a count.
    /// </summary>
    public const int SkillCountOffset = 0x16;

    /// <summary>
    /// Offset of the skill region's first byte, which is not part of the skills: it is
    /// the value of mask bit 1, the player's team (<see cref="TeamValueOffset"/>).
    /// </summary>
    public const int SkillRegionOffset = 0x17;

    /// <summary>Offset of the record's first field-mask byte, which carries bit 1 (the team).</summary>
    public const int TeamMaskOffset = 0x02;

    /// <summary>Bit 1 of the field mask: the team field is present.</summary>
    public const byte TeamMaskBit = 0x02;

    /// <summary>
    /// Offset of the team field's one-byte value: the first value behind the mask.
    /// </summary>
    /// <remarks>
    /// Read off the five Survival replays (<c>tools/replays/replay_3608*.dat</c>):
    /// the host's own slot <c>01</c> carries <c>fe</c>, a player on team 1 carries
    /// <c>01</c>, and a player on team 0 is written without the field — mask byte
    /// <c>00</c> and no value byte, a delta that leaves the field at zero. game1's
    /// Free Battle players, on no team, carry <c>ff</c>.
    /// </remarks>
    public const int TeamValueOffset = SkillRegionOffset;

    /// <summary>The team value the recorded host writes for its own slot.</summary>
    public const byte HostTeamValue = 0xfe;

    /// <summary>The team value a player on no team carries.</summary>
    public const byte NoTeamValue = 0xff;

    /// <summary>Byte the skill region ends on: the decoder's list end.</summary>
    public const byte SkillListEnd = 0xff;

    /// <summary>
    /// Byte a region may end on before the list end, which is not part of a pair
    /// and is dropped by the decoder when it is present.
    /// </summary>
    public const byte SkillRegionSuffix = 0x10;

    /// <summary>Length of the appearance block: the body's trailing 23 bytes.</summary>
    public const int AppearanceLength = 23;

    /// <summary>
    /// Length of a loadout record carrying no skill pairs, in bytes.
    /// </summary>
    /// <remarks>
    /// <b>The record's length is the pair count, not a set of lengths to
    /// choose from.</b> The region between the header and the appearance block is
    /// a leading marker, two bytes per pair, and the list end; the run between the
    /// list end and the appearance block is two bytes, so the list end always sits
    /// <see cref="ListEndFromBodyEnd"/> bytes from the body's end and the body is
    /// <see cref="BodyLengthFor"/> long. That is what the replay console's
    /// length list encodes, and it is why a shape for a pair count the captures
    /// never held can be written rather than looked for.
    /// </remarks>
    public const int BodyLengthWithoutPairs = 50;

    /// <summary>
    /// Bytes a loadout record grows by for each skill pair it carries: the pair
    /// itself, behind the region's leading marker.
    /// </summary>
    public const int BytesPerPair = 2;

    /// <summary>
    /// Distance from the end of a loadout body to the list end that closes its
    /// skill region: the region's own leading marker and closing byte, the two
    /// bytes the run behind the list end occupies, and the appearance block.
    /// </summary>
    public const int ListEndFromBodyEnd = 26;

    /// <summary>
    /// The length a loadout record of a pair count is written at.
    /// </summary>
    /// <param name="skillCount">Skill pairs the player's own skills make.</param>
    /// <returns>The body length.</returns>
    public static int BodyLengthFor(int skillCount) =>
        BodyLengthWithoutPairs + (BytesPerPair * skillCount);

    /// <summary>
    /// Skill pairs a loadout record is written with: three.
    /// </summary>
    /// <remarks>
    /// <b>Four is the open one, and it is a real gap rather than a limit.</b>
    /// <see cref="TrySkillsOf"/> reads the four slots a character's skills are
    /// saved in, so a player with four equipped skills is reachable and
    /// <c>L = 58</c> is the length the rule above gives that shape —
    /// <see cref="LoadoutBodiesUtils.FourthLoadout"/> builds it. It is not written
    /// yet, for two reasons stated where they belong: no capture and no replay file
    /// holds a body of that length, so the shape is arithmetic and not an
    /// observation; and the replay console's own skill reader
    /// (<c>rpdt.js</c>, <c>skillRecord</c>) searches at most three pairs, so at
    /// four it matches the trailing three, reads them, and **silently drops the
    /// first pair** rather than refusing the record. Until a body of that length
    /// is seen, a four-skill player is announced in his own slot behind the
    /// no-pairs body, which loses his skills; the alternative risks a record the
    /// peer cannot read at all.
    /// </remarks>
    public const int MaximumSkills = 3;

    /// <summary>Highest skill identifier the replay parser's list names.</summary>
    public const int MaximumSkillIdentifier = 25;

    /// <summary>Highest level a skill pair may carry.</summary>
    public const int MaximumSkillLevel = 3;

    /// <summary>
    /// The number of skill pairs a template carries, read the way the decoder
    /// reads it: the byte at <see cref="SkillCountOffset"/> sizes the run before
    /// the appearance block, the list ends on <see cref="SkillListEnd"/>, an
    /// optional suffix is dropped, and the pairs fill what is left.
    /// </summary>
    /// <param name="template">A recorded loadout body.</param>
    /// <returns>The pair count, or <c>-1</c> when the body is not that shape.</returns>
    public static int SkillCountOf(ReadOnlySpan<byte> template)
    {
        if (template.Length <= SkillCountOffset + 1
            || template.Length <= AppearanceLength + 1
            || template[0] != PlayerSettingsBurstService.SettingsPayloadType)
        {
            return -1;
        }

        var count = template[SkillCountOffset];
        var end = template.Length - AppearanceLength - count - 1;
        if (end < SkillRegionOffset || end >= template.Length || template[end] != SkillListEnd)
        {
            return -1;
        }

        var region = end - SkillRegionOffset;
        if (region > 0 && template[SkillRegionOffset + region - 1] == SkillRegionSuffix)
        {
            region--;
        }

        return region < 2 ? 0 : region / 2;
    }

    /// <summary>
    /// Writes a player's own fields into a copy of a recorded body of the same
    /// shape.
    /// </summary>
    /// <param name="loadout">The player's slot, appearance, experience and skills.</param>
    /// <param name="template">
    /// A recorded body carrying the same number of skill pairs as the player has.
    /// It supplies everything the decoder does not name.
    /// </param>
    /// <param name="body">The body to send, when the shape fits.</param>
    /// <returns>
    /// <c>true</c> when the body was built; <c>false</c> when the player's skills
    /// are a shape no captured body has, which is what the caller falls back on.
    /// </returns>
    public static bool TryWrite(LobbyLoadout loadout, ReadOnlySpan<byte> template, out byte[] body)
    {
        ArgumentNullException.ThrowIfNull(loadout);

        body = [];
        if (loadout.Appearance.Length != AppearanceLength
            || loadout.Skills.Count != SkillCountOf(template)
            || loadout.Skills.Count > MaximumSkills)
        {
            return false;
        }

        var built = template.ToArray();
        built[SlotByteOffset] = (byte)(loadout.Slot + 1);

        // The team is written as a value and never by clearing its mask bit: a
        // cleared bit with the value byte left in place shifts every later field
        // by one, which is how a team-0 player came to read its own team byte as
        // its first skill. Written explicitly rather than omitted for team 0, so a
        // value left over from an earlier record cannot survive the delta.
        built[TeamMaskOffset] |= TeamMaskBit;
        built[TeamValueOffset] = TeamValueOf(loadout.Slot, loadout.Side);

        // The pairs sit directly behind the region's leading byte, which is what
        // the recorded bodies hold: a region of five bytes is `ff` and two pairs,
        // and the decoder reads them from the region's end back to the front.
        for (var index = 0; index < loadout.Skills.Count; index++)
        {
            built[SkillRegionOffset + 1 + (index * 2)] = loadout.Skills[index].Identifier;
            built[SkillRegionOffset + 1 + (index * 2) + 1] = loadout.Skills[index].Level;
        }

        // The sixteen bits in front of the appearance block are the player's
        // experience, which the client shows the LEVEL from, as in the gear body
        // (`PlayerGearBodiesUtils.ExperienceOffsetFromEnd`). A body left as recorded
        // showed every player at the template's level; a room that states no
        // experience keeps the recorded value.
        if (loadout.Experience is { } experience)
        {
            PlayerGearBodiesUtils.WriteValue(
                built,
                built.Length - PlayerGearBodiesUtils.ExperienceOffsetFromEnd,
                experience);
        }

        loadout.Appearance.CopyTo(built, built.Length - AppearanceLength);
        body = built;
        return true;
    }

    /// <summary>
    /// The team field's value for a player: its side when the room holds one, the
    /// host's own marker for the host's slot, and the no-team value otherwise.
    /// </summary>
    /// <param name="slot">The player's key in the room's player table.</param>
    /// <param name="side">Side the room holds for the player, or <c>null</c>.</param>
    /// <returns>The byte to write.</returns>
    public static byte TeamValueOf(byte slot, short? side) =>
        RoomSideUtils.IsSide(side) ? (byte)side!.Value
        : slot == RoomRosterService.HostSessionSlot ? HostTeamValue
        : NoTeamValue;

    /// <summary>
    /// A character's saved appearance as the record's trailing block: the 23
    /// fields <c>rpdt.js</c> names, in its order.
    /// </summary>
    /// <remarks>
    /// <b>The order is the network block's and not this repository's.</b>
    /// <c>PROTOCOL.md</c>'s appearance struct runs <c>gender, face, upper, …</c>;
    /// this block runs <c>head, chest, hand, waist, foot, accessories, colours,
    /// gender, face, upper, lower, face paint, voice, pitch</c> and has no four
    /// zero bytes — byte 0 is the head here. <c>UDP_SETTINGS_PAYLOAD.md</c> carries
    /// the field table; the two orders are not interchangeable.
    /// </remarks>
    /// <param name="appearance">The character's saved appearance.</param>
    /// <param name="block">The 23-byte block, when every field fits a byte.</param>
    /// <returns>
    /// <c>true</c> when the block was built. A row outside a byte's range is a row
    /// this record cannot express, and the caller falls back rather than truncating
    /// it onto the wrong face.
    /// </returns>
    public static bool TryAppearanceBlock(CharacterAppearance appearance, out byte[] block)
    {
        ArgumentNullException.ThrowIfNull(appearance);

        int[] values =
        [
            appearance.Head,
            appearance.Chest,
            appearance.Hands,
            appearance.Waist,
            appearance.Feet,
            appearance.Accessory1,
            appearance.Accessory2,
            appearance.HeadColor,
            appearance.ChestColor,
            appearance.HandsColor,
            appearance.WaistColor,
            appearance.FeetColor,
            appearance.Gender,
            appearance.Face,
            appearance.Upper,
            appearance.Lower,
            appearance.FacePaint,
            appearance.UpperColor,
            appearance.LowerColor,
            appearance.Voice,
            appearance.Pitch,
            appearance.Accessory1Color,
            appearance.Accessory2Color,
        ];

        block = new byte[AppearanceLength];
        for (var index = 0; index < values.Length; index++)
        {
            if (values[index] is < byte.MinValue or > byte.MaxValue)
            {
                block = [];
                return false;
            }

            block[index] = (byte)values[index];
        }

        return true;
    }

    /// <summary>
    /// A character's equipped skills as the record's pairs, in slot order.
    /// </summary>
    /// <remarks>
    /// An empty slot is a zero identifier and is skipped; a slot that names a skill
    /// outside the parser's list, or a level outside 1 to 3, makes the whole record
    /// unreadable there, so it is reported as such rather than written. A character
    /// with no row saved has no skills, which is a loadout the game's own bodies
    /// carry and not a failure.
    /// </remarks>
    /// <param name="equipped">The character's equipped skills, or <c>null</c>.</param>
    /// <param name="skills">The pairs, when they fit the record.</param>
    /// <returns><c>true</c> when the pairs can be written.</returns>
    public static bool TrySkillsOf(CharacterEquippedSkill? equipped, out List<LobbySkill> skills)
    {
        skills = [];

        if (equipped is null)
        {
            return true;
        }

        (int Identifier, int Level)[] slots =
        [
            (equipped.Skill1, equipped.Level1),
            (equipped.Skill2, equipped.Level2),
            (equipped.Skill3, equipped.Level3),
            (equipped.Skill4, equipped.Level4),
        ];

        foreach (var (identifier, level) in slots)
        {
            if (identifier == 0)
            {
                continue;
            }

            if (identifier is < 1 or > MaximumSkillIdentifier || level is < 1 or > MaximumSkillLevel)
            {
                skills = [];
                return false;
            }

            skills.Add(new LobbySkill((byte)identifier, (byte)level));
        }

        return true;
    }
}
