using System.Net;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The half of the gameplay server that lets a peer start its session over: a
/// client that has been dropped — or that left and came back — is a client with
/// a new handshake, and a new handshake is a new session.
/// </summary>
/// <remarks>
/// <para>
/// <b>The client's counter base is what tells the two handshakes apart.</b> A
/// client re-sends its handshake every two seconds until the reply lands, and
/// every copy carries the base the first one did — `mgo2-started-on-solo-game`
/// sends four of them over six seconds with <c>0x8557bdb7</c> in all four. A
/// client that has restarted draws a new base, because the value is chosen per
/// run. So the base, and not the arrival, is the discriminator: a copy is the
/// same peer waiting, and a new base is the same peer joining again.
/// </para>
/// <para>
/// <b>A copy of a handshake that has already been answered reopens the
/// transport instead.</b> Re-sending is what a client does while it is still
/// waiting for the reply, so a copy on a session that is not yet established is
/// the same wait and is served as one. Once the session <i>is</i> established,
/// the same base means the opposite: the peer either never read the answer it
/// was given or has come back on the same endpoint. That answer cannot be
/// repeated as it stands, because every frame after the handshake is keyed and
/// the client derives the key from the reply's own base — a keyed reply is one
/// the client has no key to open. The session therefore keeps its peer state and
/// takes its transport back to the opening state, so the answer travels pre-keyed
/// with counters <c>0</c> and <c>1</c> as a first join's does. Retiring it would
/// drop a roster entry and a briefing report for a peer that is still the same
/// player, which is why the two cases are not one.
/// </para>
/// <para>
/// <b>The old session is not repaired, it is retired.</b> Its key, counter and
/// acknowledgement window belong to a conversation the client has forgotten, and
/// every worker of this host is watching that object — the run watcher, the
/// briefing's countdown, the ready set, the beat. Retiring it ends them all
/// (<see cref="Mgo2Server.GameplayServer.MatchRecords.MatchRecordPeerUtils.IsAlive"/>),
/// and the handshake provisions a fresh session under the same endpoint, which
/// the peer's own join then fills in from the profile it sends. What the room
/// held for it is dropped on the way out, for the reason the reaper drops it: a
/// vitals value or a roster entry kept for a session that no longer exists is
/// state about nobody. The ready state is the exception, and the one thing
/// <see cref="ForgetPeerState"/> keeps: the client is returning to the briefing
/// screen it readied on and does not ready a second time, so its ready travels
/// into the briefing the emptied room begins.
/// </para>
/// <para>
/// <b>A dropped peer rejoins the same way.</b> The reaper lets a peer go after
/// <see cref="Mgo2Server.Shared.Udp.PeerSessionService.DefaultIdleTimeout"/> and
/// the client's next handshake finds no session at all, which is the branch that
/// was always there. This one is for the peer that comes back sooner than that,
/// or whose session the reaper has not reached yet.
/// </para>
/// <para>
/// <b>A peer that says it is leaving is let go at once.</b> The leave notice is
/// a zero-length <see cref="UdpCommandConstants.LeaveGame"/> record — the last
/// thing a departing client writes
/// (<c>player-leaves-game-at-briefing-t-45.pcapng</c>) — and it is the only
/// departure this host hears stated rather than infers from silence. The reap
/// window is measured for a peer that is still there and loading, so waiting it
/// out keeps a roster entry and a session for a player who has already gone and
/// holds that player out of the room until it expires.
/// </para>
/// </remarks>
public sealed partial class GameplayServerService
{
    /// <summary>
    /// Ends the session a peer has left, when the handshake that has just
    /// arrived is for a new one.
    /// </summary>
    /// <param name="message">The message the frame opened with.</param>
    /// <param name="remote">Endpoint the datagram arrived from.</param>
    /// <param name="remoteAddress">That endpoint formatted as "address:port".</param>
    /// <param name="session">Session already held for that endpoint, when there is one.</param>
    /// <returns>
    /// The session the frame belongs to: the one passed in when the handshake is
    /// a re-send, and <c>null</c> when the peer has started over and the caller is
    /// to provision a new one.
    /// </returns>
    private PeerSession? RestartPeerIfHandshakeStartsOver(
        UdpMessage message,
        IPEndPoint remote,
        string remoteAddress,
        PeerSession? session)
    {
        if (session is null ||
            message.Type != UdpCommandConstants.Handshake ||
            message.Body.Length < 8)
        {
            return session;
        }

        var counterBase = BinaryUtility.ReadUInt32LittleEndian(message.Body, 4);
        if (counterBase == session.CounterBase)
        {
            if (!session.Established)
            {
                logger.LogDebug(
                    "[{LogPrefix}] IN {RemoteAddress} re-sent its handshake (base 0x{CounterBase:x8}); "
                    + "the session it belongs to is the one already held",
                    LogPrefix,
                    remoteAddress,
                    counterBase);
                return session;
            }

            logger.LogInformation(
                "[{LogPrefix}] IN {RemoteAddress} sent its handshake again on an established session "
                + "(base 0x{CounterBase:x8}); answering it pre-keyed again, with the peer's room state kept",
                LogPrefix,
                remoteAddress,
                counterBase);
            ReopenHandshake(session);
            return session;
        }

        logger.LogInformation(
            "[{LogPrefix}] {RemoteAddress} started its session over: handshake base 0x{PreviousCounterBase:x8} "
            + "-> 0x{CounterBase:x8}, answered on {DialBack}; its room state is dropped and it joins again",
            LogPrefix,
            remoteAddress,
            session.CounterBase,
            counterBase,
            remote == session.DialBack ? remoteAddress : $"{remote} (was {session.DialBack})");

        // Retired first: every worker of this host tests it, and a worker that
        // wakes between this line and the removal must not write to a session the
        // peer has left.
        session.Retired = true;
        sessions.Remove(session.RemoteAddress);
        ForgetPeerState(session, clientJoinsAgain: true);
        return null;
    }

