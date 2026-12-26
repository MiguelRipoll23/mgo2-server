# The `0b` settings payload — host rotation and per-player loadout

## Finding

The `0b <slot>` family a dedicated host sends over the gameplay channel is the
replay console's `TYPE_SETTINGS` record (`TYPE_SETTINGS = 0x0b`): the host's map
rotation, and each player's appearance and equipped skills. It was previously
filed as undecoded — *"Loadout — bodies 25–161 bytes [U]"* — and, when one body
was run through the roster reader, it came back as a roster entry with a name of
control bytes (`\x0d\x05`). Both readings are the same record; this is what it
decodes to.

The layout is **ported, not re-derived**, from `rpdt.js` (`?v=ins236`), the
decoder the SaveMGO replay console loads. A verbatim copy is committed at
`docs/analysis/replay-console/rpdt.js` — that copy is what these offsets were
read from, and its hash is in that directory's README. Its `appearanceRecord`
and `skillRecord` functions are the source of every offset, length and alignment
rule below. The captures are the evidence that the port is
right: the sample values in each section are what it produces for
`mgo2-game1.pcapng` and `mgo2-game2.pcapng`.

The decoder is `tools/udp_settings_semantics.py`; `tools/pcap_roster_acks.py`
prints it under *"settings payloads (0x0b)"*.

## Envelope

| offset | size | field |
| --- | --- | --- |
| `0x00` | 1 | `0x0b`, the shape discriminator |
| `0x01` | 1 | slot / kind byte |

Body lengths run 3 to 161. The leading `0x0b` is a property of the **body**, not
the record identifier — a `0x1001` or `0x9001` record carries a `07 48` roster
entry on one datagram and a `0b` payload on the next (`UDP_GAME_CAPTURE.md` §4).
**[V]**

The slot byte picks the shape:

* `0x00` with `L >= 71` — the replay decoder's host settings/rotation shape.
  The complete native 16-slot field requires at least 74 bytes.
* `>= 1` with `L` `24` or `25` — the player's settings header, a slot-state
  transfer of one or two fields (below).
* `>= 1` with `L` in `{50..62}` — a player loadout, whose slot is the byte minus
  one, so slot `0` is the same first joining player the roster counts from zero.
  The host itself is the rotation record, never a loadout (`rpdt.js` requires
  `b[a + 1] >= 1`). The set is the pair count's own arithmetic, not a list of
  shapes: `L = 50 + 2·pairs`, plus one when the region carries the `0x10` suffix,
  so `52` is one pair and `59` is four pairs with the suffix. **[D]** for the
  rule; **[V]** for the slot byte.

A `0b` body of exactly **10** bytes is not this family: it is a state-`0x00`
transfer of one field — `[key 0x0b][state 0x00][7-byte map][value]` — read by
`0x27E8B0`, and all 188 in the corpus fit that parse
(`docs/analysis/join-stall-after-mode2.md` §34).

## When they arrive — and whose body the slot-0 loadout is

A `0b` payload is **not** part of the roster run. The run carries roster entries
only; the host's own record is a later frame, in the post-join burst. Measured,
both captures **[V]**:

| capture | roster run | host's `0b 00` rotation | loadouts in the same frames |
| --- | --- | --- | --- |
| `mgo2-game1.pcapng` | t+4.170, `0x9001`/`0x1001` roster entries only | t+6.687, 161 B — 2.5 s later | slots 0 and 20 at t+6.687; each later joiner with its own join |
| `mgo2-game2.pcapng` | t+6.112, roster entries only | t+10.236, 161 B — 4.1 s later, then re-sent | slot 1 at t+6.112, and again beside the rotation |

**The slot is the room's own player-table key, and one of the bodies is the
host's.** Every loadout-shaped record in both captures has `slot byte >= 1`, so
`appearanceRecord` and `skillRecord` — which refuse `b[a + 1] < 1` outright —
read all of them; the keys they name are the same ones §8.4 of
`UDP_GAME_CAPTURE.md` reads out of the same capture's roster records. In `game1`
the five joining players hold keys `14`, `0f`, `04`, `0b` and `06`, and the six
loadout bodies name those five **and slot `0`**, which no joining player holds —
slot `0` is the host's own entry in its player table
(`RoomRosterService.HostSessionSlot`). The burst's pairing says the same thing:
the two bodies it writes while the room holds the host and its first joiner are
slot `0` and slot `14`, the two players who are there. So a slot-0 loadout is
sent, and it is the host's own; an earlier reading of this file called it a
sixth joining player. **[V]** for the keys and the pairing; that the slot-0 body's
appearance is the host character's own **[I]** — in the capture it is identical to
the joiner's, both being default appearances.

The host also sends a rotation record. Its 16 triples occupy `0x1a..0x49`;
the remaining 87 bytes (`0x4a..0xa0`) are selected fields from native state
`0x00`, not an appearance block. Reading them as a single appearance would give
gear ids `02 02 02 04 00 02 04`, unlike observed character gear such as
`1e 45 2f 57 39 67 68`. The host's own appearance is therefore the slot-0
loadout body above and not a section of the rotation.

