# MGO2 — UDP command reference

Every UDP message type and record shape this project has evidence for, one heading each,
with a best guess at what it does and how much that guess can be trusted. Two sources
carry the detail:

- **`UDP_P2P_PROTOCOL.md`** — the wire format, crypto, handshake and data phase.
- **`src/Shared/Constants/UdpCommandConstants.cs`** — the constants the gameplay server
  dispatches on today.

The recorded evidence is the five survival-match replays in `tools/replays/`. Walking each
one's recorded UDP block — records framed `type u16 LE | len u8 | flags u8 | body`, with the
`<u32> <u16>` run markers skipped — yields **78 records per replay, byte-for-byte identical
across all five matches on four maps**, carrying exactly **two type values**: `0x0102` (once)
and `0x1001` (77 times). The replay is the *host's* recorded outbound stream, so client-only
types (`0x1000`, `0x5000`, `0x5001`, `0x9001`) do not appear in it.

Confidence tags follow the protocol document: **[V]** verified in `MGO2.ELF` and/or a live
capture, **[I]** inferred, **[U]** unresolved.

---

## Frame message types

These are the values in the message header `type u16 LE | len u8 | flags2 u8 | body`, and the
bits that modify the frame header. The type word is `(id & 0xfff) | class-bits` in the
serializer (`FUN_00269860`), so `0x1000` is the *reliable class* and its low twelve bits an id.

### The type word — id plus class bits [V]

Read off the serializer `FUN_00269860` (`0x269860`..`0x269a2c`). It takes the low twelve bits
of the message record's first word as the **id**, and derives the remaining four bits from the
message record's flags byte at `+9` and from its length:

| source | type bit | note |
|---|---|---|
| `flags & 0x01` | `0x1000` | reliable class — also the base `0x1000 \| seq` acknowledgements use (`0x2698bc`) |
| `flags & 0x02` | `0x4000` | second class bit; with `0x1000` gives `0x5000` (`0x269a18`) |
| body length `> 0xff` | `0x2000` | long-length form (`0x2698e8`) |
| `flags & 0x20` | `0x8000` | LZSS-compressed content (`0x2699b4`) |

The **id** is the low twelve bits and the **class** is the top nibble. The two are independent:
the same id appears in more than one class (`0x1001` reliable, `0x9001` reliable+compressed,
`0x5001` reliable+`0x4000` are all id 1), and the same class carries more than one id
(`0x5000` is id 0 and `0x5001` is id 1).

**The class bits do not select a handler.** The receiver's per-message lookup masks them out
(`FUN_00269860`'s counterpart at `0x2614f8` compares `word & 0x7f00fff`, which leaves the low
twelve bits and drops bits 12-15), so `0x5000` and `0x5001` are two distinct messages rather
than a value and its sequence number. The class is delivery metadata — reliable, compressed,
long — and the id is the command. **[V]**

Consequences for the table below: read every type as `id | class`, not as one opaque number.

### `0x0102` — roster-format descriptor

**Guess: a descriptor of the roster record format that follows, not of the match.** **[I]**

Seen **once per replay**, at file offset `0x14`, the first framed record in the file:
`type 0x0102, len 0x10, flags 0x39`, then a 16-byte body. Thirteen of its sixteen bytes are
constant across five matches on four maps; the two that vary are the per-match words at `0x0c`
and `0x10`, and it carries no map id and no mode. Its body reads big-endian
`0x0007` and `0x0032`, exactly the version byte and roster base of the `0x1001` records that
follow — which is why it reads as a format descriptor rather than match data. It has **no
confirmed wire counterpart**: the map the joiner plays is learned over TCP, so this looks like
replay-file bookkeeping (or a real message whose role is unknown). Not implemented; sending
16 bytes of half-guessed structure is worse than sending none.

### `0x1000` — handshake [V]

**Guess: session handshake — the first datagram of a session, one per direction.** **[V]**

The 44-byte first datagram of the p2p channel (§4). Carries `peer_id` (the sender's own
character id), the `counter_base` seed, `module_magic` (`0x4d258ab7`), `ver`, `count`, and the
sender's own public/private endpoints. Both directions use it. The receiver validates
`module_magic`; the dialer additionally gates on `peer_id` against its stored peer descriptor.
Sent pre-keyed (chain key `0x87103c2f`, not validated by the receiver). Also the base of the
reliable class used for acknowledgements — see `0x1000 | seq` below.

### `0x1000 | seq` — acknowledgement entry [V]

**Guess: a reliable-frame acknowledgement of outbound frame sequence `seq`.** **[V]**

Type `0x1000 | (ackedSeq & 0xfff)`, `len 1`, `flags2` = the send attempt (starts at 1, escalates
per re-send), body `0x00`. Cumulative: one ack covers every frame up to the acknowledged
sequence. A host acks each newly observed inbound sequence exactly once, and never acks a frame
whose only content is ack entries (acks of acks are consumed, never answered). In the live
capture the joiner's 17-byte `05 00 | 01 10 | 01 01 00` frames are its acks of host seq 1.
Implemented in `DedicatedHostService.ackInbound()`.

### `0x1001` — player entry [V]

**Guess: the reliable profile record — one player's entry per record, the host's own among
them, re-sent until the room answers.** **[V]**

The only other type the recorded stream ever carries: 77 of the 78 records in every replay.
It is the *reliable-class id 1*. The host answers a joiner's profile with the whole room
roster, one `0x1001` per player, host first. Its body has **four distinct shapes**, below.
The same tag covers the joiner's one-byte acks in some captures, which is why the handler
parses the body before answering. Implemented by `RoomRecordHandler` /
`PlayerProfileRecordUtility`.

### `0x2000` — long-length class bit [V]

**Guess: a class bit on the type word, not a command — set when the message body exceeds a
single length byte.** **[V]**

The serializer writes `(id & 0xfff) | class-bits`; `0x2000` marks the long-length form. It
lives in the same u16 as the type, so it must be masked off before dispatch.

### `0x5000` — keep-alive, id 0 [V]

**Guess: an empty heartbeat; mirrored straight back.** **[V]**

`0x5000` is **id 0** in the `0x1000\|0x4000` class. `type 0x5000, len 0, flags2 0` — a 16-byte
frame carrying no body. The joiner emits these pre-keyed after each host reply (internal session
state 6). The recorded host's opening keep-alive is also **pre-keyed** — its tail digest verifies
with the bare constant `0x2b58de69`, not with `K ^ 0x2b58de69`. A fake-host trial found that a
keyed keep-alive stopped handshake re-dials, but a later live join reached the keyed phase and
still timed out in connect-FSM state 2. It therefore does not establish the state-8 promotion
condition. The current `AcceptHandshakeHandler` sends the two captured opening frames pre-keyed
and does not send an extra keyed keep-alive; the first keyed host response is the roster after a
valid client profile. See `P2P_CONNECT_FSM.md` §7 and `UDP_P2P_PROTOCOL.md` §6.1. A host that
marks its session established before sending the reply sends both opening frames keyed, and the
joiner drops them at the digest gate (`UDP_GAME_CAPTURE.md` §4). The joiner's keep-alive is read
and not answered by `PeerKeepAliveHandler`.

### `0x5001` — **[U]**; an earlier keep-alive reading is refuted by the live capture [V]

An earlier reading, taken from the binary's serializer, called `0x5001` a data-phase
keep-alive of id 1 and mirrored it back the way `0x5000` is mirrored. **A live capture
refutes the mirroring.** Over all 541 records of the type in one complete round:

