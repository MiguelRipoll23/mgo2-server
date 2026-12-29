namespace Mgo2Server.GameplayServer.Match;

/// <summary>
/// A point an item box is set out on, in the units the item-box position record
/// carries: <c>x</c> and <c>z</c> in tenths of a stage unit, <c>y</c> in stage units
/// with the box's 250-unit lift already added.
/// </summary>
/// <param name="X">The stage's <c>x</c>, divided by ten.</param>
/// <param name="Y">The stage's <c>y</c>, plus 250.</param>
/// <param name="Z">The stage's <c>z</c>, divided by ten.</param>
public readonly record struct ItemBoxPoint(short X, short Y, short Z);

/// <summary>
/// The two boxes a round sets out: the ENVG first and the drum can second, the order
/// of the opening events.
/// </summary>
/// <param name="Envg">Where the round's ENVG box stands.</param>
/// <param name="DrumCan">Where the round's drum can box stands.</param>
public readonly record struct ItemBoxPlacement(ItemBoxPoint Envg, ItemBoxPoint DrumCan)
{
    /// <summary>
    /// The point of one opening event's box.
    /// </summary>
    /// <param name="eventIndex">Opening event, 0 for the ENVG and 1 for the drum can.</param>
    /// <returns>The box's point.</returns>
    public ItemBoxPoint Of(int eventIndex) => eventIndex == 0 ? Envg : DrumCan;
}

/// <summary>
/// The four places each stage offers each of its two item boxes, and the pair a
/// round sets out.
/// </summary>
/// <remarks>
/// <para>
/// <b>Every row is the stage's own <c>ITEM</c> props.</b> A stage's <c>.geom</c>
/// names four candidates per box under its <c>ITEM</c> effect group —
/// <c>PRP_ENVG01</c>…<c>04</c> and <c>PRP_DRUM01</c>…<c>04</c> — read here with
/// Haven's GEOM reader (<c>GeomFile.GeoEffects</c>) from the disc's
/// <c>game/stage/&lt;stage&gt;/&lt;stage&gt;.geom</c>. The table was generated, not
/// typed: re-read the stages rather than editing a row.
/// </para>
/// <para>
/// <b>The wire point is the prop's, scaled.</b> Every box event of the captures —
/// fifteen distinct points over Blood Bath, Hazard House, Midtown Maelstrom and Virtuous
/// Vista — is one of its stage's candidates as <c>(x / 10, y + 250, z / 10)</c>,
/// each truncated toward zero, a value within a hundredth of a whole number taking
/// that number (the props store <c>4999.999</c> for <c>5000</c>). Box 1 is always an
/// ENVG candidate and box 2 always a drum candidate.
/// </para>
/// <para>
/// <b>The candidate is the round's.</b> The same stage sets its boxes out on
/// different candidates from one round to the next (Blood Bath's captures show all
/// four of each), so the pair is chosen per round. It is a function of the map and
/// the round number alone, so every peer of the room is told the same pair, and it
/// is seeded per process, so it is not the same pair every match.
/// </para>
/// <para>
/// <b>Two stages set out no box.</b> Urban Ultimatum (<c>n003a</c>, map 3) and
/// <c>n024a</c> (map 19) carry no ENVG or drum props, only cardboard boxes, and the
/// host chooses its boxes from those props, so <see cref="For"/> answers them with no
/// pair and the round writes the filler alone. A map id with no stage at all (none,
/// or the table's placeholder) is answered with Blood Bath's candidates, the room
/// this host serves by default, as the spawn table does.
/// </para>
/// </remarks>
public static class ItemBoxPlacementUtils
{
    /// <summary>The stage whose candidates answer a map with none of its own.</summary>
    public const int DefaultMap = MapSpawnUtils.DefaultMap;

    /// <summary>The stages that state no ENVG or drum prop: Urban Ultimatum and <c>n024a</c>.</summary>
    private static readonly HashSet<int> BoxlessMaps = [3, 19];

    /// <summary>Candidates a stage offers each box.</summary>
    public const int CandidateCount = 4;

