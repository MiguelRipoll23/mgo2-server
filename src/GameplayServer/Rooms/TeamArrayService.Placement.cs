using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// Tells the room when a player is put on a team: the host writes the pair to every peer
/// each time it places one (<c>P2P_HostPlacePlayer</c>, <c>0x7A3728</c>) and when it gives
/// the held teams out (<c>Host_AutoBalanceWaitingPlayers</c>, <c>0x7A3198</c>).
/// </summary>
public sealed partial class TeamArrayService
{
    /// <summary>Whether the teams are still held.</summary>
    public bool HoldsTeams => placement.IsHeld;

    /// <summary>The peers that have asked to be placed, by endpoint.</summary>
    private readonly Dictionary<string, PeerContext> placedPeers = [];

    /// <summary>
    /// Holds the teams because a briefing begins, and gives them out once every player has
    /// asked to be placed (<see cref="TeamPlacementService"/>).
    /// </summary>
    /// <param name="isNewStage">
    /// Whether the briefing follows a stage. Any other briefing holds the teams only while
    /// nobody in the room is on one: a player who joins a briefing does not hold the others.
    /// </param>
    public void HoldTeams(bool isNewStage)
    {
        if (!isNewStage && (placement.IsHeld || placement.HasPlacedPlayers))
        {
            return;
        }

        placement.Hold();
        if (placement.IsHeld)
        {
            _ = WatchHoldAsync(placement.HoldNumber);
        }
    }

    /// <summary>
    /// Gives the teams out because a round opens. The pair each player is sent with the round
    /// carries them, so nothing is written here.
    /// </summary>
    public void ReleaseTeams() => placement.TryRelease(isRoundOpening: true);

    /// <summary>
    /// Takes a player's request to be placed, and tells the rest of the room if it changed a
    /// team. The player's own answer is written by the caller.
    /// </summary>
    /// <param name="context">Context of the peer that asked.</param>
    private async Task NotePlacementAsync(PeerContext context)
    {
        var member = roster.Find(context.Remote.ToString()) ?? roster.Find(context.Session.DialBackAddress);
        if (member is null)
        {
            return;
        }

        placedPeers[context.Remote.ToString()] = context;
        var isFirst = placement.NoteRequest(member);
        if (placement.TryRelease() || isFirst)
        {
            await PublishPlacementAsync(except: context.Remote.ToString());
        }
    }

    /// <summary>
    /// Gives the teams out when the last player who was still loading has left, or when the
    /// hold has lasted its longest.
    /// </summary>
    /// <param name="holdNumber">The hold being watched.</param>
    private async Task WatchHoldAsync(int holdNumber)
    {
        while (placement.IsHeld && placement.HoldNumber == holdNumber)
        {
            await ticks.DelayAsync(MatchRoundStateService.BriefingRunPollMilliseconds);
            if (placement.HoldNumber == holdNumber && placement.TryRelease())
            {
                await PublishPlacementAsync();
            }
        }
    }

    /// <summary>Writes the pair to the peers that have asked to be placed.</summary>
    /// <param name="except">Endpoint of a peer that is answered on its own.</param>
    private async Task PublishPlacementAsync(string? except = null)
    {
        foreach (var (key, context) in placedPeers.ToList())
        {
            if (key == except)
            {
                continue;
            }

            if (!MatchRecordPeerUtils.IsAlive(context.Session))
            {
                placedPeers.Remove(key);
                continue;
            }

            try
            {
                await PublishNextPairAsync(context, roster.PairSequenceOf(key));
            }
            catch (Exception exception)
            {
                logger.LogDebug(
                    exception,
                    "UDP {LocalPort}: the room's teams were not written to {RemoteAddress}",
                    context.LocalPort,
                    context.Remote);
            }
        }
    }
}
