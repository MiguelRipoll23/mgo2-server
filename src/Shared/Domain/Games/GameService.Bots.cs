using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Games;

/// <summary>One bot seat a room states: the bot's name and the side it plays on.</summary>
/// <param name="Name">Name the bot is shown under.</param>
/// <param name="Team">Side it plays on, or <c>null</c> while it has none.</param>
public sealed record GameBotSeat(string Name, short? Team);

/// <summary>
/// The bot half of the game service: the seats a gameplay server's own bots hold,
/// kept beside the human roster so a reader of the room sees both sides whole.
/// </summary>
public sealed partial class GameService
{
    /// <summary>
    /// Replaces the bot seats a room states with the ones given. A room with no
    /// bots is stated by an empty list, which clears every row it held.
    /// </summary>
    /// <remarks>
    /// The seats are written as one set rather than one bot at a time because the
    /// population changes as a set: a pass trims, seats and re-sides together, and
    /// a reader that caught the rows between two of those writes would list a bot
    /// that had already gone.
    /// </remarks>
    /// <param name="gameIdentifier">Identifier of the room.</param>
    /// <param name="seats">Every bot the room holds now.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task ReplaceBotSeatsAsync(
        int gameIdentifier,
        IReadOnlyList<GameBotSeat> seats,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        await context.GameBots
            .Where(bot => bot.GameIdentifier == gameIdentifier)
            .ExecuteDeleteAsync(cancellationToken);

        var gameExists = await context.Games
            .AnyAsync(game => game.Identifier == gameIdentifier, cancellationToken);
        if (gameExists && seats.Count > 0)
        {
            var now = DateTimeOffset.UtcNow;
            context.GameBots.AddRange(seats.Select(seat => new GameBot
            {
                GameIdentifier = gameIdentifier,
                Name = seat.Name,
                Team = seat.Team,
                UpdatedAt = now,
            }));
            await context.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
