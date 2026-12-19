using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Match;

/// <summary>
/// The areas a round's rule raises on its stage, in the order the host writes them.
/// </summary>
/// <remarks>
/// <para>
/// <b>The script decides, the props place.</b> Every stage's <c>proc 46</c> runs the
/// rule's own setup and then, for any rule but Base, <c>proc 60</c>, which raises the
/// rule's team areas (<c>chara [bed7a5] -weaponbase 1 -team N -prp …</c>):
/// </para>
/// <list type="bullet">
/// <item>Team Deathmatch, Sneaking and any rule not named below: <c>PRP_TDM_SUPBASE_A/B</c>.</item>
/// <item>Capture: <c>PRP_CAP_SUPBASE_A/B</c>. Bomb: <c>PRP_BOMB_SUPBASE_A/B</c>.</item>
/// <item>Deathmatch: <c>PRP_DM_SUPBASE</c> alone, as team 1. Sneaking Capture:
/// <c>PRP_SCAP_SUPBASE</c> alone. Interval: <c>PRP_CT_SUPBASE_B</c> alone.</item>
/// <item>Rescue, Team Sneaking and Stealth Deathmatch: none.</item>
/// </list>
/// <para>
/// <b>Race's team areas are its spawns.</b> Its script raises none, but the host writes
/// each side's spawn point as a four-point team area behind the trace targets, team 0
/// first (<see cref="StageRaceAreaTableUtils"/>): the home gates as a round opens, the
/// side's last goal once it has scored.
/// </para>
/// <para>
/// Base's <c>proc 56</c> raises the two home areas instead, each a four-point outline
/// (<c>PRP_HOMEBASE_A/B</c> with <c>-resp1</c>…<c>-resp4</c>), and then three bases, or
/// five once the stage holds ten players (<c>if (ComGetStagePlayers &lt; 10)</c>). Bomb's
/// <c>proc 55</c> places the bomb and raises <c>PRP_BOMB_AREA01/02</c> before
/// <c>proc 60</c> runs, which is why its custom point leads its run
/// (<c>bomb-rule</c> t+7.642: the point, the two areas, the two team areas).
/// </para>
/// <para>
/// <b>A team area's index is its side and swaps with the sides.</b>
/// <c>swap-spawnpoint-side-between-rounds-enabled</c> writes A's centre under team 0
/// in its first round and under team 1 in its second (t+72.215), and the record's own
/// node index stays 0 then 1. A base area's index is the base's number.
/// </para>
/// <para>
/// <b>The client packs a prop's centre to tens.</b> Every captured centre is its prop
/// truncated toward zero to a multiple of ten — Blood Bath's <c>PRP_CAP_SUPBASE_A</c>
/// (−23562.5, 0, 23250) is written (−23560, 0, 23250), Midtown's <c>PRP_HOMEBASE_A</c>
/// (−40937, 125, −109937) is written (−40930, 120, −109930) — while the outline's
/// points are written whole.
/// </para>
/// </remarks>
public static class StageAreaUtils
{
    /// <summary>Players below which a Base stage places three bases rather than five.</summary>
    public const int FullBaseStagePlayers = 10;

    /// <summary>Bases a Base stage places for a room below <see cref="FullBaseStagePlayers"/>.</summary>
    public const int SmallBaseCount = 3;

    /// <summary>Bases a Base stage places for a full room.</summary>
    public const int FullBaseCount = 5;

    /// <summary>A team area that is its centre alone.</summary>
    private const byte CentreOutline = 2;

    /// <summary>A team area or base drawn by its four points.</summary>
    private const byte FourPointOutline = 3;

    /// <summary>A Bomb area: a centre, and four points the client is handed but does not draw.</summary>
    private const byte BombOutline = 1;

    /// <summary>The side a single team area is raised for: the scripts' <c>-team 1</c>.</summary>
    private const byte SingleAreaTeam = 1;

    // Positions in StageAreaPlacements.TeamPoints.
    private const int TeamDeathmatchPair = 0;
    private const int CapturePair = 2;
    private const int BombPair = 4;
    private const int IntervalArea = 7;
    private const int DeathmatchArea = 8;
    private const int SneakingCaptureArea = 9;

    /// <summary>Bases a Base stage places for its players.</summary>
    /// <param name="players">Players the stage holds.</param>
    /// <returns>Three, or five from <see cref="FullBaseStagePlayers"/>.</returns>
    public static int BaseCount(int players) =>
        players < FullBaseStagePlayers ? SmallBaseCount : FullBaseCount;

