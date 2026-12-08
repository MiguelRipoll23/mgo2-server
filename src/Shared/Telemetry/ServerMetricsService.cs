using System.Diagnostics.Metrics;
using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.Shared.Telemetry;

/// <summary>
/// Publishes the server totals over OpenTelemetry. The instruments follow the
/// metric conventions: names are lower case with underscores, the unit is a
/// separate field, and the dimension a dashboard filters on is an attribute
/// rather than part of the name, so total_players and total_matches each carry
/// the lobby they belong to. Every metric is recorded when its value changes
/// rather than on a timer, so nothing polls the database. The instruments are
/// no-ops while no collector is listening, which is what makes the reports
/// harmless on a server started without telemetry.
/// </summary>
public sealed class ServerMetricsService : IDisposable
{
    /// <summary>Name of the meter every server publishes its metrics under.</summary>
    public const string MeterName = "Mgo2Server";

    /// <summary>Name of the metric that carries the number of accounts.</summary>
    public const string TotalAccountsMetricName = "total_accounts";

    /// <summary>Name of the metric that carries the players of a lobby.</summary>
    public const string TotalPlayersMetricName = "total_players";

    /// <summary>Name of the metric that carries the matches of a lobby.</summary>
    public const string TotalMatchesMetricName = "total_matches";

    /// <summary>Name of the metric that carries the number of characters.</summary>
    public const string TotalCharactersMetricName = "total_characters";

    /// <summary>Name of the attribute that carries the lobby of a total.</summary>
    public const string LobbyAttributeName = "lobby";

    private readonly IDbContextFactory<Mgo2DatabaseContext> contextFactory;
    private readonly ServerOptions serverOptions;
    private readonly Meter meter;
    private readonly Gauge<long> totalAccounts;
    private readonly Gauge<long> totalPlayers;
    private readonly Gauge<long> totalMatches;
    private readonly Gauge<long> totalCharacters;
    private readonly ILogger<ServerMetricsService> logger;

    /// <summary>Creates the instruments of the server.</summary>
    /// <param name="contextFactory">Factory used to count the rows.</param>
    /// <param name="serverOptions">Options that carry the window a room is published within.</param>
    /// <param name="logger">Logger the characters total is reported to when it fails.</param>
    public ServerMetricsService(
        IDbContextFactory<Mgo2DatabaseContext> contextFactory,
        IOptions<ServerOptions> serverOptions,
        ILogger<ServerMetricsService> logger)
    {
        this.contextFactory = contextFactory;
        this.serverOptions = serverOptions.Value;
        this.logger = logger;
        meter = new Meter(MeterName);
        totalAccounts = meter.CreateGauge<long>(
            TotalAccountsMetricName,
            unit: "{account}",
            description: "Number of registered accounts.");
        totalPlayers = meter.CreateGauge<long>(
            TotalPlayersMetricName,
            unit: "{player}",
            description: "Number of players currently in a lobby.");
        totalMatches = meter.CreateGauge<long>(
            TotalMatchesMetricName,
            unit: "{match}",
            description: "Number of matches currently published in a lobby.");
        totalCharacters = meter.CreateGauge<long>(
            TotalCharactersMetricName,
            unit: "{character}",
            description: "Number of characters that have not been deleted.");
    }

    /// <summary>Records the number of accounts.</summary>
    /// <param name="value">New total.</param>
    public void RecordTotalAccounts(long value) => totalAccounts.Record(value);

    /// <summary>Records the number of characters.</summary>
    /// <param name="value">New total.</param>
    public void RecordTotalCharacters(long value) => totalCharacters.Record(value);

    /// <summary>Records the number of players in a lobby.</summary>
    /// <param name="value">New total.</param>
    /// <param name="lobby">Lobby the total belongs to.</param>
    public void RecordTotalPlayers(long value, string lobby) =>
        totalPlayers.Record(value, LobbyAttribute(lobby));

