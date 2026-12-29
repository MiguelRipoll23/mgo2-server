namespace Mgo2Server.Shared.Domain.Characters;

/// <summary>
/// The level a character displays, derived from experience exactly as the client
/// derives it.
/// <para>
/// The table is not in <c>MGO2.ELF</c>. The client walks a 64-entry array that is filled
/// at runtime by a GCX native (hash <c>0xD3656D</c>, <c>0x75E120</c>) from the stage
/// scripts; the numbers below are the list 1.36's scripts pass, the same in the lobby and
/// in every stage read, and the PC client's <c>savemgo.dll</c> holds the same ones in code
/// (<c>0x1025AE90</c>). The disc's own scripts carry an older list, 1,275 from the ninth
/// level to 4,600 at the last, which this class held until 2026-12-29. The client's walk
/// (<c>Experience_GetLevel</c>, <c>0x75DF20</c>) counts the entries at or below the
/// experience and returns the count, so a level is the number of thresholds cleared and
/// the table's length is the cap: level 22 at 4,075 experience, everything above it
/// still 22.
/// </para>
/// <para>
/// Twenty-two entries is why the automatch panel's gauge is 23 columns wide — levels
/// zero through twenty-two — and why the client clamps its own centre column to that
/// range. That clamp is <c>docs/AUTOMATCH.md</c>'s reading: its code addresses are from a
/// different build than the ELF in this repository (checked 2026-11-08), so the clamp is
/// carried as a reading rather than a re-verification.
/// </para>
/// </summary>
public static class LevelUtils
{
    /// <summary>
    /// Experience at which each level is reached, ascending. Level <i>n</i> is
    /// reached at <c>Thresholds[n - 1]</c>.
    /// </summary>
    private static readonly int[] Thresholds =
    [
        125, 250, 375, 500, 650, 800, 950, 1100, 1250, 1400,
        1550, 1700, 1850, 2000, 2175, 2350, 2525, 2725, 2975, 3275,
        3625, 4075,
    ];

    /// <summary>
    /// Highest level the table defines, and the client's own display clamp. Zero is a
    /// real level rather than an error: it is what everyone below 125 experience shows.
    /// </summary>
    public const int MaximumLevel = 22;

    /// <summary>Derives the level shown for an experience total.</summary>
    /// <param name="experience">Experience of the character.</param>
    public static int CalculateLevel(int experience)
    {
        var level = 0;
        while (level < Thresholds.Length && Thresholds[level] <= experience)
        {
            level++;
        }

        return level;
    }

    /// <summary>
    /// First experience total that displays as a level, which is the entry that level
    /// is reached at rather than one above it: the level is the count of entries at or
    /// below the total, so <c>CalculateLevel(ExperienceAtLevel(n))</c> is <i>n</i>.
    /// <para>
    /// The client carries the same inverse, which clamps a level past the table to its
    /// last entry instead of refusing it — level 0 is below the first threshold rather
    /// than a missing entry — and this clamps the same way.
    /// </para>
    /// </summary>
    /// <param name="level">Level to find the first total of.</param>
    public static int ExperienceAtLevel(int level) => level <= 0
        ? 0
        : Thresholds[Math.Min(level, Thresholds.Length) - 1];
}
