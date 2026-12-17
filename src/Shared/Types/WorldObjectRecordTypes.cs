namespace Mgo2Server.Shared.Types;

/// <summary>
/// The two streams of the world-object channel: what a dedicated host states about
/// the objects standing on the stage and about the devices placed on it.
/// </summary>
/// <remarks>
/// <para>
/// A world-object record travels under an identifier whose low byte is the stream's:
/// <c>0x1a50</c> / <c>0x1a5a</c> in the first round's generation, <c>0x1250</c> /
/// <c>0x125a</c> in the sibling one, and <c>0x9a50</c> / <c>0x9a5a</c> with the payload
/// class bit (<c>MatchRecordGenerationUtils</c>).
/// The replay console's parser splits them the same way, by low <c>vid = 0x250</c> /
/// <c>0x25a</c> (<c>docs/analysis/replay-console/rpdt.js</c>;
/// <c>docs/protocol/RPDT_REPLAY_RECORDS.md</c>).
/// </para>
/// <para>
/// <b>The stream is what tells two records of the same length apart.</b> An item box and
/// a planted bomb both write a six-byte head, and only the stream says which object the
/// head names: <see cref="Object"/> is the things lying in the world — the two item boxes
/// and whatever a player drops — and <see cref="Device"/> the devices placed by a player,
/// the bomb among them. A host that writes a box under the device stream, or a bomb under
/// the object stream, describes an object the client cannot place.
/// </para>
/// </remarks>
public enum WorldObjectStream : byte
{
    /// <summary>Things lying in the world: the item boxes and dropped items.</summary>
    Object = 0x50,

    /// <summary>Placed devices: the bomb, the magazine trap, the SOP destabilizer.</summary>
    Device = 0x5a,
}

/// <summary>
/// Which record of an event a body is. One event is up to four records written in this
/// order in the same tick, and the six-byte <see cref="Head"/> of five zero bytes is the
/// filler that only says an object is still there.
/// </summary>
/// <remarks>
/// Measured over the twelve replays the replay console's parser was checked against, and
/// against the capture's own opening events, whose four bodies are a head
/// (<c>00 74 01 00 00 00</c>), an item (<c>01 8c 00 01 00 00</c>), a ten-byte position
/// (<c>02 b4 fb 08 07 72 06 00 00 00</c>) and a nine-byte tail
/// (<c>03 00 00 00 21 00 21 00 21</c>).
/// </remarks>
public enum WorldObjectRecordType : byte
{
    /// <summary>
    /// The event's head, six bytes: <c>00</c>, the event byte
    /// (<see cref="WorldObjectHeadUtils.StateOf"/> and <see cref="WorldObjectHeadUtils.ActionOf"/>),
    /// the object id (little-endian sixteen, <see cref="WorldObjectHeadUtils.OwnerSlotOf"/>)
    /// and a little-endian sixteen holding the acting slot in its low five bits
    /// (<see cref="WorldObjectHeadUtils.ActorSlotOf"/>) and a tag in the rest.
    /// </summary>
    /// <remarks>
    /// The client's writer is <c>PlacedDevice_SerializeAndSend</c> (<c>0x7315A8</c>) and its
    /// readers <c>0x734B10</c> (host) and <c>0x72E078</c> (peer).
    /// </remarks>
    Head = 0x00,

    /// <summary>
    /// The object's item, six bytes: <c>01</c>, the item, a byte that names the defuser on a
    /// bomb's removal and is <c>0x6c</c> on every trap record captured, the host's placement
    /// order (little-endian sixteen) and a value —
    /// the rounds of a dropped weapon, or the reason of a removal
    /// (<see cref="WorldObjectRemovalReason"/>).
    /// </summary>
    /// <remarks>
    /// The placement order is the host's: when its 12-entry device table is full it removes
    /// the device with the lowest order that is not a bomb, a base buster, a drum can or an
    /// ENVG (<c>0x7315A8</c>). A peer's own request carries whatever its buffer last held.
    /// </remarks>
    Item = 0x01,

    /// <summary>
    /// The object's position and facing, ten bytes: <c>02</c>, three signed little-endian
    /// sixteens (x and z in tenths, y in stage units), then three Euler angles of one byte
    /// each, the high byte of a sixteen-bit angle rounded (<c>(angle + 0x80) &gt;&gt; 8</c>,
    /// 1/256 of a turn). A device set down on the ground carries <c>00 &lt;yaw&gt; 00</c>.
    /// </summary>
    /// <remarks>Sent only by an event whose action is above 3 (<c>0x7315A8</c>).</remarks>
    Position = 0x02,

