using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// The 161-byte room-state body carried by a <c>0x1001</c> settings record.
/// </summary>
/// <remarks>
/// <para>
/// <b>What is measured.</b> Field 9 (<c>0x55</c>) is the current rotation slot,
/// field 10 (<c>0x56</c>) the room population, host included, field 29 is the
/// room's rule times in seconds, and <c>0x93</c> the round's starting ticket count.
/// The rule round counts and the two ticket counts are the room's own bank when one
/// is given; the default body writes the capture's values, and the remaining fields
/// are named by offset (<c>docs/analysis/rotation-payload-corpus.md</c> §5a).
/// </para>
/// <para>
/// <b>What the client confirms.</b> The rotation the two readers select from is a
/// 48-byte block of sixteen triples plus a one-byte slot index: <c>system.dll</c>'s
/// getters at <c>0x8eb0c0</c> and <c>0x8eb148</c> fetch 48 bytes at object offset
/// <c>0x15</c> and one byte at <c>0x52</c> through the same accessor
/// (<c>0x27e480</c>), then return triple <c>[slot][0]</c> and <c>[slot][1]</c> —
/// the map and the rule. So a triple is three bytes and the slot index is one,
/// which is what this writer emits.
/// </para>
/// <para>
/// This file owns the entry points and the validation; the body is written by
/// <see cref="RoomStateRegionUtils"/> for its framed regions and
/// <see cref="RoomStateFieldUtils"/> for its single-valued fields, one method per
/// contiguous run and each documented with its own offsets.
/// </para>
/// </remarks>
internal static class RoomRotationPayloadUtils
{
    public const int PayloadLength = 161;

    /// <summary>Slots in the rotation field, of which fifteen play and one is zeroed.</summary>
    internal const int RotationEntryCount = 16;

    private const byte DefaultRoundNumber = 2;
    private const int DefaultRotationIndex = 4;

    private static readonly MatchRotationEntry[] DefaultRotation =
    [
        new(Rule: 5, Map: 12, RoundOptions: RoundOption.Normal, TimeLimitMinutes: 5),
        new(Rule: 6, Map: 4, RoundOptions: RoundOption.Normal, TimeLimitMinutes: 5),
        new(Rule: 3, Map: 5, RoundOptions: RoundOption.Normal, TimeLimitMinutes: 5),
        new(Rule: 16, Map: 2, RoundOptions: RoundOption.Normal, TimeLimitMinutes: 5),
        new(Rule: 3, Map: 7, RoundOptions: RoundOption.Normal, TimeLimitMinutes: 5),
        new(Rule: 1, Map: 3, RoundOptions: RoundOption.Normal, TimeLimitMinutes: 5),
        new(Rule: 2, Map: 14, RoundOptions: RoundOption.Normal, TimeLimitMinutes: 5),
        new(Rule: 1, Map: 1, RoundOptions: RoundOption.Normal, TimeLimitMinutes: 5),
        new(Rule: 5, Map: 6, RoundOptions: RoundOption.Normal, TimeLimitMinutes: 5),
    ];

    /// <summary>
    /// The capture's own rotation and round, with the room's population.
    /// </summary>
    /// <remarks>
    /// The rotation is the default's, because a room whose rotation could not
    /// be read has nothing better to tell a joiner; the population is not, because
    /// the joiner counts the room it is in and not the capture's two seats. The two
    /// constants above are the capture's reported round and slot and stay pinned.
    /// </remarks>
    /// <param name="playerCount">The room's population, host included.</param>
    /// <param name="sneakingDogTags">The room's SNE dog-tag count, body <c>0x8e</c>.</param>
    /// <param name="checkpoints">The room's checkpoint count, body <c>0x95</c>.</param>
    /// <returns>The body.</returns>
    /// <summary>
    /// The round's ticket limit, both sides, from the room's own entry.
    /// </summary>
    /// <remarks>
    /// The kill limit the room's rotation states is the number the ticket panel
    /// starts from, so the body's pair at <c>0x5a</c>/<c>0x5e</c> and the records
    /// <c>TeamTicketBodiesUtils</c> writes count down from the same number. A round
    /// that states no limit plays no ticketed round and keeps the default pair.
    /// </remarks>
    /// <param name="rotation">The room's rotation.</param>
    /// <param name="currentRotationIndex">Slot of the round being played.</param>
    /// <returns>The pair's value.</returns>
    internal static int TeamTickets(IReadOnlyList<MatchRotationEntry> rotation, int currentRotationIndex)
    {
        var slot = ((currentRotationIndex % rotation.Count) + rotation.Count) % rotation.Count;
        return rotation[slot].Tickets ?? RoomStateBodyConstants.TicketLimit;
    }