- **The identifier never varies.** Every one is `0x5001`; the low twelve bits, which
  carry the id, are always `0x001`.
- **The fourth byte is a monotonic per-session counter**, climbing to 194 on the joiner and
  147 on the server over the round and never resetting. A keep-alive has nothing to count.
- **The body is always empty**, and the *server* sends 60 of them as well as answering
  them.

It is therefore registered as a recognised in-game control record
(`UdpCommandConstants.RosterHead`, handled by `InGameControlHandler`) and **not answered**,
and it is *sent* at the head of a roster run because the live host sends it there. What it
means is **[U]**. The class-bit reading itself — a type being `id | class`, so `0x5000`
and `0x5001` are two ids rather than a value and its sequence — is unaffected and stands.
See [`UDP_GAME_CAPTURE.md`](UDP_GAME_CAPTURE.md) §3 for the measurement.

### Record framing — two conventions on one wire [V]

**Corrected from a live dedicated-server game** (`docs/mgo2-game.pcapng`, written
up in `UDP_GAME_CAPTURE.md` §2). The `type u16 LE | len u8 | flags2 u8 | body` layout
below is **not the whole story**, and reading every record the session way desynchronises a
content region at its first in-game record.

| record | identifier | fourth byte is | `len` is |
| --- | --- | --- | --- |
| session record | `id >= 0x1000` | the message flags | the **body length** |
| in-game tick record | `id < 0x1000` | the **attribute class** | the **body length + 1** |

