using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The opening sequence of a round, split out of
/// <c>MatchStartRunService.Runs.cs</c> so that file stays inside the
/// repository's size limit and so that a join can take its own path.
/// </summary>
/// <remarks>
/// <para>
/// <b>It is the round's open and not a peer's arrival.</b> The score reset of the
/// round that closed, the lobby-slot confirmation the briefing ends on, the
/// release transfers and the state-0 transition are the records that put a client
/// into a round the room is starting, and they are written once per peer that is
/// there when the round opens — see <c>MatchStartRunService.Runs.cs</c> and the
/// measurements behind <see cref="MatchStartRunService.ConfirmEntryAsync"/>.
/// </para>
/// <para>
/// <b>A peer that joins a round already playing is answered by
/// <see cref="MatchStartRunService.WriteJoinedRoundAsync"/> instead</b>: it has
/// nothing to start and the room has already moved.
/// </para>
/// </remarks>
public sealed partial class MatchStartRunService
{
    /// <summary>
    /// Writes a round's opening sequence to a peer that was there when the round
    /// opened.
    /// </summary>
    /// <param name="context">Context the open is written through.</param>
    /// <param name="echoesHeard">
    /// Lobby-slot echoes the peer had already sent when its watcher took the count,
    /// which the run behind the open waits on.
    /// </param>
    private async Task WriteRoundOpenAsync(PeerContext context, int echoesHeard)
    {
        var round = roundState.RoundNumber;
        var generation = roundState.Generation;

        // The room's round number runs on across a stage end, but the round that
        // follows one is its stage's first. Opened as a round that follows another
        // (field 13 above 0), the client took the stage-end briefing's round as a
        // continuation and showed no weapon selection and no spawn
        // (`spawnpoints-maps` t+127.090 opens it without field 13).
        var stageRound = roundState.StageRoundsClosed + 1;

        // The score of the round that closed is not this round's. The reset
        // is queued by OpenRound and goes out before the run and before the
        // beat, so the first kill's streak starts from zero rather than from
        // the last round's number.
        await scoreboard.PublishAsync(context);

        // The briefing ends on the lobby-slot confirmation, which is
        // written here and not at the entry (ConfirmEntryAsync). The pair it
        // names is the one the client answers next, and that pair is written
        // behind the open's transfers rather than in the same pass.
        var nextPairSequence = await ConfirmEntryAsync(context);

        // **The open is paced like the capture's** (`81 NN` t+97.610, transfers
        // t+97.960, release t+98.330): one burst leaves the client on its screens.
        await ticks.DelayAsync(MatchScreenTimingsUtils.RoundOpenTransfersGapMilliseconds);

        // **The state goes out at the open and the run behind the client's
        // echo.** Both captures write the state first (`briefing-then-solo-game`
        // t+146.007, `rounded-ended-by-reaching-tickets-limit` t+96.482) and the
        // run only once the pair is echoed (t+97.320 against t+97.516); the
        // two state-0 transfers the reference writes ahead of the state ride in
        // the same frame here.
        // Field 51 is the sequence the confirmation named (`81 03` then `07 04`).
        // The release gap is taken between the hold and the release, inside the writer.
        await WriteRoundOpenTransfersAsync(context, stageRound, nextPairSequence ?? round);

        // **The open states the transition, not the round's start.** Both
        // captures write field 0 at `1` in the frame that opens a round —
        // `briefing-then-solo-game` t+146.007 and
        // `rounded-ended-by-reaching-tickets-limit` t+96.482, the record
        // behind the release transfer — and the round's own value (`4`, or
        // `3` in a room of one) only appears later, in the phase tick.
        await WriteRoomStateAsync(context, Rooms.RoomState.Transition);

        // **The pair the client is to echo goes behind the release, not in
        // front of it.** The reference confirms the sequence the client
        // answered, holds the room on field 0 at `7`, releases it with `0`
        // and `1`, and only then publishes `85 NN`/`86 NN` at the next
        // sequence, which the client echoes
        // (`rounded-ended-by-reaching-tickets-limit` t+97.610, 97.960,
        // 98.330, 98.345 and the echo at 99.168). Written in the
        // confirmation's own pass the pair reaches a client the hold has not
        // released yet, and the echo this worker waits on is the one it must
        // then still ask for.
        if (nextPairSequence is { } nextPair)
        {
            await teamArrays.PublishNextPairAsync(context, nextPair);
        }

        await WaitForArrayEchoAsync(context, echoesHeard);

        // The run waits for the client's answer to the pair the open
        // published (echo t+97.320, run t+97.516), and then for the rest of
        // the open-to-run gap; the echo alone is not enough (Spawn.cs).
        await WriteRunAsync(context, generation);

        // And the round places the peer in the map behind its run, whether
        // or not the client asks to be placed (Placement.cs).
        await PlacePeerInRoundAsync(context, round);
    }

