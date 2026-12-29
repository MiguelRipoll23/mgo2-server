using System.Text.Json;
using System.Text.Json.Nodes;
using Mgo2Server.Shared.Options;

namespace Mgo2Server.Shared.Domain.GameplayServers;

/// <summary>One setting the web may change, as the web describes it.</summary>
/// <param name="Name">Name the setting is stored under.</param>
/// <param name="Kind">One of <c>text</c>, <c>number</c> or <c>flag</c>.</param>
/// <param name="Minimum">Lowest value of a number setting.</param>
/// <param name="Maximum">Highest value of a number setting.</param>
public sealed record GameplayServerSettingDescription(string Name, string Kind, int? Minimum, int? Maximum);

/// <summary>
/// The game settings of a dedicated gameplay server that the web may change: each
/// one's stored name, how it is read off and written onto the server's options,
/// and the range a stored value is held to.
/// </summary>
/// <remarks>
/// The stored names are the ones the web writes. A value of the wrong kind, or a
/// name that is none of these, is skipped rather than refused: the stored object is
/// written by another program, and a server that refused to start over one bad
/// value would be a room nobody can play in.
/// </remarks>
public static class GameplayServerSettingsUtils
{
    /// <summary>How one setting is stored and applied.</summary>
    /// <param name="Name">Name the setting is stored under.</param>
    /// <param name="Read">Reads the setting off the target, as its stored value.</param>
    /// <param name="Write">Writes a stored value onto the target; false when the value is not of its kind.</param>
    /// <param name="Description">How the web describes the setting.</param>
    private sealed record Setting(
        string Name,
        Func<GameplayServerSettingsTarget, JsonNode> Read,
        Func<GameplayServerSettingsTarget, JsonNode, bool> Write,
        GameplayServerSettingDescription Description);

    /// <summary>The longest text a text setting holds.</summary>
    private const int MaximumTextLength = 1024;

    /// <summary>The longest room password: the lobby's password field is sixteen bytes.</summary>
    private const int MaximumPasswordLength = 16;

    /// <summary>The fewest rounds a mode is played for: a first round and a final one.</summary>
    private const int MinimumRounds = 2;

    /// <summary>The most rounds the game takes for a mode (<c>CreateGame_ClampSettings</c>, ELF <c>0x99fb64</c>).</summary>
    private const int MaximumRounds = 20;

    /// <summary>The unique character number that leaves the choice to the game's own draw.</summary>
    private const int AutomaticCharacter = -1;

    /// <summary>The highest unique character number a room can ask for.</summary>
    private const int LastCharacter = 10;

    /// <summary>The bot difficulties in the order the web numbers them, from one.</summary>
    private static readonly string[] BotDifficulties =
        [BotOptions.EasyDifficulty, BotOptions.MediumDifficulty, BotOptions.HardDifficulty, BotOptions.AdaptiveDifficulty];