Both share the wire and the header shape; the identifier is what tells them apart. The
tick form is the one `tools/mgo2_replay_parser.js` already walks (*"`len` is
`data_len+1`"*), so the replay format and the live channel agree and the lobby section of
this file was the odd one out.

Measured over the capture's 19 018 digest-verified frames: reading every length as a body
length walks **291** to their last byte, reading every length as `data + 1` walks
**17 423**, and partitioning on the identifier walks **18 728**. The remaining **290**
carry a constant 8-byte trailer (`ff cf ff 0f 01 02 06 00` and 13 others) that no framing
rule accounts for — **unresolved**, see `UDP_GAME_CAPTURE.md` §2.

Implemented in `MessageCodecUtility.ReadBodyLength`, threshold
`UdpCommandConstants.TickRecordThreshold`.

### `0x8000` — LZSS compression marker [V]

**Guess: a bit in the frame header (not the type word) marking the content region as a raw
LZSS stream.** **[V]**

Set on the frame's `hdr` u16, not a message type. When set, `[2 .. len-0xa)` is a raw LZSS
stream with **no** wire message header; the `type | len | flags2 | body` messages materialize
only after decompression. Masked out of the seed by `hdr & 0x7fff`. The joiner's profile frame
arrives marked (`hdr 0x8001`).

**Measured over the bench: a message-level `0x8000` is not that marker.** It is rare and it
appears in both kinds of frame — `mgo2-game1` carries 211 of its 70 212 messages in
compressed frames with the bit set and 305 of its 78 290 in plain ones, `round1` 45 of 653
and 390 of 237 095, `started-on-briefing` 74 of 14 493 with no compressed frame at all. So
the bit inside a type word is the class bit the receiver masks
(`word & 0x7f00fff`), the one that makes `0x9001` of `0x1001` and `0x9a54` of `0x1a54`;
the frame's own marker is the `hdr` bit above and the two are written independently.
`PeerAcknowledgementUtils.PayloadClassBit` and `MatchRecordFramesUtils` name it as such.

### `0x1001` — join profile and player roster record [V]

**The joiner opens the exchange with its own player record.** The host also uses
this type for the joining players' entries in its roster answer. **[V]**

Live capture: the joiner's `type 0x1001` profile opens the exchange; the host's
own head entry is sent as `0x9001`, followed by joining-player entries under
`0x1001`. The handler registers the same profile parser for both tags. Do not
infer sender role from the record layout or assume `0x9001` is a join request.

---

## `0x1001` body shapes

Four shapes share the type. Counts are per replay; they are identical in all five.

### Roster entry — 12 per replay, bodies 77–93 bytes [V]

**Guess: one player's room entry — name and clan.** **[V]**

Body layout (§6.4), little-endian: byte `0x00 = 0x07`, and at `0x01` the record's **own
length less seven** — not a sub-type, as this line used to say; `UDP_GAME_CAPTURE.md`
§8.11 has the measurement, and it is what makes the value move with the name —
`0x04 = 0xe2 + roster index` (or a plain `0x00` for the host), and the same per-player
value at `0x05` and `0x07`. Those values match the member bytes in the `0x0261`/`0x0a61`
rules-roster-shaped records, making them likely opaque per-player handles **[I]**; their
allocation is unresolved. The **character id** is a u32 at `0x08`. The block from
`0x0b` to `0x42` is not decoded as a whole; it contains the two endpoint pairs copied
from the handshake at `0x13`–`0x1e`. At `0x43`, `0x03` marks a clan name; the character
name starts at `0x44` and is NUL-terminated, with the non-terminated clan name running
to the end of the record. The host's own entry is first at roster index `-1` and writes
`0x00` rather than `0xe2 - 1`; joining players fill `0`, `1`, `2`, … and are written
`0xe2`, `0xe3`, `0xe4`… The live capture supersedes the replay-derived `0x32 + index`
and secondary-index readings.

**Also corrected from the same capture**: `0x08` is a **u32 character id**, not a u16 value of
unresolved meaning, and the byte at `0x0a` is its high byte rather than a flag. Every one of
the fifteen player entries in the capture carries the same id at `0x08` for the same character,
including the entries a rejoin wrote at a different roster index under a different handle, and
carries. The twelve bytes at `0x13`–`0x1e` match that character's public/private handshake
endpoint pairs; the remainder of the per-player block is not decoded. The u32 character-id
interpretation is **[V]**; the handle interpretation is **[I]**. The endpoint bytes are
copied into the roster response.

### Roster close — 1 per roster run, body 7 bytes [V] — **implemented**

**Guess: a terminator for the roster run.** **[V]**

`type 0x1001, len 7, body 07 00 00 00 00 00 03` at `0x480`, immediately after the twelve
entries of the recorded match, and again in the live dedicated-server session
(`docs/protocol/UDP_GAME_CAPTURE.md` §4) closing a **two-entry** roster — so it is not
tied to a roster size. Establishes the end of the flat roster. Not otherwise decoded.

Sent by `RoomRecordHandler` as the last record of the run, to the joiner and to the
peers already in the room alike (`PlayerProfileRecordUtility.BuildRosterClose()`).

### Spawn-state — 48 per replay, 26-byte bodies [I]

**Guess: initial spawn state for players who have not spawned yet.** **[I]**

Forty-eight 26-byte records in runs of 4/6/2/2/2/4/10/4/2/… separated by `<u32> <u16>` markers
at `0x48b` onward. Only **two** distinct bodies alternate — `85 12 fe ff ff ff ff 00 …` and
`86 12 7f 7f 7f 7f 7f 07 …` — plus one variant differing in a single byte. The `fe`/`7f` and
`ff`/`07` runs read as a default-constructed bitfield between sentinels, hence "unspawned
player state". **Not implemented** — sending guessed structure would be worse than sending
none.

### The `07` record, field by field — and the kind byte at `0x03` [V]

Every body these two identifiers carry opens `07`, and the six bytes behind it are fixed:
the record's own length less seven, a zero, and a **kind** byte. The kind is what the four
shapes above never accounted for — `[0x03]` is `0x00` on a roster entry and on its close, and
`0x01`–`0x04` on the records that share the version byte without being entries at all. Read
over the fourteen captures on this repository's bench, on `0x1001` and `0x9001` only:

| `[0x03]` | lengths | records | what it is |
| --- | --- | --- | --- |
| `0x00` | 7, 9, 57, 61–67, 78–83 | 156 + 257 + 29 | the roster entry (156), its close (257), a name-less entry (10 of the entries), a nine-byte shape (29) |
| `0x01` | 54 | 39 | four eight-byte items behind a count of four, which is kind `0x02`'s tail two bytes further down — **[U]** what the items state |
| `0x02` | 20, 52 | 138, 28 | a box: an eight-byte header, a count, then that many eight-byte corners |
| `0x03` | 22, 29 | 41, 2 | a tag byte, a six-byte triple written twice, and a sixteen-bit tail |
| `0x04` | 9, 25 | 13, 142 | one spawn point per slot, and a marker for a slot whose point the host does not write |

**The seven-byte header, shared by all five shapes.** Little-endian:

| offset | size | field |
| --- | --- | --- |
| `0x00` | 1 | `0x07`, the record version |
| `0x01` | 1 | the payload's length, `L - 7` — on all 156 entries and on 390 of the 403 kind-`0x01`…`0x04` records; the thirteen nine-byte records of kind `0x04` write `0x00`, as the twenty-nine of kind `0x00` do |
| `0x02` | 1 | `0x00` in every record here |
| `0x03` | 1 | the kind |
| `0x04` | 1 | the record's index within its kind: the roster index on an entry, `0`, `1`, `2`… on the others |
| `0x05` | 1 | the slot in the host's 24-entry player table: the entry's and kind `0x04`'s; `0x00` on kinds `0x01`–`0x03`, and equal to the index on the nine-byte kind-`0x00` shape |
| `0x06` | 1 | `0x00` on the entry and on kinds `0x01`–`0x03`, `0x01` on the nine-byte shape, `0x03` on the close |
| `0x07`– | | the payload, which is what every offset table below indexes |

**What the client does with those six bytes.** The key-`07` dispatcher consumes `+0` (it is
the key itself) and the handler `0x282D80` then reads the rest with the cursor reader in the
order `2, 1, 2, 1`, stopping at `+0x07`: **`+3` (the kind) indexes a node table** on the
stream's own stage object, `+4`–`+5` is the word it passes on, and **`+6` is the branch
key** — `0` calls that node's first virtual slot with the cursor now standing on the payload
at `0x07`, `1` sets a flag and walks a list at `0x80` of the object matching `(+3, u16)` of
that list's nodes, `2` walks it alone, and `3` clears a flag and consumes nothing. That is
why `+6` reads `0x00` on the entry and on kinds `0x01`–`0x03`, `0x01` on the nine-byte
shape and `0x03` on the roster close. The roster entry is the shape that carries a name and
is read by the replay console as well; the kinds below reach the client only through their
node. The trace, the registry entry and the branch byte are in
`docs/analysis/roster-record-kinds.md`.

**A roster entry, long layout — 61 records here, and the 79/83-byte form §4 measured.**
Little-endian, and `L` is the body's length:

| offset | size | field |
| --- | --- | --- |
| `0x00` | 1 | `0x07`, the record version |
| `0x01` | 1 | `L - 7` — the record's own length, which is why it moves with the name |
| `0x02` | 1 | `0x00` |
| `0x03` | 1 | kind: `0x00` |
| `0x04` | 1 | roster index: `0x00` for the host; otherwise a per-session base plus the index (`0xe2`… in `mgo2-game1`, `0x01`…) |
| `0x05` | 1 | slot in the host's 24-entry player table |
| `0x06` | 1 | `0x00` |
| `0x07` | 1 | the same slot as `0x05` |
| `0x08` | 4 | character id |
| `0x0c` | 1 | `0x01` on all 28 records whose `0x04` is `0x00` and `0x00` on the other 124 **[U]** |
| `0x0d` | 1 | `0x02` wherever `0x0c` is `0x01`, `0x00` elsewhere — it moves with it and with nothing else **[U]** |
| `0x0e`–`0x0f` | 2 | `0x00` |
| `0x10` | 1 | `0x01` on the 18 named host entries and on 10 player records, `0x02` in 63, `0x00` in 61 — the 51 `BOT-xx` entries and the 10 name-less ones; **[U]**, below |
| `0x11` | 1 | `0x00` |
| `0x12` | 1 | **the number of endpoint pairs that follow**: `0x02` in all 65 long entries, `0x00` in all 91 short ones **[I]** |
| `0x13`–`0x18` | 6 | first pair: four address octets, then its port little-endian |
| `0x19`–`0x1e` | 6 | second pair, the same shape |
| `0x1f` | 2 | clan id, `0x0000` in 153 of the 156, `0x2284` on the two records whose clan is `gta6`, and `0x04cb` on one **[I]** — `rpdt.js`'s `clanId` |
| `0x21`–`0x42` | 34 | `0x00` in every record here |
| `0x43` | 1 | `0x03` when a clan name follows, `0x00` when none does |
| `0x44` | var | the character name, NUL-terminated, then the clan name to the end |

**The short layout is the same record with no endpoint pair.** `[0x12]` is `0x00`, no pair
follows, and every offset from `0x13` moves down twelve: clan id at `0x13`, the thirty-four
zeros at `0x15`–`0x36`, the marker at `0x37` and the name at `0x38`. That is why the short
entries are 57–67 bytes and the long ones 78–83, and it is the same twelve bytes either way —
so `[0x12]` is the field that decides which layout a record is, not a constant.

**What `0x10` is not.** It is not the player's side: the `0b` loadout record carries a team
byte at `0x02` (`UDP_SETTINGS_PAYLOAD.md`), and that byte is `0x02` for every slot in each of
the ten captures that hold both records, while `0x10` reads `0x01` on the host's own slot and
on `Libertine`'s beside it. It is not the layout either — both layouts carry all three values.
What it does line up with is the kind of entry: **`0x00` on all ten name-less 57-byte records
and on all 51 `BOT-01`…`BOT-11` entries**, `0x01` on the host and on ten records of three
players, `0x02` on the other 63. Nothing in the captures names the distinction; **[U]**.

**Where LEVEL and GRADE are not — measured 2026-11-08, and still open.** The client's
vocabulary for the two figures is its own: every map's `scenerio.gcx` carries `LEVEL`
and `GRADE` beside the room's labels (`n003a` strings 18970/18974, `lobby` 14226/14230),
with `"%s's grade is now %d."` spelling grade as a number. Neither figure is in this
record, and three scans say so on the two captures that carry known levels
(`pcapng1`, whose room screen lists OFF_PAKO 14, pink_panty 15, Oreia Seca 10,
keﬁn nero 12, fargraven2 10 and ten `BOT-` entries):

* **`0x10` is not either of them.** Read against those names it is `0x00` on every
  `BOT-` entry and on `OFF_PAKO`, `pink_panty`, `Oreia Seca` and `fargraven2`, and
  `0x02` on keﬁn nero — so it does not follow the level (10 and 15 both appear on `0x00`).
* **no per-player `0x1001` body carries a level or an experience total.** Tested against
  fifteen slots at once, which is sharper than any one player: the 15:58:44 room screen
  gives a level for every player in the room, bots included — OFF_PAKO 14, pink_panty 15,
  Oreia Seca 10, kefin nero 12, fargraven2 10, BOT-01/02/05/07/08/09/10 14, BOT-03/04/06 13
  — and the roster entries map each name to its slot, so every `0b <slot>` state transfer
  and every kind-`0x04` spawn record is that slot's. Over every offset of those bodies at
  one, two and four bytes and both endiannesses, for the level itself and for any total
  whose level-by-`LevelUtils` is that level, **the best any single offset managed was two of
  the fifteen slots** — a coincidence, not a field. The bodies are visibly indifferent to the figure besides: slots `0x0d` and
  `0x16` are both level 14 yet differ at `[0x04]` (`00` against `0c`), which is the roster
  index. A scan of every `0x1001` body of `pcapng2` for `20750` returns nothing either. (The
  stage kinds `0x01`–`0x03` name no player slot, so a per-player figure could not be in
  them by construction; `0x01`'s geometry is the subject of §2 above.)
* **the round-result screen's EXP column is `0000` for every player** in both captures,
  which is what a host that states no experience writes, so a zero there cannot be told
  from a field the host never fills.

What would settle it: a capture of a room where one joiner's level is read off the
screen and their join records are the only ones that differ — or the briefing HUD's
reader in `system.dll` (`h_mgo2_briefing.cc`), which names the `PL_NET_PLAYER` member
it formats and therefore the wire byte that fills it.

**Two more scans have since narrowed it, and neither locates it.** A **byte-level**
pass over the same records, which the earlier 16/32-bit experience scan did not cover:
no offset carries a slot's level, or that level ± 1, consistently across the five known
slots. The only offsets that matched were the records' own headers — the `0b` of a
settings body read as level 10 + 1, and the `07`/`04` of the roster header — which is
what a coincidence looks like and not a field. And the **two channels disagree about
one character**: this server's lobby channel (TCP) reports a character at **level 12**
while the same character's gameplay briefing shows **level 10**. That difference is the
sharpest discriminator the search has, because the two levels sit one threshold apart
(level 12 begins at 2 200 experience, level 10 at 1 450 in `LevelUtils.Thresholds`), so
a candidate byte is the right one only if it reads `10` where the room's character
reads `12` — and the gameplay server sends no experience at all, so the figure is either
a level byte the host never writes or a value the client derives from one it does.

**A live experiment has moved the figure into the settings body, and narrowed it to a handful
of bytes.** On 2026-11-09 the gameplay server began writing the sixty-one- to ninety-one-byte
per-player settings body its rooms lacked (`PlayerGearBodiesUtils`), built from the recorded
body of slot `0x0e` of `pcapng1` as its template. The client's briefing then showed this
host's own character at **level 14 instead of 10** — so the level is read from that body, and
not from the roster entry, the `0b <slot>` state transfer or the kind-`0x04` spawn record the
scans above covered.

**What the builder writes, and therefore what the level cannot be in.** It writes exactly two
things: the slot at `0x01`, and the appearance block — the body's trailing twenty-three bytes,
`0x2f`–`0x45` of the seventy-byte template. Every other byte is the recorded slot `0x0e`'s.
So the level is one of the recorded bytes, and it is not any byte that is **constant across
the fourteen captured bodies** of this family: `0x05`, `0x06`, `0x09`, `0x0d`, `0x0e`, `0x10`,
`0x11`, `0x14`, `0x16`. A constant cannot carry a per-player figure. Nor can offsets past
`0x22` be compared between bodies by absolute position at all, because the block starts
twenty-three bytes from each end and the bodies run 61 to 91 bytes long — only `0x02`–`0x22`
is the same field in every one of them. Within that run the per-body varying bytes are
`0x02`–`0x04`, `0x07`, `0x08`, `0x0a`–`0x0c`, `0x0f`, `0x12`, `0x13`, `0x15`, `0x17`–`0x22`.

**The sharpest suspect is the two bytes immediately before the appearance block** (`0x2d` and
`0x2e` of the template, `-26` and `-25` from the body's end: the `0xff` closes the region and
the pair follows it). That pair is per player, and it is the field the older fifty-byte body
filled from the recorded host's own template — the version that showed level 10 — while this
body fills it from slot `0x0e`'s. Over the fourteen bodies the pair's second byte runs `05`
to `08`: `05` on slot `0x03`, `06` on `0x05`, `07` on `0x04`, `0x08`, `0x09`, `0x0b`, `0x0e`,
`0x13`, `0x14`, `0x15` and `0x16`, and `08` on `0x02`, `0x0f` and `0x17`.
Read as `ceil(level / 2)` it fits every figure known from a screen: the host's own body
carries `05` where its briefing showed 10, and slot `0x0e`'s carries `07` where this host's
briefing showed 14. Half a level per unit also explains why the sample holds only four
distinct values for fourteen players, whose stated levels are 10, 12, 13, 14 and 15: those map
onto `05`, `06`, `07`, `07` and `08`, which is exactly the set the bodies carry. **This is a lead, not a field**: two
levels share one byte, so it cannot be the figure itself, nothing in the captures names the
pair's first byte, and the name-to-slot map the sample rests on is read out of the entries'
name field and did not agree between two readings of `pcapng1`. What would settle it: one
client at two levels in different halves (10 and 15, say) with only these bodies differing, or
the briefing HUD's reader in `system.dll`.

**The gameplay server now writes it.** `PlayerGearBodiesUtils.Build` takes each player's own
level — the characters domain's `LevelUtils.CalculateLevel` over the character's experience,
the derivation the lobby screens use — and writes its half at `LevelByteFromEnd`, twenty-four
bytes back from the body's end. That is the first field of the level search that two screens
predict at once, and it is what makes the host's own character show 10 while the room's own
level for each bot comes from that bot's row. Two things remain unmeasured: what the client
does with an **odd** level, which this byte cannot state (it is written rounded down), and what
the pair's first byte is.

**Settled 2026-12-08: the pair is a little-endian sixteen-bit experience, not half a level.**
The first byte is the low half. Over `pcapng1`, `pcapng2` and `pcapng3` the pair reads 1289
to 4360 across the players, which is the range of real characters, and the working host
copies it straight from the joiner's own 140-byte join request, whose bytes `0x01`–`0x02`
(and again `0x03`–`0x04`) carry the same figure: `02 78 05 78 05 …` in, `… 78 05 <appearance>`
out, 1400 both times, in all three captures that hold that joiner. Reading the pair as
experience also accounts for the *two channels disagreeing*: the briefing's level comes from
the figure the client puts in its join request, not from the lobby's. Writing half a level into
the high byte alone left the template's low byte under it — a figure that matched neither
— so a joiner showed at a level other than its own. The server now writes the join request's
figure at `ExperienceOffsetFromEnd` (twenty-five from the end, two bytes), falling back to the
character row's experience for the host's own character and a peer that states none.

**The client's own reading agrees (Ghidra, 2026-12-08).** The pair is field 158 of the slot
state: offset `+300`, two bytes, in the descriptor table at `0x01229DA6`. The briefing's
LEVEL column calls `P2P_GetSlotLevel` (`0x00B175A0`), which reads that field from slot
state `slot + 1` and passes it to `Level_FromExperience` (`0x0075DF20`). That function walks
the 64-entry threshold table `Gcl_NewHeadUpDisplay` fills from its script's `-r` option and
returns the count of thresholds at or below the figure: the walk and the table `LevelUtils`
carries. `Level_ExperienceAtLevel` (`0x0075DF88`) is the inverse, and `P2P_GetLocalLevel`
(`0x00B1E710`) is the local player's copy of the same read. The first live test after this
change still showed a joiner stated at 1800 as level 15 rather than 12. The loadout records
that test wrote held 1800 at this offset, and no capture of it exists yet, so the source of
the 15 is still open.

**The static lookup stops at the image boundary, and at two stale addresses.** The
binary is not in question: `MGO2.ELF` is the file this document was read from, and its
own anchor says so — `4d 25 8a b7` (`module_magic`) at vaddr `0x0122a5cc`, exactly where
§“Wire verification against `MGO2.ELF`” below records it, with text `0x10000`–`0x118e347`
and `.data` from `0x1190000`, the LOAD layout `docs/BUILD_1_36.md` states. Two different
things stop the level table being read from it:

* **The table has no bytes in the file.** `docs/AUTOMATCH.md` puts the 128-entry array in
  `.bss` at `0x1659D24`, past the last file-backed section (`0x12a9fff`). The `.bss`
  section that contains it (`0x12aca00`–`0x191ad37`) is uninitialised, so a Ghidra read
  answers *not accessible* rather than zeros, no relocation and no reference to
  `0x1659D24` exists anywhere in the image, and neither the address nor its neighbours
  appear as data. “Zero at load” is literal: the contents exist only in a running
  console, after the stage script's `-r` payload fills them, so no copy of the ELF can
  show the mapping however it is read.
* **The walker's own addresses do not resolve here.** `0x6F9260` in this image is
  `lhz r0,0x20(r29)` / `mulli r0,r0,0x32` / `stw r0,0x15e0(r31)` — an object's timer, not
  a threshold walk — and `0x1031584`, the GCX registration hash `0x00D3656D` AUTOMATCH
  cites, holds instructions (`38812ab4 \u2026`). Those two are stale the way `0xD78CC8` was
  for the Channel B dispatcher, which this document re-derived at `0xF4A248`; a figure
  read through them has to be re-derived the same way before it is used.

**The nine-byte body is a fifth shape, not an entry.** `07 00 00 00 02 02 01 00 01` carries
length byte `0x00` and no name, so it satisfies neither layout's minimum; 29 records of kind
`0x00` here, and 13 of kind `0x04`. Its seven-byte header is followed by the constant `00 01`
whatever the kind, and it names a player in the two bytes before that: `kind | index | slot`.
On kind `0x00` the index and the slot are the same byte (`03 03`, `04 04`, `06 06`…); on kind
`0x04` they differ (`01 03`, `02 04`, `00 0f`), and slots the same capture also writes with
a 25-byte body. The reading that it is a player the host names without a payload is **[I]**.

### Kinds `0x01`–`0x04`: what the host writes beside the roster

**Not entries, and not the joiner's.** These travel the other way from the roster: **host to
joiner**. Every one of the 403 records here was written by a host endpoint to the joining
client's `5730`; none travels the other way in any capture. 166 datagrams carry one across
the fourteen captures, and in 146 of those the team and occupancy arrays precede them and
the roster close follows. They repeat every two to two and a half seconds while the state
holds, and the same burst is written two or three times before the next.

They are read out of the captures whose two handshakes are both present, so the frame key is
recoverable — the session key, and for the hosts that digest with the constant instead, the
fallback in `udp_frame.decode_frame`; a frame that verifies under neither is dropped rather
than read.

**Kind `0x04` — a spawn point, one record per slot. [I]**

The strongest of the four. A burst carries one 25-byte record per player (four, five, six or
eight of them, never two naming the same slot), and the payload reads:

| offset | size | field |
| --- | --- | --- |
| `0x07` | 1 | the slot, repeated |
| `0x08` | 1 | the slot, repeated — `0x05`, `0x07` and `0x08` are the same byte in 136 of the 142 records |
| `0x09` | 1 | this player's place in the group: `0` in 67 records, `1` in 46, `2` in 19, `3` in 6, `4` in 2, and `0x16` on the last two |
| `0x0a` | 2 | heading, a signed sixteen-bit turn: `0x0000` in 30 records, `0x3fff` in 32, `0xc001` in 27, `0x5fff` in 19, and values between |
| `0x0c` | 4 | x, signed |
| `0x10` | 4 | y, signed — the ground height, 625, 656, 800, 5925 across a map |
| `0x14` | 4 | z, signed |
| `0x18` | 1 | `0x00` in 139 of the 142 |

`mgo2-game-joined-when-red-team-then-briefing` t+134.92 is the clearest: six slots, three at
`x` −37500, −36000, −34500 with `y` 656, 496, 302 and `z` −5000, and three at `x` 43000,
44500, 46000 with `y` 625 and `z` −500, the two groups facing `0x3fff` and `0xc001`. Two
spawn lines a round apart, the height tracking the ground under each of the three points.
How many units a count is, the captures do not say; the three are read as a point **[I]**,
and that they are three signed thirty-twos, that the fourth byte is the slot and that each
slot appears once are **[V]**. **That point is the respawn point and `0x0a` its
direction — [V].** The client's setter in the native port, `PL_NetSetRespawn`
(`0x1026eaa0`), stores exactly this pair: it copies the 16 bytes at its position pointer
into `player+0x830` (`movups`/`movaps`) and its `u16` argument into `player+0x840`, then
sets a presence byte at `+0x842`. Called without a position it asks the supervisor for one
with the team at `player+0x1` (`0x101abab0(team, &u16, &position)`), which is the sibling of
the routine `SV_GetInitialPosDir` calls — and that one adds **800.0** to the `y` before it
publishes (`addsd` of `0x10a53f0`). A client uses this point for its first spawn only and
draws its later ones itself (`SpawnPoints_ChooseRespawn`, `0x759BD0`). So the `u16` here is the direction, the three integers
the position, and `y` carries the floor plus that lift
(`docs/analysis/roster-record-kinds.md` §7).

The three integers also say which side of a stage a player is put on, and a room
of one is told only the side it spawns on: `working-server-4-sessions` t+8.643 is
eight entries on one Blood Bath room, four at heading `0000` with `x` 20750, `y`
800, `z` -23750 and four at heading `5fff`–`7ffe` with `x` -23750, `y` 800, `z`
20750, while `briefing-then-solo-game` t+148.490 carries one of the second kind.
Which markers a rule and side use is in `docs/analysis/gameplay-data-functions.md` §4
(`MapSpawnUtils`), and §76 of
`docs/analysis/join-stall-after-mode2.md` is the correction to an earlier reading
that took the high halves of `x` and `z` for a side's flag.

**Kind `0x03` — an objective point, its task, and a sixteen-bit tail.** 41 records of 22
bytes and 2 of 29. `[0x07]` is `(task << 4) | index` and `[0x04]` the index alone; the six
bytes at `0x08`–`0x0d` are written again at `0x0e`–`0x13`; and a sixteen-bit value closes
the record (`0x00fd`, `0x0012`, `0x0002`). The six are three signed sixteen-bit values,
**[V]** — the mirror the recording showed (`-2500, 916, 1800` and `2500, 900, -1800`) is
Race's two targets, not one point stated twice. The 29-byte form is the same tag and the
same triple with seven more bytes behind it, and only two of those exist.

**The point is the stage's own target, and the task byte says what kind of target.**
Every measured body matches the prop its stage's script hands the target placement: Blood
Bath's Capture pair is `PRP_RUGBY_TGT_01/02`, Tomb of Tubes' Bomb body is
`PRP_TGT_BOMB`, Blood Bath's Sneaking Capture body `PRP_SCAP_TGT_00` and its Race pair
`PRP_TRACE_TGT_A/B`. The wire is the stage's `x` and `z` ÷ 10 with `y` lifted 900 —
`(900, 900, -706)` is `(9000, 0.83, -7062.5)` — and the task byte is `0` Capture, `4`
Bomb, `5` Sneaking Capture, `6` Race, with `1` Rescue and `2` Team Sneaking inferred from
that ladder. **A rule that places no target is written no kind-`0x03` record at all**:
Deathmatch, Team Deathmatch, Base, Sneaking and Stealth Deathmatch have none, and sending
the recorded pair in one of them is how KEROTAN and GA-KO reached Team Deathmatch.
`docs/analysis/custom-points.md` is the whole of it: §2 the four captures, §3 the
conversion, §4 the per-rule proc and props, §5 the per-stage table.

**Kind `0x02` — a box.** 134 records of 20 bytes and 28 of 52, and the two lengths are the
same record with a count of nought and of four:

| offset | size | field |
| --- | --- | --- |
| `0x07` | 1 | the index, or its complement — it and `0x04` differ on which of the two is set, per capture |
| `0x08` | 1 | `0x02` on the 20-byte form, `0x03` on the 52-byte one |
| `0x09`–`0x10` | 8 | a header, unread — `cc 5b 00 00 00 00 89 7e` is its commonest value |
| `0x11`–`0x13` | 3 | the count, little-endian: `00 00 00` on every 20-byte record, `00 00 04` on every 52-byte one |
| `0x14` | 8 × count | that many eight-byte tuples |

The four tuples of a 52-byte record are **the corners of an axis-aligned box**, and that is
what fixes the reading: read as four signed sixteen-bit values they take two distinct values
in the first and third positions and the full 2 × 2 product of them, with the second position
constant and the fourth within a few counts of itself — `(22500, 0, 12288, 32385)`,
`(22500, 0, 28672, 32416)`, `(24500, 0, 12288, 32385)`, `(24500, 0, 28672, 32416)` in one,
and the negatives of that in another. **[I]**, and the count is what the length agrees with in
all 166 — while 22 of the 28 corner records fit the two-by-two pattern, the other six
carrying four corners that do not.

**Kind `0x01` — four items behind a quad, and kind `0x02`'s tail two bytes down.** 39
records, all 54 bytes, and only seven distinct bodies across five captures
(`mgo2-game1`, `mgo2-game3`, `mgo2-started-briefing-then-solo-game`,
`mgo2-joined-game-in-progress-last-round`, `myserver24`). Read as a frame it is complete:

| offset | size | field |
| --- | --- | --- |
| `0x04` | 1 | index: `0`, `1`, `2` measured, and never higher — the recorded room's stage carries a pair at `0` and `1`, and `joined-game-in-progress` a third at `2` |
| `0x05`–`0x06` | 2 | `0x00` in all 39 |
| `0x07` | 1 | the index again, equal to `0x04` in all 39 |
| `0x08` | 1 | `0x26` in all 39, which is the byte that tells the kind apart from `0x02`'s `[0x08]` |
| `0x09` | 1 | variant: `0x01` in 26 records, `0x03` in 6, `0x00` in 7 — the four changed copies of `mgo2-game1`'s pair and the three of `joined-game-in-progress`'s index `1` |
| `0x0a` | 1 | `0x00` in 36 records, `0xc1` in the three of that same index `1` body |
| `0x0b`–`0x12` | 8 | a **quad of four signed sixteens**, the record's own |
| `0x13`–`0x15` | 3 | `00 00 04` — the number of items behind it, in all 39 |
| `0x16`–`0x35` | 8 × 4 | four items, each four signed sixteens |

**The tail is kind `0x02`'s, moved two bytes down.** The 52-byte `0x02` body carries its
quad at `0x09`–`0x10`, its `00 00 04` at `0x11`–`0x13` and its 32 bytes at `0x14`; this one
carries the same three pieces at `0x0b`, `0x13` and `0x16` — the same eight, three and
thirty-two bytes at the same spacing, two bytes further down — with a byte and a zero at
`0x09`–`0x0a` in front of the quad, and `0x26` at `0x08` where the other writes its
`0x02`/`0x03`. So the difference is one type byte and two bytes before the list, not two
unrelated records that happen to start alike.

**The items are not a box's corners.** On the 32 bytes, kind `0x02`'s four corners take the
2 × 2 product of two of their four positions in **22 of the 28** corner records, which is
what reads them as a box. None of this kind's **seven** bodies does that with any pair of
positions: the four items are four independent entries, `(-18750, -3041, 22529, 32045)`,
`(-28000, -2945, 12289, 32135)`, `(-28125, 30495, 12289, 32177)` and
`(-27750, 2751, -2046, 32060)` in `mgo2-game1`'s index `0`, where no pair of positions
holds two values between them. In two of the seven bodies the items do repeat the quad's
second word — `8031` in `joined-game-in-progress`'s index `0` and `-12608` in its index
`1`, in all four items of each — so the quad and the items do share a field there; in the
other five they share nothing.

**What the records are, and what is left [U].** They are a stage's, not a session's: the
pair `mgo2-game1` writes at indices `0` and `1` is byte for byte the pair
`mgo2-started-briefing-then-solo-game` writes — two sessions with no client in common —
and `myserver24`'s run writes the same bytes because this host copies the recorded pair.
The one live change is `[0x09]` moving `0x01` → `0x00` in `mgo2-game1` at t+765.794, with
the two copies written after it carrying `0x00`; nothing else in the 39 records has ever
differed from its body. The quad's words are not coordinates in the kind-`0x04` sense —
`11500`, `14464`, `-32767` and `437` in that same body — and no reading of the four items
fixes them to a point, a box or a pair of points. **The frame is [V]; what a stage is
saying here is [U].** A capture of a room on a stage other than `mgo2-game1`'s (the
`mgo2-game2` room writes the 22-byte record and no entries) or the client's own parser for
this kind is what would settle it.

### Loadout — 16 per replay, bodies 25–161 bytes [U]

**Superseded.** The record is decoded in `UDP_SETTINGS_PAYLOAD.md`: it is the
replay console's `TYPE_SETTINGS` — the host's rotation record, each player's
appearance and skills, and the 24/25-byte settings header a player is announced
with. The reading below is kept for provenance.

**Guess: a per-thing loadout record, not per-player.** **[U]**

Sixteen records from `0xa88` to `0xe5e` whose bodies all begin `0b <id>`, with `id` running
`0, 1, 6, 7, 8, … 24, 24` and lengths 161, 50, 54, … The 161-byte one lists many items; the
25-byte ones almost nothing. The ids are **not** the twelve roster slots, which is what reads
as per-thing rather than per-player. A cross-sample constant `45 2f 57 39 67 68` ("E/W9gh")
from a live join request occurs once in the whole replay, inside the `0b 01` record, so this
run shares a fixed template with the live request body. **Not implemented.**

---

## Gameplay record classes (recorded tick stream)

After the opening block the replay switches to the recorded data-phase stream, organised in
ticks. Each record there is `{id u16 LE, len u8, class u8, data}` — the same 4-byte field
*order* as a wire message header, but `len` counts the class byte (`len = data + 1`), where the
wire header's `len` is the body length. The low byte of `id` is `0x75 + 10*slot + OFF[class]`,
so it identifies a **player slot**, not a command id.

**No message-type record above carries health or position — both live only here.** Health is
the `class 0x03` family, position the `class 0x02` family; slot 0 is `0x0076` / `0x0077`,
slot 1 `0x0080` / `0x0081`, and so on (`0x75 + 10*slot + 1` / `+ 2`). The replay is **not a raw
capture** (it has no handshakes, `module_magic` or IP/port pairs) and the protocol document
scopes the UDP record shape to the opening block only, so whether these records go on the wire
verbatim is not established. Class meanings are from `tools/mgo2_replay_parser.js`.

| class | name | data | guess | tag |
| --- | --- | --- | --- | --- |
| `0x01` | state | 3 bytes (`00 ff 00` alive), 9 bytes (aim/fire) | alive/dead state; the 9-byte form is an aim/fire update (used to infer attackers) | [V] |
| `0x02` | transform | 16/17/18/32/38/44 bytes | world position (compressed 3×i16 z/y/x at ×10, verified <1 unit), body yaw, and in the 32/38/44 forms a second camera/aim yaw | [V] |
| `0x03` | vitals | 2 bytes | `{HP, STAMINA}`, each 0..250; HP drops are hits, HP→0 is a kill; stamina depletes and regenerates | [V] |
| `0x04` | ? | 5 bytes | unknown; per-player and often all-zero at spawn, so not health or position | [U] |
| `0x05` | ? | 6 bytes | three i16 values; its first component also splits by team at spawn, so it reads as a **direction/velocity vector** rather than position | [I] |
| `0x06` | ? | 1–2 bytes | unknown | [U] |
| `0x07` | ? | — | observed in the replays but not labelled by the parser | [U] |
| `0x08` | rare event | 13 bytes | rare match event | [I] |

**The live capture confirms this record rather than the replay.** `id 0x0080` (and
`0x0880` for a second player) carries the same two bytes under attribute class `3`, 3 269
times in one round in seven distinct bodies: `fa fa` 2 893 times, `00 fa` 316 times, and the
ladder `46 7f c2 a0 0e` in between. Health is 250 when untouched and 0 when dead, with three
deaths and three restores over the round, and stamina read 250 in every record. See
`UDP_GAME_CAPTURE.md` §5 and `PlayerVitalsRecordUtility`. **[V]**

**The live capture places the position record as well as the replay.** Attribute class
`2`, one identifier above the same character's health record (`0x0080` health,
`0x0081` position). Three signed coordinates, `z y x`, each at a tenth of a world
unit, at offsets that move with the record's length: `6/8/10` in the 16-byte
walking form, `22/24/26` in the 32-byte form, `28/30/32` in the 38-byte one. The
32-byte form also carries the position in single precision at offset 8, which is
what fixes the scale at ten — the compressed `x` and `z` land within 10 units of
it. **`y` does not agree with that copy and stays [U].** The 44-byte form is
[U]: nothing in it lands on any player's path. **Bit 1 of the first byte is
death** — 390 records set it, all of them a character whose health was zero, and
all of them the 32-byte form. A dead character reappears near its own spawn point
2–7 s later. See `UDP_GAME_CAPTURE.md` §5 and `PlayerPositionRecordUtility`.
**[V]** on the coordinates, the scale and the death bit.

