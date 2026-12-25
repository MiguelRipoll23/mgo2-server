using System.Net;
using System.Net.Sockets;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Udp;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The outbound half of the gameplay server: it writes a message to one peer,
/// or to every peer but the one it came from, each through its own session
/// counter and dial-back endpoint.
/// </summary>
public sealed partial class GameplayServerService
{
    /// <summary>
    /// Writes a message to every established peer of the room except the one it
    /// came from. A session that is established but still has no roster entry is
    /// skipped: it has contacted the host but has not joined, and a record sent to
    /// it before its own roster answer is a record it has no player table to place.
    /// </summary>
    /// <param name="origin">Session the message came from, which is left out.</param>
    /// <param name="messageType">Type of the message.</param>
    /// <param name="body">Body of the message.</param>
    /// <param name="ordinal">Fourth byte of the record.</param>
    /// <param name="ofThisHost">Whether the record is this host's own rather than one relayed from a peer.</param>
    private void SendToOthers(
        PeerSession origin,
        ushort messageType,
        byte[] body,
        byte ordinal,
        bool ofThisHost = true)
    {
        var message = FrameBuilderUtility.MessageOf(messageType, body, ordinal);
        ShowSpectators(message);

        // Every relayed tick record passes here once per recipient, so the room is
        // walked directly rather than filtered into a second list first.
        var recipientCount = 0;
        foreach (var session in sessions.Snapshot())
        {
            if (!session.Established || ReferenceEquals(session, origin) || !IsInRoom(session))
            {
                continue;
            }

            WriteMessage(session, message, ofThisHost);
            recipientCount++;
        }

        logger.LogTrace(
            "[{LogPrefix}] Broadcast 0x{MessageType:x4} ({BodyLength} body bytes, ordinal={Ordinal}) " +
            "from {Origin} to {RecipientCount} established peers",
            LogPrefix,
            messageType,
            body.Length,
            ordinal,
            origin.DialBack,
            recipientCount);
    }

    /// <summary>
    /// Writes a host message to the peers a caller names, each through its own
    /// session counter. The origin is left out even when its endpoint is named.
    /// </summary>
    /// <param name="origin">Session the message came from, which is left out.</param>
    /// <param name="recipients">Roster endpoints that should receive the record.</param>
    /// <param name="messageType">Type of the message.</param>
    /// <param name="body">Body of the message.</param>
    /// <param name="ordinal">Fourth byte of the record.</param>
    private void SendToPeers(
        PeerSession origin,
        IReadOnlyCollection<string> recipients,
        ushort messageType,
        byte[] body,
        byte ordinal)
    {
        var message = FrameBuilderUtility.MessageOf(messageType, body, ordinal);
        ShowSpectators(message);
        if (recipients.Count == 0)
        {
            return;
        }

        var targetCount = 0;
        foreach (var session in sessions.Snapshot())
        {
            if (!session.Established
                || ReferenceEquals(session, origin)
                || !(recipients.Contains(session.RemoteAddress) || recipients.Contains(session.DialBackAddress))
                || !IsInRoom(session))
            {
                continue;
            }

            WriteMessage(session, message);
            targetCount++;
        }

        logger.LogDebug(
            "[{LogPrefix}] Sent 0x{MessageType:x4} ({BodyLength} body bytes, ordinal={Ordinal}) " +
            "from {Origin} to {RecipientCount} named peer(s)",
            LogPrefix,
            messageType,
            body.Length,
            ordinal,
            origin.DialBack,
            targetCount);
    }

    /// <summary>
    /// Tells every client in the room that the event game is over, which sends it back to
    /// the lobby without an error (<see cref="Rooms.EventMatchEndingService"/>).
    /// </summary>
    private void NotifyEventGameEnded()
    {
        var message = FrameBuilderUtility.MessageOf(
            UdpCommandConstants.LeaveGame,
            [],
            UdpCommandConstants.EventGameEndedValue);
        foreach (var session in sessions.Snapshot())
        {
            if (session.Established && IsInRoom(session))
            {
                WriteMessage(session, message);
            }
        }
    }

    /// <summary>
    /// The round trip measured to the peer a roster endpoint names, or -1 while this
    /// host has no session for it or has not timed one.
    /// </summary>
    /// <param name="endpoint">Roster endpoint, "address:port".</param>
    /// <returns>The smoothed round trip in milliseconds, or -1.</returns>
    private int RoundTripOf(string endpoint)
    {
        foreach (var session in sessions.Snapshot())
        {
            if (session.RemoteAddress == endpoint || session.DialBackAddress == endpoint)
            {
                return session.RoundTripMilliseconds;
            }
        }

        return -1;
    }

