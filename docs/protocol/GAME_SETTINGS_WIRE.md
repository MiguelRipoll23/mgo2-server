# Where a match's rule, map, briefing time and kill limit live

**What this file answers.** A gameplay host needs the rule, the map and the
round's limits to open a round, and none of them is on the gameplay channel. They
are carried by the lobby's `0x4313` reply — the answer to `0x4312`, "get game
details" — and the gameplay channel only carries their *effect*, which is the
round's clock. This file names each field, gives the measured value from three
captures, and marks the two readings that are inference rather than measurement.

It revises one habit in the code: the operations record this server writes when a
round opens was named for the capture it came from (`RoundClockUnits` = 3 360,
one room's 7-minute TDM limit) as if it were a constant.It is a room's own setting for the round's rule — this instance's, for a dedicated
host — and the three captures below show three different values for it.

**Where the code reads each field.** A *player-hosted* room's fields are rows: the
client pushes its settings with `0x4312` and the lobby writes them into the room
row (`games`) and the hosting character's `characters_host_settings`. A dedicated
host — the gameplay server — receives no such push, so the settings it serves are
its own configuration and the room row is written *from* them rather than read
back. `MatchSettingsService` resolves this instance's options,
`MatchRotationUtils` parses the round list and the per-rule bank and turns each
round's rule name into a rule id and its map name into a map id
(`MatchRuleUtils`, `MatchMapUtils`), and `MatchService` writes that rotation into
`games.games` — which is the column the lobby's `0x4313` reply hands a joining
client, so the room a client sees and the rounds this host plays are one rotation
from one source.

| field | where it is read | setting |
| --- | --- | --- |
| game id | `games.id`, the row this host publishes | none: the row is the room |
| game name | this instance's own, and `server-<port>` when unset | `GAMEPLAY_SERVER_GAME_NAME` |
| rotation (rule, map and optional Drebin or Headshots flag, one per stage) | this instance's own, by the decoder's rule names and the room's map names | `GAMEPLAY_SERVER_ROTATION` — `TDM@Blood Bath:DREBIN, TDM@Ambush Alley:DREBIN, …` |
| briefing time | this instance's own | `GAMEPLAY_SERVER_BRIEFING_MINUTES` |
| max players | this instance's own, plus one for the host's seat, which the client takes off again (`0x9B75C4`) | `GAMEPLAY_SERVER_MAX_PLAYERS` |
| team-kill kick | this instance's own | `GAMEPLAY_SERVER_TEAM_KILL_KICK` |
| Sneaking SNAKE defeats | this instance's own | `GAMEPLAY_SERVER_SNAKE_DEFEATS` |
| idle kick | this instance's own | `GAMEPLAY_SERVER_IDLE_KICK_MINUTES` |
| host stance | this instance's own | `GAMEPLAY_SERVER_HOST_STANCE` |
| Capture extra time | this instance's own | `GAMEPLAY_SERVER_CAPTURE_EXTRA_TIME` |
| unnamed host flags bits 0 and 2 | this instance's own | `GAMEPLAY_SERVER_HOST_FLAG0` / `GAMEPLAY_SERVER_HOST_FLAG2` |
| Deathmatch rounds | this instance's own | `GAMEPLAY_SERVER_DEATHMATCH_ROUNDS` |
| Stealth Deathmatch rounds | this instance's own | `GAMEPLAY_SERVER_STEALTH_DEATHMATCH_ROUNDS` |
| Sneaking Capture rounds | this instance's own | `GAMEPLAY_SERVER_SNEAKING_CAPTURE_ROUNDS` |
| Race rounds | this instance's own | `GAMEPLAY_SERVER_RACE_ROUNDS` |
| Deathmatch tickets without a bank | this instance's own | `GAMEPLAY_SERVER_DEATHMATCH_TICKETS` |
| room tail word | this instance's own | `GAMEPLAY_SERVER_ROOM_TAIL_WORD` |
| weapon restrictions | this instance's own `weaponRestrictions` setting (`WeaponRestrictionUtils.FieldOf`); empty is all zero, every weapon offered | the web's game settings page |
| level-limit base | this instance's own | `GAMEPLAY_SERVER_LEVEL_LIMIT_BASE` |
| auto assign teams | this instance's own; clear makes the client show its Red / Blue / Auto screen | `GAMEPLAY_SERVER_AUTO_ASSIGN_TEAMS` |
| round length and kill limit, per rule | this instance's own bank, at the round's rule's own index | `GAMEPLAY_SERVER_RULE_TIMERS` — the reply's seventeen words |

Both names are mapped through the replay console's own tables — `MODE_NAMES` and
`MAPS` of `docs/analysis/replay-console/rpdt.js` — rather than through a second
spelling of them, and a name neither table holds stops the process at startup
(`MatchSettingsUtils.Validate`): a room that runs a rule or a map no client was
told about is a room the client is not playing. Nothing on the gameplay channel
carries the character cap and the briefing at `0x4a` and `0x61`–`0x62`, and the kick and
SNAKE count at `0x4e` and `0x96`; the rest reach a player through the row or the rotation,
which is why the clock below is where their effect is
measured.

## 1. The `0x4313` reply

Layout from [`../PROTOCOL.md`](../PROTOCOL.md) §`0x4313` (the parser at
`0xD44388`, 372 bytes plus 28 per player), read against the decrypted TCP of the
three captures. Only the fields this file is about are repeated here.

| offset | size | type | meaning | measured |
| --- | --- | --- | --- | --- |
| `0x004` | 4 | u32 **BE** | game id | equals the id in the `0x4312` request and in the `0x4320` join |
| `0x008` | 16 | text | game name | `Best TDM [EU]`, `MAFIA TSNE`, … |
| `0x0a8` | 48 | u8×3 ×16 | **round rotation**: 16 triples of (rule, map, flags) | 15 rounds filled, the 16th zero |
| `0x0ea` | 1 | u8 | max players | 16, 17, 8, 12 |
| `0x0eb` | 1 | u8 | current player count | 1 in a room still filling |
| `0x0ec` | 4 | u32 **BE** | **briefing time** | 1 and 2 (minutes) |
| `0x108` | 4 | u32 **BE** | level-limit base | 22, the value `PROTOCOL.md` records |
| `0x10c` | 68 | u32 **BE** ×17 | **per-rule times and rounds** | see §2 |
| `0x160` | 4 | u32 **BE** | `PROTOCOL.md`'s regression guard | 46 = `0x2e`, as documented |

**The u32s are big-endian**, which `PROTOCOL.md` does not say and which is worth
stating: every one of the rows above reads as a sensible small number only in
big-endian — `0x0ec` is `00 00 00 01`, `0x108` is `00 00 00 16` (22), `0x160` is
`00 00 00 2e` (46) — and read little-endian they are `0x01000000` and so on. Both
`0x4312` and `0x4320` agree: the game id they carry is the big-endian reading of
the `0x4313` reply's own id. The rotation's three bytes are single bytes and
depend on no order.

## 2. The rule, the map and the clock

The rule and the map are one triple per round, `0x0a8 + 3 × round`:

```
Best TDM [EU]   round 0..5   rule 1 TDM   maps 5, 4, 3, 2, 10, 6    flags 0x02
MAFIA TSNE      round 0..2   rule 15 SCAP, 7 TSNE, 7 TSNE          maps 4, 10, 7
SNE LOBBY       round 0..14  rule 15 SCAP then 7×14 SNE            maps Blood Bath, Ambush Alley, …
```

Rule ids are the replay decoder's set (`MODE_NAMES` in `rpdt.js`): `0` DM, `1`
TDM, `2` RES, `3` CAP, `4` SNE, `5` BASE, `6` BOMB, `7` TSNE, `8` COOP, `9` TRA, `10` OFFICER_TRA, `11` CLANROOM, `12` SDM, `13`
INTERVAL, `15` SCAP, `16` RACE. Map ids are its `MAPS` table: `1` `n001a` Forest
Firefight … `15` `n015a` Outer Outlet, `17` `sm_dd` Desert Duel, `19` Perilous
Palace, `22` `n020a` Eastern Europe. Both tables were checked against the game's
own stage names in the comments and room names the players wrote
(`MAFIA TSNE` plays TSNE, `SNE LOBBY` plays SNE), which is what makes them worth
reusing rather than re-deriving.

**The per-rule block**, `0x10c`, is seventeen big-endian u32s in the order
`PROTOCOL.md` gives: `SNE t, r | CAP t, r | RES t, r | TDM t, r, tickets | DM t,
tickets | BASE t, r | BOMB t, r | TSNE t, r`. **`t` is minutes and `tickets` is
the round's ticket limit — the count its panel starts on and the deaths that end
it reach.** Measured:

| room | rule in play | its `t` | its `tickets` | the gameplay clock |
| --- | --- | --- | --- | --- |
| `Best TDM [EU]` | TDM | 8 | 55 | **3 840 units = 480 s = 8:00** |
| `vs bots` | TDM | 5 | 50 | **2 400 units = 300 s = 5:00** |
| `MAFIA TSNE` | TSNE | 4 | — | not played in the capture |

The two rooms whose round is captured agree with their own setting to the
second, and `MAFIA TSNE`'s comment says *"4 min rounds"* against its TSNE `t` of
4, which is a third, independent reading of the same field. The gameplay
counterpart is the operations clock: opcode `0x01`, a little-endian u16 of
125 ms units, first written when the round opens and counted down behind it (see
[`BRIEFING_FLOW.md`](BRIEFING_FLOW.md) §3). **480 units are one minute**, so

```
clock units = the round's rule time in minutes × 480
```

For the eight standard rules, the bank's own order is what a room's time comes
from, and a dedicated host states its own bank instead of receiving the client's
push: `GAMEPLAY_SERVER_RULE_TIMERS` is the same seventeen words. The crosswalk
between the rotation's rule IDs and the bank's time entries is SNE 0, CAP 2,
RES 4, TDM 6, DM 9, BASE 11, BOMB 13 and TSNE 15. A round's time is never zero,
because zero is a round that ends as it opens.

The bank supplies no named time/round pair for SDM, INTERVAL, ANEST, SCAP or
RACE. The earlier claim that those rules fall back to the bank's first time is
not established and is withdrawn: the separate gameplay `0b 00` state record
appears to carry per-rule seconds for IDs 12–16, including SDM, INTERVAL, SCAP
and RACE, but no direct client reader of that field has been found. See
[`UDP_SETTINGS_PAYLOAD.md`](UDP_SETTINGS_PAYLOAD.md) for the evidence and
confidence limits; the timer source and effect for these rules remain open.

**The flags byte is the round's mode.** `0x02` is Drebin Points and `0x04` is
Headshots Only (`RoundOption`), which the client draws pink and light blue
(`docs/GATES.md` §2). `pcapng1` carries `0x02` on all of its configured triples and
the Drebin-disabled room carries `0x00` on all of its own, so the byte is a setting
the host states. `0x20` rides beside the radio on two of one room's triples and is
still unnamed. `GAMEPLAY_SERVER_ROTATION` writes `0x02` with a `:DREBIN` suffix and
`0x04` with `:HEADSHOTS`. A dedicated Free Battle host plays each entry as a stage of
its rule's round count — the bank's `r`, or the room's own DM, SDM, SCAP and RACE
setting — and never fewer than two: the last is the final round, followed by the
round result, the stage result and the next briefing (`MatchRoundPlanUtils`). The slot
it states moves once per stage, so a rotation of nine maps fits the sixteen triples
the field holds. A Survival or Tournament host's rotation is the current map stated
twice, and there each entry is one round.

**[U]** the meaning of the raw 14-byte tail at `0x166`–`0x173`. The native
`0x4313` parser does not expose fields within it, and no field-level consumer
has been found. In matched captures, bytes `0x166`, `0x168` and `0x16a`
correlate with state-field-29 entries 12, 13 and 15 multiplied by 60; that
does not establish the old claim that the tail is a five-byte timer bank.
See [`UDP_SETTINGS_PAYLOAD.md`](UDP_SETTINGS_PAYLOAD.md) for the likely
per-rule interpretation of those state entries.

## 3. Which limits a round ends on — and why a relay cannot end one

`tickets` is the round's ticket limit, and a round ends on whichever of the two
limits comes first: the clock (`0x01` reaching zero) or a side's tickets reaching
zero. A ticket is spent by that side's own death, which is the count the
`0x1001` ticket record steps down (§4), so the side whose deaths reach the rule's
`tickets` loses and the other side takes the round. `vs bots` played three rounds of a 50-ticket, 5-minute TDM and all three
ended on the clock — the note's *"40 kills to win"* does not appear on the wire
for that room (its `tickets` reads 50); the note is the player's recollection and
the field is the measured value.

**Nothing on the gameplay channel counts kills for a host.** Every scoreboard
record in the captures travels host → client, and so does the kill feed
(`0x254` opcode `0x09`, two bytes). The clients send their own position and
state (`0x8077`/`0x8877`) and nothing that says "I killed". A host that only
relays the records cannot know a round's winner, which is the finding
`BRIEFING_FLOW.md` §6 leaves open.

**What this server does with it.** It keeps its own count and publishes it
(`MatchScoreService`, `docs/GAMEPLAY_SERVER.md` §3.1): a death when a player's
own vitals report health `0`, a kill and its death when a kill feed record
arrives (`OperationsStreamHandler`), and a side's total from the opposing side's deaths
until a feed names one (`MatchScoreService.TeamLimits`). A round ends when a
side's deaths reach the ticket limit this host is configured with — the same
count its ticket panel steps down — and the other side takes it; a room that
states no limit plays its clock out.

## 4. The scoreboard, if a host has a score to publish

The per-player scoreboard rides the roster identifier as payload type `0x0b`:

```
[0x0b, lobby slot + 1, 21-byte bit mask (LSB first), one value per set bit]
```

with each value a little-endian u16 except bit 1 and bits 128..152, which are one
byte — `rpdt.js`'s rule, and it holds on 10 135 of 10 301 replay records. Decoded
from the live captures it moves exactly as a scoreboard should: in
`joined-when-red-team`, slot 1's `kills` (bit 5) steps 1, 2, 3, 4, 5 while the
players it kills (`0x1001 0x0b` on slots 6, 7, 8) take `deaths` (bit 6), and its
`score` (bit 8) climbs 3, 7, 13, 20, 28. Named bits: **5** kills, **6** deaths,
**8** score, **11** headshots, **152** last-result code, **153** streak (the kill
run after a kill, the consecutive-death count after a death). Bit 8 is the score
itself — a TDM kill's award is 3, plus 1 for a headshot — so a first kill's
`KILL COUNT +3` is that award, not the streak (`RULE_WIRE_DATA.md` §8); the death
side of the same score is the rule's death score penalty.

A team's total is the sum over the slots the lobby-slot arrays assign to it: the
`0x85`/`0x86` pair (`0x1001`, 26 bytes, `TeamArrayFramesUtils`) says which slot
holds which team and which slots are occupied. That pair is the only place on the
gameplay channel a team is named; the round's *result* is `state[2]` of the
operations state block, coded `2` = raw team 0, `3` = raw team 2.

The pair is written from the room's own rows — `game_players.team` for the side,
the roster's session slot for the slot (`LobbySlotService`) — and it names the
plain raw values the captures write: `0` and `1` for a player whose side is known,
and `0xe0` for one the room puts on no side. What a *scoreboard* is summed
against is therefore in place, and the counting is this host's own:
`MatchScoreboardFramesUtils` builds the body, `MatchScoreService` counts, and
`ScoreboardPublishService` writes each delta to the peer it came from and to the
room (`GAMEPLAY_SERVER.md` §3.1; what is left of the score is its §5 item 4).

**A death also states its side's remaining tickets.** The working host answers
every death with an eleven-byte `0x1001` body
`0b 00 00 00 <side> 00 00 00 00 <left> 00`, where `<side>` is `0x08` for raw team
`0` and `0x40` for raw team `1`, and `<left>` is a little-endian count that steps
down one per death of that side from the round's limit. Measured on
`game-with-bots-workingserver`: `19` at t+40.85, `18` at t+45.61, `17` at t+52.01
and `16` at t+53.75 for team `0`; `19` at t+55.26, `18` at t+80.75 and `17` at
t+87.88 for team `1` — against the twenty tickets the room's own body states at
`0x5a`/`0x5e` (§2). `TeamTicketBodiesUtils` builds it and
`ScoreboardPublishService` writes it with the deltas; a host that writes none
leaves both sides on their starting number for the whole round.

**The count the panel starts on is the count the round ends on.** Both the pair
at `0x5a`/`0x5e` and the records `TeamTicketBodiesUtils` writes come from the
round's own ticket limit, and `MatchResultService.TicketsReachedAsync` ends the
round when a side's deaths reach that same limit. The reference capture's panel
held forty while its bank's word read fifty (`bots1.pcapng` of 2026-11-11 12:34
writes `0b 00 00 00 08 … 32 00` and `… 31 00` where the panel shows forty);
counting from the bank's word there wrote records the panel could not draw.