**Both are dispatched and logged** (`PlayerVitalsHandler` on `0x0080` / `0x0880`,
`PlayerPositionHandler` on the six measured position identifiers). Each record is
logged at debug and a death or a revive again at information, and neither is
answered — the capture has the host reading these and writing none. The 44-byte
position form has no position to report, so it is logged with its bytes.

The **attacker is never on the wire**: the vitals record names the victim only, and no field
co-varies with an HP drop, so a candidate attacker is inferred from an `0x01 len 10` aim/fire
record in the same tick.

### How health and position were pinned from the data

Tracking each class per player slot across the tick stream and watching how its values move
identifies both without needing a field name. `replay_360827_5.dat` (map 17, 8.4 MB):

**Position is class `0x02`.** Decoding the walking-form transform (`i16` at `6/8/10`, ×10) and
taking each slot's first sample splits the twelve players into **two groups of six at two
distinct spawn areas** — the strongest available evidence that the field is world position:

```
cluster A  z≈54,520…56,520   x≈107,890…108,890   y≈+300     slots 0, 2, 3, 9, 10, 11
cluster B  z≈144,420…147,420 x≈88,870…89,870     y≈−1,700   slots 1, 4, 5, 6, 7, 8
```

The clusters are ~90,000 units apart on `z` and ~19,000 on `x`, and every slot's trajectory
stays inside its own area (per-slot `x`/`z` spans are only a few thousand units over the whole
match). Six and six is the team split.

