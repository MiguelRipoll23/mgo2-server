using System.Collections.Frozen;

namespace Mgo2Server.GameplayServer.Match;

/// <summary>
/// Where each side of each rule spawns on each stage: at a round's start and after a death.
/// </summary>
/// <remarks>
/// <para>
/// <b>The points are the stage's own markers, and the rule chooses the list.</b> Every
/// stage's script hands <c>ComNetPlayerSetArgs</c> (<c>SpawnPoints_LoadFromScript</c>, ELF
/// <c>0x759558</c>) one list per rule and side. <see cref="StageSpawnFileUtils"/> reads them
/// from the build. Thirty recorded matches of six rules start on these markers.
/// </para>
/// <para>
/// <b>The free-for-all rules have no sides here.</b> Deathmatch, Stealth Deathmatch and
/// Sneaking Capture hand both sides the same 32 points spread over the stage
/// (<see cref="IsShared"/>).
/// </para>
/// <para>
/// <b>Sneaking's Snake and Mk. II have sixteen points each of their own</b>
/// (<c>-sne_init</c>), and the host picks one at random (<c>0x759F18</c>). Later respawns are
/// the client's own choice (<c>0x759BD0</c>).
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
    /// <summary>The stage whose points answer a map no file states.</summary>
    public const int DefaultMap = 7;

    private static readonly Lazy<FrozenDictionary<int, StageSpawns>> Stages = new(StageSpawnFileUtils.ReadEmbedded);

    /// <summary>
    /// Reads every stage's spawns, so a faulty file stops the process at its start and not a
    /// room at its first round.
    /// </summary>
    /// <returns>How many stages have spawns.</returns>
    /// <exception cref="InvalidDataException">Thrown when a file is faulty or the default map has none.</exception>
    public static int Load() =>
        IsMeasured(DefaultMap)
            ? Stages.Value.Count
            : throw new InvalidDataException($"The build carries no spawn file for the default map {DefaultMap}.");

    /// <summary>The markers a side starts a round on, in the order the host hands them out.</summary>
    /// <param name="map">Map id from a rotation triple.</param>
    /// <param name="rule">Rule id from a rotation triple.</param>
    /// <param name="team">Raw team byte, where <c>1</c> is the second team and anything else the first.</param>
    /// <param name="sidesSwapped">Whether the round plays with its sides swapped.</param>
    /// <returns>The markers.</returns>
    public static IReadOnlyList<SpawnMarker> InitialMarkersOf(int map, int rule, byte team, bool sidesSwapped) =>
        SpawnsOf(map, rule, team, sidesSwapped).Initial;

    /// <summary>The markers a side comes back on after a death.</summary>
    /// <param name="map">Map id from a rotation triple.</param>
    /// <param name="rule">Rule id from a rotation triple.</param>
    /// <param name="team">Raw team byte, where <c>1</c> is the second team and anything else the first.</param>
    /// <param name="sidesSwapped">Whether the round plays with its sides swapped.</param>
    /// <returns>The markers.</returns>
    public static IReadOnlyList<SpawnMarker> RespawnMarkersOf(int map, int rule, byte team, bool sidesSwapped)
    {
        var spawns = SpawnsOf(map, rule, team, sidesSwapped);
        return spawns.Respawn ?? spawns.Initial;
    }

    /// <summary>The markers Sneaking's Snake or Mk. II enters on.</summary>
    /// <param name="map">Map id from a rotation triple.</param>
    /// <param name="isMarkTwo">Whether the player is Mk. II rather than Snake.</param>
    /// <returns>The markers, as many for the one as for the other on every map.</returns>
    public static IReadOnlyList<SpawnMarker> SneakingMarkersOf(int map, bool isMarkTwo)
    {
        var sneaking = StageOf(map).Sneaking;
        return isMarkTwo ? sneaking.MarkTwo : sneaking.Snake;
    }

    /// <summary>Whether a rule spawns every player on one shared set of points, whatever its side.</summary>
    /// <remarks>
    /// The rules <c>SpawnPoints_ChooseInitial</c> (<c>0x759F18</c>) deals in shuffled order:
    /// its mask is <c>0x9001</c>.
    /// </remarks>
    /// <param name="rule">Rule id from a rotation triple.</param>
    /// <returns><c>true</c> when both sides share the points.</returns>
    public static bool IsShared(int rule) =>
        rule is MatchRuleUtils.Deathmatch or MatchRuleUtils.StealthDeathmatch or MatchRuleUtils.SneakingCapture;

    /// <summary>Whether a map has points of its own.</summary>
    /// <param name="map">Map id from a rotation triple.</param>
    /// <returns><c>true</c> when a file states the map's points.</returns>
    public static bool IsMeasured(int map) => Stages.Value.ContainsKey(map);

    private static StageSpawns StageOf(int map) =>
        Stages.Value.TryGetValue(map, out var stage) ? stage : Stages.Value[DefaultMap];

    /// <summary>
    /// A team's markers in a rule. Team 0 holds side A, and the two trade sides on a swapped
    /// round (<c>P2P_GetSideOfTeam</c>, <c>0x7502D8</c>). Any rule the scripts do not name
    /// takes Team Deathmatch's, as their <c>default</c> does; Sneaking's two teams do too.
    /// </summary>
    private static SideSpawns SpawnsOf(int map, int rule, byte team, bool sidesSwapped)
    {
        var stage = StageOf(map);
        return rule switch
        {
            MatchRuleUtils.Deathmatch => new SideSpawns(stage.Deathmatch),
            MatchRuleUtils.StealthDeathmatch => new SideSpawns(stage.StealthDeathmatch),
            MatchRuleUtils.SneakingCapture => new SideSpawns(stage.SneakingCapture),
            MatchRuleUtils.Rescue => SideOf(stage.Rescue),
            MatchRuleUtils.TeamSneaking => SideOf(stage.TeamSneaking),
            MatchRuleUtils.Capture => SideOf(stage.Capture),
            MatchRuleUtils.Base => SideOf(stage.Base),
            MatchRuleUtils.Bomb => SideOf(stage.Bomb),
            MatchRuleUtils.Interval => SideOf(stage.Interval),
            MatchRuleUtils.Race => SideOf(stage.Race),
            _ => SideOf(stage.TeamDeathmatch),
        };

        SideSpawns SideOf(RuleSpawns spawns) => (team == 1) != sidesSwapped ? spawns.SideB : spawns.SideA;
    }
}