    /// <summary>
    /// Whether a record is a client's leave notice: the zero-length
    /// <see cref="UdpCommandConstants.LeaveGame"/> record, in either of the two classes
    /// a client writes it in (<see cref="UdpCommandConstants.LeaveGameCompressed"/>).
    /// </summary>
    /// <remarks>
    /// It must never reach the relay: every other client reads a relayed record as its
    /// host's own, and a leave notice from the host ends its game.
    /// </remarks>
    /// <param name="message">Record to test.</param>
    /// <returns><c>true</c> when the record says the peer is leaving.</returns>
    private static bool IsLeaveNotice(UdpMessage message) =>
        message.Body.Length == 0
        && message.Type is UdpCommandConstants.LeaveGame or UdpCommandConstants.LeaveGameCompressed;

    /// <summary>
    /// Ends the session of a peer that has said it is leaving, and the room state
    /// filed against it, so the player can join again immediately.
    /// </summary>
    /// <remarks>
    /// It does what the reaper does at the end of its window, at the one moment the
    /// peer has stated the same thing itself. Nothing is kept for a return: the
    /// player is not coming back to the briefing screen it readied on, it is
    /// leaving the room, so its ready state goes with the rest.
    /// </remarks>
    /// <param name="session">Session of the peer that is leaving.</param>
    private void LeavePeer(PeerSession session)
    {
        if (session.Retired)
        {
            return;
        }

        logger.LogInformation(
            "[{LogPrefix}] {RemoteAddress} left the game (record 0x{LeaveType:x4}); its session is "
            + "dropped now rather than at the reap window, so it can join again",
            LogPrefix,
            session.RemoteAddress,
            UdpCommandConstants.LeaveGame);

        // Retired first, for the reason the restart retires first: every worker of
        // this host tests it, and one that wakes between this line and the removal
        // must not write to a session the peer has left.
        session.Retired = true;
        sessions.Remove(session.RemoteAddress);
        ForgetPeerState(session);
    }

