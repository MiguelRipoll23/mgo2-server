using Mgo2Server.Shared.Options;

namespace Mgo2Server.Shared.Domain.GameplayServers;

/// <summary>
/// The options a dedicated server's web settings are read off and written onto: the
/// room's own options and the bot options, which are bound apart from them.
/// </summary>
/// <remarks>
/// The bot team the deployment stated is kept when the target is made, because the
/// web's <c>botsEnabled</c> switch only says whether bots play: turning them on again
/// restores the sides the deployment named rather than guessing a default.
/// </remarks>
/// <param name="server">The room's options.</param>
/// <param name="bots">The bot options.</param>
public sealed class GameplayServerSettingsTarget(ServerOptions server, BotOptions bots)
{
    /// <summary>The bot team that means no bots play.</summary>
    public const string NoBots = "NONE";

    /// <summary>The sides bots hold when a deployment that states none turns them on.</summary>
    public const string DefaultBotTeam = EnemyTeam;

    /// <summary>The bot team that fills only the side the players are not on.</summary>
    public const string EnemyTeam = "ENEMY";

    /// <summary>The bot team that fills both sides.</summary>
    public const string BothTeams = "BOTH";

    /// <summary>The room's options.</summary>
    public ServerOptions Server { get; } = server ?? throw new ArgumentNullException(nameof(server));

    /// <summary>The bot options.</summary>
    public BotOptions Bots { get; } = bots ?? throw new ArgumentNullException(nameof(bots));

    /// <summary>The bot team the deployment started on, restored when bots are switched on.</summary>
    public string StartedBotTeam { get; } = IsNoBots(bots?.Team) ? DefaultBotTeam : bots!.Team;

    /// <summary>Whether a bot team states that no bots play.</summary>
    /// <param name="team">The team text.</param>
    /// <returns><c>true</c> when it is <c>NONE</c>.</returns>
    public static bool IsNoBots(string? team) =>
        string.Equals(team?.Trim(), NoBots, StringComparison.OrdinalIgnoreCase);
}