    /// <summary>
    /// Whether a session has a roster entry under either endpoint it is known by. A
    /// session without one has contacted the host but has not joined the room.
    /// </summary>
    /// <param name="session">Session to look up.</param>
    private bool IsInRoom(PeerSession session) =>
        roster.Find(session.RemoteAddress) is not null || roster.Find(session.DialBackAddress) is not null;

    /// <summary>
    /// Writes a message to a peer through the session's shared counter, to the
    /// endpoint the session dials back rather than to the address a datagram
    /// happened to arrive from. The two differ whenever the host sits behind a
    /// load balancer, and only the first is a socket the peer is reading.
    /// </summary>
    /// <remarks>
    /// The counter is sixteen bits and wraps at <c>0xffff</c>, as the image's own
    /// send counter does. Compression is bit 15 toggled relative to the counter the
    /// peer expects, so wrapping at <c>0x7fff</c> instead put a plain frame
    /// <c>0x8000</c> away from that counter and the peer dropped every frame after
    /// it as a failed decompression (<see cref="FrameCounterUtility"/>).
    /// </remarks>
    /// <param name="session">Session to write through.</param>
    /// <param name="messageType">Type of the message.</param>
    /// <param name="body">Body of the message.</param>
    /// <param name="ordinal">Fourth byte of the record.</param>
    private void SendMessage(PeerSession session, ushort messageType, byte[] body, byte ordinal = 0) =>
        SendMessages(session, [FrameBuilderUtility.MessageOf(messageType, body, ordinal)]);

    /// <summary>
    /// Writes a peer its own records and shows them to the spectators, which follow one
    /// player's view of the room (<c>GameplayServerService.Spectators.cs</c>).
    /// </summary>
    /// <param name="session">Session to write through.</param>
    /// <param name="messages">Messages to write, in order.</param>
    private void SendMessages(PeerSession session, IReadOnlyList<UdpMessage> messages)
    {
        ShowSpectators(session, messages);
        WriteMessages(session, messages);
    }

    /// <summary>Writes one message to a peer, as <see cref="WriteMessages"/> writes several.</summary>
    /// <param name="session">Session to write through.</param>
    /// <param name="message">Message to write, which may be shared between recipients.</param>
    /// <param name="ofThisHost">Whether this host built the record.</param>
    private void WriteMessage(PeerSession session, UdpMessage message, bool ofThisHost = true) =>
        WriteMessages(session, [message], ofThisHost);

    /// <summary>
    /// Writes several messages to a peer: stamped and windowed now, and packed with the
    /// rest of the tick's writes into as few datagrams as they fit in, on one outbound
    /// counter each, when the tick ends.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The recorded host keeps a roster run together rather than writing it one
    /// record per datagram: sending those one per frame spends an outbound
    /// sequence each and reaches the peer as a scatter of frames rather than the
    /// exchange it reads.
    /// </para>
    /// <para>
    /// <b>Together, but only as far as a datagram reaches.</b> The records are appended to
    /// the datagram under construction while the next one's aligned size still fits, and the
    /// rest start the next frame, in order, each on its own counter — the image's own rule
    /// (<c>append_udp_datagram_to_send_buffer</c>, <c>0x2696d8</c>, reproduced by
    /// <see cref="OutboundDatagramBufferService"/>). The whole run is appended to the
    /// session's outbox in one synchronous call on the game thread, so no other write can
    /// land between its records.
    /// </para>
    /// </remarks>
    /// <param name="session">Session to write through.</param>
    /// <param name="messages">Messages to write, in order.</param>
    /// <param name="ofThisHost">
    /// Whether this host built the records. Everything it writes is its own but
    /// the relay, which is a peer's record passed on. Both are numbered on this
    /// session's streams; they differ in how a stream this host does not write
    /// itself restarts (<see cref="MatchRecords.MatchRecordSequenceService.RelayEpochOf"/>).
    /// </param>
    private void WriteMessages(
        PeerSession session,
        IReadOnlyList<UdpMessage> messages,
        bool ofThisHost = true)
    {
        if (messages.Count == 0)
        {
            return;
        }

        // A record carrying the timed class opens an exchange whose answer says how far
        // behind the peer is, and that margin is what paces this peer's re-sends.
        timedExchange.NoteWritten(session, messages);

        // **The fourth byte is stamped here, in the one call the session writes
        // through.** `P2P_SendRecord` (0x26b778) reads the stream's byte from the
        // record's channel entry, stores it in the record it is about to queue, and
        // increments it in the same call — the number and the wire order are one
        // sequence because both happen inside that call. Taking the number where a run
        // is built instead lets two publishers number one stream in the order they
        // happened to build and write it in another, which is the hole the client
        // refuses everything behind (`docs/GHIDRA.md`, `stream-sequencing.md` D3).
        messages = NumberRecords(session, messages, ofThisHost);

        // A record the peer has not answered is a hole in its stream, and the peer takes
        // a stream's records only in order: the window's re-sends are put in front of
        // this write so the frame carries them in the order the peer reads them. The
        // window sees stamped records, so the byte it holds is the byte the peer answers.
        messages = retransmit.NoteWriting(session, messages);

        // Held for the tick's flush, which packs the tick's writes together
        // (`GameplayServerService.Outbox.cs`).
        Enqueue(session, messages);
    }