## The rotation record — `0b 00`, `L >= 71`

Sixteen three-byte entries beginning at offset `0x1a`:

| bytes | field |
| --- | --- |
| `0x1a + 3i + 0` | map id |
| `0x1a + 3i + 1` | mode / game rule |
| `0x1a + 3i + 2` | unresolved |

`rpdt.js` picks an entry among its fifteen iterations whose map equals the file
header's map and reads that entry's `[1]` as the round's mode. The full 48-byte
field has sixteen slots and is read as such by the native client; a body needs
`L >= 74` to contain all of them. **[V]** for the offsets and native count; the
third byte is `0x00` in `game1` and `0x00` for all
but one entry in `game2`, and is **[U]**. The live server writes it from the
room's own flags byte — the only non-zero value this position was ever seen to
hold — and what the peer does with it is still **[U]**. The engine does read it on
its own: `system.dll:0x8eb0c0` and `0x8eb148` return `triple[slot][1]` and
`triple[slot][2]` of the slot the room selected, so the third byte is a per-entry
value and not room state (`docs/analysis/rotation-payload-corpus.md` §4).

* `mgo2-game1.pcapng` (`0b 00`, 161 B, t+6.687) — map/mode
  `5/1, 7/5, 10/3, 6/7, 14/1, 15/4, 3/1, 17/2, 2/16, 9/1, 12/5, 4/4, 1/1, 8/6, 13/5`.