    private static readonly Setting[] Settings =
    [
        Text("gameName", options => options.GameplayServerRoomName, (options, value) => options.GameplayServerGameName = value, 16),
        Text("roomPassword", options => options.GameplayServerPassword, (options, value) => options.GameplayServerPassword = value, MaximumPasswordLength, allowEmpty: true),
        Text("gameComment", options => options.GameplayServerGameComment, (options, value) => options.GameplayServerGameComment = value, 128),
        Text("rotation", options => options.GameplayServerRotation, (options, value) => options.GameplayServerRotation = value),
        Text("ruleTimers", options => options.GameplayServerRuleTimers, (options, value) => options.GameplayServerRuleTimers = value),
        Number("maxPlayers", 1, 16, options => options.GameplayServerMaxPlayers, (options, value) => options.GameplayServerMaxPlayers = value),
        Number("briefingMinutes", 1, 10, options => options.GameplayServerBriefingMinutes, (options, value) => options.GameplayServerBriefingMinutes = value),
        Number("hostStance", 0, 3, options => options.GameplayServerHostStance, (options, value) => options.GameplayServerHostStance = value),
        Number("teamKillKick", 0, 10, options => options.GameplayServerTeamKillKick, (options, value) => options.GameplayServerTeamKillKick = value),
        Number("levelLimitBase", 1, 30, options => options.GameplayServerLevelLimitBase, (options, value) => options.GameplayServerLevelLimitBase = value),
        Number("levelLimitTolerance", 0, 10, options => options.GameplayServerLevelLimitTolerance, (options, value) => options.GameplayServerLevelLimitTolerance = value),
        Number("deathmatchRounds", MinimumRounds, MaximumRounds, options => options.GameplayServerDeathmatchRounds, (options, value) => options.GameplayServerDeathmatchRounds = value),
        Number("deathmatchTickets", 1, 999, options => options.GameplayServerDeathmatchTickets, (options, value) => options.GameplayServerDeathmatchTickets = value),
        Number("stealthDeathmatchRounds", MinimumRounds, MaximumRounds, options => options.GameplayServerStealthDeathmatchRounds, (options, value) => options.GameplayServerStealthDeathmatchRounds = value),
        Number("sneakingCaptureRounds", MinimumRounds, MaximumRounds, options => options.GameplayServerSneakingCaptureRounds, (options, value) => options.GameplayServerSneakingCaptureRounds = value),
        Number("raceRounds", MinimumRounds, MaximumRounds, options => options.GameplayServerRaceRounds, (options, value) => options.GameplayServerRaceRounds = value),
        Number("sneakingDogTags", 1, 10, options => options.GameplayServerSneakingDogTags, (options, value) => options.GameplayServerSneakingDogTags = value),
        Number("snakeDefeats", 1, 10, options => options.GameplayServerSnakeDefeats, (options, value) => options.GameplayServerSnakeDefeats = value),
        Number("checkpoints", 1, 10, options => options.GameplayServerCheckpoints, (options, value) => options.GameplayServerCheckpoints = value),
        Number("idleKickMinutes", 0, 30, options => options.GameplayServerIdleKickMinutes, (options, value) => options.GameplayServerIdleKickMinutes = value),
        BotsEnabled(),
        BotsEnemyTeamOnly(),
        BotNumber("botCount", 0, 16, bots => bots.Count, (bots, value) => bots.Count = value),
        BotDifficulty(),
        Flag("friendlyFire", options => options.GameplayServerFriendlyFire, (options, value) => options.GameplayServerFriendlyFire = value),
        Flag("autoAim", options => options.GameplayServerAutoAim, (options, value) => options.GameplayServerAutoAim = value),
        Flag("ghosts", options => options.GameplayServerGhosts, (options, value) => options.GameplayServerGhosts = value),
        Flag("enemyNametags", options => options.GameplayServerEnemyNametags, (options, value) => options.GameplayServerEnemyNametags = value),
        Flag("silentMode", options => options.GameplayServerSilentMode, (options, value) => options.GameplayServerSilentMode = value),
        Flag("recordStats", options => options.GameplayServerRecordStats, (options, value) => options.GameplayServerRecordStats = value),
        Flag("autoAssignTeams", options => options.GameplayServerAutoAssignTeams, (options, value) => options.GameplayServerAutoAssignTeams = value),
        Flag("teamsSwitchPositions", options => options.GameplayServerTeamsSwitchPositions, (options, value) => options.GameplayServerTeamsSwitchPositions = value),
        Flag("levelLimitEnabled", options => options.GameplayServerLevelLimitEnabled, (options, value) => options.GameplayServerLevelLimitEnabled = value),
        Flag("captureExtraTime", options => options.GameplayServerCaptureExtraTime, (options, value) => options.GameplayServerCaptureExtraTime = value),
        Text("weaponRestrictions", options => options.GameplayServerWeaponRestrictions, (options, value) => options.GameplayServerWeaponRestrictions = value, 1024, allowEmpty: true),
        Flag("uniqueCharacters", options => options.GameplayServerUniqueCharacters, (options, value) => options.GameplayServerUniqueCharacters = value),
        Number("uniqueCharacterRed", AutomaticCharacter, LastCharacter, options => options.GameplayServerUniqueCharacterRed, (options, value) => options.GameplayServerUniqueCharacterRed = value),
        Number("uniqueCharacterBlue", AutomaticCharacter, LastCharacter, options => options.GameplayServerUniqueCharacterBlue, (options, value) => options.GameplayServerUniqueCharacterBlue = value),
    ];

