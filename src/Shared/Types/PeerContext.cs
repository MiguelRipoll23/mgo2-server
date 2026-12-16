using System.Net;

namespace Mgo2Server.Shared.Types;

/// <summary>
/// Context handed to a peer command handler for one inbound message.
/// </summary>
/// <param name="Session">Negotiated session the message arrived on.</param>
/// <param name="Message">Decoded message to handle.</param>
/// <param name="Remote">Endpoint the datagram came from.</param>
/// <param name="LocalPort">UDP port this host is listening on, used for endpoint advertisement.</param>
/// <param name="Send">
/// Writes a message back to the peer through the session's shared outbound
/// counter. Frames are keyed with the pre-handshake key or with the session
/// key according to <see cref="PeerSession.Established"/>. The last argument
/// is the record's fourth byte, which the recorded host fills on a roster
/// run and leaves at zero elsewhere.
/// </param>
/// <param name="Broadcast">
/// Writes a message to every other peer in the room, each through its own
/// session and counter. The peer this message came from is not included: a
/// handler that has to answer it as well uses <paramref name="Send"/> for that.
/// The last argument is the record's fourth byte.
/// </param>
/// <param name="SendRecords">
/// Writes several messages to the peer as one datagram on one outbound
/// counter. The recorded host sends a whole roster run in a single frame, and
/// the run's records only mean anything together: a handler that writes them
/// one per datagram spends an outbound sequence on each and hands the peer a
/// roster it never saw assembled. Null where the context was built without it,
/// and a handler falls back to sending one message at a time.
/// </param>
/// <param name="Relay">
/// The same write as <paramref name="Broadcast"/>, for a record that is the
/// <em>peer's</em> and is only passed on: a handler relaying one of the peer's
/// records to the room. It differs from <paramref name="Broadcast"/> in one
/// thing, and it is not on the wire — a relayed record is not this host's, so
/// the replay console does not count it among the records this server builds.
/// Null where the context was built without it, and a handler falls back to
/// <paramref name="Broadcast"/>.
/// </param>
/// <param name="BroadcastTo">
/// Writes a message to the peers the caller names, each through its own session
/// and counter, and not to the peer this message came from. A name is a roster
/// endpoint ("address:port"); a session is matched by its observed or dial-back
/// endpoint. Null where the context was built without it, and a caller that needs
/// a subset falls back to <paramref name="Broadcast"/>.
/// </param>
/// <param name="RoundTripOf">
/// The round trip this host has measured to the peer the caller names, in
/// milliseconds, or -1 while it has none. A name is a roster endpoint
/// ("address:port"), matched against a session's observed or dial-back endpoint
/// the way <paramref name="BroadcastTo"/> matches it. Null where the context was
/// built without it.
/// </param>
public sealed record PeerContext(
    PeerSession Session,
    UdpMessage Message,
    IPEndPoint Remote,
    int LocalPort,
    Func<ushort, byte[], byte, Task> Send,
    Func<ushort, byte[], byte, Task> Broadcast,
    Func<IReadOnlyList<UdpMessage>, Task>? SendRecords = null,
    Func<ushort, byte[], byte, Task>? Relay = null,
    Func<IReadOnlyCollection<string>, ushort, byte[], byte, Task>? BroadcastTo = null,
    Func<string, int>? RoundTripOf = null);