    /// <summary>
    /// The event's tail, nine bytes: <c>03</c>, a little-endian sixteen and six bytes the
    /// client copies from its device entry (<c>+0x46</c>–<c>+0x4D</c>) untouched. What the
    /// item reads from them is not traced.
    /// </summary>
    /// <remarks>Sent only by an event whose action is above 3, like <see cref="Position"/>.</remarks>
    Tail = 0x03,
}

/// <summary>
/// The event code in a world-object head: what happened to the object the record names.
/// </summary>
/// <remarks>
/// <para>
/// <b>The byte is two fields.</b> Its high three bits are the object's state and its low
/// five the action (<see cref="WorldObjectHeadUtils"/>); the client's host dispatches on the
/// action's low four bits (<c>0x7321C0</c>, actions 0–5, action 0 ignored from a peer).
/// The client's senders write action 1 for an update (<c>PlacedDevice_PublishUpdate</c>,
/// <c>0x735828</c>), 2 for a removal request (<c>PlacedDevice_PublishRemoved</c>,
/// <c>0x736318</c>) and 5 for a set-down (<c>0x735DC8</c>), and an action above 3 is
/// followed by the position and the tail. So <see cref="SetDown"/> is state 3 action 5,
/// <see cref="Removed"/> state 5 action 0 and <see cref="DeviceRemoved"/> state 5 action 5.
/// </para>
/// <para>
/// Read off the replay console's parser, which was measured over twelve replays
/// (<c>rpdt.js</c>, "objects <c>0x1250</c> ... and <c>0x125a</c>"), and off the console's
/// own drawing of the events, which reads the same codes over further replays
/// (<c>docs/analysis/replay-console/app.js</c>, <c>buildItemBoxes</c>).
/// </para>
/// <para>
/// <b>Which field carries the player depends on the event.</b> <see cref="Taken"/> names
/// its taker in the head's slot byte, <see cref="Dropped"/> packs its dropper into the
/// object id as <c>slot &lt;&lt; 3</c>, and <see cref="Removed"/> names its defuser in the
/// item record's second byte. A reader that looks for a slot in the same place on every
/// event reads the wrong player.
/// </para>
/// </remarks>
public enum WorldObjectEvent : byte
{
    /// <summary>
    /// A box set out afresh: its number is 1 or 2 and its item the stream's own. Each
    /// round opens with one per box, which is what tells a round's boxes from the filler.
    /// </summary>
    Placed = 0x74,

    /// <summary>
    /// A peer asking the host for an object lying in the world — an item box, a dropped
    /// item: state 3, action 3, the asker in the head's slot bits, followed by the item
    /// record. The host answers with <see cref="Taken"/>; until it does, the client does
    /// not pick the item up (<c>grabbing-items-and-objetives.pcapng</c>, 63.19 s and
    /// 378.73 s).
    /// </summary>
    TakeRequested = 0x63,

    /// <summary>
    /// A peer that has been given an object asking the host to take it out of the world:
    /// state 3, action 2, sent right after it reads <see cref="Taken"/>. The host answers
    /// with <see cref="Removed"/>.
    /// </summary>
    TakenRemovalRequested = 0x62,

    /// <summary>Picked up: the head's slot byte names the player who took it.</summary>
    Taken = 0x83,

    /// <summary>
    /// Let go where the carrier stood: the object id is the dropper's slot shifted left
    /// three, and the position record is his hip.
    /// </summary>
    Dropped = 0x64,

    /// <summary>
    /// A device put down where the player stood: a magazine trap, a planted bomb, a
    /// placed SOP destabilizer. The bomb's plant is within 3 s of the round's own plant
    /// flag in every recorded case.
    /// </summary>
    SetDown = 0x65,

    /// <summary>
    /// Gone, with the reason in the item record's fifth byte
    /// (<see cref="WorldObjectRemovalReason"/>). The bomb's own ending.
    /// </summary>
    Removed = 0xa0,

    /// <summary>
    /// A placed device gone, with the reason in the item record's fifth byte
    /// (<see cref="WorldObjectRemovalReason"/>). Measured over 395 replays, 123 traps in
    /// 25 of them: the record keeps the placer's object id and the device's number.
    /// </summary>
    DeviceRemoved = 0xa5,

