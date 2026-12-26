using System.Net;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.DependencyInjection;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// Provisions peer sessions and dispatches decoded messages to their handlers.
/// </summary>
public sealed partial class GameplayServerService
{
    /// <summary>
    /// Provisions a session from a decoded handshake datagram.
    /// </summary>
    /// <param name="decoded">Decoded handshake frame.</param>
    /// <param name="remote">Endpoint the handshake came from.</param>
    /// <param name="remoteAddress">Endpoint formatted as "address:port".</param>
    private void ProvisionSession(byte[] decoded, IPEndPoint remote, string remoteAddress)
    {
        var peerIdentifier = BinaryUtility.ReadUInt32LittleEndian(decoded, 6);
        var counterBase = BinaryUtility.ReadUInt32LittleEndian(decoded, 10);

        sessions.Put(new PeerSession
        {
            RemoteAddress = remoteAddress,
            DialBack = remote,
            CounterBase = counterBase,
            OutboundCounter = 0,
            SessionKey = counterBase ^ hostIdentity.CounterBase,
            PeerIdentifier = peerIdentifier,
            HostPeerIdentifier = hostIdentity.PeerIdentifier,
            Established = false,
            LastSeenAt = GameClockUtils.NowMilliseconds,
            LastInboundSequence = 0,
        });

        logger.LogDebug(
            "[{LogPrefix}] Created provisional session for {RemoteAddress}: peer=0x{PeerIdentifier:x8}, " +
            "counter base=0x{CounterBase:x8}",
            LogPrefix,
            remoteAddress,
            peerIdentifier,
            counterBase);
        TrafficLogger.LogPeerConnection(
            logger,
            LogPrefix,
            $"{remoteAddress} (peer {peerIdentifier}, answered on {remote})");
    }

    /// <param name="message">Message to hand to its handler.</param>
    /// <param name="remote">Endpoint the message arrived from.</param>
    /// <param name="session">Session the frame was decoded against.</param>
    /// <param name="isCopy">
    /// Whether the peer sent the message before. Every relay takes a number of its own from
    /// each recipient's stream, so relaying a copy would apply it twice; its handler still
    /// sees it.
    /// </param>
    private async Task DispatchMessageAsync(
        UdpMessage message,
        IPEndPoint remote,
        PeerSession session,
        bool isCopy = false)
    {
        // A peer that says it is leaving takes its session with it, and the rest of
        // the frame with it: nothing follows a departure. The session is this
        // server's own, which is why it is closed here and not by a handler.
        if (IsLeaveNotice(message))
        {
            LeavePeer(session);
            return;
        }

        var remoteAddress = $"{remote.Address}:{remote.Port}";
        var handlerType = registry.ResolveHandlerType(message.Type);
        if (handlerType is null)
        {
            // A record above the tick threshold with no handler is still the live
            // game's own traffic: the capture's joiner sends its operations record
            // as 0x1a54 and its position and vitals records as 0x810d and 0x890d,
            // all at or above 0x1000, and the recorded host forwards what it has no
            // handler of its own for to the room's other players. Relaying here as
            // well as in the tick loop is what keeps a record on either side of the
            // threshold from being dropped on a room of two.
            if (isCopy)
            {
                logger.LogDebug(
                    "[{LogPrefix}] IN {RemoteAddress} sent 0x{MessageType:x4} ordinal {Ordinal} again; not relayed twice",
                    LogPrefix,
                    remoteAddress,
                    message.Type,
                    message.Flags);
                return;
            }

            if (session.Established)
            {
                logger.LogDebug(
                    "[{LogPrefix}] IN {RemoteAddress} relayed record 0x{MessageType:x4} " +
                    "({BodyLength} bytes, ordinal={Ordinal}) to the other established peers, no handler",
                    LogPrefix,
                    remoteAddress,
                    message.Type,
                    message.Body.Length,
                    message.Flags);
                SendToOthers(session, message.Type, message.Body, message.Flags, ofThisHost: false);
                return;
            }

            logger.LogWarning(
                "[{LogPrefix}] IN {RemoteAddress} message type {MessageType:x4}: {BodyLength} bytes dropped, no handler",
                LogPrefix,
                remoteAddress,
                message.Type,
                message.Body.Length);
            return;
        }

        var handler = (IPeerCommandHandler)serviceProvider.GetRequiredService(handlerType);
        logger.LogDebug(
            "[{LogPrefix}] IN {RemoteAddress} invoking {HandlerType} for 0x{MessageType:x4} " +
            "({BodyLength} body bytes, ordinal={Ordinal})",
            LogPrefix,
            remoteAddress,
            handlerType.Name,
            message.Type,
            message.Body.Length,
            message.Flags);
        var context = new PeerContext(
            session,
            message,
            remote,
            port,
            (type, body, ordinal) =>
            {
                SendMessage(session, type, body, ordinal);
                return Task.CompletedTask;
            },
            (type, body, ordinal) =>
            {
                SendToOthers(session, type, body, ordinal);
                return Task.CompletedTask;
            },
            records =>
            {
                WriteMessages(session, records);
                return Task.CompletedTask;
            },
            (type, body, ordinal) =>
            {
                // A handler can also relay an earlier record it had held back, which is
                // not the copy being handled.
                if (!isCopy || !ReferenceEquals(body, message.Body))
                {
                    SendToOthers(session, type, body, ordinal, ofThisHost: false);
                }

                return Task.CompletedTask;
            },
            (recipients, type, body, ordinal) =>
            {
                SendToPeers(session, recipients, type, body, ordinal);
                return Task.CompletedTask;
            },
            RoundTripOf);

        await handler.HandleAsync(context);
        logger.LogDebug(
            "[{LogPrefix}] IN {RemoteAddress} completed {HandlerType} for 0x{MessageType:x4}",
            LogPrefix,
            remoteAddress,
            handlerType.Name,
            message.Type);
    }
}
