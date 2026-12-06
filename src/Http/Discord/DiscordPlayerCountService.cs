using System.Text.RegularExpressions;
using Mgo2Server.Http.Coordination;
using Mgo2Server.Http.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.Http.Discord;

/// <summary>
/// Publishes the global player count of the deployment as the name of a
/// dedicated Discord channel: the channel is created once and renamed as often
/// as Discord lets a channel be renamed.
/// </summary>
/// <remarks>
/// It is an observer of the coordinator, so it needs the global count rather
/// than the count of one lobby, which is why the integration belongs to the
/// HTTP API. The channel carries the count and nothing else: no message is
/// written in it: a change of presence moves only the name. None of its failures
/// reach the coordinator; a Discord that refuses a rename is logged and
/// forgotten.
/// </remarks>
/// <param name="restClient">REST side of the integration, which owns the channel calls.</param>
/// <param name="renames">Renames of the channel, which the rate limit of Discord governs.</param>
/// <param name="options">Options of the integration.</param>
/// <param name="logger">Logger of this service.</param>
public sealed partial class DiscordPlayerCountService(
    DiscordRestClientService restClient,
    DiscordChannelRenameService renames,
    IOptions<DiscordOptions> options,
    ILogger<DiscordPlayerCountService> logger) : IPlayerPresenceObserver
{
    private readonly DiscordOptions options = options.Value;

    private string? channelIdentifier;

    /// <summary>Builds the name of the channel for a number of players.</summary>
    /// <param name="totalPlayers">Players connected across every lobby.</param>
    public static string FormatChannelName(int totalPlayers) => $"players [{totalPlayers}]";

    /// <summary>Finds the channel this integration manages, creating it when the guild has none.</summary>
    /// <param name="totalPlayers">Count the channel is named with.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task InitializeAsync(int totalPlayers, CancellationToken cancellationToken)
    {
        if (!options.IsPlayerCountConfigured)
        {
            logger.LogInformation(
                "The Discord player count is not published; DISCORD_BOT_TOKEN and DISCORD_GUILD_ID are required");
            return;
        }

        var name = FormatChannelName(totalPlayers);
        channelIdentifier = await ResolveChannelAsync(name, cancellationToken);

        if (channelIdentifier is null)
        {
            logger.LogWarning("The Discord player count channel is unavailable; the count is not published");
            return;
        }

        renames.Adopt(channelIdentifier);
        var published = await renames.ApplyAsync(name, cancellationToken);

        logger.LogInformation(
            published
                ? "The Discord player count channel {ChannelIdentifier} publishes {TotalPlayers} players"
                : "The Discord player count channel {ChannelIdentifier} could not be named for {TotalPlayers} players",
            channelIdentifier,
            totalPlayers);
    }

    /// <inheritdoc />
    public Task PlayerTotalChangedAsync(int totalPlayers, CancellationToken cancellationToken)
    {
        // Not awaited: the channel is renamed once the rate limit allows it, so
        // the coordination stream that reported the change is not held up by a
        // call to a third party, and the token of the caller is not the one
        // that governs the rename.
        renames.Request(FormatChannelName(totalPlayers));
        return Task.CompletedTask;
    }

    /// <summary>
    /// Returns the channel the count is published in: the configured one, the
    /// one a previous run created, or a new one.
    /// </summary>
    /// <param name="name">Name the channel should carry.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    private async Task<string?> ResolveChannelAsync(string name, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(options.PlayerCountChannelIdentifier))
        {
            return options.PlayerCountChannelIdentifier;
        }

        var channels = await restClient.ListGuildChannelsAsync(cancellationToken);
        if (channels is null)
        {
            return null;
        }

        // The channel is remembered by its name rather than by a row of the
        // database, so a restart adopts the one it created instead of adding a
        // second one.
        var existing = channels.FirstOrDefault(channel => IsPlayerCountChannelName(channel.Name));
        if (existing?.Identifier is { Length: > 0 } identifier)
        {
            return identifier;
        }

        logger.LogInformation("The guild holds no player count channel; creating one");
        return await restClient.CreateChannelAsync(name, cancellationToken);
    }

    /// <summary>
    /// Reports whether a channel name is one this integration could have
    /// applied, so a channel it created before a restart is found again.
    /// </summary>
    /// <remarks>
    /// Discord stores a text channel name lowercased with its spaces as
    /// dashes, so the channel this integration created as
    /// <c>players [0]</c> is listed back as <c>players-[0]</c>; both spellings
    /// are accepted, or a restart would create a second channel.
    /// </remarks>
    /// <param name="name">Name of a channel.</param>
    private static bool IsPlayerCountChannelName(string? name) =>
        name is not null && PlayerCountChannelNamePattern().IsMatch(name);

    [GeneratedRegex(@"^players[ -]\[\d+\]$", RegexOptions.IgnoreCase)]
    private static partial Regex PlayerCountChannelNamePattern();
}