    public static byte[] BuildDefaultBody(
        byte playerCount,
        int teamTickets,
        LevelLimitBand? levelLimit = null,
        byte settingsGeneration = MatchSettingsService.SettingsGenerationSeed,
        byte sneakingDogTags = 2,
        byte checkpoints = 5,
        RoomBodySettings? settings = null) =>
        BuildCore(
            DefaultRotation,
            (RoomState)DefaultRoundNumber,
            DefaultRotationIndex,
            playerCount,
            settings ?? RoomBodySettings.Defaults,
            teamTickets,
            ruleTimers: null,
            autoAssignTeams: true,
            levelLimit,
            settingsGeneration,
            sneakingDogTags,
            checkpoints);

    /// <summary>
    /// The body for a room this host serves: its rotation, its state, the slot it
    /// is playing and its population.
    /// </summary>
    /// <remarks>
    /// <b>None of the three state fields is a constant of the format.</b> The
    /// client reads the slot at <c>0x55</c> and names its round by that triple's
    /// map byte — the getter at <c>system.dll 0x8eb0c0</c> returns
    /// <c>rotation_data[slot * 3]</c> — and the walk at <c>0x27bb10</c> wraps the
    /// slot to zero when that byte is zero. So a body pinned to slot <c>0</c> tells
    /// a room on its fifth entry that it is playing the first, and one pinned to a
    /// population of two tells a room of nine it holds two.
    /// </remarks>
    /// <param name="rotation">The room's rotation, entry zero first.</param>
    /// <param name="state">The room state.</param>
    /// <param name="currentRotationIndex">Slot of the round the room is playing.</param>
    /// <param name="playerCount">The room's population, host included.</param>
    /// <param name="sneakingDogTags">The room's SNE dog-tag count, body <c>0x8e</c>.</param>
    /// <param name="checkpoints">The room's checkpoint count, body <c>0x95</c>.</param>
    /// <returns>The body.</returns>
    public static byte[] BuildDefaultBody(
        IReadOnlyList<MatchRotationEntry> rotation,
        RoomState state,
        int currentRotationIndex,
        byte playerCount,
        int teamTickets,
        bool autoAssignTeams = true,
        LevelLimitBand? levelLimit = null,
        byte settingsGeneration = MatchSettingsService.SettingsGenerationSeed,
        byte sneakingDogTags = 2,
        byte checkpoints = 5,
        bool uniqueCharacters = false,
        byte uniqueRed = RoomStateBodyConstants.UnassignedUniqueCharacterSlot,
        byte uniqueBlue = RoomStateBodyConstants.UnassignedUniqueCharacterSlot,
        RoomBodySettings? settings = null) =>
        BuildCore(
            rotation,
            state,
            currentRotationIndex,
            playerCount,
            settings ?? RoomBodySettings.Defaults,
            teamTickets,
            ruleTimers: null,
            autoAssignTeams,
            levelLimit,
            settingsGeneration,
            sneakingDogTags,
            checkpoints,
            uniqueCharacters,
            uniqueRed,
            uniqueBlue);

    public static byte[] Build(
        IReadOnlyList<MatchRotationEntry> rotation,
        RoomState state,
        int currentRotationIndex,
        byte playerCount,
        IReadOnlyList<int> ruleTimers,
        int teamTickets,
        RoomBodySettings settings,
        bool autoAssignTeams = true,
        LevelLimitBand? levelLimit = null,
        byte settingsGeneration = MatchSettingsService.SettingsGenerationSeed,
        byte sneakingDogTags = 2,
        byte checkpoints = 5,
        bool uniqueCharacters = false,
        byte uniqueRed = RoomStateBodyConstants.UnassignedUniqueCharacterSlot,
        byte uniqueBlue = RoomStateBodyConstants.UnassignedUniqueCharacterSlot)
    {
        ArgumentNullException.ThrowIfNull(ruleTimers);
        return BuildCore(
            rotation,
            state,
            currentRotationIndex,
            playerCount,
            settings,
            teamTickets,
            ruleTimers,
            autoAssignTeams,
            levelLimit,
            settingsGeneration,
            sneakingDogTags,
            checkpoints,
            uniqueCharacters,
            uniqueRed,
            uniqueBlue);
    }

