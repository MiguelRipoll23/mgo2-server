using Mgo2Server.GameplayServer.Rooms;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The seat a departing player leaves: a bot takes it at once, whether or not a round
/// is playing.
/// </summary>
/// <remarks>
/// Split from <c>BotPopulationService.Members.cs</c> to keep both files inside the
/// repository's size limit.
/// </remarks>
public sealed partial class BotPopulationService
{
    /// <summary>
    /// Seats the bots a player's departure has made room for, and answers which
    /// members they are so the room can be told.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The working host refills the seat the moment the player goes, round or no
    /// round.</b> <c>pcapng1</c> takes the human in slot <c>0b</c> out of the room at
    /// t+393.86 and, in the same instant, appends <c>BOT-…</c> in slot <c>0c</c> —
    /// entry, close, count and loadout — with its spawn entry 17 ms behind. The pass
    /// that waits for the round to end (<see cref="ReconcileCoreAsync"/>) would leave
    /// the seat empty for the rest of the round, so this does not wait.
    /// </para>
    /// <para>
    /// <b>A bot seated here gives its seat up like any other.</b> The next joining
    /// player is made room for by <see cref="MakeRoomForPlayerAsync"/>, which trims a
    /// bot and notes its seat for the join's announcement.
    /// </para>
    /// <para>
    /// A room the departure emptied is not refilled: a room with no player in it is
    /// nobody's to fill, and the room is reset behind the last player instead.
    /// </para>
    /// </remarks>
    /// <param name="cancellationToken">Token that cancels the reads.</param>
    /// <returns>The roster members of the bots just seated, in roster order.</returns>
    public async Task<List<RosterMember>> FillVacatedSeatsAsync(CancellationToken cancellationToken)
    {
        await reconcileGate.WaitAsync(cancellationToken);
        try
        {
            var policy = BotOptionsUtils.Team(botOptions);
            var matchIdentifier = match.MatchIdentifier;
            var members = roster.Snapshot();
            var humans = members.Where(member => !member.IsBot).ToList();
            if (policy == BotTeamPolicy.None || matchIdentifier == 0 || humans.Count == 0)
            {
                return [];
            }

            var mode = BotOptionsUtils.PopulationMode(botOptions);
            var target = TargetFor(mode, members, IncomingPlayerCount(members));
            var before = Bots.Select(bot => bot.RosterKey).ToHashSet();
            if (Bots.Count >= target)
            {
                return [];
            }

            var teams = (await roomSides.ReadAsync(cancellationToken)).Teams;
            var humanSides = humans
                .Select(human => teams.TryGetValue(human.CharacterId, out var side) ? side : (short?)null)
                .Where(RoomSideUtils.IsSide)
                .Select(side => side!.Value)
                .ToList();
            var lineup = (await roomSides.ReadAsync(cancellationToken)).Lineup;
            await SpawnAsync(target, policy, humanSides, lineup, cancellationToken);
            StoreSeats(matchIdentifier);

            var added = Bots
                .Where(bot => !before.Contains(bot.RosterKey))
                .Select(bot => bot.RosterKey)
                .ToHashSet();
            var seated = roster.Snapshot()
                .Where(member => member.IsBot && added.Contains(member.RemoteAddress))
                .OrderBy(member => member.RosterIndex)
                .ToList();
            logger.LogInformation(
                "A player left, so {BotCount} bot(s) took the seat(s) it freed: slot(s) {Slots}",
                seated.Count,
                string.Join(", ", seated.Select(member => member.SessionSlot)));
            return seated;
        }
        finally
        {
            reconcileGate.Release();
        }
    }

    /// <summary>
    /// Makes the characters of every bot the room can seat, in the background, before
    /// any player arrives: a spawn then reads its character from memory rather than
    /// creating it while a join waits for its seat.
    /// </summary>
    /// <param name="cancellationToken">Token that stops the work.</param>
    public Task WarmCharactersAsync(CancellationToken cancellationToken)
    {
        if (BotOptionsUtils.Team(botOptions) == BotTeamPolicy.None)
        {
            return Task.CompletedTask;
        }

        // The most bots the room ever holds: a filled room seats them beside its
        // first player, and a permanent one with nobody in it.
        var mode = BotOptionsUtils.PopulationMode(botOptions);
        var most = Math.Max(
            BotPopulationUtils.TargetCount(mode, botOptions.Count, 0, Capacity),
            BotPopulationUtils.TargetCount(mode, botOptions.Count, 1, Capacity));
        return characters.WarmAsync(most, cancellationToken);
    }
}
