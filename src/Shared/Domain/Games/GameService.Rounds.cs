using Mgo2Server.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Games;

/// <summary>
/// The round half of the game service: the latency the host reports and the
/// roster snapshot that end-of-round statistics are attributed against.
/// </summary>
public sealed partial class GameService
{
    /// <summary>Returns the reported ping of every player in a room.</summary>
    /// <param name="gameIdentifier">Identifier of the room.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<Dictionary<int, int>> GetPlayerPingsAsync(
        int gameIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.GamePlayers
            .AsNoTracking()
            .Where(player => player.GameIdentifier == gameIdentifier && !player.IsBot)
            .ToDictionaryAsync(player => player.CharacterIdentifier, player => player.Ping, cancellationToken);
    }

    /// <summary>
    /// Stores the host's latency report: the median of all players' pings on the
    /// game row (which the browser shows), and each player's ping on their roster
    /// row (which the player list shows). The game's updated_at is refreshed so
    /// player-hosted games are not cleaned up while the host is still active.
    /// </summary>
    /// <param name="gameIdentifier">Identifier of the room.</param>
    /// <param name="hostPing">Ping reported for the host.</param>
    /// <param name="playerPings">Ping reported for each player.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task UpdatePingsAsync(
        int gameIdentifier,
        int hostPing,
        IReadOnlyDictionary<int, int> playerPings,
        CancellationToken cancellationToken = default)
    {
        var allPings = new List<int> { hostPing };
        foreach (var ping in playerPings.Values)
        {
            allPings.Add(ping);
        }

        var medianPing = CalculateMedian(allPings);
        var now = DateTimeOffset.UtcNow;

        await using var context = await CreateContextAsync(cancellationToken);
        await context.Games
            .Where(game => game.Identifier == gameIdentifier)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(game => game.Ping, medianPing)
                    .SetProperty(game => game.UpdatedAt, now),
                cancellationToken);

        foreach (var (characterIdentifier, ping) in playerPings)
        {
            if (characterIdentifier <= 0)
            {
                continue;
            }

            var clampedPing = Math.Clamp(ping, 0, 0xffff);
            await context.GamePlayers
                .Where(player => player.GameIdentifier == gameIdentifier && player.CharacterIdentifier == characterIdentifier)
                .ExecuteUpdateAsync(setters => setters.SetProperty(player => player.Ping, clampedPing), cancellationToken);
        }
    }

    private static int CalculateMedian(List<int> values)
    {
        values.Sort();
        var count = values.Count;
        if (count == 0)
        {
            return 0;
        }

        if (count % 2 == 1)
        {
            return values[count / 2];
        }

        return (values[(count / 2) - 1] + values[count / 2]) / 2;
    }

    /// <summary>
    /// Snapshots the roster at round start. Insert-only: rows accumulate
    /// everyone who has been in the room, so the statistics of a player who
    /// left mid-round still apply.
    /// </summary>
    /// <param name="gameIdentifier">Identifier of the room.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task MarkRoundPlayersAsync(int gameIdentifier, CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var roster = await context.GamePlayers
            .AsNoTracking()
            .Where(player => player.GameIdentifier == gameIdentifier && !player.IsBot)
            .Select(player => player.CharacterIdentifier)
            .ToListAsync(cancellationToken);

        if (roster.Count == 0)
        {
            return;
        }

        // Parameterize every value. The identifiers come from the database
        // today, but inlining them would turn a future edit into an injection
        // point. {0} is the room, {1..} are the characters.
        var parameters = new List<object> { gameIdentifier };
        parameters.AddRange(roster.Select(characterIdentifier => (object)characterIdentifier));
        var values = string.Join(
            ", ",
            roster.Select((_, index) => "({0}, {" + (index + 1) + "})"));
        var statement = "INSERT INTO game_rounds (game_id, character_id) VALUES " + values +
                        " ON CONFLICT DO NOTHING";

        await context.Database.ExecuteSqlRawAsync(statement, parameters, cancellationToken);
    }

    /// <summary>Returns whether a character was in the room when a round started.</summary>
    /// <param name="gameIdentifier">Identifier of the room.</param>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<bool> PlayedLastRoundAsync(
        int gameIdentifier,
        int characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.GameRounds
            .AsNoTracking()
            .AnyAsync(
                round => round.GameIdentifier == gameIdentifier && round.CharacterIdentifier == characterIdentifier,
                cancellationToken);
    }

    /// <summary>
    /// Roster or round-snapshot membership. This is the attribution check for
    /// host-reported statistics: the host reports on behalf of everyone, so the
    /// character identifier carried by the packet must be validated against the
    /// room rather than trusted.
    /// </summary>
    /// <param name="gameIdentifier">Identifier of the room.</param>
    /// <param name="hostCharacterIdentifier">Identifier of the hosting character.</param>
    /// <param name="characterIdentifier">Identifier of the reported character.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<bool> IsInGameAsync(
        int gameIdentifier,
        int hostCharacterIdentifier,
        int characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        if (characterIdentifier <= 0)
        {
            return false;
        }

        if (characterIdentifier == hostCharacterIdentifier)
        {
            return true;
        }

        if (await IsOnRosterAsync(gameIdentifier, characterIdentifier, cancellationToken))
        {
            return true;
        }

        return await PlayedLastRoundAsync(gameIdentifier, characterIdentifier, cancellationToken);
    }

    private async Task<bool> IsOnRosterAsync(
        int gameIdentifier,
        int characterIdentifier,
        CancellationToken cancellationToken)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.GamePlayers
            .AsNoTracking()
            .AnyAsync(
                player => player.GameIdentifier == gameIdentifier && player.CharacterIdentifier == characterIdentifier,
                cancellationToken);
    }
}
