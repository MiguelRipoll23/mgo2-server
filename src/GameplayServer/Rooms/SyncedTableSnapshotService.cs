using Mgo2Server.GameplayServer.MatchRecords;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// Which slots this host has already sent the synced value table's snapshot to, so each
/// slot gets one <c>e0 &lt;slot&gt;</c> per opening of the client's table.
/// </summary>
/// <remarks>
/// <para>
/// <b>This is the host's own mask, read off the client's code.</b> The table's tick
/// (<c>SyncedValueTable_Tick</c>, MGO2.ELF 0x739578) takes an <c>e1 &lt;slot&gt;</c> on the
/// host's side by testing bit <c>slot</c> of the word at <c>+0x474</c>. Clear: it sets the
/// bit and writes <c>e0 &lt;slot&gt;</c> with every field packed behind it. Set: it writes
/// nothing, and the transport's acknowledgement is the request's only answer. Each tick it
/// clears the bit of every slot that has no player entry (<c>P2P_GetPlayerEntryBySlot</c>),
/// so a departed slot is answered afresh, and the table is a new object, with a clear
/// mask, every time a set is entered.
/// </para>
/// <para>
/// <b>Why it matters.</b> The client repeats its request on a timer until a snapshot
/// naming its own slot is read, then sets its own bit and stops. A host that
/// answered every repeat put one more reliable record in the client's queue per repeat,
/// and when the first one could not be read (the stream reopened under it, 2026-12-05
/// 17:39 UTC) those answers grew to 116 unread records and overflowed it. The reference
/// writes one <c>e0</c> per opening: <c>0x12de</c> at t+97.516 and <c>0x1ade</c> at t+15.975
/// and t+211.359 of <c>rounded-ended-by-reaching-tickets-limit</c>, and none for the
/// repeats around them.
/// </para>
/// <para>
/// Keyed by the identifier's stream (the two sets are two tables) and the slot the
/// request names, which is the byte the client compares the snapshot against.
/// </para>
/// </remarks>
public sealed class SyncedTableSnapshotService
{
    private readonly Lock gate = new();
    private readonly Dictionary<(ushort Stream, byte Slot), string> answered = [];

    /// <summary>
    /// Claims a slot's snapshot on a stream, which succeeds only once per opening.
    /// </summary>
    /// <param name="identifier">Identifier the request arrived on.</param>
    /// <param name="slot">Slot the request names.</param>
    /// <param name="peer">Peer that sent it, so a departure frees the slot.</param>
    /// <returns><c>true</c> when the snapshot is owed and is now marked sent.</returns>
    public bool TryClaim(ushort identifier, byte slot, string peer)
    {
        lock (gate)
        {
            return answered.TryAdd((MatchRecordSequenceService.StreamOf(identifier), slot), peer);
        }
    }

    /// <summary>
    /// Frees a slot's snapshot on a stream, because the client opened its table again.
    /// </summary>
    /// <param name="identifier">Identifier the request arrived on.</param>
    /// <param name="slot">Slot the request names.</param>
    public void Release(ushort identifier, byte slot)
    {
        lock (gate)
        {
            answered.Remove((MatchRecordSequenceService.StreamOf(identifier), slot));
        }
    }

    /// <summary>Frees every slot a departing peer was answered for.</summary>
    /// <param name="peer">Endpoint the peer's requests arrived from.</param>
    public void ForgetPeer(string peer)
    {
        lock (gate)
        {
            foreach (var key in answered.Where(entry => entry.Value == peer).Select(entry => entry.Key).ToList())
            {
                answered.Remove(key);
            }
        }
    }

    /// <summary>Frees every slot, for a room that has emptied.</summary>
    public void Reset()
    {
        lock (gate)
        {
            answered.Clear();
        }
    }
}
