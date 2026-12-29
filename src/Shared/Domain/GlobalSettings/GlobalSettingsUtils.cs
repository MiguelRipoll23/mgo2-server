namespace Mgo2Server.Shared.Domain.GlobalSettings;

/// <summary>One setting of the whole game that the staff may change.</summary>
/// <param name="Name">Name it is stored and sent under.</param>
/// <param name="EnabledByDefault">Whether it is on while nobody has changed it.</param>
public sealed record GlobalSettingDefinition(string Name, bool EnabledByDefault);

/// <summary>The settings of the whole game, and what they are until the staff change them.</summary>
public static class GlobalSettingsUtils
{
    /// <summary>The Patriot, for the players chosen as a Patriot and in the weapon restrictions.</summary>
    public const string Patriot = "patriot";

    /// <summary>The Patriot in the weapons of every player.</summary>
    public const string PatriotForEveryone = "patriotForEveryone";

    /// <summary>The "Lock On (AUTO AIM)" option of a room.</summary>
    public const string LockOnOption = "lockOnOption";

    /// <summary>Quick-Join, in the lobby and as an option of a room.</summary>
    public const string QuickJoin = "quickJoin";

    /// <summary>The Icebound Inferno map.</summary>
    public const string IceboundInferno = "iceboundInferno";

    /// <summary>Reward points and everything they are spent on or ranked by.</summary>
    public const string RewardPoints = "rewardPoints";

    /// <summary>The Reward Shop in the lobby menu.</summary>
    public const string RewardShop = "rewardShop";

    /// <summary>The Grade Point Ranking of the clans.</summary>
    public const string GradePointRanking = "gradePointRanking";

    /// <summary>The chart in the tournament list.</summary>
    public const string TournamentListChart = "tournamentListChart";

    /// <summary>The chart in the team menu of the events.</summary>
    public const string EventTeamChart = "eventTeamChart";

    /// <summary>The MGO EYES column in the lobby menu.</summary>
    public const string MgoEyes = "mgoEyes";

    /// <summary>Every setting. The defaults are what the reference server sent.</summary>
    public static IReadOnlyList<GlobalSettingDefinition> Definitions { get; } =
    [
        new(Patriot, true),
        new(PatriotForEveryone, false),
        new(LockOnOption, true),
        new(QuickJoin, true),
        new(IceboundInferno, true),
        new(RewardPoints, true),
        new(RewardShop, true),
        new(GradePointRanking, true),
        new(TournamentListChart, true),
        new(EventTeamChart, true),
        new(MgoEyes, false),
    ];

    /// <summary>Names the settings of a change that do not exist.</summary>
    /// <param name="names">Names the change carries.</param>
    public static List<string> FindUnknown(IEnumerable<string> names) =>
        [.. names.Where(name => Definitions.All(definition => definition.Name != name))];
}
