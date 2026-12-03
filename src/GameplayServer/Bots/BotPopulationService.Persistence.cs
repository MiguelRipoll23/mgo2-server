using Mgo2Server.Shared.Domain.Games;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The stored half of the population: the room's bot seats, written beside its
/// human roster so a reader outside the game sees every member of each side.
/// </summary>
public sealed partial class BotPopulationService
{
    /// <summary>
    /// What was last written, as room and seats, so a pass that changed nothing
    /// writes nothing. The population is reconciled every few hundred
    /// milliseconds, and almost every pass leaves the seats as they were.
    /// </summary>
    private string? storedSeatsSignature;

    /// <summary>
    /// Writes the room's bot seats when they differ from what was last written.
    /// </summary>
    /// <remarks>
    /// A failed write is logged and retried on the next pass rather than raised:
    /// the stored seats are for readers of the room, and a database that is slow
    /// must not hold the pass that keeps the bots playing.
    /// </remarks>
    /// <param name="matchIdentifier">Room the bots are seated in.</param>
    /// <param name="cancellationToken">Token that cancels the write.</param>
    private async Task StoreSeatsAsync(int matchIdentifier, CancellationToken cancellationToken)
    {
        if (matchIdentifier == 0)
        {
            return;
        }

        var seats = Bots
            .OrderBy(bot => bot.SessionSlot)
            .Select(bot => new GameBotSeat(bot.Name, bot.Team))
            .ToList();
        var signature = $"{matchIdentifier}:" +
            string.Join(',', seats.Select(seat => $"{seat.Name}={seat.Team}"));
        if (signature == storedSeatsSignature)
        {
            return;
        }

        try
        {
            await gameService.ReplaceBotSeatsAsync(matchIdentifier, seats, cancellationToken);
            storedSeatsSignature = signature;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(
                exception,
                "The bot seats of room {GameIdentifier} could not be stored; the next pass retries",
                matchIdentifier);
        }
    }
}
