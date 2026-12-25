using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The peer-state half of the gameplay server: what the room drops when a peer's
/// session goes.
/// </summary>
public sealed partial class GameplayServerService
{
    /// <summary>
    /// Takes a peer off the room roster when its session is reaped.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The reaper is the only place a peer is let go, so it is the only place
    /// the roster can hear that one has left. Without this the roster keeps
    /// every peer that ever sent a profile, and hands each one to every later
    /// joiner in the roster run - with the endpoint the peer announced, which is
    /// a real address a real client will dial.
    /// </para>
    /// <para>
    /// Both endpoints are cleared. The roster is filed under the endpoint the
    /// profile arrived from, which is the observed source, while the session
    /// is keyed on the one its handshake arrived from and answers at the one the
    /// peer advertised; those three are the same for a peer out on the internet
    /// and differ wherever something rewrites the source in between.
    /// </para>
    /// </remarks>
    /// <param name="session">Session the reaper has dropped.</param>
    private void DropReapedPeer(PeerSession session)
    {
        // The drop runs on the peer's lane, after anything already queued. A
        // datagram queued before the reap can have taken the session back up
        // (EndpointRecovery); the peer is still here then, and keeps its state.
        if (ReferenceEquals(sessions.Get(session.RemoteAddress), session))
        {
            return;
        }

        // What the peer did with what it was sent, read back at the one moment
        // the session is known to be over. A roster that was never acknowledged
        // is the stalled join: the client keeps asking for the room roster and
        // never reaches its data phase (`P2P_CONNECT_FSM.md` §7.1b, and the
        // measurement in `docs/protocol/UDP_GAME_CAPTURE.md` §8.6 that the
        // recorded host's roster draws an answer 56 ms after it arrives and
        // this one draws none). Nothing on the wire says so while the join is
        // still in progress, which is why it is reported here.
        logger.LogInformation(
            "[{LogPrefix}] Peer {RemoteAddress} acknowledged {AcknowledgedCount} record(s) before going "
            + "quiet; roster acknowledged: {RosterAcknowledged}",
            LogPrefix,
            session.RemoteAddress,
            session.AcknowledgedRecords.Count,
            session.RosterAcknowledged ? "yes" : "no");

        ForgetPeerState(session);
    }

    /// <summary>
    /// Drops every piece of room state this host holds for one peer.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It is what a peer that has gone takes with it, and it is the same call a
    /// peer that starts its handshake over makes: a session the client has
    /// abandoned and a session the client has replaced hold the same stale state,
    /// and both have to leave the room as if the player had walked out and come
    /// back in (<see cref="RestartPeerIfHandshakeStartsOver"/>).
    /// </para>
    /// <para>
    /// Nothing here waits on the reaper's window. The peer is not asked whether
    /// it is still there; the caller has already decided that, either because the
    /// window ran out or because the peer sent a handshake for a new session.
    /// </para>
    /// </remarks>
    /// <param name="session">Session whose peer state is dropped.</param>
    /// <param name="clientJoinsAgain">
    /// Whether the peer has started its handshake over and is coming back into the
    /// room (<see cref="RestartPeerIfHandshakeStartsOver"/>). Its briefing report is
    /// dropped either way; its ready state stays when it is, because the briefing
    /// screen it readied on is the one it returns to.
    /// </param>
    private void ForgetPeerState(PeerSession session, bool clientJoinsAgain = false)
    {
        // The held lobby-slot confirmation is filed by the peer's own endpoint and
        // not by its session, so it has to be named: its ordinals belong to the
        // session that answered the pair, and a peer joining again reads the
        // exchange from the run it is served.
        teamArrays.Forget(session.RemoteAddress);
        teamArrays.Forget(session.DialBackAddress);

        ForgetPeerPendingState(session, clientJoinsAgain);

        // The briefing state the peer reported goes with it. A ready state kept
        // for a player who has left would hold a round shut on somebody who is
        // never going to report, which is a room waiting for nothing. It is filed
        // by character, so a session that goes while the same player is here on
        // another one leaves it alone, as the values below do.
        if ((clientJoinsAgain || !HasOtherSessionOf(session))
            && briefingStates.Forget(session.CharacterId, clientJoinsAgain))
        {
            logger.LogDebug(
                "[{LogPrefix}] Cleared the briefing state of peer {RemoteAddress}",
                LogPrefix,
                session.RemoteAddress);
        }

        // The vitals and position it last reported go with it, for the same reason: a
        // value kept for a player who has left is a value about nobody, and a reader
        // that took it for a live one would be reading the round before, or writing a
        // bot at a point where no one stands. Both are filed by character rather than
        // by endpoint, so a session that goes while the same player is still here on
        // another one — the old port of a client that joined again, reaped after it —
        // leaves them alone. A client starting over drops them either way.
        if (clientJoinsAgain || !HasOtherSessionOf(session))
        {
            var hadVitals = vitals.Forget(session.CharacterId);
            positions.Forget(session.CharacterId);
            equipment.Forget(session.CharacterId);
            spawnProtection.Forget(session.CharacterId);
            if (hadVitals)
            {
                logger.LogDebug(
                    "[{LogPrefix}] Cleared the vitals of peer {RemoteAddress}",
                    LogPrefix,
                    session.RemoteAddress);
            }
        }

        RemoveFromRoster(session, clientJoinsAgain);
        ResetEmptiedRoom(session, clientJoinsAgain);
    }

    /// <summary>
    /// Whether another live session belongs to the same character as this one.
    /// </summary>
    /// <param name="session">Session that is going.</param>
    private bool HasOtherSessionOf(PeerSession session) =>
        sessions.Snapshot().Exists(other =>
            !ReferenceEquals(other, session) && other.PeerIdentifier == session.PeerIdentifier);
}
