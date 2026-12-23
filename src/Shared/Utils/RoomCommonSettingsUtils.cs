using Mgo2Server.Shared.Persistence.Entities;

namespace Mgo2Server.Shared.Utils;

/// <summary>
/// The two common-settings bytes of a room, which the room list (<c>0x4302</c>) and the
/// game details (<c>0x4313</c>) both state, and the event records with them: one bit per
/// Create Game switch.
/// </summary>
/// <remarks>
/// A player's host pushed the two bytes themselves (<c>0x4310</c>, <c>0x142</c> and
/// <c>0x143</c>), and they are replayed as stored. A dedicated host pushes none and states
/// each switch in its settings row's own column, so the columns are added on top. The bits
/// are those the client's builder expands into the gameplay room's settings word
/// (<c>P2P_BuildRoomStateBody</c>, <c>0x9E8D74</c>).
/// </remarks>
public static class RoomCommonSettingsUtils
{
    private const int IdleKickBit = 0x01;
    private const int AlwaysBit = 0x04;
    private const int FriendlyFireBit = 0x08;
    private const int GhostsBit = 0x10;
    private const int AutoAimBit = 0x20;
    private const int UniqueCharactersBit = 0x80;

    private const int TeamsSwitchBit = 0x01;
    private const int AutoAssignBit = 0x02;
    private const int SilentModeBit = 0x04;
    private const int EnemyNametagsBit = 0x08;
    private const int LevelLimitBit = 0x10;
    private const int VoiceChatBit = 0x40;
    private const int TeamKillKickBit = 0x80;

    /// <summary>Host-options bit of a room whose rounds record no stats.</summary>
    private const int NonStatBit = 0x02;

    /// <summary>Length of the settings block's tail.</summary>
    private const int TailLength = 14;

    /// <summary>Position of the host-options byte in the tail.</summary>
    private const int HostOptionsIndex = 9;

    /// <summary>The first byte: idle kick, friendly fire, ghosts, auto aim and unique characters.</summary>
    /// <param name="settings">The host's settings row, or <c>null</c> when it has none.</param>
    /// <returns>The byte.</returns>
    public static int CommonA(CharacterHostSettings? settings) =>
        settings is null
            ? AlwaysBit
            : (byte)settings.CommonA
                | AlwaysBit
                | (IsStatedByColumns(settings) && settings.IdleKick > 0 ? IdleKickBit : 0)
                | (settings.FriendlyFire ? FriendlyFireBit : 0)
                | (settings.Ghosts ? GhostsBit : 0)
                | (settings.AutoAim ? AutoAimBit : 0)
                | (settings.UniquesEnabled ? UniqueCharactersBit : 0);

    /// <summary>
    /// The second byte: switching sides, auto assign, silent mode, nametags, the level
    /// limit, voice chat and the team-kill kick.
    /// </summary>
    /// <param name="settings">The host's settings row, or <c>null</c> when it has none.</param>
    /// <returns>The byte.</returns>
    public static int CommonB(CharacterHostSettings? settings) =>
        settings is null
            ? AutoAssignBit | VoiceChatBit
            : (byte)settings.CommonB
                | (settings.TeamsSwitch ? TeamsSwitchBit : 0)
                | (settings.AutoAssign ? AutoAssignBit : 0)
                | (settings.SilentMode ? SilentModeBit : 0)
                | (settings.EnemyNametags ? EnemyNametagsBit : 0)
                | (settings.LevelLimitEnabled ? LevelLimitBit : 0)
                | (settings.VoiceChat ? VoiceChatBit : 0)
                | (settings.FriendlyFire && settings.TeamKillKick > 0 ? TeamKillKickBit : 0);

    /// <summary>
    /// The settings block's last fourteen bytes: the times and rounds of the expansion
    /// rules, then the host-options byte, whose stats bit is the row's own column.
    /// </summary>
    /// <param name="settings">The host's settings row, or <c>null</c> when it has none.</param>
    /// <returns>The bytes.</returns>
    public static byte[] Tail(CharacterHostSettings? settings)
    {
        var tail = new byte[TailLength];
        settings?.UnreadTail?.AsSpan(0, Math.Min(settings.UnreadTail.Length, TailLength)).CopyTo(tail);

        tail[HostOptionsIndex] = settings is { NonStat: true }
            ? (byte)(tail[HostOptionsIndex] | NonStatBit)
            : (byte)(tail[HostOptionsIndex] & ~NonStatBit);
        return tail;
    }

    /// <summary>
    /// Whether the row's columns state the switches: a pushed row always carries the first
    /// byte's fixed bit, and a dedicated host's row leaves both bytes zero.
    /// </summary>
    /// <param name="settings">The host's settings row.</param>
    private static bool IsStatedByColumns(CharacterHostSettings settings) =>
        settings is { CommonA: 0, CommonB: 0 };
}