* `mgo2-game2.pcapng` (`0b 00`, 161 B) — `7/15, 5/7, 15/7, 2/7, 10/7, 6/7, 7/7,
  9/7, 12/7, 3/7, 17/7, 4/7, 8/7, 1/7, 13/7` — one mode repeated, a single-rule
  rotation (`rpdt.js`'s `TSNE_RULE` is `7`). **[V]**

Both captures have fifteen populated slots; slot 16 is zeroed.

### State fields outside the rotation

The body begins with the seven-byte state-`0x00` presence map
`ff 27 fe ee ff ff 3f`. The descriptor has 55 fields; selected field values
follow in field-index order, with the descriptor's declared widths. Standalone phase updates establish field 0 as the room's round-phase value; the
native reader at `0x8EB0C0`/`0x8EB148` uses field 9 to select a triple (a stage end moves it to the next entry), and
matched room-state captures identify field 10 as the room population. These
three are written from the live room by this server. Other fields whose meanings
are not established retain their values from
`.pcapngs/briefing/working-server/briefing-then-solo-game.pcapng` at t+4.712.

#### The presence map and the packing

**This is the arithmetic that turns the descriptor into a body.** With the seven
map bytes and the 55 records a reader can derive every offset below without a
capture: the map says which records are on the wire, and the offsets are the
running sum of their widths.

The map is **one bit per record, in table order, low bit first** — body `0x02`
bit 0 is record 0, bit 7 is record 7, body `0x03` bit 0 is record 8, and so on to
record 54 in body `0x08` bit 6. A set bit means the record's bytes follow; a
clear bit means it contributes nothing.

```
body  02 03 04 05 06 07 08
map   ff 27 fe ee ff ff 3f
```

Packing starts at body `0x09` and walks the records in index order:

```
offset = 0x09
for i in 0..54:
    if bit i is set:
        record i is at offset, width[i] bytes
        offset += width[i]
```

| # | object key | width | stride | map | body |
| ---: | ---: | ---: | ---: | --- | ---: |
| 0 | `0x00` | 1 | 1 | set | `0x09` |
| 1 | `0x01` | 16 | 1 | set | `0x0a` |
| 2 | `0x15` | 48 | 1 | set | `0x1a` |
| 3 | `0x45` | 1 | 1 | set | `0x4a` |
| 4 | `0x46` | 2 | 1 | set | `0x4b` |
| 5 | `0x48` | 1 | 1 | set | `0x4d` |
| 6 | `0x49` | 1 | 1 | set | `0x4e` |
| 7 | `0x4c` | 4 | 1 | set | `0x4f` |
| 8 | `0x50` | 2 | 1 | set | `0x53` |
| 9 | `0x52` | 1 | 1 | set | `0x55` |
| 10 | `0x53` | 1 | 1 | set | `0x56` |
| 11 | `0x54` | 2 | 1 | **clear** | — |
| 12 | `0x56` | 2 | 1 | **clear** | — |
| 13 | `0x58` | 1 | 1 | set | `0x57` |
| 14 | `0x59` | 1 | 1 | **clear** | — |
| 15 | `0x5a` | 8 | 1 | **clear** | — |
| 16 | `0x5a` | 4 | 2 | **clear** | — |
| 17 | `0x5a` | 1 | 1 | set | `0x58` |
| 18 | `0x5b` | 1 | 1 | set | `0x59` |
| 19 | `0x5c` | 2 | 1 | set | `0x5a` |
| 20 | `0x5e` | 1 | 1 | set | `0x5c` |
| 21 | `0x5f` | 1 | 1 | set | `0x5d` |
| 22 | `0x60` | 2 | 1 | set | `0x5e` |
| 23 | `0x62` | 1 | 1 | set | `0x60` |
| 24 | `0x63` | 1 | 1 | **clear** | — |
| 25 | `0x64` | 2 | 1 | set | `0x61` |
| 26 | `0x66` | 1 | 1 | set | `0x63` |
| 27 | `0x67` | 1 | 1 | set | `0x64` |
| 28 | `0x68` | 34 | 1 | **clear** | — |
| 29 | `0x68` | 2 | 17 | set | `0x65` |
| 30–44 | `0x8a`–`0x98` | 1 each (15) | 1 | set | `0x87`–`0x95` |
| 45–48 | `0x9a`–`0x9d` | 1 each (4) | 1 | set | `0x96`–`0x99` |
| 49 | `0x9e` | 2 | 1 | set | `0x9a` |
| 50 | `0xa0` | 1 | 1 | set | `0x9c` |
| 51 | `0xa1` | 1 | 1 | set | `0x9d` |
| 52 | `0xa2` | 2 | 1 | set | `0x9e` |
| 53 | `0xa4` | 1 | 1 | set | `0xa0` |
| 54 | `0xa5` | 1 | 1 | **clear** | — |

The two `0x68` records are the same 34 bytes seen two ways — one declares 34
bytes at stride 1, the other two bytes at stride 17 — and the map selects the
second. So the timer bank is **one** 34-byte field, not seventeen fields, and a
reader who sums the table must take record 29 and not record 28.

Seven records are clear: `0x54` and `0x56` (two bytes each), `0x59`, the 8-byte
`0x5a`, the stride-2 `0x5a`, `0x63` and `0xa5`. They are why the shift from an
object key to a body offset is **not a constant**:

| object key | shift | why |
| --- | ---: | --- |
| `0x00`–`0x10` | +9 | the nine-byte header |
| `0x15`–`0x49` | +5 | object `0x11` (4 bytes) is not a record |
| `0x4c`–`0x53` | +3 | object `0x4a`–`0x4b` (2 bytes) is not a record |
| `0x58` | −1 | `0x54` and `0x56` dropped |
| `0x5a`–`0x62` | −2 | `0x59` and the two wide `0x5a` views dropped |
| `0x64`–`0x98` | −3 | `0x63` dropped |
| `0x9a`–`0xa4` | −4 | object `0x99` is not a record |

Two keys the builder fills are in the object and not in the table: `0x11` (four
bytes, which is why the rotation follows the sixteen-byte field directly at
`0x1a`) and `0x99` (the byte between the fifteen one-byte fields and the four
that follow, which is why the run is 15 + 4 and starts its second half at
`0x96`). There is no `0x65` record: the field at `0x64` is two bytes wide, so
`0x65` is its high byte.

The present records add up to 152 bytes, and `0x09 + 152 = 0xa1` — the 161 bytes
every capture writes. That total is the check on the table: a width read one byte
wrong, or a bit read the wrong way round, changes the body's length.

**The band's two bytes follow from the table, not from a convention.** Record 26
is object `0x66` at body `0x63` — `level_limit_tolerance` — and record 27 is
object `0x67` at body `0x64` — `level_limit_base`. Body `0x62` is the second byte
of the two-byte field at object `0x64` (record 25), which the working capture
writes as `01 00`; it is not the field at `0x66`.

#### The fields, by meaning

| state field | body offset | wire type | working-capture value | finding |
| ---: | ---: | --- | --- | --- |
| 0 | `0x09` | `u8` | `02` | Round-phase value, matching standalone field-0 updates. **[I]** |
| 1 | `0x0a` | 16 bytes | all zero | **Weapon restrictions**, the `0x4310` block's `0xd5`–`0xe4` layout: byte 0 bit `0x01` the enable, every other bit one locked weapon (`WeaponRestrictionUtils`). `stun-by-knife.pcapng` carries `9d 81 80 40 40 08 f0 8f 2f` (every handgun and grenade locked, knife bit clear); `grabbing-items-and-objetives.pcapng` the enable plus stun and chaff. **[V]** |
| 2 | `0x1a` | 48 bytes | 16 rotation triples | Map, rule, third byte as above. |
| 3–8 | `0x4a`–`0x54` | `u8`, `u16`, `u8`, `u8`, `u32`, `u16` | `11 b4 00 02 03 22 40 27 00 00 00` | Field 3 is the character cap, 4 a client constant, 5 the setup state (`0x02` in game, `0x14` at briefing), 6 the team-kill kick, 7 the room's switch word and 8 the idle kick in seconds — **not** the briefing time, which is `0x61`–`0x62` — see below. |
| 9 | `0x55` | `u8` | `04` | Current rotation-slot index; native readers use it to select a triple. **[V]** |
| 10 | `0x56` | `u8` | `02` | Room population, host included, inferred from matched joins. **[I]** |
| 13, 17–23, 25–27 | `0x57`–`0x64` | `u8` / `u16` | `00 00 00 05 00 00 00 05 00 00 01 00 00 00` | Field 13 at `0x57` is the current round's place in its stage, from zero, and field 53 at `0xa0` whether its sides are swapped; `0x60` is the host stance, `0x61`–`0x62` the briefing time in minutes, `0x63`/`0x64` the level band (below), and `0x5a`/`0x5e` the teams' remaining tickets. |
| 29 | `0x65`–`0x86` | 17 little-endian `u16`s | See below. | Eight standard timers verified; higher rule-index entries partly identified. |
| 30–53 | `0x87`–`0xa0` | `u8` / `u16` | `02 02 02 02 02 02 02 02 01 02 02 02 32 1e 05 03 00 00 00 7f 7f ff 8c 28 01 00` | In fields 30–44: `0x87`–`0x8d` are the per-rule round counts, `0x8e` the SNE dog-tag count, `0x93`/`0x94` the two ticket counts, `0x8f`–`0x92` the DM/SDM/SCAP/RACE round counts, `0x95` the checkpoint count, `0x96`/`0x97` the Sneaking kill count and Capture extra time, `0x98`/`0x99` bits 0 and 2 of an unnamed host-flag byte the client never reads, and `0x9a`/`0x9b` the unique-character pair; field 51 is the settings generation (below); field 52 remains opaque. |

**Field 51 (`0xa1`, body `0x9d`) is the settings generation.** The client's
`P2P_ApplyFieldA1Record` (`0x26dd60`) adopts the byte, adds one and writes it
back, and the role-pair draw at `0x77b628` indexes with it, so the field is a
counter and not a room constant. This server seeds it at `1` for a room that has
opened no round and steps it once per round the room opens — the round count is
the unit of the settings body — so the value a joiner is told names the round's
generation. It is one byte and wraps: round `255` writes `0` and the next writes
`1`. The capture's `0x8c`/`0xe8` values are the recorded host's own count, not a
constant of the format.

Field 29 is not a copy of the lobby timer bank: its widths and units differ.
Across ten pairs matched by the full rotation, elements 0–7 equal the eight
standard rule times in seconds. Their rule order is DM, TDM, RES, CAP, SNE,
BASE, BOMB, TSNE, using timer-bank positions `9, 6, 4, 2, 0, 11, 13, 15`
respectively, multiplied by 60. The working capture's values are eight `300`s.
The builder computes these eight elements from the room's configured timer bank.

Elements 8–11 are zero in that capture and remain unmapped. Elements 12–16 are
`300` there. They now appear to be per-rule times, indexed by rule ID:

| field 29 index | likely rule | evidence |
| ---: | --- | --- |
| 12 | SDM (12) | PC code maps ID 12 to `Rule_Eng_SDM`; matched replies correlate this value with byte `0x166` × 60. |
| 13 | INTERVAL (13) | PC code maps ID 13 to `Rule_Eng_INTERVAL`; matched replies correlate this value with byte `0x168` × 60. |
| 14 | ANEST (14) | The PC binary's adjacent rule-name pointers place `Rule_Eng_ANEST` here; the server does not currently accept rule 14 and no captured rotation uses it, so this is the least certain mapping. |
| 15 | SCAP (15) | PC code maps ID 15 to `Rule_Eng_SCAP`; SCAP captures carry this value as seconds, and it correlates with byte `0x16a` × 60. |
| 16 | RACE (16) | `Rule_Eng_RACE` follows SCAP in the PC binary's rule-name table; RACE captures carry changing values here (300 and 1,200 seconds). |

The PC evidence is from `.game/pc/savemgo.dll`: code at VA `0x1020fd59` compares
the current rule ID and selects the SDM, INTERVAL and SCAP names for IDs 12, 13
and 15. The five adjacent name pointers at file offset `0x441b24` are ordered
SDM, INTERVAL, ANEST, SCAP, RACE, consistent with indices 12–16. Across
matched captures, field 29 indices 12, 13 and 15 also equal 60 times bytes 0, 2
and 4 of the `0x4313` reply tail at `0x166`–`0x16a`; for example, the SCAP value
is 1,800 seconds when that byte is 30 and 5,940 seconds when it is 99. The
`0x4313` spec still describes the whole `0x166`–`0x173` region as opaque and
unconsumed, so this correlation does not establish a five-byte timer-bank
layout.

The likely per-rule mapping is strong for 12, 13 and 15, and supported by
rotation/value pairs for 16. Index 14 is only a name-table inference. No direct
ELF reader of field 29's state offset `+0x68` has been found, so the complete
vector's use by the client remains unproven. The builder continues to preserve
the reference values for these entries rather than inventing a source mapping.

The corpus of fifteen bodies backs both halves of that: index 14 is `0` in exactly
the ten rooms that state an INTERVAL or SCAP time other than 300 and 300 inthe other five, so the five entries belong to the room and not to the format, while
elements 8–11 (`0x75`–`0x7c`) are the slots for rule ids 8–11, which no shipped rule
uses (`53251 44192 9216 34`, `10240` in place of `9216`, or zero). They carry no room
fact and no reading as time: they are identical in every room that sets them across
nine hosts while their neighbours move per room, they are the only four of the
seventeen that are not whole minutes, and the two variants differ in one bit
(`0x2400`/`0x2800`). `docs/analysis/rotation-payload-corpus.md` §1 lists all seven
distinct vectors and the readings that fail.

### The room's switches and its level band

The `.pcapngs/settings` set is one capture per Create Game option, all of the same
room except the option under test. Two regions of the body carry them.

`0x4f`–`0x52` is a little-endian 32-bit switch word. Every capture starts from
`0x00204022`; the option that changed moved exactly one bit:

| bit | value | option | capture |
| ---: | ---: | --- | --- |
| 16 | `0x00010000` | **Auto Assign Teams** | `auto-assign-teams-enabled` |
| 17 | `0x00020000` | **Teams Switch Positions** — the sides swap between rounds | `swap-spawnpoint-side-between-rounds-enabled` |
| 18 | `0x00040000` | **Lock On (AUTO AIM)** | `auto-aim-enabled` |
| 22 | `0x00400000` | **Level Limit** enable | `level-limit-enabled-level-8-giveortake-±2` |
| 21 | `0x00200000` | **Stats off** — the client's round-result commit `Match_HostCommitRoundResult` (`0x7A8248`) reads it as its unranked gate: reports carry zeros and no experience is rated. Set in every reference-server room ("Record stats" defaults off there). `GAMEPLAY_SERVER_RECORD_STATS` / web `recordStats` | ELF |
| 0 and 4 | `0x00000011` | **Friendly Fire** — both bits moved in the one capture, and no capture separates them | `friendly-fire-enabled` |

The field is a **bitmask**, not a one-of-N value: the single-variable captures
isolate each bit, while rooms outside that set set several together —
`0x00274022` carries Auto Assign Teams, Teams Switch Positions and Lock On at
once, and `0x00274033` adds the Friendly Fire pair. `GAMEPLAY_SERVER_AUTO_ASSIGN_TEAMS`
controls bit 16 for a dedicated host.

This is **not** the `0x4310` common-settings word at `0x142`/`0x143`. That block
carries the same rows at its own positions (Friendly Fire is `0x142` bit 3 there),
so the two words are not interchangeable.

**Drebin Points is not a switch here.** The Drebin capture leaves this word on the
baseline and writes `0x02` into the rotation triple's third byte, which is
`RoundOption.DrebinPoints` (`docs/GATES.md` §2). **Team switching is not carried by
this body at all:** its capture changed no byte.

`0x63` and `0x64` are the level band — tolerance first, base second, the same order
the `0x4310` block states at `0xF7`/`0xF8`, and the enable is bit 22 above. The
level-limit capture writes `0x02`/`0x08` (level 8 ± 2); every room without the
option writes `0x00`/`0x00`. The working server's body keeps `0x02`/`0x0a` with the
enable clear, which is a band retained while the limit is switched off.

Other native consumers narrow, but do not fully resolve, a few fields:

* Field 1 is copied as a 16-byte indexed array; a native accessor returns the
  selected byte. It is the weapon-restriction field (see the table above).
* Field 7 is a four-byte word. Native readers test masks `0x20` and `0x40`;
  those bits' meanings are not established.
* Field 15 is an eight-byte container. Accessors expose bytes at container
  offsets `+1` and `+5`; their meanings are unknown.
* Field 50 (state-block offset `+160`, body offset `0x9c`) is compared with
  room-slot numbers and set to `0xff` when a matching slot is cleared. This
  supports a slot-reference interpretation, with `0xff` as the unassigned
  value; what it refers to remains unknown.
* Field 51 (`+161`) is initialized from an instance byte, and field 52 (`+162`,
  `u16`) from a global word. Their values vary between captures; neither source
  has a resolved semantic name.
* Field 53 (`+164`, body offset `0xa0`) is `1` while the round plays with its sides
  swapped, and field 13 (`+88`, body offset `0x57`) is the round's place in its stage.
  `P2P_HostAdvanceRoundState` (`0x7A8AD0`) steps the second and toggles the first.
  Neither is the unique-character setting: `pcapng3`, the one captured room with a
  pair, carries `0` in both, and rooms joined in a second round carry `1` at `0x57`.
  Field 54 (`+165`) is written natively but is not selected by this payload's
  presence map.

The sender now writes the header, presence map, each typed field, the sixteen
rotation slots, and the 17 timer words individually. It no longer starts from
an opaque captured byte array. This reproduces the working capture's
unresolved values while deriving the current slot, player count and verified
timer entries from the room.

## The settings header — `0b <slot + 1>`, `L` 24 or 25

A third shape shares the discriminator, and it is neither the rotation nor a
loadout: a **state transfer** of the player's own slot state, one field or two.
It is the record a host writes for a player at the join and again when that
player asks to be placed in the room (`SettingsHeaderBodiesUtils`). **[V]**

| offset | size | field |
| --- | --- | --- |
| `0x00` | 1 | `0x0b` |
| `0x01` | 1 | slot + 1 — the same slot byte the loadouts carry |
| `0x02` | 21 | presence map, one bit per slot-state field, read low bit first |
| `0x17` | 1–2 | the value of each field whose bit is set, in field order |

So the body is the map and then one byte per field it names; the length follows
the field count, which is what tells the two forms apart:

| form | `L` | map bits set | values | when |
| --- | ---: | --- | --- | --- |
| join | 25 | field 1 (`0x02` at `0x02`), field 156 (`0x10` at `0x15`) | `0xFE`, `0xFF` | the host's own player, in the post-join burst |
| answer | 24 | field 1 only | `0x00` | the player asking to be placed in the room |

```
join   0b 01 02 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 10 00 fe ff
answer 0b 02 02 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
```

The map is **not** a phase. Bit 1 is field 1 — the map reads low bit first, so
`0x02` is field 1 and not field 0 — and bit 156 is `0x10` of the map's
twentieth byte, at body `0x15`. A copy whose map sets other bits is another
family of the same length: a scoreboard row or a slot-state patch is a 25-byte
`0b` body too, and only the map says which. `tools/join_header_check.py`
separates them and checks every join copy against the layout above.

**The join form is in every reference join of a room that has not played** —
`mgo2-game2.pcapng` four times (t+10.236 ×3, t+12.361),
`mgo2-game-started-on-briefing.pcapng` twice (t+8.125, t+10.379) and
`mgo2-game-failed-memoryviolation.pcapng` twice (t+11.085, t+13.206) — always
host-to-joiner, always slot `01`, always the same bytes, and 47 to 49 s before
that client echoes its own lobby slot. Two more in
`mgo2-game-joined-when-red-team-then-briefing.pcapng` (t+150.644, t+153.153) are
the same bytes, later in that session. Ten copies over four captures, byte for
byte identical. `join_header_check.py` checks every copy
against the layout above; a harness calling
`SettingsHeaderBodiesUtils.BuildJoin` for each slot reproduced all ten exactly,
so the server's body and the reference's agree byte for byte. The join captures
whose clients are already in a round
(`mgo2-game1`, `myserver28`) hold none, and neither `myserver24` nor `myserver27`
does. **[V]**

The first field's value is the team array's **"no side"** byte, `0xFE`
(`TeamArrayFramesUtils` writes the same byte for a player on none), and the
second field's is `0xFF`, which reads as the empty value; what either field
*means* is **[U]**. The answer form carries the first field at `0x00`, which is
the same slot-state field written with no value.

**Who writes it.** `PlayerSettingsBurstService` writes the join form for the
host's own player between the rotation and the loadouts, under the same
consecutive ordinals as the rest of the burst; `TeamArrayService.RoomEntry`
writes the answer form when a peer asks to be placed in the room. See
`docs/analysis/join-stall-after-mode2.md` §33 for the measurement that made the
join copy a requirement rather than an answer.

## The loadout record — `0b <slot + 1>`, `L` in 50–62

| offset | size | field |
| --- | --- | --- |
| `0x00` | 1 | `0x0b` |
| `0x01` | 1 | slot + 1 |
| `0x02` | 1 | team byte |
| `0x16` | 1 | the constant `2` — see below |
| `L - 23` | 23 | appearance block |
| `0x17 .. L - 26` | var | skill region: marker, pairs, list end |

**The length is the pair count, and `0x16` is not a count.** The region between
the header and the appearance block is a leading marker, two bytes per pair and
the list end, and the run between the list end and the appearance block is two
bytes, so the list end always sits `26` bytes from the body's end and the body is
`50 + 2·pairs` long. `rpdt.js` reads the byte at `0x16` as a size and computes
the list end from it, which is why it looks like a count; over every body the
captures hold it is `2`, and `2` is what makes the list end land `26` bytes out.
**[D]** — the rule, from the three recorded bodies, whose `0x16`, list end and
pair counts are `2 / 24 / 0`, `2 / 28 / 2` and `2 / 30 / 3` at lengths `50`, `54`
and `56`.

### Appearance — the trailing 23 bytes

Field order, `rpdt.js`'s `APPEARANCE_FIELDS`, byte `L-23+i`:

| # | field | # | field | # | field |
| --- | --- | --- | --- | --- | --- |
| 0 | head | 8 | chestColor | 16 | facePaint |
| 1 | chest | 9 | handColor | 17 | upperColor |
| 2 | hand | 10 | waistColor | 18 | lowerColor |
| 3 | waist | 11 | footColor | 19 | voice |
| 4 | foot | 12 | gender | 20 | pitch |
| 5 | acc1 | 13 | face | 21 | acc1Color |
| 6 | acc2 | 14 | upper | 22 | acc2Color |
| 7 | headColor | 15 | lower | | |

`gender` is `0` male, `1` female, and is **measured** (`rpdt.js` carries it as
"item keys, gender 0 = male"); the seven colour bytes' order is **inferred** by
the replay decoder and is marked so there. **[V]** for the offsets; **[I]** for
the colour order.

**Where the client puts these bytes.** The PC client does not consume the block
from the packet: it stores it at **offset `0x181` of the data share numbered
`playerId + 1`** and reads it back from there when it applies a player's
appearance (`FUN_10170130` in `system.dll`: `FUN_100a0500(id + 1)`, then
`FUN_100a0360(share, 0x181, 0x17, …)`), writing each byte into a
`slot_online_*` property. A player whose share holds nothing there is applied
with zeros — no part ids and no voice, which reads on the wire as a body that
never appears. The apply path, its sixteen-slot manager and its object budget
are `docs/analysis/join-stall-after-mode2.md` §86.

**Byte `0x02` is not a side byte: it is the first byte of the record's field
mask, and bit 1 is the player's team.** The body is the client's state-transfer
record, `[slot + 1][field bitmask][one value per set bit]`, applied by
`apply_state_transfer_record` (`0x27e8b0`) — the codec the scoreboard delta uses
too. Bit 1's value is the byte at `0x17` that this page used to read as the skill
region's leading marker. The five Survival replays settle it: the host's own slot
`01` carries `fe`; a team-1 player carries mask `02` and value `01`; a team-0 player
carries mask `00` **and no value byte**, a delta that leaves the field at zero.
game1's Free Battle players, on no team, carry `ff`. rpdt.js's "group 0 is `00`,
group 1 is `02`" is the same fact read from the mask side. **[V]**

The live server once wrote that byte as `2 × side` and left the value byte in
place, so a team-0 body cleared bit 1 while keeping its value: the client read the
team byte as the first skill's id and every field behind it one off (2026-12-08: a
player with CQC 3 and Assault Rifle 1 played with Assault Rifle at level 3). The
mask bit is now always set and the team written as its value
(`LoadoutFramesUtils.TeamValueOf`): the side when the room holds one, `fe` for the
host's slot, `ff` for no team.