**Health is class `0x03`.** Every slot opens at `FA FA` = `250, 250`. The first byte drops on
hits (`0` on a kill) and jumps back to `250` on a respawn — 59 drops against 20 rises in this
match — while the slots that take no damage stay pinned at `250` (the control):

```
slot  1  HP 0..250  6 drops
slot  4  HP 0..250  7 drops   stamina 219..250
slot  6  HP 0..250  8 drops
slot  8  HP 0..250 10 drops
slot 10  HP 0..250  6 drops   stamina 0..250
slot  2  HP 250..250  0 drops
slot  3  HP 250..250  0 drops
```

So the first byte is HP (drops on hits to `0`, restored on respawn) and the second is stamina
(regenerates — 180 rises against 3 falls here — and a slot that never uses it reads a flat
`250`).

**`0x05` is not position, but behaves like a direction.** Its three `i16` values also separate
by team at spawn — slots 0/2/3/9/10/11 open with a **negative** first value (`−1082…−1538`) and
slots 1/4/5/6/7/8 with a **positive** one (`+3017…+3173`) — while its spans over the match are
larger and noisier than `0x02`'s. That reads as a facing/velocity vector rather than a second
position encoding. **[I]**

### Wire verification against `MGO2.ELF`

Checked 2026-10-01 with Capstone over the image's first `PT_LOAD` (`vaddr 0x10000`, 17.5 MB).
The verdict is split, and the split matters:

