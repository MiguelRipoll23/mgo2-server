# Gear: items, colours, and the two gates

> **PS3 parser correction:** The outfit-commit reply `0x4133` starts with its
> item count, then the five-byte records, sixteen highlight pairs and a final
> four-byte value. `0xF09140` reads that layout directly; it does not skip the
> custom connect reply's 32-byte skin prefix. The server now builds the two
> replies separately. The PS3 parsers index a 256-entry table by item byte;
> statements below that they discard IDs above 128 are not supported by these
> parsers. The custom PS3 plugin hooks the `0x4124` count read at `0xF098DC`.

Everything the server controls about Personal Data -> Appearance Settings. Written down because the
derivation was expensive and none of it is recoverable from the code alone: the item names are on
the disc, the colour vocabulary is in a client table, and the mapping between a mask bit and a
colour is **per item**.

## The two gates, and they are both ours

Ownership and colour are the only things the server decides here. Both were briefly recorded as
"gear has no server-side gate", which was wrong — see `OBSERVED.md`.

| gate | wire | client |
| --- | --- | --- |
| **item ownership** | `0x4124` / `0x4133` record `+8` | `0x927350`. An item with no record is **never appended** to the wardrobe list |
| **colour availability** | same record `+12`, a `u32` mask | `0x925538` / `0x92772C`, `mask & (1 << slot)` per swatch |

Confirmed live 2026-07-30 by stripping a character to one item: everything else vanished and the
one item showed a single swatch.

**Face, gender, voice, pitch and face paint are NOT on this screen** — they are creation-only
(`0x3101`), stored and echoed with no validation. There is nothing to gate.

## Packet shape

```
32    x zeroes                                the count starts at +32, not +0
 u32 count
count x { u8 item_id, u32 colour_mask }      5 bytes each
16    x { u8 item_id, u8 bit_index }         32 bytes, see below
```

**The catalogue is the item table, and the weapons live in it.** Records are keyed by the protocol's
own item ids, whose first fifty-four rows are the knives, the firearms and the launchers. The
wardrobe reads the 67 ids of its category windows back out of this table; the **loadout screen and
the in-match weapon select read the weapons out of the same records**, one list per category.

**The reference payload is one account's owned ids, not the whole table.** The working server's 750
bytes carry 130 records — `0..7`, `11..19`, `22`, `28..44`, `46..53`, `57..64`, `68..83`, `86..100`,
`102..119`, `128..143`, `160..162`, `176`, `192..196`, `240..244` — and the gaps in them are the
items **that account had not unlocked**: no record for the Desert Eagle (`8`, `9`), THOR (`10`),
P90 (`20`), BIZON (`21`), SKORPION (`23`), M4 (`24`), AK102 (`25`), G3A3 (`26`), AN94 (`27`), VSS
(`39`), RAILGUN (`45`), the stun/chaff/smoke grenades (`54`–`56`), the sleep claymore and both C4s
(`65`–`67`), the scope and dot sight (`84`, `85`), XM8 Long (`101`) or `120`–`127` — **29 of the
ids below 128**. Serving that list verbatim is a short weapon list, and it is what the loadout and
the in-match select showed: every weapon whose id was missing from it was missing from both.

So every id below **128** is served, because 128 is where the client's parser stops
(`0xD3CF00`, `cmplwi r9,128; bgt` — an id above it is silently dropped), and the reference's own ids
above it are carried behind them as measured. That is **158 records and an 890-byte payload**, each
record at `0xffffffff` so every colour and attachment slot is open (a bit indexes an item's own
slot, so bits past its count are unreadable and harmless).

**The thirty-two zero bytes are load-bearing.** The parser reaches the count thirty-two bytes in.
The working server's `0x4124` is **750 bytes** — these zeroes, a `u32` count of 130, its records,
the sixteen-pair tail, then thirty-two bytes it never reads — captured 2026-11-13 in
`.pcapngs/character-gears.pcapng`. The payload that was observed gating the wardrobe on
2026-07-30 was a thirty-five-byte header followed by a **one-byte** count (651 bytes for 123 items,
41 for one), and a `u32` read at +32 of that is `00 00 00 <count>` — the same count. A payload with
the count at +0 instead (which this project briefly served) is read as a count taken from the middle
of a record, so the wardrobe came up broken.

