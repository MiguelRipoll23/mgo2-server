using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Games;

/// <summary>One occupant of a listed room.</summary>
/// <param name="CharacterIdentifier">Character that holds the seat.</param>
/// <param name="Name">Name of the character.</param>
/// <param name="Experience">Experience of the character.</param>
/// <param name="Team">Side as the roster stores it: 0 blue, 1 red, 2 orange.</param>
/// <param name="IsBot">Whether the seat is a bot's.</param>
public sealed record GameListingMember(
    int CharacterIdentifier,
    string Name,
    int Experience,
    short Team,
    bool IsBot);

/// <summary>One published room with everything a listing shows of it.</summary>
/// <param name="Identifier">Identifier of the room.</param>
/// <param name="HostIdentifier">Character that hosts it.</param>
/// <param name="HostName">Name of that character.</param>
/// <param name="LobbyName">Name of the lobby the room is in.</param>
/// <param name="Name">Name of the room.</param>
/// <param name="Comment">Comment of its host.</param>
/// <param name="HasPassword">Whether a password is asked for.</param>
/// <param name="MaximumSeats">Seats of the room, a dedicated host's own included.</param>
/// <param name="Ping">Ping the room reports, in milliseconds.</param>
/// <param name="Rotation">Rotation as it is stored: rule, map and flag of each round.</param>
/// <param name="CurrentRound">Index of the round being played.</param>
/// <param name="Members">Occupants, a dedicated host's own seat and the bots included.</param>
public sealed record GameListing(
    int Identifier,
    int HostIdentifier,
    string HostName,
    string LobbyName,
    string Name,
    string Comment,
    bool HasPassword,
    int MaximumSeats,
    int Ping,
    string Rotation,
    int CurrentRound,
    IReadOnlyList<GameListingMember> Members);

/// <summary>The rooms as a listing outside the game shows them.</summary>
public sealed partial class GameService
{
    /// <summary>Lists every room that is still being published, with its occupants.</summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<List<GameListing>> FindListingsAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var games = await StillPublished(context.Games.AsNoTracking())
            .Include(game => game.Host)
            .Include(game => game.Lobby)
            .Include(game => game.Players)
            .ThenInclude(player => player.Character)
            .OrderBy(game => game.Identifier)
            .ToListAsync(cancellationToken);

        return
        [
            .. games.Select(game => new GameListing(
                game.Identifier,
                game.HostIdentifier,
                game.Host?.Name ?? string.Empty,
                game.Lobby?.Name ?? string.Empty,
                game.Name,
                game.Comment,
                game.Password.Length > 0,
                game.MaximumPlayers,
                game.Ping,
                game.Games,
                game.CurrentGame,
                [
                    .. game.Players
                        .OrderBy(player => player.JoinedAt)
                        .Select(player => new GameListingMember(
                            player.CharacterIdentifier,
                            player.Character?.Name ?? string.Empty,
                            player.Character?.Experience ?? 0,
                            player.Team,
                            player.IsBot)),
                ])),
        ];
    }
}