**Confirmed — the UDP transport exists in the ELF.** The `module_magic` `0x4d258ab7` is present
exactly once, at file `0x121a5cc` = vaddr **`0x0122a5cc`**, the address the protocol document
cites. The outbound chain is all here and all reachable: frame builder `0x264c78`, message
serializer `0x269860`, queue append `0x2696d8`, send gate `0x263530`, queue drains
`0x269230/240/280`, and **direct `send` syscall** calls in the `0x28xxx` block (37 of them). The
receive side is `recvfrom` at `0x2622e0` / `0x2624a4`. So the engine does serialize messages into
frames and hand them to a UDP send syscall.

**Not confirmed — that these records are the payload.** Three negatives, each checked:

- The replay's record id encoding is **absent as data**: neither the base table
  `75 7f 89 93 9d a7 b1 bb…` (`0x75 + 10*slot`) nor that sequence exists anywhere in the image, in
  either endianness. The four `mulli …,10` sites are all date/byte-swap arithmetic.
- The module's outbound queue (`0x2696d8`) is appended to **only from inside the module**
  (`0x26xxxx`–`0x28xxxx`); no game-side `bl` site feeds it directly. The game must reach it through
  a module entry point, and that entry point is not identified here.
- The **only** message type ever seen on the wire in a live capture is `0x1001` — a measure of how
  thin the live evidence is, not proof of absence, since no capture has been taken of a match
  already in progress.

