namespace Mgo2Server.Shared.Domain.Games;

/// <summary>The names the client gives the rules and maps of a rotation.</summary>
public static class GameNameUtils
{
    private static readonly Dictionary<int, string> RuleNames = new()
    {
        [0] = "Deathmatch",
        [1] = "Team Deathmatch",
        [2] = "Rescue Mission",
        [3] = "Capture Mission",
        [4] = "Sneaking Mission",
        [5] = "Base Mission",
        [6] = "Bomb Mission",
        [7] = "Team Sneaking",
        [12] = "Stealth Deathmatch",
        [13] = "Interval",
        [15] = "Solo Capture",
        [16] = "Race Mission",
    };

    private static readonly Dictionary<int, string> MapNames = new()
    {
        [0] = "None",
        [1] = "Forest Firefight",
        [2] = "Ambush Alley",
        [3] = "Urban Ultimatum",
        [4] = "Gronznyj Grad",
        [5] = "Coppertown Conflict",
        [6] = "Hazard House",
        [7] = "Blood Bath",
        [8] = "Tomb of Tubes",
        [9] = "Ravaged Riverfront",
        [10] = "Silo Sunset",
        [11] = "Icebound Inferno",
        [12] = "Midtown Maelstrom",
        [13] = "Winter Warehouse",
        [14] = "Virtuous Vista",
        [15] = "Outer Outlet",
        [17] = "Desert Duel",
        [18] = "Lethal Leviathan",
        [19] = "Perilous Palace",
        [20] = "Quaint Quarrel",
        [21] = "Jade Junction",
        [22] = "Eastern Europe",
        [23] = "Turmoil Town",
        [24] = "Nuclear Nival",
        // Added by the patcher.
        [25] = "Advent Palace",
        [26] = "Port Area",
    };

    /// <summary>Name of a rule.</summary>
    /// <param name="rule">Rule as a rotation stores it.</param>
    public static string RuleName(int rule) => RuleNames.GetValueOrDefault(rule) ?? $"Mode {rule}";

    /// <summary>Name of a map.</summary>
    /// <param name="map">Map as a rotation stores it.</param>
    public static string MapName(int map) => MapNames.GetValueOrDefault(map) ?? $"Map {map}";

    /// <summary>Whether a rule puts the players on teams.</summary>
    /// <param name="rule">Rule as a rotation stores it.</param>
    public static bool HasTeams(int rule) => rule is not (0 or 12);
}
