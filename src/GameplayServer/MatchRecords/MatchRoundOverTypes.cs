namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The byte the operations stream's round-over record (<c>0x0e</c>) carries.
/// </summary>
/// <remarks>
/// The image's thirteen <c>P2P_PublishOpcode0E</c> callers pass one of these literals.
/// <c>3</c>, "main base destroyed", has no caller. The banner each one draws is picked by
/// <c>HudNotice_ShowRoundOverReason</c> (ELF <c>0xB9C1C0</c>).
/// </remarks>
public enum RoundOverVerdict : byte
{
    /// <summary>
    /// A side has no player left in the room (<c>P2P_ResolveRoundOverVerdictFallback</c>,
    /// <c>0x7749F8</c>): "All members of the enemy team are gone!".
    /// </summary>
    SideGone = 0,

    /// <summary>Base's clock ran out (<c>0x7A58D0</c>): "Time Up".</summary>
    BaseClock = 1,

    /// <summary>One side holds every base (<c>0x7A58D0</c>): "All bases captured".</summary>
    BaseAllBasesCaptured = 2,

    /// <summary>Bomb's clock ran out (<c>0x764228</c>): "Time Up".</summary>
    BombClock = 4,

    /// <summary>The planted bomb went off (<c>0x764228</c>). It draws no banner.</summary>
    BombDetonated = 5,

    /// <summary>The round's bombs were lost (<c>0x764228</c>): the banner names the bomb.</summary>
    BombsLost = 6,

    /// <summary>The round's last bomb was defused (<c>0x764228</c>). It draws no banner.</summary>
    BombsDefused = 7,
}

/// <summary>
/// Why this host closed a round, before the rule decides whether that is announced.
/// </summary>
public enum RoundOverReason
{
    /// <summary>This host has no reason for the close.</summary>
    None,

    /// <summary>The round's clock ran out.</summary>
    Clock,

    /// <summary>A side spent its ticket pool.</summary>
    Tickets,

    /// <summary>One side holds every base.</summary>
    AllBasesCaptured,

    /// <summary>A side won the round on its rule's objective.</summary>
    SideWin,

    /// <summary>The planted bomb went off.</summary>
    BombDetonated,

    /// <summary>Every bomb of the round was lost.</summary>
    BombsLost,

    /// <summary>The round's bombs are used up, the last ones by a defuse.</summary>
    BombsDefused,
}