**What this means.** `MGO2.ELF` proves the channel can send, not what it sends. The replay is an
**RPDT save file** — a game-produced recording format — and its per-tick records are the only
place these health and position encodings are seen. Whether the server would ever receive them on
the p2p socket is therefore **not established**; the byte evidence that they ride the wire does
not exist yet. Closing it needs one live capture of a match in the data phase, or the module entry
point the game calls to enqueue outbound messages.

---

## Channel B command ids — recovered from `MGO2.ELF`

`docs/COMMANDS.md` records a second, independent stack — **Channel B**, the in-game host↔peer
link — with its own id space, and says its enumeration "lived in a `/tmp` file that is gone"
and would need re-extraction from the dispatcher it names as `0xD78CC8`. **That address is
stale:** today it disassembles as byte-copy code (`lbz`/`stb` runs), not a dispatch. The table
is at **`0xF4A248`**, a leaf function (no stack frame; the next function starts at `0xF4B970`).

**What it is.** A binary-search resolver keyed on the id in `r3`. The entry loads a default from
the TOC, pivots on `0x2121`, `0x3616` and `0x407D`, and sub-pivots; every terminal arm is
`lwz r9, -0xNNNN(r2)` followed by a branch to `0xF4A324`, which returns `r9 & 0xffffffff`. A scan
of the function body finds **312 `cmpwi …, r3, imm` sites against 312 distinct ids** — 1:1, so
the set below is the whole table, not a sample.

