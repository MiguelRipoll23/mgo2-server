namespace Mgo2Server.Shared.Domain.Characters;

/// <summary>
/// The game's own rule numbers, which index a character's per-mode tallies: the rule a
/// round report stores, and the row slot of the client's personal statistics grid.
/// Numbers missing here name no mode a match is scored under.
/// </summary>
public static class ModeRuleUtils
{
    /// <summary>Deathmatch.</summary>
    public const int Deathmatch = 0;

    /// <summary>Team Deathmatch.</summary>
    public const int TeamDeathmatch = 1;

    /// <summary>Rescue.</summary>
    public const int Rescue = 2;

    /// <summary>Capture.</summary>
    public const int Capture = 3;

    /// <summary>Sneaking.</summary>
    public const int Sneaking = 4;

    /// <summary>Base.</summary>
    public const int Base = 5;

    /// <summary>Bomb.</summary>
    public const int Bomb = 6;

    /// <summary>Team Sneaking.</summary>
    public const int TeamSneaking = 7;

    /// <summary>Stealth Deathmatch.</summary>
    public const int StealthDeathmatch = 12;

    /// <summary>Solo Capture.</summary>
    public const int SoloCapture = 15;

    /// <summary>Race.</summary>
    public const int Race = 16;
}
