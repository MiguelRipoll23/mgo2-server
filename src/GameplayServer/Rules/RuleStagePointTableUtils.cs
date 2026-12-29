namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Each stage's objective placements, in the stage's own world units: the two
/// Capture goals, the Rescue and Team Sneaking goals, the two Bomb areas, the five
/// Base points and the lost bomb's wait.
/// </summary>
/// <remarks>
/// <para>
/// <b>Read from the client's stage files, not from a capture.</b> Every value is
/// the position of a named prop in the stage's <c>.geom</c> props tree —
/// <c>PRP_RUGBY_GOAL_A0</c>, <c>PRP_RUGBY_GOAL_B0</c>, <c>PRP_RES_GOAL_00</c>,
/// <c>PRP_TEAM_SNEAKING_GOAL_01</c>, <c>PRP_BOMB_AREA01</c>/<c>02</c> and
/// <c>PRP_BASE01</c>…<c>PRP_BASE05</c> — resolved through Haven's dictionary with
/// the GEOM reader in <c>tools/stage-navigation/Stage</c>, truncated toward zero.
/// The minimap twins (<c>PRP_MINI_*</c>) are not read: a dedicated host is not a
/// player-hosting client, which is the same choice
/// <see cref="Match.CustomPointTableUtils"/> makes for the targets.
/// </para>
/// <para>
/// <b>The bomb's wait is the script's, not the props'.</b> Each stage's
/// <c>scenerio.gcx</c>, decompiled with <c>.gametools/gcl-vscode</c>, sets Bomb up
/// with <c>[79146e] -prop PRP_TGT_BOMB -resetcount 3 -resettime N</c>; <c>N</c> is
/// 30 on Gronznyj Grad, Virtuous Vista, Jade Junction and Perilous Palace, 15 on
/// Blood Bath and Silo Sunset, and 20 everywhere else.
/// </para>
/// <para>
/// <b>Every stage names both Capture goals.</b> <c>A0</c>/<c>A1</c> and
/// <c>B0</c>/<c>B1</c> share one point each, so one of each is kept. Which side
/// scores at which is the rule's (<see cref="RuleObjectiveUtils.CaptureGoalOf"/>),
/// not the table's.
/// </para>
/// <para>
/// The map keys are <see cref="Match.MatchMapUtils"/>'s ids, as
/// <c>docs/analysis/custom-points.md</c> §5 tabulates them;
/// <c>docs/protocol/RULE_HOST_OBJECTIVES.md</c> §6 says how to regenerate.
/// </para>
/// </remarks>
public static class RuleStagePointTableUtils
{
    private static readonly Dictionary<int, RuleStagePoints> Points = new()
    {
        // n001a — Forest Firefight
        [1] = new(
            new(5500, 3766, 14625),
            new(9000, 184, -20500),
            new(28500, 265, 5500),
            new(28500, 265, 5500),
            [new(1687, 2993, 23312), new(-17625, 3250, -19250)],
            [new(-4000, -112, 1000), new(18125, 4366, -28000), new(1000, 2250, 32000), new(30000, 0, 21250), new(-34000, -307, -2750)],
            20),

        // n002a — Ambush Alley
        [2] = new(
            new(-11000, 93, -112875),
            new(7750, 288, -87500),
            new(14500, 4000, -108000),
            new(14500, 4000, -108000),
            [new(-20000, 187, -112000), new(12000, 0, -90000)],
            [new(-1500, -906, -100500), new(9500, 125, -73000), new(-21000, 87, -130000), new(14500, 4000, -108000), new(-12000, 4125, -75500)],
            20),

        // n003a — Urban Ultimatum
        [3] = new(
            new(4000, 0, -20000),
            new(6875, 4000, 27500),
            new(-10498, 3999, 42044),
            new(18562, 15875, 9000),
            [new(-15500, 4000, -16000), new(16000, 4118, 31875)],
            [new(-8687, 10062, -3437), new(-6000, 0, 16000), new(12000, 4125, 25000), new(30062, -35, 45562), new(-2000, 0, -20000)],
            20),

        // n004a — Gronznyj Grad
        [4] = new(
            new(-20000, -124, -95000),
            new(30250, -124, -57625),
            new(66187, -125, -97437),
            new(10812, 0, -19250),
            [new(29187, 0, -97812), new(-29500, 0, -53875)],
            [new(68000, -125, -99125), new(-29875, 0, -43500), new(12000, 8000, -78562), new(32000, -125, -94500), new(6375, 125, -40500)],
            30),

        // n005a — Coppertown Conflict
        [5] = new(
            new(-29250, 0, 6000),
            new(14000, 0, 20000),
            new(-28000, 0, -6000),
            new(-28000, 0, -6000),
            [new(-8062, 127, 7000), new(-3000, -5000, -42125)],
            [new(-7000, 2, 19500), new(-35750, 0, 3500), new(11500, -5000, -23000), new(-14000, 4000, -18500), new(25000, 5000, 9500)],
            20),

        // n006a — Hazard House
        [6] = new(
            new(14625, 62, -2375),
            new(-32250, 62, -4875),
            new(-31000, 125, 10500),
            new(-31000, 125, 10500),
            [new(-3562, 49, 16250), new(-12750, 5125, -5375)],
            [new(-6000, -4875, 6000), new(11500, 5000, 1000), new(-29000, 5000, 500), new(21750, 125, -12500), new(-28625, -437, 18750)],
            20),

        // n007a — Blood Bath
        [7] = new(
            new(-19625, 71, -23500),
            new(24000, 4, 24500),
            new(-23375, 0, 24062),
            new(-24750, 10, 14625),
            [new(-17000, 509, -17125), new(15875, 511, 15000)],
            [new(-19500, 167, -9000), new(22000, 0, 6000), new(1000, -6000, 1000), new(-3500, -4000, 22500), new(14500, -4000, -21750)],
            15),

        // n008a — Tomb of Tubes
        [8] = new(
            new(24500, 0, 26000),
            new(29937, 2250, -25750),
            new(-42562, 4003, -23125),
            new(-42750, 4003, -22000),
            [new(28000, 2500, 11500), new(-36000, 0, 15000)],
            [new(-41687, 4000, -23000), new(-9687, 0, -8562), new(24000, 0, 26125), new(33000, 3000, -1812), new(-32812, -2750, -1437)],
            20),

        // n009a — Ravaged Riverfront
        [9] = new(
            new(26062, -125, -44000),
            new(-26062, -125, -27500),
            new(13000, -125, -35000),
            new(19000, -125, -35000),
            [new(-25000, 4000, -44125), new(5875, -4000, -28000)],
            [new(13000, 0, -55000), new(-14000, 0, -13000), new(0, 1500, -35000), new(11000, 0, -11000), new(-11562, 0, -59250)],
            20),

        // n010a — Silo Sunset
        [10] = new(
            new(-8125, -12000, 16000),
            new(32000, -12000, 7125),
            new(43375, -8624, 3750),
            new(43375, -8624, 3750),
            [new(-8125, -12000, 16000), new(8250, -5991, -3875)],
            [new(24000, -6000, -19500), new(32000, -6000, 20000), new(7000, -11500, 12062), new(30500, -11791, 0), new(8000, -6023, -3000)],
            15),

        // n018a — Icebound Inferno
        [11] = new(
            new(44500, -15581, 106187),
            new(30250, -13000, 32875),
            new(44501, -15918, 129982),
            new(44500, -15914, 130000),
            [new(-4125, -10561, 79000), new(89000, -12763, 58562)],
            [new(41750, -13000, 75000), new(76625, -12606, 59125), new(9500, -10288, 99000), new(-875, -12653, 50625), new(81125, -12750, 101375)],
            20),

        // n012a — Midtown Maelstrom
        [12] = new(
            new(3000, 2, -77500),
            new(7000, 0, -126250),
            new(-35125, 125, -105000),
            new(59500, 0, -81500),
            [new(3250, 2, -76000), new(562, 250, -114375)],
            [new(2562, 125, -99000), new(-5062, 0, -123250), new(3000, 2, -77500), new(-28500, 0, -93500), new(37000, 125, -114000)],
            20),

        // n013a — Winter Warehouse
        [13] = new(
            new(1750, 11252, 500),
            new(16500, 5750, -3500),
            new(51500, 3933, -5250),
            new(51500, 3933, -5250),
            [new(5000, 11050, -21000), new(10000, 250, -2125)],
            [new(8500, 250, -8500), new(4000, 5750, 9000), new(8750, 11127, -20750), new(37750, 8500, 3000), new(-19000, 8500, 1500)],
            20),

        // n014a — Virtuous Vista
        [14] = new(
            new(-23000, 86, 30000),
            new(22106, 1247, -3004),
            new(17687, 7994, 80000),
            new(11812, 8252, 98625),
            [new(-33000, 304, 50000), new(29000, 8153, 41000)],
            [new(-33562, 218, 49437), new(23750, 81, 22625), new(7500, 8060, 106750), new(11500, 7931, 54500), new(36750, 1503, -8625)],
            30),

        // n015a — Outer Outlet
        [15] = new(
            new(-26000, 0, -21000),
            new(16500, 250, 5062),
            new(8000, 0, -30500),
            new(8000, 0, -30500),
            [new(-3000, 375, 8000), new(-1000, 0, -17000)],
            [new(-12000, 0, -4000), new(28000, 0, -23500), new(-33000, -4000, 6000), new(-33000, 0, -17500), new(46000, 0, 13000)],
            20),

        // sm_dd — Desert Duel
        [17] = new(
            new(156500, -2482, 71419),
            new(83966, -2025, 113754),
            new(145919, -2500, 88959),
            new(50799, -350, 86741),
            [new(106731, -2281, 84567), new(104985, -2434, 116249)],
            [new(60114, -502, 101185), new(151362, -2123, 77605), new(96563, -1617, 86171), new(97003, -240, 65967), new(109889, 2032, 118434)],
            20),

        // sm_ll — Lethal Leviathan
        [18] = new(
            new(13451, 0, 8642),
            new(-13481, 0, 8506),
            new(60, 0, 65543),
            new(31, 0, 60871),
            [new(-18323, 0, 19515), new(13562, 0, 998)],
            [new(17484, 0, -7797), new(17948, 150, 26163), new(23, 150, 8970), new(-18010, 0, 26204), new(-18585, 150, -16701)],
            20),

        // n024a — Perilous Palace
        [19] = new(
            new(-64539, 9050, -232216),
            new(-142705, 11000, -181199),
            new(-60236, 9050, -232783),
            new(-145634, 10950, -187714),
            [new(-91874, 8950, -180260), new(-130375, 11000, -235473)],
            [new(-102473, 9000, -177542), new(-80008, 10700, -220423), new(-130278, 11050, -233956), new(-135405, 12200, -220531), new(-106492, 12200, -225375)],
            30),

        // n022a — Quaint Quarrel
        [20] = new(
            new(-64362, 0, 50326),
            new(-34054, 0, 64240),
            new(-60081, 0, 86518),
            new(-21133, 0, 37748),
            [new(-55626, 100, 53407), new(-34943, 100, 65045)],
            [new(-79726, 0, 80341), new(-48884, 0, 57134), new(-21325, 0, 45747), new(-63569, 4100, 55759), new(-30868, 4100, 53491)],
            20),

        // n023a — Jade Junction
        [21] = new(
            new(-72393, 4033, -274747),
            new(-67543, 2390, -214462),
            new(-95988, 4268, -269428),
            new(-95988, 4268, -269428),
            [new(-82946, 3961, -272929), new(-74081, 4146, -247931)],
            [new(-94536, 4275, -269433), new(-74603, 2441, -216448), new(-50555, 4236, -270557), new(-74072, 4009, -248500), new(-48435, 4192, -242602)],
            30),

        // n020a — Eastern Europe
        [22] = new(
            new(-7822, 5200, -92101),
            new(14739, 5200, -133842),
            new(34238, 6200, -181894),
            new(34238, 6200, -181894),
            [new(-9332, 5200, -133552), new(29488, 3100, -84324)],
            [new(27202, 3100, -134026), new(-19509, 3100, -91972), new(7962, 5200, -114098), new(30478, 3100, -85313), new(-25987, 3100, -143375)],
            20),

        // n025a — Turmoil Town
        [23] = new(
            new(27000, 0, -20500),
            new(67000, 0, -28000),
            new(49500, 0, -5250),
            new(49500, 0, -5250),
            [new(67000, 0, -28000), new(42000, 8000, -54000)],
            [new(60600, 4000, -37700), new(70500, 0, -26800), new(41700, 0, -37700), new(41800, 0, -2700), new(62700, 8000, -57300)],
            20),

        // n026a — Nuclear Nival
        [24] = new(
            new(-19250, 1500, 20250),
            new(39750, 2129, -5250),
            new(-6250, 2500, 58250),
            new(-6250, 2500, 58250),
            [new(1750, 1500, 15250), new(-42750, 1513, 22250)],
            [new(-39250, 1514, 6250), new(37250, 1508, 7250), new(-13750, 1500, 5750), new(-16250, 1502, 52250), new(24250, 6568, -14750)],
            20),

        // s01a60l — Advent Palace
        [25] = new(
            new(9750, 0, 8750),
            new(1250, 4000, -21250),
            new(31250, 0, 2750),
            new(31250, 0, 2750),
            [new(8750, 0, -2750), new(17250, 0, 21750)],
            [new(6250, 0, 17750), new(3750, 125, -21750), new(2750, 0, 5750), new(31250, 0, 4750), new(-15750, 125, -15750)],
            20),

        // s04a70l — Port Area
        [26] = new(
            new(15250, 99, 3750),
            new(-3750, 0, -46250),
            new(44750, 250, -7250),
            new(44750, 250, -7250),
            [new(11750, 201, -14250), new(16750, 0, 23750)],
            [new(4750, 0, 20750), new(5750, 0, -44250), new(4750, 387, -750), new(39250, 250, 1250), new(-10750, 0, -33250)],
            20),
    };

    /// <summary>The objective placements of a map, when this table holds the map.</summary>
    /// <param name="map">Map id, as <see cref="Match.MatchMapUtils"/> numbers it.</param>
    /// <param name="points">The map's placements.</param>
    /// <returns><c>true</c> when the map has a row.</returns>
    public static bool TryFor(int map, out RuleStagePoints points) =>
        Points.TryGetValue(map, out points);
}
