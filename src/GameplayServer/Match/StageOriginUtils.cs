namespace Mgo2Server.GameplayServer.Match;

/// <summary>
/// Each map's origin: the marker <c>0x07B6AA</c> of the stage's GEOM file, which the
/// client reads once a stage loads (PC client, <c>system.dll</c> <c>0x1017A020</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Aim points and impact points are written from this origin; positions are not.</b>
/// The client reads a state record's aim point (<c>0x10266F70</c>), an aim record
/// (<c>0x10267910</c>) and a damage record's impact (<c>0x10269EB0</c>) as
/// <c>word × 10 + origin</c>, and a living body's position (<c>0x10268FC0</c>) as
/// <c>word × 10</c>.
/// </para>
/// <para>
/// <b>Measured on 24 replays of real matches.</b> With its map's origin added, the aim
/// point lies two to seven degrees (median) off the shooter's written heading and the
/// impact about 800 units from its victim. Without it, Gronznyj Grad's lie 53 to 72
/// degrees and 66 000 units off, while Blood Bath's origin is too small to notice.
/// </para>
/// </remarks>
public static class StageOriginUtils
{
    /// <summary>The marker's position by map id, read from the client's stages.</summary>
    private static readonly Dictionary<int, StageOrigin> Origins = new()
    {
        [1] = new(0, 0, 0),
        [2] = new(-3000, 5000, -100000),
        [3] = new(2125, 0, 11938),
        [4] = new(20500, 0, -63000),
        [5] = new(-4000, 1000, -4000),
        [6] = new(0, 0, 0),
        [7] = new(1000, 0, 1000),
        [8] = new(0, 0, 0),
        [9] = new(0, 8000, -35000),
        [10] = new(20000, -6000, -4000),
        [11] = new(44250, 0, 85125),
        [12] = new(10000, 10000, -95000),
        [13] = new(10000, 0, -12000),
        [14] = new(-10875, 8250, 23375),
        [15] = new(-6750, 125, -7000),
        [17] = new(90750, 10000, 95750),
        [18] = new(0, 0, 8875),
        [19] = new(-97299, 0, -208381),
        [20] = new(-45566, 14844, 54539),
        [21] = new(-64149, 10000, -252659),
        [22] = new(-6750, 125, -7000),
        [23] = new(55209, 250, -30549),
        [24] = new(-3000, 1500, 1000),
    };

    /// <summary>The origin of a map, which is zero for an id with no stage.</summary>
    /// <param name="map">Map id from a rotation triple.</param>
    /// <returns>The origin, in stage units.</returns>
    public static StageOrigin For(int map) => Origins.GetValueOrDefault(map);
}
