namespace Mgo2Server.GameplayServer.Rules;

/// <summary>Which hits a Headshots Only round expects to land on the head.</summary>
public static class HeadshotsOnlyUtils
{
    /// <summary>
    /// Whether the option applies to a weapon or damage source. Grenades that do no harm,
    /// traps, books, close combat and the stage's own damage are spared
    /// (<c>Supervisor_HostScoreHit</c>, ELF <c>0x74AD50</c>).
    /// </summary>
    /// <param name="source">The weapon or damage source.</param>
    /// <returns><c>true</c> when a hit outside the head is told off.</returns>
    public static bool Applies(byte source) => source is not (
        0x02 or 0x2b or 0x36
        or (>= 0x38 and <= 0x3c)
        or 0x3e or 0x3f or 0x41 or 0x43 or 0x45 or 0x47 or 0x49
        or (>= 0x6b and <= 0x71)
        or 0x77
        or (>= 0xb1 and <= 0xb4)
        or 0xf3);
}