`0x4124` (connect burst) and `0x4133` (reply to `0x4132`) populate the **same** client table,
so their item records must agree — whichever arrives last wins. Their wire headers differ as
described above. Both are built by `GearCatalogue`.

### There is no weapon list anywhere else

Searched for, and measured, while chasing a short weapon list in 2026-11-13: the gameplay channel
carries no item catalogue and no unlock mask. Comparing every host→client record of
`different-explosives-mines-grenades-on-me.pcapng` with `myserver.pcapng` across the round's open,
two things look like candidates and neither is one:

- The four bytes at `state[40..43]` of the 90-byte `0x00` state block — `ff ff ff ff` in that
  capture against this host's `1e 1e 1e 1e`. They are the two objective holders and the two capture
  clocks, and another working capture (`briefing-then-solo-game`) writes `1e` there, so the value
  is the match's, not an unlock.
- `0x0a61`, which does carry short lists (`18 01 02 03 04 05 06 fe ff 07 fe fe`). It is the
  rules-roster record; the ids in it are rule numbers, and the weapons a player holds travel in
  its own weapon record.

So the loadout screen's list is read from the gear table above: serve the 130 ids and every weapon
is offered, serve the 67 wardrobe ids and it is not.

The 32-byte tail is **not a terminator and grants nothing**: a pair is ORed into record `+16` only
if the bit is already set in `+12`, and `+16` drives a wardrobe highlight. Unused slots are `0xff`,
which the parser skips because item 255 exceeds its 128-entry bound. See `gear_colour_highlight`.

## Categories

The wardrobe enumerates fixed `{base, count}` windows from a 9-arm table at `0x9270AC`. **67 ids,
maximum 116** (`POST_LAUNCH.md`). The catalogue carries 130 ids, the measured working-server set:
the wardrobe's 67 plus the weapons, pickups and faces the other screens enumerate.

**The empty-category fallback matters.** A category with nothing owned does **not** render empty:
`0x92751C`-`0x927568` force-equips the category's **base id** and draws one colourless row. Observed
live — emptying upper body and feet produced ids 11 and 57. It **writes the equipped byte**, so a
character left stripped who then commits an outfit persists those ids over what they were wearing.

Five ids are hardcoded always-available at `0x92735C`-`0x927384`: **28, 46, 68, 86, 102** — the
"None" entry of every category that has one. Granting them is a no-op. Upper body, lower body and
feet have no None, which is why they hit the fallback instead.

## Colour: a bit is a PER-ITEM SLOT

The single most important thing here, and the one that makes a global colour bitmask impossible.

The client's catalogue at **`0x10506BC`** (1044 records of 36 bytes, `{u32 item_id, u32 slot,
u32 colour_name_ordinal}`, negative-terminated at `0x105998C`, scanned by `0x7E2D98`) maps each
item's slots to colour NAMES. The mask indexes **`slot`**; the name is a separate field reaching 35,
which a 32-bit mask could not express anyway.

So **bit 0 is Auscam Desert on item 29, Black on item 33, and Orange on item 103.**

A slot with no catalogue record is skipped **before** the mask is read, so bits above an item's
count are unreadable — which is why the old `0xFFFFFFFF` was harmless and meaningless at once.

### Slot -> colour-name ordinal, by family

Every item's slots are a contiguous `0..n-1` run, so the fully-unlocked mask is `(1 << n) - 1`.

| family | n | slots map to ordinals | items |
| --- | --- | --- | --- |
| camo 21 | 21 | `1..21` (slot + 1) | 11, 22, 29-32, 34-37, 57-62, 69-80, 87-97 |
| solid 10 | 10 | `15..24` (slot + 15) | 12, 13, 33, 38, 104, 108 |
| eight | 8 | `15,16,17,19,20,21,23,24` — **skips Green and Maroon** | 105, 109, 111 |
| lens 6 | 6 | `30..35` | 103 |
| lens 5 | 5 | `30..34` | 106, 107 |
| scarf 5 | 5 | `25..29` | 113 |
| single | 1 | `0` (the null name) | 46-51, 112, 114-116 |
| absent | — | no records at all | 28, 68, 86, 102 |

The widest item is **110 (Scarf) at 24 slots**; nothing exceeds it, so bits 24-31 are dead
everywhere.

### Colour-name ordinals

```
 0 (none)          9 Tree Bark       18 Green          27 Gray *
 1 Auscam Desert  10 Rain Drop       19 Khaki          28 Blue *
 2 Choco Chip     11 Marpat          20 Navy Blue      29 Black *
 3 DPM            12 New JGSDF       21 Sage Green     30 Black
 4 Desert Tiger   13 Old Rhodesian   22 Maroon         31 Yellow
 5 Leaf           14 Russian Flora   23 Slate Gray     32 Rose
 6 Snow           15 Black           24 Dark Slate Gray 33 Orange
 7 Splitter       16 Olive Drab      25 Brown *        34 Brown
 8 Tiger Stripe   17 Coyote Brown    26 Green *        35 Clear