    /// <summary>
    /// The candidates by map id, in <see cref="MatchMapUtils"/>'s numbering: the four
    /// ENVG points, then the four drum can points, each in prop order 01 to 04.
    /// </summary>
    private static readonly Dictionary<int, (ItemBoxPoint[] Envg, ItemBoxPoint[] DrumCan)> Candidates = new()
    {
        [1] = ( // n001a Forest Firefight
            [new(2750, 659, -1700), new(3150, 250, 100), new(100, 150, -1000), new(-1100, 1800, 1650)],
            [new(550, 130, -1700), new(1000, 4256, 1000), new(-1000, 2377, -1400), new(-1900, 4320, 2100)]),
        [2] = ( // n002a Ambush Alley
            [new(-1475, 714, -12531), new(-200, -1087, -10081), new(981, 250, -8793), new(-2812, 250, -13093)],
            [new(1056, 250, -7900), new(-1212, 250, -10712), new(-306, -1000, -10081), new(2943, 250, -8450)]),
        [4] = ( // n004a Gronznyj Grad
            [new(1199, 2250, -7757), new(3149, 3250, -7594), new(-2213, 1250, -4957), new(2336, 8250, -5963)],
            [new(1586, 4250, -8194), new(2474, 5250, -8025), new(6999, 8250, -10919), new(-75, 4250, -5963)]),
        [5] = ( // n005a Coppertown Conflict
            [new(75, -4750, -4325), new(-1475, 4250, -1000), new(-900, 5079, 900), new(-1450, 4625, 2850)],
            [new(200, 365, 2675), new(1525, 5250, 1100), new(1025, 250, -2075), new(700, -4750, -2350)]),
        [6] = ( // n006a Hazard House
            [new(1000, 10753, -1675), new(3900, 250, 1300), new(137, 150, -2200), new(-1625, 375, 1437)],
            [new(2325, 250, 1656), new(-200, 375, 1500), new(-550, -4750, 800), new(1543, 125, -1950)]),
        [7] = ( // n007a Blood Bath
            [new(-350, -5625, -600), new(550, -5625, -300), new(-350, -5625, 800), new(550, -5625, 500)],
            [new(2450, 254, 2450), new(-2100, 250, -2500), new(-1400, 5250, 150), new(1600, 5250, 200)]),
        [8] = ( // n008a Tomb of Tubes
            [new(-11, 1250, -2667), new(-59, 1250, 1862), new(804, -4750, 2097), new(-927, -750, -267)],
            [new(-4824, 750, 983), new(4490, 5250, 722), new(2491, -4750, 2296), new(-1196, -750, 332)]),
        [9] = ( // n009a Ravaged Riverfront
            [new(-500, -3750, -3750), new(500, -3750, -3125), new(-500, -3750, -3125), new(500, -3750, -3750)],
            [new(0, -2750, -5050), new(0, -2750, -2050), new(-100, 1750, -3500), new(100, 1750, -3500)]),
        [10] = ( // n010a Silo Sunset
            [new(900, -5768, -500), new(2243, -5750, 6), new(900, -5000, 1200), new(1600, -5750, 500)],
            [new(-600, -11750, 1000), new(4537, 219, -181), new(1025, -5750, 675), new(1118, -5750, 2118)]),
        [11] = ( // n018a Icebound Inferno
            [new(2662, -2750, 5068), new(3840, -12900, 7796), new(6953, -12887, 11178), new(2909, -7750, 6684)],
            [new(8431, -11750, 4125), new(4050, -15975, 11600), new(-537, -12066, 4650), new(8625, -12750, 10175)]),
        [12] = ( // n012a Midtown Maelstrom
            [new(43, 250, -10093), new(-2762, 625, -11000), new(4950, 250, -9731), new(456, 8375, -11681)],
            [new(81, 250, -7243), new(-2762, 625, -11575), new(6368, 375, -6150), new(1406, 8375, -10368)]),
        [13] = ( // n013a Winter Warehouse
            [new(2700, 500, -1000), new(-350, 500, 1000), new(1550, 6000, -400), new(550, 12000, 450)],
            [new(-2300, 1625, 200), new(-650, 6000, 200), new(-1150, 11500, -2350), new(3100, 11750, -250)]),
        [14] = ( // n014a Virtuous Vista
            [new(-512, 1250, 193), new(275, 1906, 4575), new(3775, 9616, 6043), new(-3243, 110, 6306)],
            [new(-2193, 1223, 668), new(-18, 6509, 6081), new(106, 1374, 7700), new(-1325, -587, 3312)]),
        [15] = ( // n015a Outer Outlet
            [new(-5368, -688, -2525), new(1968, 250, 337), new(-1812, 4250, -1162), new(-856, 4250, -2443)],
            [new(-2881, 250, -3212), new(-387, 4250, -412), new(2518, 250, 1587), new(306, 4250, -1525)]),
        [17] = ( // sm_dd Desert Duel
            [new(10774, -2230, 11406), new(14149, -1925, 6235), new(5650, 3979, 10681), new(8243, -626, 9103)],
            [new(8822, 1112, 8230), new(8120, 2456, 11318), new(8233, 257, 6275), new(10651, 1900, 8315)]),
        [18] = ( // sm_ll Lethal Leviathan
            [new(2662, -2750, 5068), new(3840, -12900, 7796), new(6953, -12887, 11178), new(2909, -7750, 6684)],
            [new(5062, -12900, 6443), new(4337, 250, 8968), new(7912, -12898, 11418), new(1362, -12556, 8493)]),
        [20] = ( // n022a Quaint Quarrel
            [new(-5115, 970, 6806), new(-5115, 970, 6806), new(-5115, 970, 6806), new(-5115, 970, 6806)],
            [new(-3089, 400, 6065), new(-6823, 270, 5408), new(-6823, 270, 5408), new(-4354, 525, 8814)]),
        [21] = ( // n023a Jade Junction
            [new(-9499, 4475, -26943), new(-4900, 4475, -27250), new(-5837, 4378, -22737), new(-7165, 4444, -24673)],
            [new(-4750, 2225, -23600), new(-9900, 4229, -24400), new(-6765, 4369, -23901), new(-6382, 4404, -26690)]),
        [22] = ( // n020a Eastern Europe
            [new(173, 5550, -10619), new(-3547, 3750, -12829), new(142, 3750, -16409), new(1702, 3750, -7082)],
            [new(1914, 3850, -8060), new(2128, 6250, -12919), new(-1289, 6050, -8927), new(-2816, 3850, -12377)]),
        [23] = ( // n025a Turmoil Town
            [new(2475, 2249, -75), new(6475, 4250, -5055), new(6825, 8250, -6705), new(2925, 250, -2355)],
            [new(1575, 250, -2075), new(5475, 250, -3255), new(7275, 4250, -4455), new(4275, 250, -2722)]),
        [24] = ( // n026a Nuclear Nival
            [new(4012, 2226, 137), new(-4837, 2345, -112), new(-4437, 2759, -1012), new(-4837, 1932, 537)],
            [new(-4787, 1873, 1062), new(4137, 2431, -412), new(87, 1750, 962), new(287, 1750, 962)]),
        [25] = ( // s01a60l Advent Palace
            [new(125, 4250, -2125), new(-125, 250, 2725), new(-475, 250, 2275), new(275, 250, 2725)],
            [new(625, 250, 2475), new(125, 4250, -2125), new(525, 250, -225), new(525, 250, -325)]),
        [26] = ( // s04a70l Port Area
            [new(125, 250, -4675), new(-75, 250, 2875), new(-725, 250, 2525), new(425, 250, 2875)],
            [new(825, 250, 2825), new(-275, 250, -4775), new(725, 546, -1325), new(725, 453, -1475)]),
    };