    /// <summary>
    /// A peer asking the host to remove a device it owns: state 5, action 2, written by
    /// <c>PlacedDevice_PublishRemoved</c> (<c>0x736318</c>). Nine in the captures, every
    /// one from a peer.
    /// </summary>
    RemovalRequested = 0xa2,
}

/// <summary>
/// Reads the packed fields of a world-object head (<see cref="WorldObjectRecordType.Head"/>).
/// </summary>
public static class WorldObjectHeadUtils
{
    /// <summary>The slot value that names nobody in the head's actor field.</summary>
    public const byte NoSlot = 0x18;

    /// <summary>The object's state: the event byte's high three bits.</summary>
    /// <param name="eventByte">The head's second byte.</param>
    /// <returns>The state, 0–7.</returns>
    public static byte StateOf(byte eventByte) => (byte)(eventByte >> 5);

    /// <summary>The action: the event byte's low five bits.</summary>
    /// <param name="eventByte">The head's second byte.</param>
    /// <returns>The action, 0–31; the client dispatches on its low four bits.</returns>
    public static byte ActionOf(byte eventByte) => (byte)(eventByte & 0x1f);

    /// <summary>
    /// The slot that owns an object id: the id is <c>owner &lt;&lt; 11 | serial</c>, the
    /// serial an 11-bit counter of the owner's that skips zero (<c>0x735DC8</c>).
    /// </summary>
    /// <param name="head">The head's body.</param>
    /// <returns>The owner's slot.</returns>
    public static byte OwnerSlotOf(ReadOnlySpan<byte> head) => (byte)(head[3] >> 3);

    /// <summary>The slot acting on the object: the low five bits of the head's last sixteen.</summary>
    /// <param name="head">The head's body.</param>
    /// <returns>The slot, or <see cref="NoSlot"/> for nobody.</returns>
    public static byte ActorSlotOf(ReadOnlySpan<byte> head) => (byte)(head[4] & 0x1f);
}

/// <summary>
/// The reason a removal gives for an object's end, in its item record's fifth byte.
/// </summary>
/// <remarks>
/// <b>Both removal codes carry one, and each stream codes its own endings.</b> A bomb's
/// ending is <see cref="WorldObjectEvent.Removed"/>: <c>1</c> detonated 60.0 s after the
/// plant, <c>3</c> defused by the player named in the item record's second byte. A placed
/// device's is <see cref="WorldObjectEvent.DeviceRemoved"/>: <c>1</c> went off,
/// <c>3</c> destroyed — a player firing with his aim point on it in 26 of 42 measured
/// cases — and <c>0</c> taken away with no effect, either picked up or cleared a few
/// seconds after its owner's death. Measured over 395 replays for the devices, and over
/// the bomb's own records for the other.
/// </remarks>
public enum WorldObjectRemovalReason : byte
{
    /// <summary>Taken away with no effect, as a trap its owner or another player collects.</summary>
    TakenAway = 0x00,

    /// <summary>
    /// It went off: the bomb detonating after its fuse, or a trap whose hit lands in the
    /// same second and is credited to its owner.
    /// </summary>
    WentOff = 0x01,

    /// <summary>
    /// Destroyed by a player: the bomb's defuse, or a trap shot out or caught in a
    /// grenade. The item record's second byte names the defuser on a bomb and nobody on a
    /// trap — the record does not say who ended a device.
    /// </summary>
    Destroyed = 0x03,
}