    private static byte[] BuildCore(
        IReadOnlyList<MatchRotationEntry> rotation,
        RoomState state,
        int currentRotationIndex,
        byte playerCount,
        RoomBodySettings settings,
        int teamTickets,
        IReadOnlyList<int>? ruleTimers,
        bool autoAssignTeams,
        LevelLimitBand? levelLimit,
        byte settingsGeneration,
        byte sneakingDogTags,
        byte checkpoints,
        bool uniqueCharacters = false,
        byte uniqueRed = RoomStateBodyConstants.UnassignedUniqueCharacterSlot,
        byte uniqueBlue = RoomStateBodyConstants.UnassignedUniqueCharacterSlot)
    {
        ArgumentNullException.ThrowIfNull(rotation);

        // A caller that states no restriction writes the default body's band with its
        // enable bit clear, which is what every captured room without the limit carries.
        var levelBand = levelLimit ?? LevelLimitBand.Disabled;

        if (rotation.Count == 0)
        {
            throw new ArgumentException("A room's rotation must contain at least one entry.", nameof(rotation));
        }

        // The slot has to name one of the triples this body writes. The client
        // resolves the round through that triple's map byte and falls back to slot
        // zero when the byte is zero (system.dll 0x27bb10), so a slot past the
        // rotation would be a round no client can name.
        currentRotationIndex %= rotation.Count;

        if (currentRotationIndex is < 0 or >= RotationEntryCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(currentRotationIndex),
                currentRotationIndex,
                $"The current rotation index must fit the {RotationEntryCount}-slot field.");
        }

        if (ruleTimers is not null && ruleTimers.Count != MatchRotationUtils.RuleTimerCount)
        {
            throw new ArgumentException(
                $"The room's timer bank must contain {MatchRotationUtils.RuleTimerCount} values.",
                nameof(ruleTimers));
        }

        List<byte> body = new(PayloadLength);

        RoomStateRegionUtils.WritePresenceMap(body);
        RoomStateRegionUtils.WriteRoundPhase(body, state, settings.WeaponRestrictions);
        RoomStateRegionUtils.WriteRotationTriples(body, rotation);
        RoomStateFieldUtils.WriteRoomSettings(body, playerCount, settings, autoAssignTeams, levelBand, uniqueCharacters);
        RoomStateRegionUtils.WriteCurrentSlotAndPopulation(body, currentRotationIndex, playerCount);
        RoomStateFieldUtils.WriteUniqueCharacterSetting(body, uniqueCharacters);
        RoomStateFieldUtils.WriteTeamTicketBlock(body, teamTickets);
        RoomStateFieldUtils.WriteHostStance(body, settings);
        RoomStateFieldUtils.WriteBriefingTime(body, settings.BriefingMinutes);
        RoomStateFieldUtils.WriteLevelBand(body, levelBand);
        RoomStateRegionUtils.WriteRuleTimerVector(body, ruleTimers);
        RoomStateFieldUtils.WriteRuleStateFields(
            body,
            ruleTimers,
            teamTickets,
            settings,
            sneakingDogTags,
            checkpoints);
        RoomStateFieldUtils.WriteSneakingStateFields(body, settings);
        RoomStateFieldUtils.WriteUniqueCharacterSlots(body, uniqueRed, uniqueBlue);
        RoomStateFieldUtils.WriteTailFields(body, settingsGeneration, uniqueCharacters, settings);

        if (body.Count != PayloadLength)
        {
            throw new InvalidOperationException(
                $"The state-field writer produced {body.Count} bytes instead of {PayloadLength}.");
        }

        return body.ToArray();
    }

}
