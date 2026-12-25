using System.Globalization;

namespace Mgo2Server.GameplayServer.Match;

/// <summary>
/// Where each side of each rule spawns on each stage: at a round's start and after a death.
/// </summary>
/// <remarks>
/// <para>
/// <b>The points are the stage's own markers, and the rule chooses the family.</b> Every
/// stage's script hands <c>ComNetPlayerSetArgs</c> (<c>SpawnPoints_LoadFromScript</c>, ELF
/// <c>0x759558</c>) one list per rule and side. All 21 stages name the same families, which
/// <see cref="SetsOf"/> states; the points are embedded from <c>Match/Data/spawn-points.txt</c>,
/// written by <c>tools/extract_spawn_points.py</c>. Thirty recorded matches of six rules
/// start on these markers.
/// </para>
/// <para>
/// <b>The free-for-all rules have no sides here.</b> Deathmatch, Stealth Deathmatch and
/// Sneaking Capture hand both sides the same 32 points spread over the stage
/// (<see cref="IsShared"/>).
/// </para>
/// <para>
/// The scripts name a <c>PRP_MINI_*</c> twin of each list for a room of eight players or
/// fewer (<c>Gcl_ComHostingSmallRoom</c>, <c>0x749858</c>). This host always states a cap of
/// at least <see cref="Rooms.RoomStateBodyConstants.DefaultMaximumCharacters"/>, so no client
/// of it takes that branch and the twins are left out.
/// </para>
/// </remarks>
public static class MapSpawnUtils
{
    /// <summary>The stage whose points answer a map the table does not hold.</summary>
    public const int DefaultMap = 7;

    private const string ResourceName = "match/spawn-points";
    private const string RespawnPrefix = "RES_";

    private static readonly Dictionary<(int Map, string Set), MapEntryPoint[]> Points = Read();

    /// <summary>The points a side starts a round on, in the order the host hands them out.</summary>
    /// <param name="map">Map id from a rotation triple.</param>
    /// <param name="rule">Rule id from a rotation triple.</param>
    /// <param name="team">Raw team byte, where <c>1</c> is the second team and anything else the first.</param>
    /// <param name="sidesSwapped">Whether the round plays with its sides swapped.</param>
    /// <returns>The points, each at the height an entry states.</returns>
    public static IReadOnlyList<MapEntryPoint> InitialPointsOf(int map, int rule, byte team, bool sidesSwapped) =>
        PointsOf(map, SetsOf(rule).Initial, rule, team, sidesSwapped);

    /// <summary>The points a side comes back on after a death.</summary>
    /// <param name="map">Map id from a rotation triple.</param>
    /// <param name="rule">Rule id from a rotation triple.</param>
    /// <param name="team">Raw team byte, where <c>1</c> is the second team and anything else the first.</param>
    /// <param name="sidesSwapped">Whether the round plays with its sides swapped.</param>
    /// <returns>The points, each at the height an entry states.</returns>
    public static IReadOnlyList<MapEntryPoint> RespawnPointsOf(int map, int rule, byte team, bool sidesSwapped) =>
        PointsOf(map, SetsOf(rule).Respawn, rule, team, sidesSwapped);

    /// <summary>Whether a rule spawns every player on one shared set of points, whatever its side.</summary>
    /// <remarks>
    /// The rules <c>SpawnPoints_ChooseInitial</c> (<c>0x759F18</c>) deals in shuffled order:
    /// its mask is <c>0x9001</c>.
    /// </remarks>
    /// <param name="rule">Rule id from a rotation triple.</param>
    /// <returns><c>true</c> when both sides share the points.</returns>
    public static bool IsShared(int rule) =>
        rule is MatchRuleUtils.Deathmatch or MatchRuleUtils.StealthDeathmatch or MatchRuleUtils.SneakingCapture;

    /// <summary>Whether the table holds a map's own points.</summary>
    /// <param name="map">Map id from a rotation triple.</param>
    /// <returns><c>true</c> when the map has points of its own.</returns>
    public static bool IsMeasured(int map) => Points.ContainsKey((map, "DEATHMATCH"));

    /// <summary>
    /// The marker families a rule spawns on. Any rule the scripts do not name takes Team
    /// Deathmatch's, as their <c>default</c> does; Sneaking's two teams do too.
    /// </summary>
    private static (string Initial, string Respawn) SetsOf(int rule) => rule switch
    {
        MatchRuleUtils.Deathmatch => ("DEATHMATCH", "DEATHMATCH"),
        MatchRuleUtils.StealthDeathmatch => ("SDM", "SDM"),
        MatchRuleUtils.SneakingCapture => ("SCAP", "SCAP"),
        MatchRuleUtils.Rescue => ("RESCUE", "RESCUE"),
        MatchRuleUtils.TeamSneaking => ("TEAM_SNEAKING", "TEAM_SNEAKING"),
        MatchRuleUtils.Capture => WithRespawns("KEROTAN_RUGBY"),
        MatchRuleUtils.Base => WithRespawns("HOMEBASE"),
        MatchRuleUtils.Bomb => WithRespawns("BOMB"),
        MatchRuleUtils.Interval => WithRespawns("COMBAT_TRAINING"),
        MatchRuleUtils.Race => WithRespawns("HOMEGATE"),
        _ => WithRespawns("TEAM_DEATHMATCH"),
    };

    private static (string Initial, string Respawn) WithRespawns(string family) => (family, RespawnPrefix + family);

    /// <summary>
    /// A set's points for a team. Team 0 holds side A, and the two trade sides on a swapped
    /// round (<c>P2P_GetSideOfTeam</c>, <c>0x7502D8</c>).
    /// </summary>
    private static MapEntryPoint[] PointsOf(int map, string family, int rule, byte team, bool sidesSwapped)
    {
        var set = IsShared(rule) ? family : family + ((team == 1) != sidesSwapped ? "_B" : "_A");
        return Points.TryGetValue((map, set), out var points) ? points : Points[(DefaultMap, set)];
    }

    /// <summary>Reads the embedded table, each point lifted as the host lifts it.</summary>
    private static Dictionary<(int Map, string Set), MapEntryPoint[]> Read()
    {
        using var stream = typeof(MapSpawnUtils).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The build carries no '{ResourceName}' resource.");
        using var reader = new StreamReader(stream);

        var sets = new Dictionary<(int Map, string Set), MapEntryPoint[]>();
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith('#'))
            {
                continue;
            }

            var fields = line.Split(' ');
            sets[(int.Parse(fields[0], CultureInfo.InvariantCulture), fields[1])] =
                [.. fields.Skip(2).Select(ParsePoint)];
        }

        return sets;
    }

    private static MapEntryPoint ParsePoint(string text)
    {
        var values = Array.ConvertAll(text.Split(','), value => int.Parse(value, CultureInfo.InvariantCulture));
        return new MapEntryPoint((short)values[0], values[1], values[2] + MapEntryPoint.HeightLift, values[3]);
    }
}
