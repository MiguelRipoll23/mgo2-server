using System.Text.Json;
using System.Text.RegularExpressions;
using Mgo2Server.Http.Contracts;
using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Domain.Games;

namespace Mgo2Server.Http.Discord;

/// <summary>What happened to a room.</summary>
public enum GameChange
{
    /// <summary>The room was created.</summary>
    Created,

    /// <summary>The players of the room changed.</summary>
    PlayersChanged,

    /// <summary>The room closed.</summary>
    Closed,
}

/// <summary>
/// Draws a room as a Discord card, with what the games page of the website shows: its map,
/// rule, host, players, level, ping, comment and teams.
/// </summary>
public static partial class DiscordGameCardUtils
{
    private const int CreatedColor = 0x3BA55D;
    private const int ChangedColor = 0xF0821E;
    private const int ClosedColor = 0x747F8D;

    /// <summary>What a value without content is written as.</summary>
    private const string NoValue = "—";

    /// <summary>
    /// A field that shows nothing. Discord spreads the fields of a row over its width, so a
    /// row of two needs a third for its columns to line up with the rows of three.
    /// </summary>
    private static readonly DiscordEmbedField EmptyField = new("\u200B", "\u200B");

    /// <summary>The sides in the order they are drawn, as the roster stores them.</summary>
    private static readonly (int Team, string Label)[] Teams =
    [
        (1, "🔴 Red Team"),
        (0, "🔵 Blue Team"),
        (2, "🟠 Orange Team"),
    ];

    /// <summary>Builds the card of a room.</summary>
    /// <param name="game">The room.</param>
    /// <param name="isDedicated">Whether its host does not play.</param>
    /// <param name="change">What happened to it.</param>
    /// <param name="joined">Names of the players that joined.</param>
    /// <param name="left">Names of the players that left.</param>
    public static DiscordEmbed Build(
        GameListing game,
        bool isDedicated,
        GameChange change,
        IReadOnlyList<string> joined,
        IReadOnlyList<string> left)
    {
        var (rule, map) = CurrentRoundOf(game);
        var members = game.Members
            .Where(member => !isDedicated || member.CharacterIdentifier != game.HostIdentifier)
            .ToList();
        var players = members.Where(member => !member.IsBot).ToList();
        var maximumPlayers = Math.Max(
            0,
            game.MaximumSeats - (isDedicated ? GameRosterUtils.DedicatedHostSeats : 0));

        var fields = new List<DiscordEmbedField>
        {
            new("Map", GameNameUtils.MapName(map)),
            new("Rule", GameNameUtils.RuleName(rule)),
            new("Host", TextOf(game.HostName)),
            new("Players", $"{players.Count}/{maximumPlayers}"),
            new("Avg. level", AverageLevelOf(players)),
            new("Ping", $"{game.Ping} ms"),
            new("Dedicated", isDedicated ? "Yes" : "No"),
            new("Password", game.HasPassword ? "🔒 Yes" : "No"),
            EmptyField,
            new("Comment", TextOf(game.Comment), Inline: false),
        };
        fields.AddRange(TeamFieldsOf(rule, members, maximumPlayers));

        return new DiscordEmbed(
            TextOf(game.Name),
            DescriptionOf(game, change, joined, left),
            change switch
            {
                GameChange.Created => CreatedColor,
                GameChange.Closed => ClosedColor,
                _ => ChangedColor,
            },
            fields,
            new DiscordEmbedFooter(string.IsNullOrWhiteSpace(game.LobbyName) ? NoValue : game.LobbyName));
    }

    private static string DescriptionOf(
        GameListing game,
        GameChange change,
        IReadOnlyList<string> joined,
        IReadOnlyList<string> left)
    {
        if (change == GameChange.Closed)
        {
            return "The game closed.";
        }

        var lines = new List<string>();
        if (change == GameChange.Created)
        {
            lines.Add($"**{TextOf(game.HostName)}** created the game.");
        }

        if (joined.Count > 0)
        {
            lines.Add($"**{string.Join(", ", joined.Select(TextOf))}** joined the game.");
        }

        if (left.Count > 0)
        {
            lines.Add($"**{string.Join(", ", left.Select(TextOf))}** left the game.");
        }

        return string.Join('\n', lines);
    }

    private static IEnumerable<DiscordEmbedField> TeamFieldsOf(
        int rule,
        IReadOnlyList<GameListingMember> members,
        int maximumPlayers)
    {
        if (!GameNameUtils.HasTeams(rule))
        {
            return [new($"Players ({members.Count}/{maximumPlayers})", MemberListOf(members), Inline: false)];
        }

        // Red and blue are always drawn, a third side and the players on none only when
        // somebody is there.
        var fields = new List<DiscordEmbedField>();
        foreach (var (team, label) in Teams)
        {
            var side = members.Where(member => member.Team == team).ToList();
            if (side.Count > 0 || team is 0 or 1)
            {
                fields.Add(new($"{label} ({side.Count})", MemberListOf(side)));
            }
        }

        var waiting = members.Where(member => Teams.All(side => side.Team != member.Team)).ToList();
        if (waiting.Count > 0)
        {
            fields.Add(new($"Not on a side ({waiting.Count})", MemberListOf(waiting)));
        }

        return fields;
    }

    private static string MemberListOf(IReadOnlyList<GameListingMember> members) =>
        members.Count == 0
            ? NoValue
            : string.Join(
                '\n',
                members.Select(member =>
                    $"`{CharacterLevelUtils.LevelOf(member.Experience),2}` {TextOf(member.Name)}"));

    private static string AverageLevelOf(IReadOnlyList<GameListingMember> players) =>
        players.Count == 0
            ? NoValue
            : Math.Round(
                players.Average(player => CharacterLevelUtils.LevelOf(player.Experience)),
                MidpointRounding.AwayFromZero).ToString("0");

    /// <summary>
    /// Reads the rule and map being played. A rotation that cannot be read is zero for both,
    /// as the website shows it.
    /// </summary>
    private static (int Rule, int Map) CurrentRoundOf(GameListing game)
    {
        try
        {
            var rounds = JsonSerializer.Deserialize<int[][]>(game.Rotation) ?? [];
            return rounds.ElementAtOrDefault(game.CurrentRound) is { Length: >= 2 } round
                ? (round[0], round[1])
                : (0, 0);
        }
        catch (JsonException)
        {
            return (0, 0);
        }
    }

    /// <summary>
    /// A text a player typed, with the characters Discord formats escaped, so a name shows
    /// as it is.
    /// </summary>
    private static string TextOf(string text) =>
        string.IsNullOrWhiteSpace(text) ? NoValue : FormattingPattern().Replace(text.Trim(), @"\$0");

    [GeneratedRegex(@"[\\*_~`|>#\[\]()<@:-]")]
    private static partial Regex FormattingPattern();
}
