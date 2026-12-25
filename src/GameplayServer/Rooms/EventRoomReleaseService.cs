using Mgo2Server.GameplayServer.Identity;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Domain.Events;
using Mgo2Server.Shared.Domain.Games;
using Mgo2Server.Shared.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// Gives an event room back once the players of the match it hosted have left it, and
/// moves the room to its rotation's next map.
/// </summary>
/// <remarks>
/// <para>
/// <b>An event match's clients leave when this host ends it.</b> After the final round's
/// result screens the host records the winner and writes the end-of-event value on the
/// leave record (<see cref="EventMatchEndingService"/>). The recorded winner is what the
/// lobby decides the match and unlocks the room from; this is the half that follows the
/// last client out.
/// </para>
/// <para>
/// <b>Only a Survival or Tournament host room is released.</b> A Free Battle room
/// keeps the reset it always had: its round starts over at the rotation's first
/// entry (<c>MatchStartRunService.ResetWhenEmpty</c>) and nothing here touches it.
/// </para>
/// <para>
/// <b>Three things follow the last player out, in this order.</b> The map moves on
/// first (<see cref="MatchRotationService.AdvanceAsync"/>), so the rows the next pair
/// is assigned from already name the next map. The players' rows go next: this host
/// wrote one for each of them when it seated them (<c>MatchPersistenceService</c>),
/// and a room whose rows still name its last match's players is not idle, so the
/// pool would never lease it again (<c>EventHostEligibilityUtils.IsIdle</c>). Last,
/// a match nobody decided — its players dropped out mid-round, or it ended level —
/// is cancelled once the lobby has had time to decide it, which returns
/// the room to the pool and stops the lobby offering the teams a game that is over.
/// </para>
/// </remarks>
/// <param name="eventRooms">The event match the room hosted.</param>
/// <param name="matches">The events domain's matches.</param>
/// <param name="assignments">The events domain's assignments, which cancel a match and unlock its room.</param>
/// <param name="gameService">The games domain, which owns the room's player rows.</param>
/// <param name="rotations">The room's rotation, which moves to its next map.</param>
/// <param name="match">This host's own room.</param>
/// <param name="hostIdentity">The character this host plays as, whose own row stays.</param>
/// <param name="roster">The room's roster, read again before a match is cancelled.</param>
/// <param name="eventOptions">Event settings, which state how long reports take to settle.</param>
/// <param name="ticks">The room's tick clock its waits are counted on.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class EventRoomReleaseService(
    EventRoomService eventRooms,
    EventMatchService matches,
    EventAssignmentService assignments,
    GameService gameService,
    MatchRotationService rotations,
    MatchService match,
    HostIdentityService hostIdentity,
    RoomRosterService roster,
    IOptions<EventOptions> eventOptions,
    GameTickService ticks,
    ILogger<EventRoomReleaseService> logger)
{
    /// <summary>Margin beyond the lobby's own settling, so its sweep decides first.</summary>
    private static readonly TimeSpan DecisionMargin = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Releases the room in the background. It is called from the receive loop the
    /// last departure is read on, which must not wait for the database.
    /// </summary>
    public void ReleaseWhenEmptied() => _ = ReleaseAsync();

    private async Task ReleaseAsync()
    {
        var gameIdentifier = match.MatchIdentifier;
        if (gameIdentifier == 0 || !rotations.PlaysOneMapPerMatch)
        {
            return;
        }

        try
        {
            // Every emptying of an event room moves its stage on, whether or not the
            // players got as far as a lineup: the next arrivals are told the next map.
            var hostedMatch = eventRooms.TakeHostedMatch();
            await rotations.AdvanceAsync(gameIdentifier);

            await RemovePlayerRowsAsync(gameIdentifier);
            if (hostedMatch != 0)
            {
                await CancelUndecidedAsync(gameIdentifier, hostedMatch);
            }
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "Room {GameIdentifier} emptied, but giving it back for the next event match failed",
                gameIdentifier);
        }
    }

    private async Task RemovePlayerRowsAsync(int gameIdentifier)
    {
        var hostIdentifier = (int)hostIdentity.PeerIdentifier;
        var players = await gameService.GetPlayersAsync(gameIdentifier, hostIdentifier);
        foreach (var characterIdentifier in players.Where(player => player != hostIdentifier))
        {
            await gameService.RemovePlayerAsync(gameIdentifier, characterIdentifier);
        }

        if (players.Any(player => player != hostIdentifier))
        {
            logger.LogInformation(
                "Room {GameIdentifier} is empty, so the rows of its {PlayerCount} departed player(s) were removed",
                gameIdentifier,
                players.Count(player => player != hostIdentifier));
        }
    }

    private async Task CancelUndecidedAsync(int gameIdentifier, int matchIdentifier)
    {
        var options = eventOptions.Value;
        await ticks.DelayAsync(
            TimeSpan.FromMilliseconds(Math.Max(0, options.ReportGraceMilliseconds) + options.OutcomeSweepMilliseconds)
            + DecisionMargin);

        // A player back in the room is a match still being played.
        if (roster.HumanJoinerCount > 0)
        {
            return;
        }

        var live = await matches.FindActiveByGameAsync(gameIdentifier);
        if (live is null || live.Identifier != matchIdentifier)
        {
            return;
        }

        if (await assignments.CancelAsync(matchIdentifier))
        {
            logger.LogInformation(
                "Event match {MatchIdentifier} left room {GameIdentifier} with no result, so it was cancelled "
                + "and the room unlocked",
                matchIdentifier,
                gameIdentifier);
        }
    }
}
