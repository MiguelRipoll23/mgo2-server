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

    /// <summary>The seats owed to the database, newest only, while a write is running.</summary>
    private (int Match, List<GameBotSeat> Seats, string Signature)? seatsOwed;

    /// <summary>The signature of the write running, or null when none is.</summary>
    private string? seatsWriting;

    /// <summary>
    /// Writes the room's bot seats behind the room, when they differ from what was last
    /// written.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Written behind, never waited for.</b> The stored seats are for readers outside
    /// the game — the lobby's room details, the web — and nothing the host writes to a
    /// peer depends on them, so a pass or a join that changes the seats goes on at once
    /// and the write follows. One write runs at a time; seats that change while it runs
    /// are written after it, newest only, so the rows end on the room's last seats.
    /// </para>
    /// <para>
    /// A failed write is logged and left for the next pass, which still finds the seats
    /// different from what was stored and owes them again.
    /// </para>
    /// </remarks>
    /// <param name="matchIdentifier">Room the bots are seated in.</param>
    private void StoreSeats(int matchIdentifier)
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
        if (signature == (seatsOwed?.Signature ?? seatsWriting ?? storedSeatsSignature))
        {
            return;
        }

        seatsOwed = (matchIdentifier, seats, signature);
        if (seatsWriting is null)
        {
            _ = WriteSeatsAsync();
        }
    }

    private async Task WriteSeatsAsync()
    {
        while (seatsOwed is { } owed)
        {
            seatsOwed = null;
            seatsWriting = owed.Signature;
            try
            {
                await gameService.ReplaceBotSeatsAsync(owed.Match, owed.Seats, CancellationToken.None);
                storedSeatsSignature = owed.Signature;
            }
            catch (Exception exception)
            {
                logger.LogWarning(
                    exception,
                    "The bot seats of room {GameIdentifier} could not be stored; the next pass retries",
                    owed.Match);
            }
            finally
            {
                seatsWriting = null;
            }
        }
    }

    private static string SeatsSignature(int matchIdentifier, IEnumerable<GameBotSeat> seats) =>
        $"{matchIdentifier}:" +
        string.Join(',', seats.Select(seat => $"{seat.CharacterIdentifier}={seat.Team}"));
}
