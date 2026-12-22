using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Commands.Peer.Gameplay;

/// <summary>
/// Keeps the partial value a client writes on the synced table's unsequenced stream — a decoy
/// box dented but not yet gone — and passes the record on.
/// </summary>
/// <remarks>
/// The game's host only applies this one: the full value follows on the sequenced stream,
/// where the host writes it to the room itself (<see cref="Room.SyncedTableRequestHandler"/>).
/// </remarks>
/// <param name="values">The table's values.</param>
public sealed class SyncedValueHandler(SyncedValueService values) : IPeerCommandHandler
{
    /// <inheritdoc />
    public Task HandleAsync(PeerContext context)
    {
        var message = context.Message;
        values.NotePartial(message.Type, message.Flags, message.Body);
        var relay = context.Relay ?? context.Broadcast;
        return relay(message.Type, message.Body, message.Flags);
    }
}
