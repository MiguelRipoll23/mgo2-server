namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// The records that take a bot out of the room's clients when a human joins and
/// takes its seat.
/// </summary>
/// <remarks>
/// <para>
/// <b>A seat is given up in three records, ahead of the joiner's own.</b> The
/// working host's late join in <c>pcapng2</c> (t+256.64 and t+291.91) writes, before
/// the new member's entry, a nine-byte record addressed to the bot's spawn entry
/// (kind <c>04</c>), a nine-byte record addressed to the bot's roster entry (kind
/// <c>00</c>) — both branch <c>01</c> with the value <c>0001</c> — and the close of
/// that roster entry (branch <c>03</c>). The branch-<c>01</c> walk finds the node by
/// its kind, index and slot and calls its second vtable slot with the value, which is
/// how a client that holds the bot is told it is gone
/// (<c>docs/analysis/roster-record-kinds.md</c> §3). Without them the client keeps the
/// bot on its briefing as a player who is no longer ready and never leaves.
/// </para>
/// </remarks>
public static class RoomSeatVacatedBodiesUtils
{
    private const byte Opcode = 0x07;
    private const byte RosterKind = 0x00;
    private const byte VacateBranch = 0x01;
    private const byte CloseBranch = 0x03;

    /// <summary>Builds the record that takes a bot's spawn entry out of a client's round.</summary>
    /// <param name="seat">The seat that was given up.</param>
    /// <returns>The nine-byte record body.</returns>
    public static byte[] SpawnEntry(VacatedSeat seat) =>
    [
        Opcode,
        0x00,
        0x00,
        seat.IsMarkTwo ? RoomPlayerEntryBodiesUtils.MarkTwoKind : RoomPlayerEntryBodiesUtils.SoldierKind,
        seat.SpawnIndex,
        seat.SessionSlot,
        VacateBranch,
        0x00,
        0x01,
    ];

    /// <summary>Builds the record that takes a bot's roster entry out of a client's room.</summary>
    /// <param name="seat">The seat that was given up.</param>
    /// <returns>The nine-byte record body.</returns>
    public static byte[] RosterEntry(VacatedSeat seat) =>
        [Opcode, 0x00, 0x00, RosterKind, seat.SessionSlot, seat.SessionSlot, VacateBranch, 0x00, 0x01];

    /// <summary>Builds the close that follows a roster entry's removal.</summary>
    /// <param name="seat">The seat that was given up.</param>
    /// <returns>The seven-byte record body.</returns>
    public static byte[] Close(VacatedSeat seat) =>
        [Opcode, 0x00, 0x00, RosterKind, seat.SessionSlot, seat.SessionSlot, CloseBranch];
}