/// <summary>
/// The item byte a world-object head or item record carries: which item the box holds, or
/// which device was placed.
/// </summary>
/// <remarks>
/// <para>
/// <b>These are not the game's item-pool indices.</b> The pool table the replay console
/// carries names other things at the same offsets — <c>BOOK</c> at <c>0x45</c>,
/// <c>CRITICAL KNIFE</c> at <c>0x71</c>, <c>KARAMBIT</c> at <c>0x8c</c> — so a reader must
/// not resolve a world-object item through it. Two entries do agree, the bomb at
/// <c>0x2e</c> and the base buster at <c>0x44</c>, which is why the table was mistaken
/// for the pool's in the first place.
/// </para>
/// <para>
/// What the rest name is measured from behaviour rather than from a name table: carriers
/// of <see cref="DrumCan"/> spend their time in the drum can's own motion states and
/// carriers of <see cref="ENVG"/> fight as normal, over 17 replays, and the magazine and
/// the destabilizer are named by their placement events
/// (<c>rpdt.js</c>, <c>app.js</c>). The client's own module for the boxes is
/// <c>object/itembox_mng.cc</c> and its online half <c>online/other/online_itembox.cc</c>
/// (<c>itemname</c>, <c>second_itemname</c>), both named in the native port's
/// strings — the table these bytes belong to.
/// </para>
/// <para>
/// <b>The four traps are the device stream's, and the port names them.</b> A claymore,
/// a sleeping claymore and the two C4 charges are set down and taken away by the same
/// two events the magazine uses (<see cref="WorldObjectEvent.SetDown"/> and
/// <see cref="WorldObjectEvent.DeviceRemoved"/>), measured over 395 replays with 123
/// traps in 25 of them by the replay console's <c>app.js</c> (<c>TRAP_ITEM</c>). The
/// native port carries the engine's own names for the four in <c>system.dll</c> —
/// <c>WP_BulClaymore</c>, <c>WP_BulSleepClaymore</c>, <c>WP_BulSleepC4</c> and
/// <c>bullet/claymore.cc</c>'s <c>BulletClaymoreGetPlaceNum</c> — which is a naming of
/// the item these bytes select rather than of the byte itself.
/// </para>
/// <para>
/// <b>A dropped weapon states the pool's own id.</b> <see cref="P90"/> is read from three
/// directions at once — the pool names <c>0x14</c> the P90, a player's weapon record carries
/// the same byte, and the drop's item record carries fifty rounds, the P90's magazine —
/// which is why a dropped object's item byte is the item's id where the two boxes' are not.
/// </para>
/// <para>
/// <b>One item of the object stream is carried and not named.</b>
/// <c>mgo2-started-on-game-round1</c> — the bench's largest capture — writes <c>0x7c</c> as
/// the item record of the client's own <c>0xc3</c>/<c>0xc2</c> head, and none of its four
/// trailing bytes fits a field the grammar reads. It stays out of this enum, because nothing
/// measured says what it is; the shape is in
/// <c>docs/protocol/RPDT_REPLAY_RECORDS.md</c>.
/// </para>
/// </remarks>
public enum WorldObjectItem : byte
{
    /// <summary>
    /// A P90 dropped by its carrier: <c>0x14</c>, the id the pool table and the player's own
    /// weapon record both give the weapon.
    /// </summary>
    /// <remarks>
    /// <b>Three readings agree.</b> The replay console's item table names <c>0x14</c> the P90;
    /// a player's weapon record carries the same byte (<c>00 14 00 00 0f</c> — item <c>0x14</c>,
    /// fifteen rounds); and the item record of the drop carries fifty in its fifth byte
    /// (<c>01 14 13 09 00 32</c>, then <c>01 14 13 00 00 32</c>), which is the P90's magazine,
    /// with the dropper's slot <c>0x13</c> in its second. <c>mgo2-started-on-game-round1</c>
    /// writes the whole family: the drop at t+1 205.906, the take at t+1 238.192 and the removal
    /// 0.13 s later. No other capture in the repository carries a dropped weapon.
    /// </remarks>
    P90 = 0x14,

    /// <summary>The bomb a Bomb round plays around; <c>0x2e</c>, and the pool agrees.</summary>
    TimeBomb = 0x2e,

    /// <summary>The SOP destabilizer Base's attackers plant; <c>0x44</c>, the pool's Base Buster.</summary>
    BaseBuster = 0x44,

    /// <summary>A claymore set down as a trap; measured over 395 replays by the console.</summary>
    Claymore = 0x40,

    /// <summary>The non-lethal claymore, a trap like <see cref="Claymore"/>.</summary>
    SleepingGasMine = 0x41,

    /// <summary>A C4 charge set down as a trap; the console's <c>TRAP_ITEM</c>.</summary>
    C4 = 0x42,

    /// <summary>The non-lethal C4, set down and removed like the other three.</summary>
    SleepingGasSatchel = 0x43,

    /// <summary>The magazine set down as a trap; the pool's <c>BOOK</c> slot.</summary>
    EmptyMagazine = 0x45,

    /// <summary>The drum can, a box a player hides in; <c>0x71</c>.</summary>
    DrumCan = 0x71,

    /// <summary>The ENVG, the small box of Team Sneaking's defenders; <c>0x8c</c>.</summary>
    ENVG = 0x8c,
}
