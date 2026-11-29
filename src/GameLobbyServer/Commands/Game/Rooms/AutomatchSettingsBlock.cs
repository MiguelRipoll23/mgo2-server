namespace Mgo2Server.GameLobbyServer.Commands.Game.Rooms;

/// <summary>
/// Builds the settings block an automatch hands to the elected host, which the
/// host passes straight to the room-creation task.
/// </summary>
public static class AutomatchSettingsBlock
{
    /// <summary>Size of the block.</summary>
    public const int Size = 204;

    /// <summary>Offset of the rotation.</summary>
    private const int Rotation = 0;

    /// <summary>Number of rotation entries.</summary>
    private const int RotationEntries = 16;

    /// <summary>Bytes one rotation entry occupies.</summary>
    private const int EntryBytes = 3;

    /// <summary>Offset of the player cap.</summary>
    private const int MaximumPlayers = 66;

    /// <summary>Player cap of an automatch room.</summary>
    private const int MaximumPlayersValue = 16;

    /// <summary>Offset of the current player count.</summary>
    private const int CurrentPlayers = 67;

    /// <summary>Players present when the host creates the room.</summary>
    private const int PlayersAtCreate = 1;

    /// <summary>Offset of the briefing time.</summary>
    private const int BriefingTime = 68;

    /// <summary>Briefing time of an automatch room.</summary>
    private const int BriefingSeconds = 2;

    /// <summary>Offset of the level-limit tolerance.</summary>
    private const int LevelLimitTolerance = 95;

    /// <summary>Level cap of an automatch room.</summary>
    private const int LevelCap = 22;

    /// <summary>Offset of the per-rule timer array.</summary>
    private const int Timers = 100;

    /// <summary>Offset of the unique-blue byte.</summary>
    private const int UniqueBlue = 169;

    /// <summary>Offset of the first common byte.</summary>
    private const int CommonA = 177;

    /// <summary>Value of the first common byte.</summary>
    private const int CommonAValue = 0x24;

    /// <summary>Offset of the team-kill kick limit.</summary>
    private const int TeamKillKick = 182;

    /// <summary>Value of the team-kill kick limit.</summary>
    private const int TeamKillKickValue = 3;

    /// <summary>Offset of the snake-defeat count.</summary>
    private const int Snake = 189;

    /// <summary>Snake-defeat count of an automatch room.</summary>
    private const int AutomatchSnake = 3;

    /// <summary>
    /// Offset of the settings block's unidentified word: block <c>+0x48</c>,
    /// <c>0x4313</c>'s <c>unknown_72</c>.
    /// </summary>
    /// <remarks>
    /// No meaning is established and none is guessed. The word is consumed, but
    /// only into a namespace this host cannot see: <c>0x8CA460</c> copies the
    /// first byte into a scratch that <c>0x8CA6E4</c> publishes as property-store
    /// key 86, byte 1, and the ELF-side accessor <c>0x90786C</c> has no caller. No
    /// create-game widget loads the word, so the value below is this template's
    /// own rather than one a screen states (<c>docs/proto/outbound/
    /// mgo2_cmd_4313_s2c.ksy</c>, <c>unknown_48</c>).
    /// </remarks>
    private const int SettingsBlockWord48 = 72;

    /// <summary>Value of the unidentified word: <c>02 00 00 00</c>.</summary>
    private const int SettingsBlockWord48Value = 0x02000000;

    /// <summary>
    /// Offset of the low byte of the Common Settings flags word: block
    /// <c>+0xB3</c>, <c>0x4313</c>'s <c>common_flags_lsb</c>, bits 0-7 of the
    /// 32-bit word at <c>+0xB0</c>.
    /// </summary>
    /// <remarks>
    /// The word is big-endian: <c>+0xB0</c> is bits 31-24, <c>+0xB1</c>
    /// (<see cref="CommonA"/>) bits 23-16, <c>+0xB2</c> bits 15-8 and this byte
    /// bits 0-7. All 117 flag-word sites in the image bit-test
    /// only bits 8-23, and the only load of <c>+0xB3</c> anywhere is the dead
    /// accessor <c>0x9072AC</c>, so no label exists for a bit this byte owns: the
    /// value below is the switch this template sets, not a named toggle
    /// (<c>docs/analysis/rotation-payload-corpus.md</c> §5a).
    /// </remarks>
    private const int CommonFlagsLsb = 179;

