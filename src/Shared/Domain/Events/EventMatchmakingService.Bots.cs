using Mgo2Server.Shared.Persistence.Entities;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// The bot fallback of <see cref="EventMatchmakingService"/>: a team left alone in
/// its field is paired with a bot team rather than left waiting.
/// <para>
/// A human opponent is always preferred. The fallback runs after the sweep has
/// paired every team it could, and only for a team that is the one team in its
/// field and has waited the whole bot fallback since it entered: while any other
/// team is waiting, even one too new to pair yet, the lone team waits for that
/// human instead. The bot team is formed for
/// that match alone — it never enters the queue, so it can never take the place
/// of a human opponent — and it is removed by the sweep once its match is over.
/// </para>
/// </summary>
public sealed partial class EventMatchmakingService
{
    /// <summary>
    /// Queues an entered team that has already done its waiting, so the next sweep
    /// pairs it at once: with a human team that is waiting, or else with bots.
    /// </summary>
    /// <param name="teamIdentifier">Team to queue.</param>
    /// <param name="waitedSince">Moment its players started waiting.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Whether the team was queued.</returns>
    public async Task<bool> QueueWaitedAsync(
        int teamIdentifier,
        DateTimeOffset waitedSince,
        CancellationToken cancellationToken = default)
    {
        var team = await teamService.FindAsync(teamIdentifier, cancellationToken);
        if (team is null || !IsReady(team))
        {
            return false;
        }

        lock (gate)
        {
            if (IsWaitingLocked(teamIdentifier) || pairedByTeam.ContainsKey(teamIdentifier))
            {
                return false;
            }

            EnqueueLocked(team.LobbyIdentifier, team.MatchType, teamIdentifier);
            enteredAt[teamIdentifier] = waitedSince;
        }

        return true;
    }

    /// <summary>
    /// Removes the lobby's bot teams whose match is over, and forgets any pairing
    /// this process still held for them.
    /// </summary>
    /// <param name="lobbyIdentifier">Lobby being swept.</param>
    /// <param name="cancellationToken">Token that cancels the sweep.</param>
    private async Task RemoveIdleBotTeamsAsync(int lobbyIdentifier, CancellationToken cancellationToken)
    {
        var removed = await botTeamService.RemoveIdleAsync(lobbyIdentifier, cancellationToken);
        if (removed.Count == 0)
        {
            return;
        }

        lock (gate)
        {
            foreach (var teamIdentifier in removed)
            {
                RemoveWaitingLocked(teamIdentifier);
                pairedByTeam.Remove(teamIdentifier);
            }
        }
    }

    /// <summary>
    /// Pairs the one team left in a queue with a bot team, when it has waited the
    /// whole bot fallback for a human opponent.
    /// </summary>
    /// <param name="key">Queue the sweep has finished pairing.</param>
    /// <param name="enteredBy">Latest entry moment a team may have to fall back to bots.</param>
    /// <param name="cancellationToken">Token that cancels the sweep.</param>
    /// <returns>The match with the bot team, or <c>null</c> when none was made.</returns>
    private async Task<EventMatch?> TryPairWithBotsAsync(
        (int Lobby, int MatchType) key,
        DateTimeOffset enteredBy,
        CancellationToken cancellationToken)
    {
        int teamIdentifier;
        lock (gate)
        {
            if (!waiting.TryGetValue(key, out var queue) || queue.Count != 1)
            {
                return null;
            }

            teamIdentifier = queue.Peek();

            // A team is given the whole fallback for a human to enter before it
            // is handed bots.
            if (!IsReadyLocked(teamIdentifier, enteredBy))
            {
                return null;
            }

            queue.Dequeue();
            waiting.Remove(key);
            pairing.Add(teamIdentifier);
        }

        var team = await PairableAsync(teamIdentifier, key.Lobby, cancellationToken);
        if (team is null)
        {
            Return(teamIdentifier, null, key);
            return null;
        }

        var botTeam = await botTeamService.CreateOpponentAsync(team, cancellationToken);
        if (botTeam is null)
        {
            Return(teamIdentifier, team, key);
            return null;
        }

        var match = await CreateMatchAsync(team, botTeam, cancellationToken);
        if (match is null)
        {
            // The bot team was formed for this match only; with no match it is
            // removed on the next sweep, and the human team waits again.
            Return(teamIdentifier, await PairableAsync(teamIdentifier, key.Lobby, cancellationToken), key);
            return null;
        }

        await assignmentPushService.PushPairingAsync(
            EventTeamService.BuildSnapshot(team),
            EventTeamService.BuildSnapshot(botTeam),
            cancellationToken);
        return match;
    }
}
