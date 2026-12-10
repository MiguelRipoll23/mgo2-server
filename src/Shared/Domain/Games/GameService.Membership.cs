using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Games;

/// <summary>A room a character is a member of, as the friend and clan lists show it.</summary>
/// <param name="CharacterIdentifier">Member of the room.</param>
/// <param name="GameIdentifier">Identifier of the room.</param>
/// <param name="Name">Display name of the room.</param>
/// <param name="LobbyIdentifier">Lobby the room belongs to.</param>
public sealed record CharacterRoom(int CharacterIdentifier, int GameIdentifier, string Name, int LobbyIdentifier);

/// <summary>
/// The membership half of the game service: which room a character is in.
/// <para>
/// <b>Only a published room counts.</b> A room whose host stopped stamping it is
/// deleted by the daily cleanup, and its roster with it, so until midnight a
/// player who was in it still has a roster row there. Every answer here applies
/// the same window the room list does, so that row never makes a player look as
/// if they were still in a room nobody can see, and a player who joins a new
/// room leaves the rosters of the dead ones there and then.
/// </para>
/// </summary>
public sealed partial class GameService
{
    /// <summary>Returns the published room a character is in, the latest it joined when there are several.</summary>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<Game?> GameContainingAsync(int characterIdentifier, CancellationToken cancellationToken = default)
    {
        if (characterIdentifier <= 0)
        {
            return null;
        }

        await using var context = await CreateContextAsync(cancellationToken);
        return await context.GamePlayers
            .AsNoTracking()
            .Where(player => player.CharacterIdentifier == characterIdentifier && !player.IsBot)
            .OrderByDescending(player => player.JoinedAt)
            .Join(
                StillPublished(context.Games),
                player => player.GameIdentifier,
                game => game.Identifier,
                (_, game) => game)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// Lists the published rooms the given characters are in, in one statement,
    /// for the lists that show where a batch of characters are.
    /// </summary>
    /// <param name="characterIdentifiers">Characters to look up.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<List<CharacterRoom>> FindRoomsOfAsync(
        IReadOnlyCollection<int> characterIdentifiers,
        CancellationToken cancellationToken = default)
    {
        if (characterIdentifiers.Count == 0)
        {
            return [];
        }

        // Copied into a list so the membership test is one the provider translates
        // directly, rather than an interface's extension method.
        List<int> identifiers = [.. characterIdentifiers];
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.GamePlayers
            .AsNoTracking()
            .Where(player => identifiers.Contains(player.CharacterIdentifier) && !player.IsBot)
            .Join(
                StillPublished(context.Games),
                player => player.GameIdentifier,
                game => game.Identifier,
                (player, game) => new CharacterRoom(
                    player.CharacterIdentifier,
                    game.Identifier,
                    game.Name,
                    game.LobbyIdentifier))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Removes a character from the rosters of the rooms that are no longer
    /// published, crediting the presence each one held. Called as the character
    /// joins another room, which is the moment a leftover row would otherwise
    /// make them a member of two.
    /// </summary>
    /// <param name="characterIdentifier">Character that is joining a room.</param>
    /// <param name="joiningGameIdentifier">Room being joined, which is never left here.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    private async Task LeaveUnpublishedRoomsAsync(
        int characterIdentifier,
        int joiningGameIdentifier,
        CancellationToken cancellationToken)
    {
        var cutoff = DateTimeOffset.UtcNow.AddSeconds(-options.GameStaleSeconds);

        List<int> unpublished;
        await using (var context = await CreateContextAsync(cancellationToken))
        {
            unpublished = await context.GamePlayers
                .AsNoTracking()
                .Where(player =>
                    player.CharacterIdentifier == characterIdentifier &&
                    player.GameIdentifier != joiningGameIdentifier)
                .Join(
                    context.Games.Where(game => game.UpdatedAt <= cutoff),
                    player => player.GameIdentifier,
                    game => game.Identifier,
                    (player, _) => player.GameIdentifier)
                .ToListAsync(cancellationToken);
        }

        foreach (var gameIdentifier in unpublished)
        {
            await RemovePlayerAsync(gameIdentifier, characterIdentifier, cancellationToken);
        }
    }
}