The live server applies that reading: **the rule decides whether a round has
sides at all** (`MatchRuleUtils.HasTeams`), because Blood Bath is a map and the
same map is a free-for-all under Deathmatch and a two-sided round under Team
Deathmatch. A rule with no sides assigns none, so `LobbyLoadoutService` reads no
sides and the bodies carry no team (`ff`) — which is what a Blood Bath room
was writing as `00` while its players were on the column's default slot.

**A rule with sides writes each player's own.** The five survival-match replays
(`tools/replays/replay_3608*.dat`) are a recorded host's burst, and their
loadouts are not uniform: `replay_360827_5` writes `00` for slots `06 08 09 0f
10 11` and `02` for `07 0a 0b 0c 0d 0e`, which is the replay's own six red and
six blue players in order (**[V]**). A Survival client has no team-select screen
to put it on a side after the burst, so a burst that wrote the unassigned `02`
for everyone named the player blue while the lobby-slot arrays held it red,
and the client never showed its weapon select or spawned (live, 2026-12-03).
`LobbyLoadoutService` therefore takes each slot's side from the read the arrays
are written from (`LobbySlotService`), and a player the room holds on no side
is written with no team.

**Five shapes the captures hold, and two the captures do not.** The length rule
above gives every pair count a body: no pair (`0b 01`, 50 B), one (52 B), two
(54 B), three (56 B) and four (58 B). The captures hold the zero-, two- and
three-pair bodies, so those are byte for byte what the game wrote
(`LoadoutBodiesUtils`); the one- and four-pair shapes are built from them, by
opening room for the extra pair behind the region's leading marker — every other
byte is the recorded body's, and the opened slots are the pair bytes themselves,
which the burst overwrites with the player's own.

