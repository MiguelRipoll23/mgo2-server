namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// The switches of the room-settings word in the gameplay settings body, one bit per
/// room option.
/// </summary>
/// <remarks>
/// <para>
/// Measured from the single-variable captures in <c>.pcapngs/settings</c>, each diffed
/// against a room that changed no switch (the word <c>0x00204022</c> at body
/// <c>0x4f</c>–<c>0x52</c>): flipping one Create Game option moves exactly one bit.
/// The Friendly Fire capture moves <c>0x01</c> and <c>0x10</c> together because the
/// room's team-kill kick, on by default, counts only while friendly fire does.
/// </para>
/// <para>
/// <b>It is a bitmask.</b> The single-variable captures isolate each bit, and the
/// rooms outside that set show several at once: <c>0x00274022</c> carries Auto
/// Assign Teams, Teams Switch Positions and Lock On together, and
/// <c>0x00274033</c> adds Friendly Fire and the team-kill kick. So each member is an independent
/// enable, not one value of a one-of-N field.
/// </para>
/// <para>
/// <b>This is not the <c>0x4310</c> common-settings word.</b> The host-settings block
/// carries the same options at its own positions — Friendly Fire is <c>0x142</c> bit 3
/// there — so a value read here cannot be copied into the block, or the other way
/// round.
/// </para>
/// <para>
/// <b>One of the requested settings is not in this word.</b> Drebin Points is the
/// rotation triple's third byte (<see cref="Mgo2Server.Shared.Types.RoundOption"/>):
/// the Drebin capture sets it to <c>0x02</c> and leaves this word on the baseline.
/// </para>
/// <para>
/// <b>The client's builder names the low switches.</b> <c>P2P_BuildRoomStateBody</c>
/// expands the <c>0x4310</c>/<c>0x4313</c> common-settings bytes into this word bit by
/// bit (<c>0x9E8D74</c>–<c>0x9E8F04</c>), so each switch there names one here.
/// </para>
/// </remarks>
[Flags]
internal enum RoomCommonSettingsFlag : uint
{
    /// <summary>Bit <c>0x01</c>: friendly fire is on (common A bit 3).</summary>
    FriendlyFire = 0x0000_0001,

    /// <summary>
    /// Bit <c>0x10</c>: the team-kill kick is on (common B bit 7). The client reads body
    /// <c>0x4e</c> as its limit only while this is set, and a limit of zero as one
    /// (<c>Supervisor_CheckTeamKillKick</c>, ELF <c>0x7A7B20</c>).
    /// </summary>
    TeamKillKick = 0x0000_0010,

    /// <summary>Bit <c>0x08</c>: the idle kick is on (common A bit 0).</summary>
    IdleKick = 0x0000_0008,

    /// <summary>Bit <c>0x20</c>: voice chat (common B bit 6).</summary>
    VoiceChat = 0x0000_0020,

    /// <summary>Bit <c>0x200</c>: Ghost Pranks (common A bit 4).</summary>
    Ghosts = 0x0000_0200,

    /// <summary>Bit <c>0x4000</c>: Enemy Nametag Display (common B bit 3).</summary>
    EnemyNametags = 0x0000_4000,

    /// <summary>Bit <c>0x8000</c>: Silent Mode (common B bit 2).</summary>
    SilentMode = 0x0000_8000,

    /// <summary>
    /// Bit <c>0x40</c>: the client loads the pair's models with the stage. The stage's
    /// unique-model loader (<c>UniqueModelSlots_Load</c>, <c>0xAE81A0</c>, and its PC build,
    /// which tests this bit alone) returns without loading anything while it is clear, and
    /// a player given a unique role then spawns with no model, which crashes the client.
    /// The one captured room with a pair (<c>0x00126073</c>) carries it.
    /// </summary>
    UniqueCharacterModels = 0x0000_0040,

    /// <summary>
    /// Bit <c>0x80000</c>: the room assigns unique characters from the first four
    /// entries of the client's candidate table (<c>2, 3, 4, 5</c>).
    /// <c>P2P_AssignRoleSlots</c> (<c>0x77B628</c>) draws the pair only while this bit
    /// or <see cref="UniqueCharactersExtended"/> is set.
    /// </summary>
    UniqueCharacters = 0x0008_0000,

    /// <summary>
    /// Bit <c>0x100000</c>: the room assigns unique characters from the first six
    /// entries of the candidate table (<c>2, 3, 4, 5, 6, 9</c>). The one captured
    /// room that carried a pair (<c>03/06</c>, <c>04/09</c>) also carried this bit
    /// (<c>0x00126073</c>), and only the six-entry set holds <c>6</c> and <c>9</c>.
    /// </summary>
    UniqueCharactersExtended = 0x0010_0000,

    /// <summary>Bit <c>0x10000</c>: <c>Auto Assign Teams</c>.</summary>
    AutoAssignTeams = 0x0001_0000,

    /// <summary>
    /// Bit <c>0x20000</c>: <c>Teams Switch Positions</c> — the sides swap spawn-point
    /// side between rounds.
    /// </summary>
    TeamsSwitchPositions = 0x0002_0000,

    /// <summary>Bit <c>0x40000</c>: <c>Lock On (AUTO AIM)</c>.</summary>
    LockOnAutoAim = 0x0004_0000,

    /// <summary>
    /// Bit <c>0x400000</c>: the level band at body <c>0x63</c>/<c>0x64</c> is in force.
    /// The band's own values are written whether or not this bit is set, which is why a
    /// disabled limit still carries a base and a tolerance. The meaning is the reference
    /// server's: in the 1.36 client only the prize-match code reads this bit
    /// (<c>0x747F20</c>), and its own room builder states a level limit in bit <c>0x2000</c>.
    /// </summary>
    LevelLimitEnabled = 0x0040_0000,

    /// <summary>
    /// Bit <c>0x200000</c>: the room records no stats. The client's round-result commit
    /// (<c>Match_HostCommitRoundResult</c>, <c>0x7A8248</c>) reads it from state block 0
    /// <c>+0x4c</c> as its unranked gate, next to the training, clan and Interval rules:
    /// it copies the live counters over the baseline, so every report carries zeros, and
    /// skips the experience pass. Every reference-server room in <c>.pcapngs</c> sets it
    /// (<c>0x00204022</c>), matching that server's "Record stats" option being off by
    /// default.
    /// </summary>
    StatsDisabled = 0x0020_0000,
}
