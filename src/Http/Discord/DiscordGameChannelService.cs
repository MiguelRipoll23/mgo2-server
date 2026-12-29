using System.Threading.Channels;
using Mgo2Server.Http.Coordination;
using Mgo2Server.Http.Options;
using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Domain.Games;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.Http.Discord;

/// <summary>
/// Publishes the rooms in a Discord channel: a card each time somebody creates, joins or
/// leaves one, and the number of open rooms as the name of the channel.
/// </summary>
/// <remarks>
/// The game lobbies and the gameplay servers report each change over the coordination
/// stream they keep open to this process, and only a change makes this service work. The
/// change says who joined or left; what the card shows of the room is read from the
/// database then. A room whose server crashed reports nothing, so it is found missing, and
/// closed here, with the next change of any room. Bots are never reported.
/// </remarks>
/// <param name="restClient">REST side of the integration.</param>
/// <param name="renames">Renames of this channel, which has a limit of its own.</param>
/// <param name="gameService">Service the rooms are read from.</param>
/// <param name="characterService">Service that says which hosts are dedicated and names who left.</param>
/// <param name="timeProvider">Clock the cards are stamped with.</param>
/// <param name="options">Options of the integration.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class DiscordGameChannelService(
    DiscordRestClientService restClient,
    DiscordChannelRenameService renames,
    GameService gameService,
    CharacterService characterService,
    TimeProvider timeProvider,
    IOptions<DiscordOptions> options,
    ILogger<DiscordGameChannelService> logger) : BackgroundService, IGameRosterObserver
{
    /// <summary>Changes that may wait for Discord before new ones are dropped.</summary>
    private const int Capacity = 1024;

    /// <summary>Wait between two cards; Discord takes five messages in five seconds.</summary>
    private static readonly TimeSpan CardInterval = TimeSpan.FromSeconds(1);

    private readonly DiscordOptions options = options.Value;

    private readonly Channel<GameRosterChange> changes = Channel.CreateBounded<GameRosterChange>(
        new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
        });

    /// <summary>The open rooms as of the last change.</summary>
    private Dictionary<int, KnownGame> known = [];

    /// <summary>The rooms whose creation has a card.</summary>
    private readonly HashSet<int> created = [];

    private sealed record KnownGame(GameListing Game, bool IsDedicated);

    /// <summary>Builds the name of the channel for a number of rooms.</summary>
    /// <param name="totalGames">Open rooms.</param>
    public static string FormatChannelName(int totalGames) => $"games-{totalGames}";

    /// <inheritdoc />
    public void GameRosterChanged(GameRosterChange change)
    {
        if (options.IsGamesChannelConfigured)
        {
            changes.Writer.TryWrite(change);
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.IsGamesChannelConfigured)
        {
            logger.LogInformation(
                "The games are not published in Discord; DISCORD_BOT_TOKEN and DISCORD_GAMES_CHANNEL_ID are required");
            return;
        }

        renames.Adopt(options.GamesChannelIdentifier);
        try
        {
            // The rooms that are already open are learned without a card each.
            await RunSafelyAsync(() => PublishAsync([], stoppingToken));
            while (await changes.Reader.WaitToReadAsync(stoppingToken))
            {
                var waiting = new List<GameRosterChange>();
                while (changes.Reader.TryRead(out var change))
                {
                    waiting.Add(change);
                }

                await RunSafelyAsync(() => PublishAsync(waiting, stoppingToken));
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The API is shutting down.
        }
    }

    /// <summary>Keeps the service alive through a database or a Discord that failed once.</summary>
    private async Task RunSafelyAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "The open games could not be published in Discord");
        }
    }

    /// <summary>
    /// Publishes the changes that were waiting. Those of one room share a card, so a full
    /// room that opens at once is not a card for each player.
    /// </summary>
    private async Task PublishAsync(IReadOnlyList<GameRosterChange> waiting, CancellationToken cancellationToken)
    {
        // Kept before the cards are sent, so one Discord refuses is not sent again.
        var previous = known;
        var current = await ReadAsync(cancellationToken);
        known = current;
        renames.Request(FormatChannelName(current.Count));

        foreach (var (identifier, closed) in previous)
        {
            if (!current.ContainsKey(identifier))
            {
                created.Remove(identifier);
                await PublishAsync(closed, GameChange.Closed, [], [], cancellationToken);
            }
        }

        foreach (var group in waiting.GroupBy(change => change.GameIdentifier))
        {
            if (current.TryGetValue(group.Key, out var game))
            {
                await PublishRosterAsync(game, previous.GetValueOrDefault(group.Key), [.. group], cancellationToken);
            }
        }
    }

    /// <summary>Publishes who joined and left one room that is still open.</summary>
    private async Task PublishRosterAsync(
        KnownGame game,
        KnownGame? before,
        IReadOnlyList<GameRosterChange> roster,
        CancellationToken cancellationToken)
    {
        // The host's seat is the first one of a room, so it is what opens it.
        var host = game.Game.HostIdentifier;
        var isCreation = roster.Any(change =>
                change.Kind == GameRosterChangeKind.PlayerJoined && change.CharacterIdentifier == host)
            && created.Add(game.Game.Identifier);

        var joined = new List<string>();
        var left = new List<string>();
        foreach (var change in roster)
        {
            if (change.Kind == GameRosterChangeKind.Closed
                || (change.CharacterIdentifier == host && (isCreation || game.IsDedicated)))
            {
                continue;
            }

            var names = change.Kind == GameRosterChangeKind.PlayerJoined ? joined : left;
            names.Add(await FindNameAsync(change.CharacterIdentifier, game, before, cancellationToken));
        }

        if (isCreation || joined.Count > 0 || left.Count > 0)
        {
            await PublishAsync(
                game,
                isCreation ? GameChange.Created : GameChange.PlayersChanged,
                joined,
                left,
                cancellationToken);
        }
    }

    /// <summary>Names a character, which the room no longer lists once it has left.</summary>
    private async Task<string> FindNameAsync(
        int characterIdentifier,
        KnownGame game,
        KnownGame? before,
        CancellationToken cancellationToken)
    {
        var member = game.Game.Members
            .Concat(before?.Game.Members ?? [])
            .FirstOrDefault(member => member.CharacterIdentifier == characterIdentifier);
        return member?.Name
            ?? (await characterService.FindByIdAsync(characterIdentifier, cancellationToken))?.Name
            ?? string.Empty;
    }

    private async Task<Dictionary<int, KnownGame>> ReadAsync(CancellationToken cancellationToken)
    {
        var games = await gameService.FindListingsAsync(cancellationToken);
        var dedicatedHosts = await characterService.FindDedicatedHostIdentifiersAsync(
            [.. games.Select(game => game.HostIdentifier).Distinct()],
            cancellationToken);
        return games.ToDictionary(
            game => game.Identifier,
            game => new KnownGame(game, dedicatedHosts.Contains(game.HostIdentifier)));
    }

    private async Task PublishAsync(
        KnownGame game,
        GameChange change,
        IReadOnlyList<string> joined,
        IReadOnlyList<string> left,
        CancellationToken cancellationToken)
    {
        var card = DiscordGameCardUtils.Build(
            game.Game,
            game.IsDedicated,
            change,
            joined,
            left,
            timeProvider.GetUtcNow());
        await restClient.SendChannelCardAsync(options.GamesChannelIdentifier, card, cancellationToken);
        await Task.Delay(CardInterval, cancellationToken);
    }
}
