namespace Mgo2Server.Shared.Domain.Characters;

/// <summary>The level the client shows for a character's experience.</summary>
public static class CharacterLevelUtils
{
    /// <summary>
    /// Experience each level starts at, from level 1. It is the argument list of the stage
    /// script that fills the client's own table.
    /// </summary>
    private static readonly int[] Thresholds =
    [
        125, 250, 375, 500, 650, 800, 950, 1100, 1250, 1400, 1550, 1700, 1850, 2000, 2175, 2350, 2525,
        2725, 2975, 3275, 3625, 4075,
    ];

    /// <summary>The level of a character.</summary>
    /// <param name="experience">Experience of the character.</param>
    public static int LevelOf(int experience) => Thresholds.Count(threshold => threshold <= experience);
}
