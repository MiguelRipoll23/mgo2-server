using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// The room's weapon choices: for each of the three weapon families and each
/// lobby slot, the weapon that player last reported.
/// </summary>
/// <remarks>
/// <para>
/// <b>A player has three choices, and the room holds those three.</b> The block
/// a host publishes is six records, but only three of them are families
/// (<see cref="WeaponFamily"/>); the other three carry no choice a client can
/// make and are published unset for every slot.
/// </para>
/// <para>
/// <b>It holds what the clients said and invents nothing.</b> Every slot starts
/// at <see cref="WeaponSelectionBodiesUtils.UnsetValue"/>, which is the value
/// the reference host publishes for a family nobody has reported, so a block
/// built for a slot that has said nothing is the same six rows the capture
/// shows for its silent slots. A report replaces only its own family's value.
/// </para>
/// <para>
/// <b>One room, one host.</b> The gameplay server serves a single room, so this
/// is a singleton like the room's own roster, and the lock is for the peers'
/// frames being handled side by side rather than for anything shared with
/// another room.
/// </para>
/// </remarks>
public sealed class WeaponSelectionService
{
    private const int SlotCount = 256;

    private static readonly int FamilyCount = Enum.GetValues<WeaponFamily>().Length;

    private readonly object gate = new();
    private readonly WeaponIdentifier[,] values = new WeaponIdentifier[FamilyCount, SlotCount];

    /// <summary>Builds the room's choices, every family unset for every slot.</summary>
    public WeaponSelectionService()
    {
        for (var family = 0; family < FamilyCount; family++)
        {
            for (var slot = 0; slot < SlotCount; slot++)
            {
                values[family, slot] = WeaponSelectionBodiesUtils.UnsetValue;
            }
        }
    }

    /// <summary>Records one player's choice of one weapon family.</summary>
    /// <param name="family">The family the player chose a weapon from.</param>
    /// <param name="slot">The reporting player's own lobby slot.</param>
    /// <param name="value">Weapon the player reported.</param>
    public void Note(WeaponFamily family, byte slot, WeaponIdentifier value)
    {
        lock (gate)
        {
            values[(int)family, slot] = value;
        }
    }

    /// <summary>
    /// The row one report draws: the reported family's identifier on the report's
    /// own set, carrying the slot's recorded choice for that family.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>One report, one row.</b> The reference host answers <c>12e4 ff 11</c>
    /// with <c>12e4 ff 11 18</c> and nothing else in that pass. Answering each
    /// report with the slot's whole six-row block wrote eighteen reliable records a
    /// second against a client that reports three a second, three of them on
    /// identifiers (<c>0x12e5</c>–<c>0x12e7</c>) no client reports on.
    /// </para>
    /// <para>
    /// The client queues every reliable record it receives until the game reads
    /// it, and closes the session when that queue cannot take one more
    /// (<c>P2P_Session_Close</c>, <c>0x263330</c>, from <c>decode_p2p_datagram</c>);
    /// a closed host session is the <c>0x2001</c> disconnect.
    /// </para>
    /// </remarks>
    /// <param name="family">The family the report named.</param>
    /// <param name="slot">The player's own lobby slot.</param>
    /// <param name="generation">
    /// The round set's bit of the report (<see cref="WeaponSelectionBodiesUtils.GenerationOf"/>):
    /// the row goes out on the set the client reported on.
    /// </param>
    public RosterRecord RowFor(WeaponFamily family, byte slot, ushort generation = 0)
    {
        WeaponIdentifier value;
        lock (gate)
        {
            value = values[(int)family, slot];
        }

        return new RosterRecord(
            (ushort)(WeaponSelectionBodiesUtils.IdentifierOf(family) | generation),
            WeaponSelectionBodiesUtils.Body(value, slot),
            0);
    }
}