**The one-pair shape is the one that mattered.** `52` was missing from the
decoder's length list, so a player with exactly one equipped skill had no shape
to be written in and was announced with a different player's skill count. The
working-tree `LOADOUT_LEN` adds it, and the length rule says why it is needed at
all.

**Four pairs is open, and it is a real gap.** A character's equipped skills are
saved in four slots, so four is reachable and `58` is its length. No capture and
no replay file holds a body of that length, so the shape is arithmetic and not an
observation; and the decoder's own skill reader searches at most three pairs, so
at four it matches the trailing three, reads them, and **silently drops the first
pair** rather than refusing the record. `LoadoutFramesUtils.MaximumSkills`
therefore stays `3` until a body of that length is seen, and a four-skill player
is announced in his own slot behind the no-pairs body instead. **[D]** for the
rule and the lengths; **[V]** for the captured shapes; **[U]** for the four-pair
body.

**This is not this repository's own appearance order.** `PROTOCOL.md`'s 27-byte
appearance struct runs `gender, face, upper, lower, face paint, upper colour,
lower colour, voice, pitch, [4 zero], head … accessory-2 colour`; this network
block is the same fields in a different order, without the four zero bytes, and
byte 0 is `head`, not `gender`. The two are not interchangeable. **[V]**

**The cross-sample constant is a character's gear, not a template.** §6.6 of
`UDP_P2P_PROTOCOL.md` and §Loadout of `UDP_COMMANDS.md` read `45 2f 57 39 67 68`
as a fixed template. At body offset `0x1a` is `head` and `0x1b` is `chest`, so
those six bytes are `chest, hand, waist, foot, acc1, acc2` — the character's
gear ids, the same field the join request carries at body offset `0x11`. **[V]**