## 5. Reading this from a capture

```bash
python3 tools/pcap_decrypt.py CAPTURE.pcapng --type tcp --json > tcp.json
# 0x4313 replies: 372-byte settings block + 28-byte player entries
python3 tools/pcap_decrypt.py CAPTURE.pcapng --type udp   # the gameplay channel
python3 tools/udp_briefing_flow.py CAPTURE.pcapng         # briefing, reports, round open
```

`pcap_decrypt.py --json` emits the frame's `cmd`, `rel`, direction and full
payload as hex, which is what the field offsets above are read against.

## 6. Open

* **[U]** the rotation's flags byte (§2).
* **[U]** the u8 timer bank at `0x166`, and therefore the round length of SDM,
  INTERVAL, SCAP and RACE rooms as the *client* states it. A dedicated host no longer
  needs it (its round length is its own setting), and a player-hosted room's use of
  it is the lobby's.
* **[U]** whether the first round a client plays is always the rotation's round
  0 — no capture joins a room early enough to see a rotation advance, and the join
  result does not say: its last two bytes are the current round's *rule and map*
  (`docs/PROTOCOL.md` §`0x4321`; `briefing-then-solo-game` answers `00 03 07`, which
  is its rotation's entry four, `CAP @ Blood Bath`), so the recorded room was four
  rounds in when the client joined and the pair is a round and not an index.
* **[V]** what this host does with the column, since nothing maintained it before:
  `MatchService` keeps `games.current_game` on the entry it is playing — one less
  than the count of rounds opened, modulo the rotation, written when it changes; a
  stage end stages the next entry when its briefing begins. That entry
  is the one the room list and the join result name — the join answer states its
  rule and map, the list entry the same pair — and the one the host's own records
  are written on, so a browse screen and the map a joiner loads are one round. Left
  at zero it named the rotation's first entry for the life of the container, which
  from the second round on is a room naming one map and a client standing on
  another.
* **[I]** that a rule's `tickets` ends a round on its own; no capture holds a
  round that ended on kills.