```

**Confidence is not uniform.**

- **0-24: solid.** Two independent extractions agree exactly.
- **25-29 (marked `*`): DISPUTED.** One reading gives `Brown, Green, Gray, Blue, Black`, another
  `Brown, Gray, Blue, Yellow, Rose`. Only item 113 (Shemagh Scarf) uses them, and nothing has
  forced the question. **Re-derive before relying on these.**
- **30-35: confirmed live.** The operator asked for Goggles in *Black and Clear* and Eye Wear in
  *Black and Brown*; that is only satisfiable if 30 is Black, 34 Brown and 35 Clear. Tier-2
  observation settled a contested dump.

Names are the disc's, resolved as `GetString(groupHash, ordinal)` via `0x240708`.

### Worked example

Granting **Black, Olive Drab, Coyote Brown, Khaki, Sage Green** — the same five colours — produces
three different masks:

```
21-slot camo item   ordinals 15,16,17,19,21 -> slots 14,15,16,18,20 -> 0x15C000
10-slot solid item  ordinals 15,16,17,19,21 -> slots  0, 1, 2, 4, 6 -> 0x000057
8-slot item         ordinals 15,16,17,19,21 -> slots  0, 1, 2, 3, 5 -> 0x00002F
```

The 8-slot row differs because its ordinal list skips Green, shifting everything after it.

## The reward shop of the custom builds

**Unofficial.** The retail client has none of this; it belongs to the custom builds. On PC
`savemgo.dll` draws the shop and calls `/api/v2/shop`, `/inventory`, `/purchase` and `/equip`. On the
PlayStation 3 and RPCS3 `plugin.sprx` draws it and calls `/api/v2/shop/ps3?character=<id>`,
`/purchase` and `/equip`; see [the table it reads](#the-shop-table-of-the-playstation-3-plugin).
`/gender` is this server's own, for the two gender changes on the list (slots 3000 and 3001): the
dll files them under no category, so the game never offers them. The
"Put it on now?" question after a purchase is the client's own, and a yes calls `/equip`.

| table | holds |
| --- | --- |
| `shop_slots`, `shop_items` | the catalogue, seeded by the `RewardShop` migration |
| `shop_purchases` | what an account bought and paid; the primary record of ownership |
| `shop_service_payments` | what an account paid for a gender change, which is paid every time |
| `character_shop_skins` | the weapon and cardboard box skins a character has on |

The balance is `characters.total_rewards` summed over the account, deleted characters included, less
what `shop_purchases` and `shop_service_payments` paid. `total_rewards` is never reduced, because the game shows it as earned.

After a shop action the client sends `0x4100` again and applies the `0x4124` it gets back, which is
how a purchase reaches a player who is already in the lobby. That packet carries two shop things:

- **Items the catalogue below lacks**: `146` (beret) and `245`-`250` (masks), sent only to accounts
  that bought them, with only the colours bought. Every other gear id
  is already sent to everyone with every bit set, so buying one of its colours below 32 (168 of the
  items for sale) adds nothing the wardrobe did not offer.
- **The skin table**: the first 32 bytes, zero in the retail protocol. One byte per position, zero
  for no skin. A weapon's value is the item's colour; position 24 is the cardboard box, where `1` is
  the Tank Box and `2` the Love Box. The positions are in `ShopSlotUtils`.

**Other players' skins** travel in the host's `0x1001` roster entry, as the same 32 bytes ahead of
the name (`mgo2-docs`, roster entry). The dll keeps one table per player slot and draws that
player's weapons and box from it; a host that writes zeros there hides every skin but one's own.

**Open:** a mask has 32 bits and 952 of the gear items for sale are colours above 31. Those can be worn through
`/equip`, since the appearance holds the colour as a byte, but whether the wardrobe lists them is
not established.

## What a character owns

**Exactly what it chose at character creation, each in the single colour it chose. Nothing else.**

That is the original service's behaviour, and the only route to more was a **reward system added
after launch** — so for release-day scope there is no unlock mechanism at all. A character keeps its
creation choices permanently.

`CharacterService.create` grants it directly from the appearance, which is available at that point:

```
for each of head, upper, lower, chest, waist, hands, feet, accessory1, accessory2:
    if the item is 0 or one of the always-available None ids -> skip
    grant { item_id, colours = 1 << colour_byte }