### Skills

`skillRecord`: the byte at `0x16` sizes the region, the region ends on `0xff`,
an optional `0x10` suffix is dropped, and the pairs are then read back from the
region's end as **three, two or one** `(skill id, level)` pairs — the first count
whose ids all lie in 1..25 and levels in 1..3 wins. A region that cannot be
aligned is *not* reported as "no skills". Ids are base 1, measured.

**The three-pair cap is the decoder's, not the record's.** It is a search order
over candidate counts, and it stops at three because no replay file held a body
with more. At four pairs the search matches the trailing three and returns them,
so the first pair is dropped rather than the record refused — which is why the
four-pair shape is built but not yet written. **[D]**
**[V]** for the alignment; **[I]** for the name an id maps to.

Sample `mgo2-game1.pcapng` loadouts — **[V]** for the bytes:

| slot | L | team | gender | gear (head chest hand waist foot acc1 acc2) | skills |
| --- | --- | --- | --- | --- | --- |
| 0 | 50 | 2 | male | `1e 45 2f 57 39 67 68` | none |
| 4 | 54 | 2 | female | `1c c0 32 60 40 71 74` | HAND_MAS/2, FASTMOV/2 |
| 6 | 54 | 2 | male | `88 47 a2 5a 3b 6e 6a` | CQC/3, ASSLT_MAS/1 |
| 11 | 56 | 2 | male | `1f 44 2e 64 3e 6b 66` | SNIPPER_MAS/2, ENEMY/3, ALERT/1 |
| 15 | 54 | 2 | male | `88 47 a2 5a 3b 6e 6a` | ASSLT_MAS/2, FASTMOV/2 |
| 20 | 54 | 2 | male | `1e 45 2f 57 39 67 68` | HAND_MAS/3, SBMC_MAS/1 |

