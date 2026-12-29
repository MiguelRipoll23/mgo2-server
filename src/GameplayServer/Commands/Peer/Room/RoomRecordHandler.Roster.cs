using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Commands.Peer.Room;

/// <summary>The half of the handler that answers a profile with the room's roster.</summary>
public sealed partial class RoomRecordHandler
{
    /// <summary>
    /// Writes the roster run and announces it to the room's other peers.
    /// </summary>
    /// <remarks>
    /// <b>One frame, and not three.</b> This wrote the run and then a second copy
    /// of it 0.1 ms later and a bare <c>0x5001</c> head behind that, on the reading
    /// that the recorded host repeats a roster run. `briefing-then-solo-game` — the
    /// port client's own join — writes the run once, in one frame, and nothing
    /// between it and the settings burst 3.0 s later: no second copy, no trailing
    /// head. A repeat of the same records inside one pass is not the measured
    /// repeat either, which is a whole set written again seconds later on the
    /// tick, and which the stream window now stands in for; the two extra frames only put
    /// three copies of one roster in front of a client that has not answered yet.
    /// </remarks>
    /// <remarks>
    /// <b>The run closes on the answered peer's own settings payload.</b> The
    /// reference host's roster answer carries it at ordinal 4, ahead of the burst
    /// that writes the same body again 2.1 s later
    /// (<see cref="PlayerSettingsBurstService.AnsweringLoadoutBody"/>), so the
    /// loadouts are read here — in the pass that answers, as the burst's own read
    /// is — and the run is built with the peer the answer is addressed to.
    /// </remarks>
    /// <param name="context">Context of the profile this roster answers.</param>
    private async Task SendRosterAsync(PeerContext context, RosterMember member)
    {
        var answeringSlot = (byte)(member.SessionSlot + 1);

        // The profile's pass seats the bots, but not in a room that is not published yet:
        // a console waiting for a restarted server joins before its first publication,
        // and was answered a room of one (live join, 2026-12-22 13:33:42). The hold in
        // front of this answer outlasts that (RosterAnswerService.UnpublishedRoomDelay), so the fill is asked again here.
        var remoteAddress = context.Remote.ToString();
        if (roster.Find(remoteAddress) is not null
            && await bots.MakeRoomForPlayerAsync(remoteAddress, member.CharacterId, CancellationToken.None))
        {
            logger.LogDebug(
                "UDP {LocalPort}: the room's bots were seated as {RemoteAddress} is answered",
                context.LocalPort,
                context.Remote);
        }

        // The room's rows are read here, and a read that fails must not cost the
        // join its answer: the roster run is the one message a joiner cannot be
        // left without, so a failure leaves the payload out and the run closes on
        // the room's count, which is what this host wrote before the payload was
        // moved into the run at all.
        byte[]? answeringLoadout = null;
        try
        {
            answeringLoadout = burst.AnsweringLoadoutBody(
                await loadoutReader.ReadAsync(),
                answeringSlot);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "UDP {LocalPort}: the room's loadouts could not be read, so the roster answer to "
                + "{RemoteAddress} closes on the room's count without the peer's settings payload",
                context.LocalPort,
                context.Remote);
        }

        // **The peer's own entry is sent, and the run's own counts say why.** It was
        // left out once, on a survey that read sixteen entries from the first two
        // datagrams of `actions.pcapng` t+0.60. The third holds `63, 63, 72, 54`: that
        // seventy-two byte record names slot `10`, the human's own entry, with its
        // loadout behind it. So the answer is seventeen entries and its count record
        // states 17, and one carrying sixteen while counting seventeen tells the
        // client of a player in the room it cannot place — which is what a client
        // stopped at its settings burst is reading (`myserver.pcapng`, 2026-11-12).
        //
        // The run is packed, not written as one datagram: seventeen entries came to
        // 1,151 bytes and a peer drops anything past 512
        // (<see cref="RosterRunSendUtils"/>).
        var includeEndpointPairs = context.Session.PeerHandshakeShape != HandshakeShape.Native;
        var run = roster.BuildRosterRun(answeringLoadout, includeEndpointPairs);

        // This run is what the peer knows of the room, so a bot seated from here on is
        // one it still has to be told of (BotSeatAnnouncementService).
        seats.Note(context.Session);

        logger.LogDebug(
            "UDP {LocalPort}: built roster response for {RemoteAddress}: {RecordCount} records, "
            + "{JoinerCount} joiners, one outbound roster frame",
            context.LocalPort,
            context.Remote,
            run.Count,
            roster.JoinerCount);

        logger.LogDebug(
            "UDP {LocalPort}: sending roster response ({RecordCount} records), closing on "
            + "the answered peer's settings payload for slot byte {SlotByte}",
            context.LocalPort,
            run.Count,
            answeringSlot);

        // The join's roster is the one run whose close is seated in its first datagram:
        await RosterRunSendUtils.SendAsync(context, run);

        // The recorded host does not stop at the roster. 2.52 s later it writes
        // the one burst of the round - the room's rotation, the joiner's loadout,
        // the two 54-byte second loadouts and a state blob - and then keeps the
        // channel moving with the match records under it, which is what a client
        // that has been answered the roster waits on. Both are scheduled here, in
        // the pass that answered the roster, and neither is awaited: the pause is
        // longer than the dispatch loop should be held.
        logger.LogDebug(
            "UDP {LocalPort}: scheduling settings burst and match records for {RemoteAddress}",
            context.LocalPort,
            context.Remote);
        burstScheduler.Schedule(context);

        // The peer that has just been answered the roster is in the room's
        // briefing, and the room's next round will open for it too. Its watcher
        // is armed here, in the pass that answered the roster, so the round's
        // opening run reaches this peer whether it readies first or last — and
        // armed before the match records, because the clock a peer is sent counts
        // against the briefing this pass begins: a writer that started first would
        // find no briefing armed and write the peer nothing.
        matchStart.Start(context);
        matchRecords.Start(context);

        if (!member.JoinAnnounced)
        {
            member.JoinAnnounced = true;
            hudNotices.NotePlayerJoined(member.SessionSlot, GameClockUtils.NowMilliseconds);
            await announcements.AnnounceAsync(context, member, includeEndpointPairs);
        }
    }

    /// <summary>
    /// Writes a joiner's row behind the join, then reads the room's sides again so the
    /// side the write gave it is the one the room announces.
    /// </summary>
    /// <param name="characterIdentifier">The joiner's character.</param>
    private async Task EnsurePlayerAsync(int characterIdentifier)
    {
        await persistence.EnsurePlayerAsync(characterIdentifier, CancellationToken.None);
        roomSides.Refresh();
    }
}
