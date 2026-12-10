using Mgo2Server.Shared.Domain.Games;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The stored half of the population: the room's bot seats, written into its
/// roster beside the joined players so a reader outside the game sees every
/// member of each side.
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
    /// Whether the room holds no bot and an empty seat list has already been
    /// stored for it, which is what lets an empty room's pass skip the database:
    /// a process that has just started has stored nothing yet, so its first pass
    /// still clears the seats a previous one left.
    /// </summary>
    /// <param name="matchIdentifier">Room the seats belong to.</param>
    private bool AreSeatsSettledEmpty(int matchIdentifier) =>
        Bots.Count == 0 && storedSeatsSignature == SeatsSignature(matchIdentifier, []);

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

        var characterByKey = roster.Snapshot()
            .Where(member => member.IsBot)
            .GroupBy(member => member.RemoteAddress)
            .ToDictionary(group => group.Key, group => group.First().CharacterId);
        var seats = Bots
            .OrderBy(bot => bot.SessionSlot)
            .Select(bot => new GameBotSeat(
                characterByKey.TryGetValue(bot.RosterKey, out var characterIdentifier) ? characterIdentifier : 0,
                bot.Team))
            .Where(seat => seat.CharacterIdentifier > 0)
            .ToList();
        var signature = SeatsSignature(matchIdentifier, seats);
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

    /// <summary>Names a room's seats as one string, so two seat lists compare by value.</summary>
    /// <param name="matchIdentifier">Room the seats belong to.</param>
    /// <param name="seats">Seats, in slot order.</param>
    private static string SeatsSignature(int matchIdentifier, IEnumerable<GameBotSeat> seats) =>
        $"{matchIdentifier}:" +
        string.Join(',', seats.Select(seat => $"{seat.CharacterIdentifier}={seat.Team}"));
}