    /// <summary>
    /// Writes one group of messages as one datagram on the session's next
    /// outbound counter.
    /// </summary>
    /// <param name="session">Session to write through.</param>
    /// <param name="messages">Messages of the frame, in order.</param>
    private void SendFrame(PeerSession session, IReadOnlyList<UdpMessage> messages)
    {
        var counter = session.OutboundCounter;
        session.OutboundCounter = FrameCounterUtility.Next(counter);

        var plain = FrameBuilderUtility.BuildMessageFrame(counter, messages);
        var key = session.Established ? session.SessionKey : UdpCryptoKeyConstants.PreHandshakeKey;
        var digestKey = session.Established
            ? session.SessionKey ^ UdpCryptoKeyConstants.TailDigestKey
            : UdpCryptoKeyConstants.TailDigestKey;

        var wire = FrameCryptoUtility.EncodeFrame(plain, counter, key, digestKey);

        // Each record's instant is kept so the peer's answer to it can measure a
        // round trip (`PeerSession.RoundTripMilliseconds`); a client answers one
        // record per answer, which is what pairs them.
        foreach (var message in messages)
        {
            session.NoteSent(message.Type, message.Flags);
        }

        LogFrameWritten(session, counter, messages, wire);
        Send(wire, session.DialBack);
    }

    /// <summary>
    /// Logs one written frame at the levels a run is read at.
    /// </summary>
    /// <remarks>
    /// Every frame of every peer passes here, so nothing is formatted unless the level
    /// that shows it is on: at the deployed Information level this returns at once.
    /// </remarks>
    /// <param name="session">Session the frame is written through.</param>
    /// <param name="counter">Outbound counter of the frame.</param>
    /// <param name="messages">Records of the frame, in order.</param>
    /// <param name="wire">The encoded datagram.</param>
    private void LogFrameWritten(
        PeerSession session,
        ushort counter,
        IReadOnlyList<UdpMessage> messages,
        byte[] wire)
    {
        if (!logger.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        // Every record of every frame, at the level a run is read at. Without this the
        // only writes visible at Debug are the roster stream's, so a join that stalls
        // cannot be told from a join whose records are simply not logged.
        logger.LogDebug(
            "[{LogPrefix}] OUT {RemoteAddress} frame {Counter} carries {Count} record(s): {Records}",
            LogPrefix,
            session.DialBack,
            counter,
            messages.Count,
            string.Join(
                ", ",
                messages.Select(message =>
                    $"0x{message.Type:x4}/{message.Flags:x2} ({message.Body.Length}B)")));

        // The roster stream's writes are logged with their identifiers, because every
        // scoreboard, ticket and array record rides it: a value the peer never answers
        // can only be found by putting what was written beside what was acknowledged.
        // A stream that has spent a value it never wrote refuses everything until its
        // counter comes round to the missing byte, which is minutes at this rate.
        foreach (var message in messages)
        {
            if (MatchRecords.MatchRecordSequenceService.StreamOf(message.Type) == 0x001)
            {
                logger.LogDebug(
                    "[{LogPrefix}] OUT {RemoteAddress} roster write 0x{MessageType:x4} ordinal 0x{Ordinal:x2}",
                    LogPrefix,
                    session.DialBack,
                    message.Type,
                    message.Flags);
            }
        }

        if (!logger.IsEnabled(LogLevel.Trace))
        {
            return;
        }

        logger.LogTrace(
            "[{LogPrefix}] OUT {RemoteAddress} building frame counter={Counter}, compression=uncompressed, " +
            "keyed={Keyed}, records=[{Records}]",
            LogPrefix,
            session.DialBack,
            counter,
            session.Established,
            string.Join(", ", messages.Select(message =>
                $"0x{message.Type:x4}/{message.Body.Length}B/ordinal={message.Flags} "
                + $"body={Convert.ToHexStringLower(message.Body)}")));
        TrafficLogger.LogUdpOutboundPacket(
            logger,
            LogPrefix,
            $"frame counter={counter} messages={messages.Count}" +
            $"{(session.Established ? string.Empty : " pre-keyed")} " +
            $"compression=uncompressed to {session.DialBack}",
            wire);
    }

    private void Send(byte[] data, IPEndPoint remote)
    {
        try
        {
            socket?.Send(data, data.Length, remote);
        }
        catch (SocketException exception)
        {
            logger.LogWarning(
                "[{LogPrefix}] OUT {RemoteAddress} send failed: {Message}",
                LogPrefix,
                remote,
                exception.Message);
        }
    }
}
