using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Spectators;

/// <summary>One external spectator: a connection that is written the room and is not in it.</summary>
/// <param name="session">Transport session, which no other part of the server holds.</param>
public sealed class ExternalSpectator(PeerSession session)
{
    /// <summary>Transport session of the connection.</summary>
    public PeerSession Session { get; } = session;

    /// <summary>Whether the spectator has proved it is the web backend.</summary>
    public bool IsAuthenticated { get; set; }

    /// <summary>Records waiting to be written, in the order the room was written them.</summary>
    public Queue<UdpMessage> Waiting { get; } = [];
}