```

**The colour byte IS the mask's bit index**, which is what makes this a one-line grant. Confirmed
from live rows: a 21-slot item stores `14` for Black (slot 14 -> ordinal 15) while a 10-slot item
stores `0` for the same colour. The two accessory slots share one item list, so picks are ORed
rather than overwritten.

### History, because this was got wrong twice

| | what a new character owned |
| --- | --- |
| before V44 | all 123 items in every colour, from a constant |
| V44 | the same, but from a table, so narrowing became possible |
| V70 | an invented 28-item starter set with five colours each |
| **V71** | **what it chose at creation** |

V44 was deliberately behaviour-neutral and said so. V70 was a reasonable-looking policy that was
simply not what the game did. Neither is recoverable from our artifacts — the client never checks
ownership against anything, it renders whatever the two gear writers agree on — so this rests on
operator knowledge of the original service, recorded as such.

### Existing characters

V71 narrowed them to **what they were wearing**, which is an approximation and should be read as
one: their real creation choices are unrecoverable after V44 granted everything and V70 replaced
that, with the empty-category fallback rewriting at least one appearance in between. Wearing-set is
the closest honest thing, and it keeps everyone legally dressed — which matters, because the
fallback rewrites the outfit of anyone left wearing an item they do not own.

### Granting more, if it is ever wanted

There is no supported unlock path in v1, by design. Operator intervention is a row:

```sql
insert into chara_gear (chara_id, item_id, colours) values (<chara>, <item>, 1 << <slot>)
on conflict (chara_id, item_id) do update set colours = chara_gear.colours | excluded.colours;
```

Unlocking everything, using each item's real legal mask rather than `0xFFFFFFFF`:

```sql
insert into chara_gear (chara_id, item_id, colours)
select c.id, gi.item_id, gi.colour_mask from chara c cross join gear_item gi
on conflict (chara_id, item_id) do update set colours = excluded.colours;
```

## Item tables

`ord` is the index within the category, which is what resolves the name and what the empty-category
fallback renders. "legal colours" is the client's own maximum for that item; "starter" is what we
currently grant.

### HEAD — ids 28-38, name group `0x37DC7F`

| id | ord | name | legal colours | starter |
| --- | --- | --- | --- | --- |
| 28 | 0 | None | `0x000000` | — |
| 29 | 1 | Baseball Cap (Type A) | `0x1FFFFF` | — |
| 30 | 2 | Helmet (Type A) | `0x1FFFFF` | `0x15C000` |
| 31 | 3 | Baseball Cap (Type B) | `0x1FFFFF` | — |
| 32 | 4 | Helmet (Type B) | `0x1FFFFF` | `0x15C000` |
| 33 | 5 | Beret | `0x0003FF` | — |
| 34 | 6 | Ballistic Helmet (Type A) | `0x1FFFFF` | `0x15C000` |
| 35 | 7 | Bush Hat | `0x1FFFFF` | — |
| 36 | 8 | Ballistic Helmet (Type B) | `0x1FFFFF` | — |
| 37 | 9 | Baseball Cap (Type C) | `0x1FFFFF` | `0x15C000` |
| 38 | 10 | Fleece Cap | `0x0003FF` | `0x000057` |

### UPPER BODY — ids 11-13, name group `0xD14C79`

| id | ord | name | legal colours | starter |
| --- | --- | --- | --- | --- |
| 11 | 0 | Tactical Jacket | `0x1FFFFF` | `0x15C000` |
| 12 | 1 | Long Sleeve Shirt | `0x0003FF` | `0x000057` |
| 13 | 2 | T-shirt | `0x0003FF` | `0x000057` |

### LOWER BODY — ids 22, name group `(zero — no label)`

| id | ord | name | legal colours | starter |
| --- | --- | --- | --- | --- |
| 22 | 0 | (unnamed on disc) | `0x1FFFFF` | `0x15C000` |

### CHEST — ids 68-80, name group `0xAD223A`

| id | ord | name | legal colours | starter |
| --- | --- | --- | --- | --- |
| 68 | 0 | None | `0x000000` | — |
| 69 | 1 | Tactical Armor (A) | `0x1FFFFF` | `0x15C000` |
| 70 | 2 | Chest Harness (A) | `0x1FFFFF` | `0x15C000` |
| 71 | 3 | Tactical Armor (B) | `0x1FFFFF` | — |
| 72 | 4 | Tactical Vest (A) | `0x1FFFFF` | `0x15C000` |
| 73 | 5 | H Harness (A) | `0x1FFFFF` | `0x15C000` |
| 74 | 6 | H Harness (B) | `0x1FFFFF` | — |
| 75 | 7 | Tactical Armor (C) | `0x1FFFFF` | — |
| 76 | 8 | Chest Harness (B) | `0x1FFFFF` | — |
| 77 | 9 | Load Bearing Vest (A) | `0x1FFFFF` | `0x15C000` |
| 78 | 10 | Chest Harness (C) | `0x1FFFFF` | — |
| 79 | 11 | Load Bearing Vest (B) | `0x1FFFFF` | — |
| 80 | 12 | Chest Harness (D) | `0x1FFFFF` | — |

### WAIST — ids 86-97, name group `0xE9B23B`

| id | ord | name | legal colours | starter |
| --- | --- | --- | --- | --- |
| 86 | 0 | None | `0x000000` | — |
| 87 | 1 | Leg Holster (A) | `0x1FFFFF` | `0x15C000` |
| 88 | 2 | Leg Pouch (A) | `0x1FFFFF` | `0x15C000` |
| 89 | 3 | Leg Holster (B) | `0x1FFFFF` | — |
| 90 | 4 | Leg Armor | `0x1FFFFF` | — |
| 91 | 5 | Leg Holster (C) | `0x1FFFFF` | `0x15C000` |
| 92 | 6 | Dump Pouch (A) | `0x1FFFFF` | `0x15C000` |
| 93 | 7 | Dump Pouch (B) | `0x1FFFFF` | — |
| 94 | 8 | Leg Pouch (B) | `0x1FFFFF` | — |
| 95 | 9 | Leg Pouch (C) | `0x1FFFFF` | `0x15C000` |
| 96 | 10 | Leg Holster (D) | `0x1FFFFF` | — |
| 97 | 11 | Leg Pouch (D) | `0x1FFFFF` | — |

### HANDS — ids 46-51, name group `0x37CE1F`

| id | ord | name | legal colours | starter |
| --- | --- | --- | --- | --- |
| 46 | 0 | None | `0x000001` | — |
| 47 | 1 | Operator Gloves (A) | `0x000001` | `0x000001` |
| 48 | 2 | Operator Gloves (B) | `0x000001` | — |
| 49 | 3 | Flight Gloves | `0x000001` | `0x000001` |
| 50 | 4 | Hard Knuckle Gloves | `0x000001` | — |
| 51 | 5 | Half-Finger Gloves | `0x000001` | — |

### FEET — ids 57-62, name group `0x37064F`

| id | ord | name | legal colours | starter |
| --- | --- | --- | --- | --- |
| 57 | 0 | Tactical Boots & Knee Guards (A) | `0x1FFFFF` | `0x15C000` |
| 58 | 1 | Tactical Boots & Knee Guards (B) | `0x1FFFFF` | — |
| 59 | 2 | Tactical Boots & Leg Armor | `0x1FFFFF` | — |
| 60 | 3 | Tactical Boots & Knee Guards (C) | `0x1FFFFF` | — |
| 61 | 4 | Tactical Boots & Knee Guards (D) | `0x1FFFFF` | `0x15C000` |
| 62 | 5 | Tactical Boots | `0x1FFFFF` | — |

### ACCESSORIES — ids 102-116, name group `0x3454C0`

| id | ord | name | legal colours | starter |
| --- | --- | --- | --- | --- |
| 102 | 0 | None | `0x000000` | — |
| 103 | 1 | Goggles | `0x00003F` | `0x000021` |
| 104 | 2 | Headset (A) | `0x0003FF` | `0x000057` |
| 105 | 3 | Balaclava | `0x0000FF` | `0x00002F` |
| 106 | 4 | Eye Wear (A) | `0x00001F` | `0x000011` |
| 107 | 5 | Eye Wear (B) | `0x00001F` | — |
| 108 | 6 | Headset (B) | `0x0003FF` | — |
| 109 | 7 | Half Mask | `0x0000FF` | — |
| 110 | 8 | Scarf | `0xFFFFFF` | — |
| 111 | 9 | Helmet Liner | `0x0000FF` | `0x00002F` |
| 112 | 10 | Full Head Gear Set | `0x000001` | — |
| 113 | 11 | Shemagh Scarf | `0x00001F` | — |
| 114 | 12 | Johnny's Eyewear | `0x000001` | — |
| 115 | 13 | Liquid's Eyewear | `0x000001` | — |
| 116 | 14 | Otacon's Glasses | `0x000001` | — |

**Id 22 has no name** and that is not a gap in our knowledge: the disc header points its English
ordinal at a Japanese string reading *"trousers (provisional name)"*, with a stray `Aucun`
alongside. The record is mis-filled on the disc, and the lower-body arm loads a zero group hash so
the client never asks for it.

**Name confidence:** head and accessories are anchored (the ELF special-cases ids 35 and 38, landing
on the only two soft crushable hats; three colour-set signatures group the accessories
semantically). Upper body and feet were confirmed by observing the fallback render ordinal 0.
**Hands, chest and waist remain ordering-derived** — counts match and colour signatures are
consistent, but the flat string dump's group boundaries are unreliable. The fallback trick would
settle each of them.

### The shop table of the PlayStation 3 plugin

`GET /api/v2/shop/ps3?character=<id>` answers catalogue, balance, owned and worn gear in one
big-endian table, at most `0xC000` bytes. Read from the decrypted `plugin.sprx` (SHA-1 `894fbe50…`,
module offsets): the request is built at `0xF3CC`, the table is checked at `0xF78C` and any reply
is handled at `0x10184`.

| part | size | holds |
| --- | --- | --- |
| header | 16 | `u8` version, always 1; `u8` unread; `u16` slots, items, names, prices; `u16` unread; `u32` reward points |
| prices | 4 × prices | `u32` price |
| items | 4 × items | bits 24–31 colour, 16–23 price index, 13 worn, 12 owned, 0–11 name index |
| slots | 12 × slots | `u16` slot, first item, item count, name offset, description offset, unread; ascending, covering every item |
| names | 2 × names | `u16` text offset |
| identifiers | 2 × items | `u16` item identifier, sent back to buy or equip |
| text | the rest | zero-ended strings; the last byte has to be zero |

* A wrong count, index or last byte, and any status other than 200 or 401, shows "The Reward Shop can't be reached."
* A 401 asks the player to log in again.
* The plugin has no notion of an item that is not for sale, so those are left out unless owned.
* A purchase sends the `price` that was shown. `price_changed`, `not_for_sale` and `item_not_found` show
  "What's for sale has changed."
* Only the first 1,024 bytes of the reply to a purchase or an equip are read, for `"rp":`, so that field stays first.