`mgo2-game2.pcapng`: slot 1 (54 B) male, `HAND_MAS/3, SBMC_MAS/1`.

## What this changes

The host's payload `0b 00` and each player's loadout now decode; the rectangle
`UDP_COMMANDS.md` filed as "[U]" is named. **The server writes the rotation and
writes the loadouts.** The room's rotation is this instance's own setting
(`MatchSettings.Rotation`, `GAME_SETTINGS_WIRE.md` — the same rotation the host
plays and the same one it writes into the room row), so the burst's sixteen
slots are written from it — configured rounds retain their order, unused slots
are zeroed, and a longer rotation is limited to the sixteen slots the field
holds. The third byte is written from the room's flags byte. The writer is
`PlayerSettingsBurstService.RoomRotationBody`.

The loadouts are written from the room's own players. A player's own fields are
rows this server holds — the appearance block from `characters_appearance`
(`CharacterService.GetAppearanceAsync`), the skill pairs from the character's
equipped skills (`GetEquippedSkillsAsync`), the slot byte from the key the
roster handed out, and the team field from the team rows the lobby stored — so
the burst names the room's own faces, gear and skills instead of the recorded
host's. The readers and writers are `LobbyLoadoutService` and
`LoadoutFramesUtils.TryWrite`, and the body of a shape the player's skills do not
have falls back to the recorded one, logged.