**Why this is Channel B and not Channel A** — checked, not assumed. The ranges match what
`COMMANDS.md` gives for B (`0x1101`–`0x1918`, `0x2101`–`0x240c`, `0x3001`–`0x3632`, `0x4004`–
`0x4080`, `0x52xx`/`0x56xx`), and against a list of Channel A's ids the **only** member of A
that appears here is `0x3004` — the one value `COMMANDS.md` documents the two spaces as sharing.
Every other id is unique to B. [V] for the extraction; [I] for the channel label.

**How this relates to the transport types above — unresolved.** These are 16-bit ids in a
`0x11xx`–`0x56xx` space. The frame type words this server implements (`0x1000`, `0x1001`,
`0x5000`, `0x9001`) are a *different* space, and the serializer splits the type word rather than
using it whole. How the two nest — whether a B id rides inside a `0x1001` body, or B is a
separate envelope — is **not established**. They must not be encoded as message types until it
is.

Individual arm targets are `-0xNNNN(r2)` TOC entries and are relocated at load (in the file they
read as noise), so this recovers the id set only, not a handler or name per id.

**Not in the replays.** Checked directly (2026-10-01): parsing all five replays' tick records
yields ids in the slot-encoded range only — `0x75 + 10*slot + OFF[class]`, plus the `+0x800`
re-send form, 205 distinct ids all below `0x0900` and 96% of the ~158k records. No Channel B id
appears as a structured record. The scattered `0x11xx`–`0x56xx` values a resyncing parser emits
are 0.4% of records, have low bytes that violate the record-id rule, and include ids from other
channels (`0x4102` is Channel A's personal-stats id), plus round junk (`0x3fff`, `0x2f00`) —
misparse, not data. A raw byte scan is no evidence either: in a 12 MB file every 2-byte value
occurs ~180 times by chance. So the replay carries the player-state stream, not this layer.

| band | count | ids |
| --- | --- | --- |
| `0x11xx` | 6 | `1100 1101 1102 1110 1111 1112` |
| `0x12xx` | 2 | `1200 1201` |
| `0x13xx` | 16 | `1300 1301 1303 1304 1305 1306 1307 1308 1309 1310 1311 1312 1313 1318 1319 1320` |
| `0x14xx` | 28 | `1400 1402 1403 1404 1405 1407 1408 1409 1410 1411 1412 1413 1414 1415 1416 1418 1419 1421 1422 1424 1425 1426 1427 1429 1430 1431 1432 1433` |
| `0x15xx` | 48 | `1500 1501 1502 1503 1504 1506 1507 1508 1509 1510 1511 1512 1513 1514 1515 1517 1518 1519 1520 1521 1532 1533 1541 1542 1543 1545 1546 1547 1548 154a 154b 1551 1552 1554 1555 1561 1562 1563 1564 1565 1566 1567 1568 1569 1570 1571 1572 1573` |
| `0x16xx` | 9 | `1600 1601 1602 1603 1604 1605 1607 1608 1609` |
| `0x17xx` | 9 | `1750 1751 1752 1753 1754 1756 1758 1759 1760` |
| `0x18xx` | 12 | `1800 1801 1802 1804 1805 1806 1807 1809 1810 1811 1812 1813` |
| `0x19xx` | 14 | `1900 1901 1902 1903 1904 1910 1911 1912 1913 1914 1915 1916 1917 1918` |
| `0x21xx` | 13 | `2100 2101 2103 2104 2105 2106 2107 2108 2109 210a 2120 2121 2122` |
| `0x22xx` | 13 | `2200 2201 2202 2203 2205 2206 2207 2211 2213 2214 2215 2216 2217` |
| `0x23xx` | 25 | `2300 2301 2302 2303 2304 2305 2328 2329 232a 232b 232d 232e 232f 2330 2332 2333 2334 2335 2336 2337 2338 2339 238d 238e 2390` |
| `0x24xx` | 11 | `2400 2401 2402 2404 2405 2406 2407 2409 240a 240b 240c` |
| `0x30xx` | 8 | `3001 3002 3004 3008 3010 3020 3040 3080` |
| `0x31xx` | 1 | `3100` |
| `0x32xx` | 1 | `3200` |
| `0x33xx` | 4 | `3301 3302 3303 3304` |
| `0x34xx` | 5 | `3400 3401 3402 3404 3405` |
| `0x35xx` | 2 | `3500 3501` |
| `0x36xx` | 29 | `3601 3611 3612 3613 3614 3615 3616 3618 3619 361a 361b 361d 361e 3621 3622 3624 3625 3626 3627 3628 3629 362a 362b 362c 362d 362e 3631 3632 3633` |
| `0x40xx` | 19 | `4004 4009 400b 400c 400d 4016 4068 406a 406f 4070 4072 4073 4074 4075 4077 4078 407d 407f 4080` |
| `0x52xx` | 18 | `5209 520a 520b 520d 520e 520f 5210 5212 5213 5214 5215 5216 5217 5218 5219 521a 521b 521c` |
| `0x55xx` | 14 | `55f1 55f2 55f3 55f4 55f5 55f6 55f7 55f8 55f9 55fa 55fc 55fd 55fe 55ff` |
| `0x56xx` | 5 | `5600 5601 5602 5603 5604` |
| **total** | **312** | |

The two callers of the resolver are both logging helpers (`0xF4BAB8` and the loop at `0xF56620`),
which is why what it returns is passed as a `printf`-style argument — so the table reads as the
per-id name/handler lookup for this channel's trace output, and its membership is the channel's
command set. Whether any single id is *sent* or *parsed* is not decided by this table.
