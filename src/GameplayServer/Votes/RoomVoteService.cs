using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Votes;

/// <summary>
/// Runs the room's votes as the client's host does: starts one on a peer's request, counts the
/// ballots, and ends it once every human has voted or its 45 seconds are up.
/// </summary>
/// <remarks>
/// Every peer applies the result itself from the end record (<c>Vote_End</c>, <c>0x777F10</c>):
/// a passed team change sets the asking slot's team byte, which this host's team table then
/// follows (<see cref="LobbySlotService.NoteVotedTeam"/>), and a passed kick is announced by the
/// host with <c>06 &lt;slot&gt;</c>, which the kicked client acts on. Only one vote runs at a
/// time, and a request during one is dropped, as <c>Vote_Begin</c> drops it.
/// </remarks>
/// <param name="roster">The room's members, which say who may vote.</param>
/// <param name="lobbySlots">The room's team table, which a passed team change updates.</param>
/// <param name="roundState">The room's round, whose identifier set the records travel under.</param>
/// <param name="sequences">The ordinals of the host's own records.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class RoomVoteService(
    RoomRosterService roster,
    LobbySlotService lobbySlots,
    MatchRoundStateService roundState,
    MatchRecordSequenceService sequences,
    ILogger<RoomVoteService> logger)
{
    private readonly Lock gate = new();
    private ActiveVote? active;

    /// <summary>Starts a vote on a peer's request and sends its start to the room.</summary>
    /// <param name="context">The request's context, whose delegates reach the room.</param>
    /// <param name="request">The request body: <c>1a &lt;kind&gt; &lt;slot&gt; &lt;value&gt;</c>.</param>
    /// <returns>A task that completes once the start is sent.</returns>
    public async Task BeginAsync(PeerContext context, byte[] request)
    {
        var kind = (VoteKind)request[1];
        var slot = request[2];
        var value = request[3];
        ActiveVote vote;
        lock (gate)
        {
            if (active is not null)
            {
                logger.LogInformation("Vote request from slot {Slot} dropped: a vote is running", slot);
                return;
            }

            vote = new ActiveVote(kind, slot, value, context);
            active = vote;
        }

        logger.LogInformation(
            "Slot {Slot} started vote kind {Kind} with value 0x{Value:x2}", slot, kind, value);
        var body = VoteBodiesUtils.BeginBody(kind, slot, value);
        await SendToRoomAsync(context, body);
        _ = EndAfterDurationAsync(vote);
    }

    /// <summary>Counts a ballot, and ends the vote when every human has voted.</summary>
    /// <param name="ballot">The ballot body: <c>1b &lt;slot&gt;</c> or <c>1c &lt;slot&gt;</c>.</param>
    /// <returns>A task that completes once any end is sent.</returns>
    public async Task CastAsync(byte[] ballot)
    {
        ActiveVote? finished = null;
        lock (gate)
        {
            if (active is null || !active.Ballots.TryAdd(ballot[1], ballot[0] == VoteBodiesUtils.YesOpcode))
            {
                return;
            }

            var voters = roster.Snapshot().Count(member => !member.IsBot);
            if (active.Ballots.Count >= voters)
            {
                finished = active;
                active = null;
            }
        }

        if (finished is not null)
        {
            await EndAsync(finished);
        }
    }

    private async Task EndAfterDurationAsync(ActiveVote vote)
    {
        await Task.Delay(VoteBodiesUtils.Duration);
        lock (gate)
        {
            if (!ReferenceEquals(active, vote))
            {
                return;
            }

            active = null;
        }

        try
        {
            await EndAsync(vote);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "The vote's end could not be sent");
        }
    }

    private async Task EndAsync(ActiveVote vote)
    {
        var yes = vote.Ballots.Values.Count(ballot => ballot);
        var no = vote.Ballots.Count - yes;
        var passed = VoteBodiesUtils.Passes(vote.Kind, yes, no);
        logger.LogInformation(
            "Vote kind {Kind} from slot {Slot} ended {Yes} to {No}: {Outcome}",
            vote.Kind,
            vote.Slot,
            yes,
            no,
            passed ? "passed" : "failed");
        await SendToRoomAsync(vote.Context, VoteBodiesUtils.EndBody(yes, no));
        if (passed && vote.Kind == VoteKind.Kick)
        {
            await SendToRoomAsync(vote.Context, VoteBodiesUtils.KickedBody(vote.Value));
        }
        else if (passed && vote.Kind == VoteKind.TeamChange
                 && roster.Snapshot().FirstOrDefault(member => member.SessionSlot == vote.Slot) is { IsBot: false } asker)
        {
            // The clients have moved the asking slot already; the host's own tables follow.
            lobbySlots.NoteVotedTeam(asker.CharacterId, vote.Value);
        }
    }

    private async Task SendToRoomAsync(PeerContext context, byte[] body)
    {
        var identifier = roundState.Generation.Operations;
        var ordinal = sequences.Take(identifier);
        await context.Send(identifier, body, ordinal);
        await context.Broadcast(identifier, body, ordinal);
    }

    private sealed record ActiveVote(VoteKind Kind, byte Slot, byte Value, PeerContext Context)
    {
        public Dictionary<byte, bool> Ballots { get; } = [];
    }
}
