using System.Net;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Spectators;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Udp;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.DependencyInjection;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The transport of the external spectators: a second, separate set of sessions that speak
/// the players' own protocol and are written what the players are written.
/// </summary>
public sealed partial class GameplayServerService
{
    /// <summary>How often a spectator is written a keep-alive and the players' link qualities.</summary>
    private const long SpectatorHeartbeatMilliseconds = 1_000;

    private ExternalSpectatorService? externalSpectators;
    private PeerSession? spectatorReference;
    private long spectatorHeartbeatAt;

    private ExternalSpectatorService ExternalSpectators =>
        externalSpectators ??= serviceProvider.GetRequiredService<ExternalSpectatorService>();

    /// <summary>
    /// Shows the spectators what a player was written, when that player is the one whose view
    /// they follow.
    /// </summary>
    /// <remarks>
    /// Each player is written the whole room, so one player's records are the room. A record
    /// written again is not shown twice: a spectator's own window repeats what it lost.
    /// </remarks>
    /// <param name="session">Session the records are written to.</param>
    /// <param name="messages">Records of the write.</param>
    private void ShowSpectators(PeerSession session, IReadOnlyList<UdpMessage> messages)
    {
        if (!ExternalSpectators.IsEnabled || !ReferenceEquals(session, SpectatorReference()))
        {
            return;
        }

        foreach (var message in messages)
        {
            if (!message.FixedOrdinal)
            {
                ExternalSpectators.Observe(message);
            }
        }
    }

    /// <summary>Shows the spectators a record passed on from one player to the others.</summary>
    /// <param name="message">The record.</param>
    private void ShowSpectators(UdpMessage message)
    {
        if (ExternalSpectators.IsEnabled)
        {
            ExternalSpectators.Observe(message);
        }
    }

    /// <summary>The player whose view the spectators follow: any one that is in the room.</summary>
    private PeerSession? SpectatorReference()
    {
        if (spectatorReference is not { Established: true, Retired: false } || !IsInRoom(spectatorReference))
        {
            spectatorReference = sessions.Snapshot()
                .FirstOrDefault(session => session is { Established: true, Retired: false } && IsInRoom(session));
        }

        return spectatorReference;
    }

    /// <summary>
    /// Answers a spectator's handshake with the exchange a player's draws, and opens no player
    /// session for it.
    /// </summary>
    /// <param name="message">First record of a pre-keyed frame.</param>
    /// <param name="remote">Endpoint it came from.</param>
    /// <param name="remoteAddress">The endpoint as "address:port".</param>
    /// <returns><c>true</c> when the handshake was a spectator's, whether or not it was taken.</returns>
    private bool TryOpenSpectator(UdpMessage message, IPEndPoint remote, string remoteAddress)
    {
        if (HandshakeBodyUtils.ParseHandshakeBody(message.Body) is not { } handshake ||
            !SpectatorIdentityUtils.IsSpectator(handshake))
        {
            return false;
        }

        if (ExternalSpectators.Open(handshake, remote, remoteAddress) is not { } spectator)
        {
            return true;
        }

        // Both answers travel under the key a peer holds before its handshake, a copy's too.
        var session = spectator.Session;
        FlushOutbox(session);
        session.Established = false;
        var reply = HandshakeShapeUtils.BuildReplyBody(
            HandshakeShapeUtils.ShapeOf(handshake),
            hostIdentity.HandshakePeerIdentifier,
            hostIdentity.CounterBase,
            hostIdentity.AdvertisedAddress,
            hostIdentity.AdvertisedPort,
            hostIdentity.PrivateAddress);
        WriteMessage(session, FrameBuilderUtility.MessageOf(UdpCommandConstants.KeepAlive, []));
        WriteMessage(session, FrameBuilderUtility.MessageOf(UdpCommandConstants.Handshake, reply));
        session.Established = true;
        return true;
    }

    /// <summary>Reads a datagram as a spectator's, before it is tried as a player's.</summary>
    /// <param name="work">Datagram, decoded in place when it is one.</param>
    /// <param name="remoteAddress">Endpoint it came from, as "address:port".</param>
    /// <returns><c>true</c> when it was a spectator's.</returns>
    private bool TryHandleSpectator(byte[] work, string remoteAddress)
    {
        if (ExternalSpectators.Find(remoteAddress) is not { } spectator ||
            TryUnscrambleWith(work, spectator.Session.SessionKey ^ UdpCryptoKeyConstants.TailDigestKey) is not { } counter)
        {
            return false;
        }

        var session = spectator.Session;
        FrameCryptoUtility.RemoveChainInPlace(work, counter, session.SessionKey);
        var frame = MessageCodecUtility.DecodeFrame(work, ExpectedCounter(session));
        session.LastSeenAt = GameClockUtils.NowMilliseconds;
        retransmit.NoteAnswers(session, frame.Messages);
        foreach (var message in frame.Messages)
        {
            if (IsLeaveNotice(message))
            {
                ExternalSpectators.Close(spectator);
                return true;
            }

            if (PeerAcknowledgementUtils.IsRecordAcknowledgement(message))
            {
                session.NoteAcknowledgement(
                    (ushort)(message.Type & ~PeerAcknowledgementUtils.AcknowledgementBit),
                    message.Flags);
                continue;
            }

            if (PeerAcknowledgementUtils.WaitsForAcknowledgement(message))
            {
                WriteMessages(session, [PeerAcknowledgementUtils.AcknowledgementOf(message, controlByte: 0)]);
            }

            if (message.Type == SpectatorRecordBodiesUtils.Identifier)
            {
                ExternalSpectators.Prove(spectator, message.Body);
            }
        }

        TrackInbound(session, frame.Counter);

        // A player's client names the streams it waits on by writing to them; a spectator
        // writes to none, so each of its frames asks after all of them.
        WriteMessages(session, retransmit.TakeUnanswered(session));
        return true;
    }

    /// <summary>Writes each spectator what the tick wrote to the room, as the tick ends.</summary>
    private void FlushSpectators()
    {
        if (!ExternalSpectators.IsEnabled)
        {
            return;
        }

        foreach (var spectator in ExternalSpectators.Watching)
        {
            WriteMessages(
                spectator.Session,
                ExternalSpectators.TakeDue(
                    spectator,
                    message => retransmit.HasRoom(spectator.Session, message.Type)));
        }

        var now = GameClockUtils.NowMilliseconds;
        if (now - spectatorHeartbeatAt < SpectatorHeartbeatMilliseconds)
        {
            return;
        }

        spectatorHeartbeatAt = now;
        ExternalSpectators.DropLost();
        var beat = SpectatorHeartbeat();
        foreach (var spectator in ExternalSpectators.Watching)
        {
            WriteMessages(spectator.Session, beat);
        }
    }

    /// <summary>
    /// A keep-alive, so an empty room is told from a lost connection, and every player's link
    /// quality: a round only writes a player its own.
    /// </summary>
    private List<UdpMessage> SpectatorHeartbeat()
    {
        List<UdpMessage> beat = [FrameBuilderUtility.KeepAliveMessage()];
        foreach (var session in sessions.Snapshot())
        {
            if ((roster.Find(session.RemoteAddress) ?? roster.Find(session.DialBackAddress)) is { } member)
            {
                beat.Add(FrameBuilderUtility.MessageOf(
                    UdpCommandConstants.SlotStateTransfer,
                    SlotLinkQualityBodiesUtils.Body(
                        SlotLinkQualityBodiesUtils.LinkQualityFor(session.RoundTripMilliseconds)),
                    (byte)(member.SessionSlot + 1)));
            }
        }

        return beat;
    }
}
