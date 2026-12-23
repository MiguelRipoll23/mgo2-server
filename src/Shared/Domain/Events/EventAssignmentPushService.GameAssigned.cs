using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// The half of the assignment burst that names the room the pair was given.
/// <para>
/// It is a record of its own rather than a field of the burst's assigned state.
/// The state byte opens the event and leaves the client on the event screen,
/// where a room it has not been told about is only something it may be offered;
/// this record is the room itself, written into the team record the client keeps
/// its deployed room in, and cached with that room's details beside it. That is
/// the difference every pair needs, queued or drawn: it enters the room the match
/// was given, rather than being left to press a Join Game row for it.
/// </para>
/// <para>
/// The room in the team record is what the event team screen copies and fetches.
/// The parser also raises UI event 12, on which a Tournament client takes the two
/// team names of the match from its entrant table (<c>0x9F04D0</c>).
/// </para>
/// <para>
/// It is written per recipient, like every other team notification, and quotes
/// the recipient's own team identity and serial: the client validates the record
/// against its team record before reading the room, and a header written from the
/// assignment instead is dropped without a word.
/// </para>
/// </summary>
public sealed partial class EventAssignmentPushService
{
    /// <summary>Writes the game-assigned record to one recipient session.</summary>
    /// <param name="session">Recipient session of the team the assignment reached.</param>
    /// <param name="assignment">Assignment whose room is being announced.</param>
    /// <param name="team">Recipient's team, whose identity and serial the record quotes.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    private async Task PushGameAssignedAsync(
        TcpSession session,
        EventAssignment assignment,
        EventSnapshot team,
        CancellationToken cancellationToken)
    {
        var writer = new PacketWriter();
        EventAssignmentUtils.WriteGameAssigned(
            writer,
            team.SnapshotIdentifier,
            team.Sequence,
            assignment.GameIdentifier);

        await sessionHelper.SendPacketAsync(
            session,
            CommandConstants.EventTeamGameAssigned,
            writer.Build(),
            cancellationToken);
    }
}