    /// <summary>
    /// Drops the work this host still holds for a peer, on the events that drop its session.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Every service here files its state against the endpoint or against the session
    /// object, and neither is released by dropping the session.</b> The gate's expectation per
    /// container and the queue's buffered entries are keyed by endpoint; the entry note and the
    /// round's written-run flag are keyed by the session itself; the held roster answer is keyed
    /// by the endpoint of the copy that armed it. Each one read after the peer is gone is a
    /// record written to nobody, and each one read after the peer comes back is worse.
    /// </para>
    /// <para>
    /// <b>The entry note is the one that stalls a rejoin.</b> A client that starts its handshake
    /// over keeps the session object it had (<see cref="ReopenHandshake"/> only resets the
    /// transport), so a note that outlives the drop makes the client's next echo read as the
    /// duplicate of an entry this host already holds: `OnRoomEntry` returns <c>false</c>, the run
    /// that answers the entry is never written, and the client waits on its briefing screen for a
    /// briefing that is never sent. The run worker's own `finally` drops the note, but only for a
    /// peer whose run it reached — a peer reaped during the dwell never gets there.
    /// </para>
    /// <para>
    /// <b>The inbound half was the same omission one layer down, and the outbound half is not.</b>
    /// The counters are let go by <see cref="MatchRecords.MatchRecordSequenceService.Reset"/> and
    /// the retransmit, pacing and timed-exchange maps are weak tables, so a session takes them
    /// with it. These are the ones it does not. Both endpoints are cleared for the reason the
    /// roster gives: a peer is filed under the endpoint its profile arrived from and answers at
    /// the one it advertised.
    /// </para>
    /// </remarks>
    /// <param name="session">Session being dropped.</param>
    /// <param name="clientJoinsAgain">Whether the peer is starting its session over rather than leaving.</param>
    private void ForgetPeerPendingState(PeerSession session, bool clientJoinsAgain)
    {
        if (!clientJoinsAgain)
        {
            RecordDepartingPlayer(session);
        }

        inboundGate.Forget(session.RemoteAddress);
        inboundGate.Forget(session.DialBackAddress);
        inboundRecords.Forget(session.RemoteAddress);
        inboundRecords.Forget(session.DialBackAddress);
        rosterAnswers.Forget(session.RemoteAddress);
        rosterAnswers.Forget(session.DialBackAddress);
        settingsBurstScheduler.Forget(session.RemoteAddress);
        settingsBurstScheduler.Forget(session.DialBackAddress);
        var snapshots = serviceProvider.GetRequiredService<Rooms.SyncedTableSnapshotService>();
        snapshots.ForgetPeer(session.RemoteAddress);
        snapshots.ForgetPeer(session.DialBackAddress);

        // These two are keyed by the session rather than by an endpoint, so the session is what
        // is named; the entry note's own map is dropped with `ForgetEntry` behind it.
        matchStart.ForgetPeer(session);
        roundStates.Forget(session);
    }

    /// <summary>
    /// Returns a session's transport to the state its handshake opened it in,
    /// so the answer goes out pre-keyed.
    /// </summary>
    /// <remarks>
    /// Only the transport is touched. The key, the peer identifier and the pair
    /// list are what the arriving handshake is about to write again, and the room
    /// state filed against the session — a roster entry, a briefing report, the
    /// records the peer has answered — belongs to the player rather than to the
    /// conversation, so it stays.
    /// </remarks>
    /// <param name="session">Session whose handshake is being answered again.</param>
    private void ReopenHandshake(PeerSession session)
    {
        // What the old conversation was written this tick still goes out under its key.
        FlushOutbox(session);
        session.Established = false;
        session.OutboundCounter = 0;
        session.LastInboundSequence = 0;
    }
}