    /// <summary>The areas a round raises.</summary>
    /// <param name="map">The round's map.</param>
    /// <param name="rule">The round's rule.</param>
    /// <param name="players">Players the room holds, which sets Base's base count.</param>
    /// <param name="sidesSwapped">Whether the round plays with its sides swapped.</param>
    /// <param name="raceSpawns">
    /// Race's spawn point of each side, when its round is playing; the home gates
    /// otherwise.
    /// </param>
    /// <returns>The round's areas, split around its objective points.</returns>
    public static StageAreaSet For(int map, int rule, int players, bool sidesSwapped, (int TeamZero, int TeamOne)? raceSpawns)
    {
        if (rule == MatchRuleUtils.Race)
        {
            return new([], RaceSpawnAreas(map, raceSpawns ?? (sidesSwapped ? (1, 0) : (0, 1))));
        }

        if (!StageAreaTableUtils.TryFor(map, out var stage))
        {
            return StageAreaSet.None;
        }

        return rule switch
        {
            MatchRuleUtils.Base => new([.. HomeAreas(stage, sidesSwapped), .. Bases(stage, players)], []),
            MatchRuleUtils.Bomb => new([], [.. BombAreas(stage), .. TeamPair(stage, BombPair, sidesSwapped)]),
            MatchRuleUtils.Capture => new(TeamPair(stage, CapturePair, sidesSwapped), []),
            MatchRuleUtils.Deathmatch => new(SingleTeamArea(stage, DeathmatchArea), []),
            MatchRuleUtils.SneakingCapture => new(SingleTeamArea(stage, SneakingCaptureArea), []),
            MatchRuleUtils.Interval => new(SingleTeamArea(stage, IntervalArea), []),
            MatchRuleUtils.Rescue
                or MatchRuleUtils.TeamSneaking
                or MatchRuleUtils.StealthDeathmatch => StageAreaSet.None,
            _ => new(TeamPair(stage, TeamDeathmatchPair, sidesSwapped), []),
        };
    }

    /// <summary>The client's packing of a prop's centre: each value toward zero to tens.</summary>
    /// <param name="position">The prop.</param>
    /// <returns>The centre as the record carries it.</returns>
    private static StagePosition PackedCentre(StagePosition position) =>
        new(position.X / 10 * 10, position.Y / 10 * 10, position.Z / 10 * 10);

    /// <summary>A rule's two team areas, A then B, each a centre alone.</summary>
    private static List<StageArea> TeamPair(StageAreaPlacements stage, int first, bool sidesSwapped)
    {
        var areas = new List<StageArea>();
        for (var side = 0; side < 2; side++)
        {
            if (StageAreaPlacements.At(stage.TeamPoints, first + side) is { } centre)
            {
                areas.Add(new(RoomRecordKind.TeamArea, SideOf(side, sidesSwapped), CentreOutline, PackedCentre(centre), []));
            }
        }

        return areas;
    }

    /// <summary>A rule's one team area, raised for team 1.</summary>
    private static List<StageArea> SingleTeamArea(StageAreaPlacements stage, int index) =>
        StageAreaPlacements.At(stage.TeamPoints, index) is { } centre
            ? [new(RoomRecordKind.TeamArea, SingleAreaTeam, CentreOutline, PackedCentre(centre), [])]
            : [];

    /// <summary>Base's two home areas, A then B, each a four-point outline.</summary>
    private static List<StageArea> HomeAreas(StageAreaPlacements stage, bool sidesSwapped)
    {
        var areas = new List<StageArea>();
        for (var side = 0; side < 2; side++)
        {
            if (StageAreaPlacements.AreaAt(stage.HomeAreas, side) is { } area)
            {
                areas.Add(new(
                    RoomRecordKind.TeamArea,
                    SideOf(side, sidesSwapped),
                    FourPointOutline,
                    PackedCentre(area.Centre),
                    area.Points));
            }
        }

        return areas;
    }

    /// <summary>Base's bases, as many as its players open.</summary>
    private static List<StageArea> Bases(StageAreaPlacements stage, int players) =>
        Enumerable.Range(0, BaseCount(players))
            .Select(index => (Index: index, Area: StageAreaPlacements.AreaAt(stage.Bases, index)))
            .Where(entry => entry.Area is not null)
            .Select(entry => new StageArea(
                RoomRecordKind.BaseArea,
                (byte)entry.Index,
                FourPointOutline,
                PackedCentre(entry.Area!.Value.Centre),
                entry.Area.Value.Points))
            .ToList();

    /// <summary>Bomb's two areas, each on the corners of the base with its number.</summary>
    private static List<StageArea> BombAreas(StageAreaPlacements stage) =>
        Enumerable.Range(0, 2)
            .Select(index => (
                Index: index,
                Centre: StageAreaPlacements.At(stage.BombAreas, index),
                Corners: StageAreaPlacements.AreaAt(stage.Bases, index)))
            .Where(entry => entry.Centre is not null)
            .Select(entry => new StageArea(
                RoomRecordKind.BaseArea,
                (byte)entry.Index,
                BombOutline,
                PackedCentre(entry.Centre!.Value),
                entry.Corners?.Points ?? []))
            .ToList();

    /// <summary>Race's two spawn areas, team 0 first.</summary>
    private static List<StageArea> RaceSpawnAreas(int map, (int TeamZero, int TeamOne) spawns)
    {
        var areas = new List<StageArea>();
        foreach (var (side, point) in new[] { (0, spawns.TeamZero), (1, spawns.TeamOne) })
        {
            if (StageRaceAreaTableUtils.AreaOf(map, point) is { } area)
            {
                areas.Add(new(RoomRecordKind.TeamArea, (byte)side, FourPointOutline, PackedCentre(area.Centre), area.Points));
            }
        }

        return areas;
    }

    /// <summary>The side a team area is raised for: its own, or the other one on a swapped round.</summary>
    private static byte SideOf(int side, bool sidesSwapped) => (byte)(sidesSwapped ? 1 - side : side);
}