**What is left as recorded, and why.** Three regions of a loadout body are named
by nothing: the nineteen bytes at `0x03`, the four bytes at `0x12`, and the two
bytes between the skill list's end and the appearance block. The last are the
player's and not the appearance's — `game1`'s slot 20 and `game2`'s slot 1 carry
the same appearance, the same pairs and the same four leading bytes and differ in
that tail alone, `05 78` against `05 7b`, and within one capture the tail differs
between players — so they are written from the template, and so is the byte a
no-pair region opens with (`fe` in `game1`'s body, `01` in the briefing capture's).
Checked against all twenty distinct loadout bodies the five captures hold, a
written body differs from the captured one **only** in those unnamed bytes: seven
reproduce byte for byte, twelve differ in the tail and (for the no-pair bodies)
the region byte, and one — the 55-byte record of the capture where the player had
chosen red and whose skill region does not align — is refused by the shape rule
and keeps the recorded body. What this settles for the sender is
which bytes of the burst are the room's and which are one character's; the
tag-plus-slot-plus-zeros body the loadouts replaced was a shape no peer had been
shown to read.

## See also

- `tools/udp_settings_semantics.py` — the decoder
- `tools/join_header_check.py` — the join-time settings header, byte for byte
- `tools/pcap_roster_acks.py` — prints it under "settings payloads (0x0b)"
- `docs/analysis/replay-console/` — the vendored `rpdt.js` these offsets come from
- `RPDT_REPLAY_RECORDS.md` — settings records, `TYPE_SETTINGS`
- `UDP_COMMANDS.md` §Loadout, `UDP_P2P_PROTOCOL.md` §6.6 — superseded readings
