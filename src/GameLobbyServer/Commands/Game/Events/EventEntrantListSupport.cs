using Mgo2Server.Shared.Domain.Events;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameLobbyServer.Commands.Game.Events;

/// <summary>
/// Sends the entrant table that follows an event detail. Both detail replies end
/// the client's wait through their table's closing record rather than through the
/// detail itself, so the two markers are sent even when there are no rows.
/// </summary>
internal static class EventEntrantListSupport
{
    /// <summary>Sends an entrant table with no rows.</summary>
    /// <param name="sessionHelper">Helper used to write the records.</param>
    /// <param name="session">Connection that asked for the detail.</param>
    /// <param name="startCommand">Command that opens the table.</param>
    /// <param name="endCommand">Command that closes it.</param>
    /// <param name="eventIdentifier">Event identifier exactly as the detail quoted it.</param>
    /// <param name="cancellationToken">Cancels the writes.</param>
    public static async Task SendEmptyAsync(
        SessionHelper sessionHelper,
        TcpSession session,
        ushort startCommand,
        ushort endCommand,
        int eventIdentifier,
        CancellationToken cancellationToken)
    {
        var writer = new PacketWriter();
        EventActiveEventUtils.WriteEventListBoundary(writer, eventIdentifier);
        var boundary = writer.Build();

        await sessionHelper.SendPacketAsync(session, startCommand, boundary, cancellationToken);
        await sessionHelper.SendPacketAsync(session, endCommand, boundary, cancellationToken);
    }
}