    /// <summary>
    /// Writes one peer the two state-0 transfers the reference puts in front of a
    /// round's state record.
    /// </summary>
    /// <remarks>
    /// <b>They are the open's, and they are what a round's state record follows.</b>
    /// `rounded-ended-by-reaching-tickets-limit` writes them at t+96.112 and
    /// t+96.482, the pair the client answers at t+96.497 and the room's own state
    /// record in the same frame as the second; before this host wrote them the
    /// frame carried the room state alone
    /// (<see cref="Rooms.RoundStateBodiesUtils.RoundOpenTransfers"/>).
    /// </remarks>
    /// <param name="context">Context the records are written through.</param>
    /// <param name="stageRound">The round's place in its stage, which picks the first-round form.</param>
    /// <param name="nextSequence">The sequence the open's confirmation named, which field 51 carries.</param>
    private async Task WriteRoundOpenTransfersAsync(PeerContext context, int stageRound, int nextSequence)
    {
        // Both sides start the round on its own limit, the one the room body states
        // (RoomRotationPayloadUtils.TeamTickets), whatever the last round left them on.
        var tickets = roundState.RoundSettings?.Tickets ?? Rooms.RoomStateBodyConstants.TicketLimit;
        Rooms.UniqueCharacterSlots? uniqueCharacters = matchSettings.UniqueCharacters
            ? Rooms.UniqueCharacterAssignmentUtils.Assign(
                matchSettings.FindPublished()?.Rotation,
                matchSettings.CurrentRotationIndex,
                enabled: true,
                matchSettings.SettingsGeneration)
            : null;
        var transfers = Rooms.RoundStateBodiesUtils.RoundOpenTransfers(
            stageRound,
            nextSequence,
            tickets,
            matchSettings.SidesSwapped(roundState.RoundNumber),
            uniqueCharacters);

        var ownRotation = await FindOwnRotationAsync(context);

        // Field 51 moves the client to the round's channel set.
        context.Session.SetChangeAnnounced = true;
        for (var index = 0; index < transfers.Count; index++)
        {
            var body = index == 0 && ownRotation is not null
                ? Rooms.SnakeRotationUtils.AddRotation(transfers[index], ownRotation)
                : transfers[index];

            // The hold and the release are 0.37 s apart in the reference (t+96.112 and
            // t+96.482 of `rounded-ended-by-reaching-tickets-limit`), the release riding
            // in the frame with the room's state.
            if (index > 0)
            {
                await ticks.DelayAsync(MatchScreenTimingsUtils.RoundOpenReleaseGapMilliseconds);
            }

            try
            {
                await context.Send(
                    UdpCommandConstants.RoomRecord,
                    body,
                    roster.TakeRunOrdinal());
            }
            catch (Exception exception)
            {
                logger.LogDebug(
                    exception,
                    "UDP {LocalPort}: a round-open state transfer to {RemoteAddress} was not sent",
                    context.LocalPort,
                    context.Remote);
                return;
            }
        }
    }

    /// <summary>
    /// The rotation a peer's hold states, in a room whose Sneaking rounds are played for
    /// Drebin Points: the Snake's own for him, the room's for everyone else, so that a
    /// player who is no longer Snake is put back on it.
    /// </summary>
    /// <param name="context">The peer.</param>
    /// <returns>The rotation, or <c>null</c> in a room whose hold states none.</returns>
    private async Task<IReadOnlyList<MatchRotationEntry>?> FindOwnRotationAsync(PeerContext context)
    {
        if (matchSettings.FindPublished()?.Rotation is not { } rotation
            || !Rooms.SnakeRotationUtils.IsNeeded(rotation))
        {
            return null;
        }

        var slots = await lobbySlots.ReadAsync();
        var member = roster.Find(context.Session.RemoteAddress);
        var own = slots.FirstOrDefault(slot => slot.Slot == member?.SessionSlot);
        return Rules.SneakingRuleService.IsSnake(own) ? Rooms.SnakeRotationUtils.ForSnake(rotation) : rotation;
    }
}