    /// <summary>The settings as they stand on the options, as a stored JSON object.</summary>
    /// <param name="options">Target to read.</param>
    /// <returns>The JSON object, compact.</returns>
    public static string Snapshot(GameplayServerSettingsTarget options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var snapshot = new JsonObject();
        foreach (var setting in Settings)
        {
            snapshot[setting.Name] = setting.Read(options);
        }

        return snapshot.ToJsonString();
    }

    /// <summary>
    /// Writes a stored JSON object of settings onto the options, skipping any name
    /// that is no setting and any value that is not of its setting's kind.
    /// </summary>
    /// <param name="options">Target to write onto.</param>
    /// <param name="stored">Stored JSON object.</param>
    /// <returns>Names of the settings that were written.</returns>
    public static IReadOnlyList<string> Apply(GameplayServerSettingsTarget options, string stored)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(stored)
            || JsonNode.Parse(stored) is not JsonObject values)
        {
            return [];
        }

        var applied = new List<string>();
        foreach (var setting in Settings)
        {
            if (values[setting.Name] is { } value && setting.Write(options, value))
            {
                applied.Add(setting.Name);
            }
        }

        return applied;
    }

    /// <summary>Every setting the web may change, in the order it shows them.</summary>
    public static IReadOnlyList<GameplayServerSettingDescription> Describe() =>
        [.. Settings.Select(setting => setting.Description)];

    /// <summary>
    /// Checks overrides the web sent, keeping each one only when it names a setting
    /// and is of its kind and in its range.
    /// </summary>
    /// <param name="overrides">Setting name to value; a null value clears the override.</param>
    /// <param name="issues">One line per value that was refused.</param>
    /// <returns>The overrides to store, as a compact JSON object.</returns>
    public static string Normalize(JsonObject overrides, out IReadOnlyList<string> issues)
    {
        ArgumentNullException.ThrowIfNull(overrides);
        var refused = new List<string>();
        var stored = new JsonObject();
        var known = Settings.ToDictionary(setting => setting.Name, StringComparer.Ordinal);

        foreach (var (name, value) in overrides)
        {
            if (!known.TryGetValue(name, out var setting))
            {
                refused.Add($"{name} is not a setting.");
                continue;
            }

            if (value is null)
            {
                continue;
            }

            if (Refusal(setting.Description, value) is { } reason)
            {
                refused.Add($"{name} {reason}.");
                continue;
            }

            stored[name] = value.DeepClone();
        }

        issues = refused;
        return stored.ToJsonString();
    }

    private static string? Refusal(GameplayServerSettingDescription description, JsonNode value)
    {
        var kind = value.GetValueKind();
        return description.Kind switch
        {
            "text" when kind != JsonValueKind.String => "must be text",
            "text" when value.GetValue<string>().Trim().Length is var length
                && (length < (description.Minimum ?? 1) || length > (description.Maximum ?? MaximumTextLength)) =>
                $"must be {description.Minimum ?? 1} to {description.Maximum ?? MaximumTextLength} characters",
            "number" when kind != JsonValueKind.Number || !value.AsValue().TryGetValue<int>(out _) => "must be a whole number",
            "number" when value.GetValue<int>() < description.Minimum || value.GetValue<int>() > description.Maximum =>
                $"must be between {description.Minimum} and {description.Maximum}",
            "flag" when kind is not (JsonValueKind.True or JsonValueKind.False) => "must be true or false",
            _ => null,
        };
    }

    private static Setting Text(
        string name,
        Func<ServerOptions, string> read,
        Action<ServerOptions, string> write,
        int maximumLength = MaximumTextLength,
        bool allowEmpty = false) =>
        new(
            name,
            target => JsonValue.Create(read(target.Server)),
            (target, value) =>
            {
                if (value.GetValueKind() != JsonValueKind.String
                    || value.GetValue<string>().Trim() is not { } text
                    || (text.Length == 0 && !allowEmpty)
                    || text.Length > maximumLength)
                {
                    return false;
                }

                write(target.Server, text);
                return true;
            },
            new GameplayServerSettingDescription(name, "text", allowEmpty ? 0 : null, maximumLength));

    private static Setting Number(
        string name,
        int minimum,
        int maximum,
        Func<ServerOptions, int> read,
        Action<ServerOptions, int> write) =>
        NumberOn(name, minimum, maximum, target => read(target.Server), (target, value) => write(target.Server, value));

    private static Setting BotNumber(
        string name,
        int minimum,
        int maximum,
        Func<BotOptions, int> read,
        Action<BotOptions, int> write) =>
        NumberOn(name, minimum, maximum, target => read(target.Bots), (target, value) => write(target.Bots, value));

    private static Setting NumberOn(
        string name,
        int minimum,
        int maximum,
        Func<GameplayServerSettingsTarget, int> read,
        Action<GameplayServerSettingsTarget, int> write) =>
        new(
            name,
            target => JsonValue.Create(read(target)),
            (target, value) =>
            {
                if (value.GetValueKind() != JsonValueKind.Number || !value.AsValue().TryGetValue<int>(out var number))
                {
                    return false;
                }

                write(target, Math.Clamp(number, minimum, maximum));
                return true;
            },
            new GameplayServerSettingDescription(name, "number", minimum, maximum));

    private static Setting Flag(string name, Func<ServerOptions, bool> read, Action<ServerOptions, bool> write) =>
        FlagOn(name, target => read(target.Server), (target, value) => write(target.Server, value));

    /// <summary>Whether bots play: off writes the team <c>NONE</c>, on restores the sides the server started with.</summary>
    private static Setting BotsEnabled() =>
        FlagOn(
            "botsEnabled",
            target => !GameplayServerSettingsTarget.IsNoBots(target.Bots.Team),
            (target, enabled) => target.Bots.Team = enabled ? target.StartedBotTeam : GameplayServerSettingsTarget.NoBots);

    /// <summary>
    /// Whether bots fill the team the players are not on rather than both. It follows
    /// <c>botsEnabled</c> in the settings, so bots switched off stay off.
    /// </summary>
    private static Setting BotsEnemyTeamOnly() =>
        FlagOn(
            "botsEnemyTeamOnly",
            target => IsEnemyTeam(GameplayServerSettingsTarget.IsNoBots(target.Bots.Team)
                ? target.StartedBotTeam
                : target.Bots.Team),
            (target, enemyOnly) =>
            {
                if (!GameplayServerSettingsTarget.IsNoBots(target.Bots.Team))
                {
                    target.Bots.Team = enemyOnly
                        ? GameplayServerSettingsTarget.EnemyTeam
                        : GameplayServerSettingsTarget.BothTeams;
                }
            });

    /// <summary>How hard the bots play: 1 easy, 2 medium, 3 hard, 4 adaptive.</summary>
    private static Setting BotDifficulty() =>
        BotNumber(
            "botDifficulty",
            1,
            BotDifficulties.Length,
            bots => Array.FindIndex(
                BotDifficulties,
                name => string.Equals(name, bots.Difficulty.Trim(), StringComparison.OrdinalIgnoreCase)) is var index and >= 0
                    ? index + 1
                    : Array.IndexOf(BotDifficulties, BotOptions.MediumDifficulty) + 1,
            (bots, value) => bots.Difficulty = BotDifficulties[value - 1]);

    private static bool IsEnemyTeam(string team) =>
        string.Equals(team.Trim(), GameplayServerSettingsTarget.EnemyTeam, StringComparison.OrdinalIgnoreCase);

    private static Setting FlagOn(
        string name,
        Func<GameplayServerSettingsTarget, bool> read,
        Action<GameplayServerSettingsTarget, bool> write) =>
        new(
            name,
            target => JsonValue.Create(read(target)),
            (target, value) =>
            {
                if (value.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
                {
                    return false;
                }

                write(target, value.GetValue<bool>());
                return true;
            },
            new GameplayServerSettingDescription(name, "flag", null, null));
}
