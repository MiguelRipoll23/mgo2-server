using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Games;

/// <summary>One bot seat a room holds: the character the bot plays as and its side.</summary>
/// <param name="CharacterIdentifier">Character the bot plays as.</param>
/// <param name="Team">Side it plays on, or <c>null</c> while it has none.</param>
public sealed record GameBotSeat(int CharacterIdentifier, short? Team);

/// <summary>
/// The bot half of the game service: the seats a gameplay server's own bots hold.
/// <para>
/// <b>A bot is a player of the room.</b> It plays as a real character, so its seat
/// is a <c>game_players</c> row like a joiner's, marked <see cref="Persistence.Entities.GamePlayer.IsBot"/>
/// so the readers that count joiners - the room's fill, an idle host, the team
/// balance, the round snapshot and the training credit - leave it out.
/// </para>
/// </summary>
public sealed partial class GameService
{
    /// <summary>The team value of a seat on no side, the client's own 0xFE.</summary>
    private const short NoSideTeam = 0xFE;

    /// <summary>
    /// Replaces the bot seats of a room with the ones given. An empty list clears
    /// every bot the room held.
    /// </summary>
    /// <remarks>
    /// The seats are written as one set because the population changes as one: a
    /// pass trims, seats and re-sides together, and a reader that caught the rows
    /// between two writes would list a bot that had already gone. A joiner's row is
    /// never touched, even for a character a bot also plays as.
    /// </remarks>
    /// <param name="gameIdentifier">Identifier of the room.</param>
    /// <param name="seats">Every bot the room holds now.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task ReplaceBotSeatsAsync(
        int gameIdentifier,
        IReadOnlyList<GameBotSeat> seats,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(seats);

        await using var context = await CreateContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var kept = seats.Select(seat => seat.CharacterIdentifier).ToList();
        await context.GamePlayers
            .Where(player => player.GameIdentifier == gameIdentifier
                && player.IsBot
                && !kept.Contains(player.CharacterIdentifier))
            .ExecuteDeleteAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        foreach (var seat in seats.Where(seat => seat.CharacterIdentifier > 0))
        {
            // A bot on no side is stored as the client's own 0xFE, the value a
            // joiner on no side holds, rather than as a side chosen for it.
            var team = seat.Team ?? NoSideTeam;
            await context.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO game_players (game_id, character_id, team, joined_at, is_bot)
                 SELECT {gameIdentifier}, {seat.CharacterIdentifier}, {team}, {now}, TRUE
                 WHERE EXISTS (SELECT 1 FROM games WHERE id = {gameIdentifier})
                 ON CONFLICT (game_id, character_id) DO UPDATE SET team = EXCLUDED.team
                 WHERE game_players.is_bot
                 """,
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
