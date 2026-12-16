using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The link-quality half of the briefing's publication: one <c>0x0002</c> slot state
/// transfer per player of the room, carrying this host's own score for its link to
/// that player and nothing it has not measured.
/// </summary>
/// <remarks>
/// Split out of <c>BriefingRoomPublishService.cs</c> so neither file exceeds the
/// repository's size limit; the frame it rides on, and the room's other records, are
/// there.
/// </remarks>
public sealed partial class BriefingRoomPublishService
{
    /// <summary>Slot key the host's own player holds in the room's player table.</summary>
    private const byte HostOwnSlot = 0;

    /// <summary>
    /// Writes one link-quality record per player of the room on its own tick,
    /// once the sparse phase has written its last one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>It is one record per player and not one record for the room.</b> The
    /// identifier never travels alone in a room of more than one: every captured
    /// <c>0x0002</c> carries the slot byte the loadout records carry — the player's
    /// key plus one — and a capture's records for the room's players repeat on
    /// that tick. `mgo2-game1` writes seven of them, for classes `01`, `05`, `07`,
    /// `0c`, `10` and `15`, and its five joiners hold keys `04`, `06`, `0b`, `0f`
    /// and `14`; `mgo2-game-started-on-briefing` writes one for each of the six
    /// players it briefs. The class is therefore the player's own and the value is
    /// that player's own, which is what this writes.
    /// </para>
    /// <para>
    /// <b>The record is a one-field state transfer, and the class is its state.</b>
    /// The class byte is a slot state's index — one of the session's 24 slot states
    /// — and the body behind it is a 21-byte presence map plus the one field bit 150
    /// names, a single byte (`SlotLinkQualityBodiesUtils.Body`);
    /// `docs/analysis/join-stall-after-mode2.md` §28.7 carries the parse and the
    /// client's handler that reads it.
    /// </para>
    /// <para>
    /// <b>The field is the slot's link quality, the host's 0–100 score for its link to
    /// that player.</b> The client's host writes it in <c>P2P_UpdateSlotLinkQuality</c>
    /// (<c>0x2750F8</c>): 100 for its own player, 50 for a player it has no link object
    /// for yet, and otherwise <c>100 × sqrt(latency × throughput)</c>
    /// (<see cref="SlotLinkQualityBodiesUtils.LinkQualityFor(int, int)"/>). The captures
    /// agree — `mgo2-game1`'s class `0c` reads 50, 55, 73, 83, 77, 78, 83, 78, 73, 85,
    /// class `10` 50, 91, 90, 94, 98, 99 — and a slot whose player has gone reads 0. This
    /// host times the round trip but not the throughput, so it scores the latency term
    /// alone (<see cref="SlotLinkQualityBodiesUtils.LinkQualityFor(int)"/>): a player whose
    /// answer took 150 ms is written 86, one at 100 ms or less 100, one that has answered
    /// nothing yet 50, and a bot 100.
    /// </para>
    /// <para>
    /// Each slot is scored from its own player's session (<see cref="LinkQualityOf"/>),
    /// and the measurement is <see cref="Shared.Types.PeerSession.RoundTripMilliseconds"/>:
    /// every record written is stamped with its instant and a client answers one
    /// record per answer, so the pairing is the wire's own. It is an upper bound —
    /// the peer's frame handling is inside it — and it is smoothed over four samples.
    /// </para>
    /// </remarks>
    /// <param name="context">Context the records are written through.</param>
    /// <param name="frames">Passes this publication has made.</param>
    private async Task PublishLinkQualityAsync(
        PeerContext context,
        int frames)
    {
        if (frames % LinkQualityFrameInterval != 0)
        {
            return;
        }

        // **The fan-out is the join's, not the sparse phase's.** It waited for the
        // recorded phase to close — 42.2 s — on the reading that a blob beside a
        // recorded one is a record the capture does not carry. The capture carries
        // them exactly there: `actions.pcapng` t+8.75 writes sixteen of them, one per
        // player key, 5.2 s after its burst and *before* its client reports at t+9.11,
        // and the client moves the instant they land. This host wrote one blob at
        // t+7.09 and nothing per player for the whole of the join that mattered
        // (`myserver.pcapng`, 2026-11-12).

        var present = new HashSet<byte>();
        var members = roster.Snapshot()
            .GroupBy(member => member.SessionSlot)
            .ToDictionary(group => group.Key, group => group.First());
        // The class is the client's slot state index, 0x01-0x18; the client indexes its
        // 26-entry state table with it unchecked (0x27FB60), so a slot past the
        // session's 24 has no record rather than one that faults the client.
        foreach (var slot in (await lobbySlots.ReadAsync()).Where(slot => slot.Slot < 24))
        {
            var key = (byte)(slot.Slot + 1);
            present.Add(key);

            var value = LinkQualityOf(context, slot.Slot, members.GetValueOrDefault(slot.Slot));
            await context.Send(
                UdpCommandConstants.SlotStateTransfer,
                SlotLinkQualityBodiesUtils.Body(value),
                key);
        }

        // A slot whose player has gone keeps its record and empties it, which is what
        // the captures do rather than dropping the slot: `mgo2-game1`'s slot 15 reads
        // 50 at t+6.7 and 0 on every tick from t+78.3, and the solo capture's slot 04
        // reads 50 at t+6.0 and 0 from t+92.9
        // (`SlotLinkQualityBodiesUtils.NoLinkQuality`).
        List<byte> gone;
        announcedSlots.UnionWith(present);
        gone = [.. announcedSlots.Where(slot => !present.Contains(slot))];

        foreach (var slot in gone)
        {
            await context.Send(
                UdpCommandConstants.SlotStateTransfer,
                SlotLinkQualityBodiesUtils.Body(SlotLinkQualityBodiesUtils.NoLinkQuality),
                slot);
        }
    }