    /// <summary>Records the number of matches of a lobby.</summary>
    /// <param name="value">New total.</param>
    /// <param name="lobby">Lobby the total belongs to.</param>
    public void RecordTotalMatches(long value, string lobby) =>
        totalMatches.Record(value, LobbyAttribute(lobby));

    /// <summary>
    /// Counts the accounts and records the total. Nothing is read while no
    /// collector is listening, so a server without telemetry pays no query.
    /// </summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task ReportTotalAccountsAsync(CancellationToken cancellationToken = default)
    {
        if (!totalAccounts.Enabled)
        {
            return;
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        RecordTotalAccounts(await context.Accounts.LongCountAsync(cancellationToken));
    }

    /// <summary>
    /// Counts the characters that have not been deleted and records the total. A
    /// deleted character keeps its row as a tombstone with its name released, so
    /// the count excludes it rather than counting rows. The account server creates
    /// and deletes characters, so it publishes this total when it starts and again
    /// after either change; nothing is read while no collector is listening.
    /// </summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task ReportTotalCharactersAsync(CancellationToken cancellationToken = default)
    {
        if (!totalCharacters.Enabled)
        {
            return;
        }

        try
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            RecordTotalCharacters(
                await context.Characters.LongCountAsync(character => character.Active, cancellationToken));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The character change has already been committed by the caller. A figure
            // that cannot be counted is logged and left for the next change to publish,
            // so the player's request does not fail after its change took effect.
            logger.LogWarning(exception, "Could not publish the character total; the next change publishes it");
        }
    }

    /// <summary>
    /// Records the population of the lobby this server hosts and counts its
    /// matches, which is what a lobby server publishes. The account total is the
    /// API's, so a lobby server does not report it.
    /// </summary>
    /// <param name="lobbyIdentifier">Identifier of the hosted lobby.</param>
    /// <param name="lobbyName">
    /// Name the lobby is published under: the one the server registered itself
    /// with. It is passed in rather than read back, because a label that can change
    /// between reports creates a second series, and a dashboard summing the metric
    /// then counts that lobby twice.
    /// </param>
    /// <param name="playerCount">Players currently in the hosted lobby.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task ReportLobbyTotalsAsync(
        long lobbyIdentifier,
        string lobbyName,
        long playerCount,
        CancellationToken cancellationToken = default)
    {
        if (!totalPlayers.Enabled && !totalMatches.Enabled)
        {
            return;
        }

        RecordTotalPlayers(playerCount, lobbyName);
        await ReportTotalMatchesAsync(lobbyIdentifier, lobbyName, cancellationToken);
    }

    /// <summary>
    /// Counts the rooms of one lobby that are still being published and records the
    /// total under that lobby, so a dashboard can filter the metric by lobby.
    /// </summary>
    /// <remarks>
    /// A room is published while its host keeps writing to it, and a client stops
    /// seeing it the moment that stops. The rows of the rooms whose host went away
    /// without quitting outlive that by a day, because the pass that deletes them
    /// runs at midnight; counting rows rather than published rooms would report a
    /// room nobody can join, and a restart of the hosts leaves exactly those rows
    /// behind beside the ones the new hosts created. Nothing is read while no
    /// collector is listening.
    /// </remarks>
    /// <param name="lobbyIdentifier">Identifier of the lobby.</param>
    /// <param name="lobbyName">Name the lobby is reported under.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task ReportTotalMatchesAsync(
        long lobbyIdentifier,
        string lobbyName,
        CancellationToken cancellationToken = default)
    {
        if (!totalMatches.Enabled)
        {
            return;
        }

        var cutoff = DateTimeOffset.UtcNow.AddSeconds(-serverOptions.GameStaleSeconds);

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var count = await context.Games
            .LongCountAsync(
                game => game.LobbyIdentifier == lobbyIdentifier && game.UpdatedAt > cutoff,
                cancellationToken);
        RecordTotalMatches(count, lobbyName);
    }

    /// <inheritdoc />
    public void Dispose() => meter.Dispose();

    private static KeyValuePair<string, object?> LobbyAttribute(string lobby) =>
        new(LobbyAttributeName, lobby);
}