    /// <summary>Value of the low flags byte: bit 5 of the word.</summary>
    private const int CommonFlagsLsbValue = 0x20;

    /// <summary>Timer slot and count of each rule's entries.</summary>
    private static readonly Dictionary<int, int[]> RuleTimers = new()
    {
        [0] = [9, 2],
        [1] = [6, 3],
        [2] = [4, 2],
        [3] = [2, 2],
        [4] = [0, 2],
        [5] = [11, 2],
        [6] = [13, 2],
        [7] = [15, 2],
    };

    /// <summary>Timer values a real automatch room was observed to use.</summary>
    private static readonly Dictionary<int, int[]> ObservedTimers = new()
    {
        [0] = [10, 50],
        [1] = [5, 4, 25],
        [4] = [7, 4],
    };

    /// <summary>Client-default timer array.</summary>
    private static readonly int[] DefaultTimers = [8, 4, 4, 4, 4, 4, 3, 4, 15, 5, 30, 5, 4, 30, 4, 10, 4];

    /// <summary>Builds the block for a match.</summary>
    /// <param name="rules">Rotation rules, entry zero first.</param>
    /// <param name="map">Map the match runs.</param>
    public static byte[] Build(IReadOnlyList<int> rules, int map)
    {
        if (rules.Count == 0)
        {
            throw new ArgumentException("An automatch rotation needs at least one rule.", nameof(rules));
        }

        if (rules.Count > RotationEntries)
        {
            throw new ArgumentException($"At most {RotationEntries} rotation entries are allowed.", nameof(rules));
        }

        if (map == 0)
        {
            throw new ArgumentException("An automatch map must not be zero.", nameof(map));
        }

        var block = Template();
        block[CurrentPlayers] = PlayersAtCreate;

        for (var entry = 0; entry < rules.Count; entry++)
        {
            var at = Rotation + entry * EntryBytes;
            block[at] = (byte)rules[entry];
            block[at + 1] = (byte)map;
            block[at + 2] = 0;
            ApplyObservedTimers(block, rules[entry]);
        }

        return block;
    }

    private static byte[] Template()
    {
        var block = new byte[Size];
        block[MaximumPlayers] = MaximumPlayersValue;
        WriteUInt32(block, BriefingTime, BriefingSeconds);
        block[LevelLimitTolerance] = LevelCap;

        for (var index = 0; index < DefaultTimers.Length; index++)
        {
            WriteUInt32(block, Timers + index * 4, DefaultTimers[index]);
        }

        block[UniqueBlue] = 1;
        block[CommonA] = CommonAValue;
        WriteUInt16(block, TeamKillKick, TeamKillKickValue);
        block[Snake] = AutomatchSnake;
        WriteUInt32(block, SettingsBlockWord48, SettingsBlockWord48Value);
        block[CommonFlagsLsb] = CommonFlagsLsbValue;
        return block;
    }

    private static void ApplyObservedTimers(byte[] block, int rule)
    {
        if (rule == 4)
        {
            block[Snake] = AutomatchSnake;
        }

        if (!ObservedTimers.TryGetValue(rule, out var observed) || !RuleTimers.TryGetValue(rule, out var slots))
        {
            return;
        }

        for (var index = 0; index < observed.Length && index < slots[1]; index++)
        {
            WriteUInt32(block, Timers + slots[0] * 4 + index * 4, observed[index]);
        }
    }

    private static void WriteUInt32(byte[] block, int at, int value) =>
        Mgo2Server.Shared.Utils.BinaryUtility.WriteUInt32BigEndian(block, at, (uint)value);

    private static void WriteUInt16(byte[] block, int at, int value) =>
        Mgo2Server.Shared.Utils.BinaryUtility.WriteUInt16BigEndian(block, at, (ushort)value);
}
