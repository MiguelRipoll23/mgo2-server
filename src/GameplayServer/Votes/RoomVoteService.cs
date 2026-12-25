using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Votes;

/// <summary>
/// Runs the room's votes as the client's host does: starts one on a peer's request, counts the
/// ballots, and ends it when its countdown reaches zero.
/// </summary>
/// <remarks>
/// <para>
/// <b>The vote lives in the state block as much as in its records.</b> The real host opens
/// it with <c>07 &lt;kind&gt; &lt;slot&gt; &lt;value&gt;</c> and three state writes — the
/// timer at <c>0x08</c> (15), the yes count at <c>0x0d</c> and the kind at <c>0x0f</c> —
/// writes the timer down once a second, and closes it with <c>08 &lt;yes&gt; &lt;no&gt;</c>
/// and the three bytes back at zero
/// (<c>team-switching-enabled-tried-blue-then-spectator-two-times-req-denied.pcapng</c>).
/// They are the client host's own vote fields (<c>+0x54</c>, <c>+0x59</c>–<c>+0x5b</c>),
/// which <c>Vote_Begin</c>, <c>Vote_Cast</c> and <c>Vote_End</c> keep current. The asker
/// counts as a yes from the start: its client casts that yes itself as soon as it reads
/// the start.
/// </para>
/// <para>
/// Every peer applies the result itself from the end record (<c>Vote_End</c>, <c>0x777F10</c>):
/// a passed team change sets the asking slot's team byte, which this host's team table then
/// follows (<see cref="LobbySlotService.NoteVotedTeam"/>), and a passed kick is announced by the
/// host with <c>06 &lt;slot&gt;</c>, which the kicked client acts on. Only one vote runs at a
/// time, and a request during one is dropped, as <c>Vote_Begin</c> drops it.
/// </para>
/// </remarks>
/// <param name="roster">The room's members, which say who may vote.</param>
/// <param name="lobbySlots">The room's team table, which a passed team change updates.</param>
/// <param name="teamArrays">The room's side pair, rebuilt when a team change passes.</param>
/// <param name="matchStart">The room's rounds, which a passed restart or next-stage vote ends.</param>
/// <param name="roundState">The room's round, whose identifier set the records travel under.</param>
/// <param name="sequences">The ordinals of the host's own records.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class RoomVoteService(
    RoomRosterService roster,
    LobbySlotService lobbySlots,
    TeamArrayService teamArrays,
    MatchStartRunService matchStart,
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
            vote.Ballots[slot] = true;
            active = vote;
        }

        logger.LogInformation(
            "Slot {Slot} started vote kind {Kind} with value 0x{Value:x2}", slot, kind, value);
        await SendToRoomAsync(context, VoteBodiesUtils.BeginBody(kind, slot, value));
        await SendToRoomAsync(context, StateWrite(VoteBodiesUtils.TimerOffset, VoteBodiesUtils.Seconds));
        await SendToRoomAsync(context, StateWrite(VoteBodiesUtils.YesOffset, 1));
        await SendToRoomAsync(context, StateWrite(VoteBodiesUtils.KindOffset, (int)kind));
        _ = CountDownAsync(vote);
    }

    /// <summary>Counts a ballot and writes the counts it moved.</summary>
    /// <remarks>
    /// A ballot does not end the vote: the client's host only ends one on its timer
    /// (<c>Vote_Cast</c>, <c>0x778428</c>, counts and returns).
    /// </remarks>
    /// <param name="ballot">The ballot body: <c>1b &lt;slot&gt;</c> or <c>1c &lt;slot&gt;</c>.</param>
    /// <returns>A task that completes once the counts are sent.</returns>
    public async Task CastAsync(byte[] ballot)
    {
        ActiveVote vote;
        int yes;
        int no;
        lock (gate)
        {
            if (active is null || !active.Ballots.TryAdd(ballot[1], ballot[0] == VoteBodiesUtils.YesOpcode))
            {
                return;
            }

            vote = active;
            yes = vote.Ballots.Values.Count(value => value);
            no = vote.Ballots.Count - yes;
        }

        await SendToRoomAsync(
            vote.Context,
            ballot[0] == VoteBodiesUtils.YesOpcode
                ? StateWrite(VoteBodiesUtils.YesOffset, yes)
                : StateWrite(VoteBodiesUtils.NoOffset, no));
    }

    private async Task CountDownAsync(ActiveVote vote)
    {
        try
        {
            for (var left = VoteBodiesUtils.Seconds - 1; left >= 0; left--)
            {
                await Task.Delay(TimeSpan.FromSeconds(1));
                lock (gate)
                {
                    if (!ReferenceEquals(active, vote))
                    {
                        return;
                    }

                    if (left == 0)
                    {
                        active = null;
                    }
                }

                if (left > 0)
                {
                    await SendToRoomAsync(vote.Context, StateWrite(VoteBodiesUtils.TimerOffset, left));
                }
            }

            await EndAsync(vote);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "The vote's countdown or end could not be sent");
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
        await SendToRoomAsync(vote.Context, StateWrite(VoteBodiesUtils.TimerOffset, 0));
        await SendToRoomAsync(vote.Context, StateWrite(VoteBodiesUtils.YesOffset, 0));
        if (no > 0)
        {
            await SendToRoomAsync(vote.Context, StateWrite(VoteBodiesUtils.NoOffset, 0));
        }

        await SendToRoomAsync(vote.Context, StateWrite(VoteBodiesUtils.KindOffset, 0));
        if (passed && vote.Kind is VoteKind.RestartRound or VoteKind.RestartStage or VoteKind.NextStage)
        {
            // The client's host does these itself and only on the host; with no client
            // host in the room, this host ends the round and opens the one asked for.
            _ = vote.Kind switch
            {
                VoteKind.RestartRound => matchStart.RestartRound(),
                VoteKind.RestartStage => matchStart.RestartStage(),
                _ => matchStart.SkipToNextStage(),
            };
        }
        else if (passed && vote.Kind == VoteKind.Kick)
        {
            await SendToRoomAsync(vote.Context, VoteBodiesUtils.KickedBody(vote.Value));
        }
        else if (passed && vote.Kind == VoteKind.TeamChange
                 && roster.Snapshot().FirstOrDefault(member => member.SessionSlot == vote.Slot) is { IsBot: false } asker)
        {
            // The arrays are held before the table changes, so that no beat between the two
            // tells the asker its new side ahead of the vote's own end.
            teamArrays.RefreshSides(vote.Context);
            lobbySlots.NoteVotedTeam(asker.CharacterId, vote.Value);
            await PublishTeamChangeAsync(vote, asker);
        }
    }

    /// <summary>
    /// Tells the room the asking slot's new side the way the client's host does, and
    /// stops repeating the side pair that still names the old one.
    /// </summary>
    /// <remarks>
    /// The client's host applies a passed change to another slot with
    /// <c>PlayerEntry_SetTeamByte</c>, which writes the slot's state field 1 and marks it
    /// for publishing, so every peer's copy of that slot's state follows. The side pair
    /// is the room's other statement of sides; without a rebuild the round keeps
    /// repeating the pair written before the vote, and each repeat puts the old side
    /// back on the player whose spawn already moved.
    /// <para>
    /// <b>The asker is not told its new side by the state write.</b> Its client acts on the
    /// vote's end itself (<c>Vote_ApplyOwnTeamChange</c>, <c>0x77AD00</c>), which respawns the
    /// player at the new base only if its own entry still names another side. The state write
    /// is read before the queued end record, so sent together it changes the side and
    /// cancels the respawn. The side pair confirms the side one interval later.
    /// </para>
    /// <para>
    /// A player voted to the spectators also loses its body: <c>Vote_End</c> destroys the
    /// slot's actor on the host only, so the room is sent the spawn entry's removal.
    /// </para>
    /// </remarks>
    private async Task PublishTeamChangeAsync(ActiveVote vote, RosterMember asker)
    {
        var body = SettingsHeaderBodiesUtils.BuildTeam((byte)(vote.Slot + 1), vote.Value);
        var ordinal = sequences.Take(UdpCommandConstants.RoomRecord);
        if (vote.Value == LobbySlotService.SpectatorTeam)
        {
            await vote.Context.Send(UdpCommandConstants.RoomRecord, body, ordinal);
        }

        await vote.Context.Broadcast(UdpCommandConstants.RoomRecord, body, ordinal);
        if (vote.Value == LobbySlotService.SpectatorTeam && asker.SpawnIndex is { } spawnIndex && roundState.IsOpen)
        {
            var removal = RoomSeatVacatedBodiesUtils.SpawnEntry(
                new VacatedSeat(asker.SessionSlot, spawnIndex, asker.SpawnedAsMarkTwo));
            var removalOrdinal = sequences.Take(UdpCommandConstants.RoomRecord);
            await vote.Context.Send(UdpCommandConstants.RoomRecord, removal, removalOrdinal);
            await vote.Context.Broadcast(UdpCommandConstants.RoomRecord, removal, removalOrdinal);

            // The entry stays marked as written: a spectator's own positions must not
            // announce a second body for it this round.
            asker.SpawnIndex = null;
        }

        logger.LogInformation(
            "Slot {Slot} moved to side 0x{Team:x2}: its state and the side pair were republished",
            vote.Slot,
            vote.Value);
    }

    private async Task SendToRoomAsync(PeerContext context, byte[] body)
    {
        var identifier = roundState.Generation.Operations;
        var ordinal = sequences.Take(identifier);
        await context.Send(identifier, body, ordinal);
        await context.Broadcast(identifier, body, ordinal);
    }

    private static byte[] StateWrite(int offset, int value) =>
        MatchRecordBodiesUtils.StateWrite(offset, (byte)Math.Clamp(value, 0, byte.MaxValue));

    private sealed record ActiveVote(VoteKind Kind, byte Slot, byte Value, PeerContext Context)
    {
        public Dictionary<byte, bool> Ballots { get; } = [];
    }
}