    /// <summary>
    /// The process's own seed for the round's choice, so two matches on the same map
    /// do not set their boxes out on the same candidates.
    /// </summary>
    private static readonly int Seed = Random.Shared.Next();

    /// <summary>
    /// The pair of boxes a round sets out.
    /// </summary>
    /// <param name="map">Map id of the round.</param>
    /// <param name="roundNumber">The room's round number, which the choice follows.</param>
    /// <returns>The ENVG and drum can points of the round, or <c>null</c> on a stage that sets out none.</returns>
    public static ItemBoxPlacement? For(int map, int roundNumber)
    {
        if (BoxlessMaps.Contains(map))
        {
            return null;
        }

        var candidates = Candidates.TryGetValue(map, out var stage) ? stage : Candidates[DefaultMap];
        return new(
            candidates.Envg[Choose(map, roundNumber, 0)],
            candidates.DrumCan[Choose(map, roundNumber, 1)]);
    }

    /// <summary>
    /// Whether a round on a map sets out its two boxes at all.
    /// </summary>
    /// <param name="map">Map id of the round.</param>
    /// <returns><c>false</c> on a stage that states no ENVG or drum prop.</returns>
    public static bool SetsOutBoxes(int map) => !BoxlessMaps.Contains(map);

    /// <summary>
    /// Which candidate one box of one round takes.
    /// </summary>
    /// <param name="map">Map id of the round.</param>
    /// <param name="roundNumber">The room's round number.</param>
    /// <param name="box">0 for the ENVG, 1 for the drum can.</param>
    /// <returns>The candidate's index, from zero.</returns>
    private static int Choose(int map, int roundNumber, int box)
    {
        var mixed = (uint)HashCode.Combine(Seed, map, roundNumber, box);
        return (int)(mixed % CandidateCount);
    }
}