    /// <summary>
    /// Slots this host has announced, so a slot whose player has gone can be written
    /// as empty rather than left at the last value its client holds.
    /// </summary>
    /// <remarks>
    /// It is the room's and not a peer's: every peer is told the same room, and a slot
    /// that empties is empty for all of them.
    /// </remarks>
    private readonly HashSet<byte> announcedSlots = [];
    /// <summary>
    /// The link quality this host writes for one slot: its own score for its link to
    /// that slot's player, the way the client's host scores it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The host's own player and every bot score <see cref="SlotLinkQualityBodiesUtils.LocalLinkQuality"/>:
    /// the client's scorer gives 100 to an entry flagged <c>0x20000</c> or <c>0x2</c>,
    /// and <c>Bot_AddPassivePlayerEntry</c> (<c>0x8D5FC8</c>) adds every bot with
    /// <c>0x20000</c>, a player with no link because it runs on the host.
    /// </para>
    /// <para>
    /// A player is scored from the round trip measured on <em>that player's own</em>
    /// session, found by its roster endpoint, and not from the session the record is
    /// written to: each slot is the host's link to its own player, and every peer is
    /// told the same score for it.
    /// </para>
    /// </remarks>
    /// <param name="context">Context the records are written through.</param>
    /// <param name="slot">Session slot being scored.</param>
    /// <param name="member">The roster member holding the slot, when one does.</param>
    /// <returns>The link quality, 0–100.</returns>
    private static byte LinkQualityOf(PeerContext context, byte slot, Rooms.RosterMember? member)
    {
        if (slot == HostOwnSlot || member is null || member.IsBot)
        {
            return SlotLinkQualityBodiesUtils.LocalLinkQuality;
        }

        var roundTrip = context.RoundTripOf?.Invoke(member.RemoteAddress)
            ?? (member.RemoteAddress == context.Session.RemoteAddress
                || member.RemoteAddress == context.Session.DialBackAddress
                    ? context.Session.RoundTripMilliseconds
                    : -1);
        return SlotLinkQualityBodiesUtils.LinkQualityFor(roundTrip);
    }
}
