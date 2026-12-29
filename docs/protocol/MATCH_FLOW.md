# The match flow: briefing, round, and the game that holds them

**What this file is.** The measured shape of a room over time, from the fifteen
captures in `.pcapngs/`: what the room states about itself, the three phases a
client sees (briefing, round, and the end of a game), and the two kinds of
boundary between them. It is the companion to
[`BRIEFING_FLOW.md`](BRIEFING_FLOW.md), which reads one briefing in detail; this
file reads whole sessions.

Every claim is a measurement from a capture named beside it. Where a capture does
not settle a question it is marked **[U]** rather than answered.

**How it was measured.** Each capture's gameplay session is decoded with the
session key from its two handshake counter bases (`tools/udp_frame.py`), the
operations stream's clock record (`0x1254`/`0x1a54`, body `01 <u16>` in 125 ms
units) is read in order, and the room state is taken from the host's 161-byte
`0x1001` body. The script is the one `tools/udp_flow_summary.py` uses; the fields
below are the ones `docs/analysis/rotation-payload-corpus.md` names.

## 1. The room states its own place

The 161-byte room-state body carries three fields this file reads:

| body offset | field | values measured |
| --- | --- | --- |
| `0x4e` | **number of rounds** | `2` (`joined-on-game-solo`, `started-on-solo-game`), `3` (eleven captures), `6` (`mgo2-game2`) |
| `0x55` | **current rotation slot** | `0`–`14` across the corpus |
| `0x09` | room state | `2` briefing, `3` playing alone, `4` playing, `5` round set (late joiners wait), `6` result screens; `0`, `1` and `7` between rounds |
| `0x1a` | the sixteen rotation triples, three bytes each | rule, map, flags |

The corpus, one row per capture (slot and phase as the host first states them):

| capture | rounds | slot | phase |
| --- | ---: | ---: | ---: |
| `joined-final-round-solo-then-final-round…` | 3 | 0 | 3 |
| `joined-on-briefing-then-game` | 3 | 0 | 2 |
| `joined-on-game-solo` | 2 | 3 | 3 |
| `mgo2-game-failed-memoryviolation` | 3 | 0 | 2 |
| `mgo2-game-joined-when-red-team-then-briefing` | 3 | 0 | 5 |
| `mgo2-game-started-on-briefing` | 3 | 0 | 2 |
| `mgo2-game-started-team-selection-selected…` | 3 | 7 | 3 |
| `mgo2-game1` | 3 | 12 | 3 |
| `mgo2-game2` | 6 | 0 | 2 |
| `mgo2-game3` | 3 | 13 | 3 |
| `mgo2-joined-game-in-progress-last-round` | 3 | 14 | 4 |
| `mgo2-started-briefing-then-solo-game` | 3 | 13 | 2 |
| `mgo2-started-on-game-round1` | 3 | 9 | 4 |
| `mgo2-started-on-solo-game` | 2 | 0 | 3 |

`mgo2-game2` is the outlier and it is real: `6` rounds, a TSNE/SCAP rotation.
`0x4e` is the room's own setting, one value for the room — not a per-map count.

## 2. The rotation is a list of rounds, and a game's rounds repeat its entry

The sixteen triples are **one entry per round**. A game played for several rounds
appears as that many consecutive identical triples, and the room advances the
slot one entry per round — the client's own walk (`FUN_0027bb10`, `3*(slot+1)`,
wrapping past 14; `rotation-payload-corpus.md` §4).

`mgo2-started-on-game-round1` is the measurement. Its rotation, as the room
states it at t+3.3:

```
0:[12,5,0]  1:[3,1,0]  2:[5,1,0]  3:[9,5,0]  4:[10,1,0]  5:[17,1,0]
6:[7,5,0]   7:[4,1,0]  8:[6,1,0]  9:[6,1,0] 10:[6,1,0]
```

Slots **8, 9 and 10 are byte-identical** `[6,1,0]`, the room's stated round count
is **3**, and the room sits on slot 9. That is a game of three rounds of the same
rule on the same map, and it is written as three identical entries.

So a rotation that reads "map 1 twice, map 2 three times, map 3 once" is the six
entries `1,1,2,2,2,3` — the grouping exists on the wire as repetition, and a
reader that only takes `triples[slot]` still gets the right round.

**This host does not state a stage by repetition.** The field holds sixteen triples
and the client walks fifteen, so a Free Battle rotation of nine maps played two
rounds each could not be told one triple per round. A dedicated Free Battle host
states one triple per map, plays it for its rule's round count (two at least), and
moves the slot once the stage's final round is over (`MatchRoundPlanUtils`).

## 3. Briefing

A briefing is a stretch in which the room writes the **operations clock as
`01 00 00`** (a played room) or as the coming round's whole time (a room that has
not played), and in which the clients write their own briefing rows and readies.

| capture | briefing clock | what it is |
| --- | --- | --- |
| `mgo2-started-briefing-then-solo-game` t+57.6 … t+170.4 | `2400` held, `01 60 09` | fresh room: the whole time of the round it precedes |
| `mgo2-started-on-game-round1` t+191.6 … +211.6 | `0`, six writes | after a played round |
| `mgo2-started-on-game-round1` t+526.0 … +598 | `0`, ten writes | after a played round |
| `mgo2-started-on-game-round1` t+1242.2 … +1270.2 | `0` | after a played round |

The other records of a briefing are in [`BRIEFING_FLOW.md`](BRIEFING_FLOW.md) §1–§3:
the client's report (`e1 <slot>`), its five `1d <slot> 00..04` rows and the
22-byte `22 <slot>` row behind them, the host's `e0` publications one per player
in report order, the `0x0b` countdown, and the run the briefing is answered with.

**The round opens on the report that follows the briefing, not on a ready and not
on the clock.** In `mgo2-game-joined-when-red-team-then-briefing` the room readies
`1f 05 01` at t+112.750 and the host's countdown writes its zero at t+113.758 —
the ready set complete, and no round — while that briefing's run lands at
t+132.791, after the client's own records; its synced-table request was at t+57.656. A room
of one arms no deadline at all: its count is held and its round waits for its own
post-briefing report (`BRIEFING_FLOW.md` §2).

## 4. Round

A round opens under the **sibling identifier set** — every identifier of the
briefing's set with bit `0x800` flipped
(`MatchRecordGenerationUtils`) — and writes the coming round's whole clock, which
then counts down in real time on the same stream.

`mgo2-started-on-game-round1`, round after round:

| t | clock | |
| --- | --- | --- |
| +215.6 | `2400` | round opens |
| +522.0 | `32 → 0` | 306 s later: the round's clock runs out |
| +601.4 | `2400` | next round opens |
| ~+901 | `2400` | next round opens — **no briefing between** |
| +1238.2 | `32 → 0` | |
| +1353.3 | `2400` | next round opens |

The clock's own arithmetic is the round's length: 2 400 units × 125 ms = 300 s,
and the open at +215.6 has ended by +522.0.

## 5. The two boundaries

**A round boundary inside a game.** The round ends (its clock reaches 0), the
next round opens on the sibling set, and **no briefing runs**: the t+601.4 →
+1238.2 stretch of `mgo2-started-on-game-round1` is 637 s and covers two
300-second rounds with **no zero-clock stretch anywhere between them**. This is
the round pair the client shows as "ROUND 2/3" then "FINAL ROUND": the game is
still the same, and nothing is re-briefed.

**A game boundary.** The game's last round ends and the room returns to a
briefing: clock `0`, ready set and rows from the clients, the `0x0b` countdown,
and the run the briefing is answered with; the next game then opens on its own
whole clock. The three zero-clock stretches of
`mgo2-started-on-game-round1` are these, and `BRIEFING_FLOW.md` reads the same
shape out of `joined-when-red-team` (two briefings and two games in 930 s).

**A stage's result screens are not a briefing.** The final round of a stage is
followed by the client's own round result, score graph and stage result screens
before the next stage's briefing. In
`rounded-ended-by-reaching-tickets-limit.pcapng` the winning result is written at
t+163.597, the stage's two state writes at t+184.730 — `02 04 02 01 02`
(`state[4]` = winning raw team 1, `state[5]` = its 2 rounds) and `02 07 01 02`
(`state[7]` = the stage's 2 rounds) — and the next stage's
first `0x0b` count at t+208.389 — 44.792 s after the result. Through that stretch
the played round's clock stays where it stopped (`01 8c 07`, 1 932 units, from
t+164.479 to t+204.480) instead of the `01 00 00` a briefing after a round writes.
The host arms the next briefing at the close but holds its count at the whole
briefing time for `MatchScreenTimingsUtils.StageEndMilliseconds` (44.8 s); the
count then moves from 60, and the clock returns to zero.

**What the corpus does not settle [U].** The largest capture's briefings do not
fall on a strict every-third-round grid — one of them follows a single 5-minute
round (t+522.0) — so a room can also re-brief inside a game, which the capture
does not distinguish from a game boundary that arrived early (a player joining,
a rotation change). What **is** settled: a briefing is not owed to every round
(the 637 s pair proves it), every briefing after a played round writes clock
`0`, and a briefing's countdown and ready set are what a round opens from.

## 6. What this host does

`MatchStartRunService.End` closes the round, clears the ready set
(`briefingStates.BeginNextBriefing()`) and then decides the boundary from the
rotation. A round inside a stage closes on the `01 00 00` of §4; a round that is
its stage's last keeps the clock it stopped on through the stage's result
screens, and only the stage end writes the zero — the same `01 00 00` on the wire
once the screens are over. The next round's open writes its whole clock again.

**A stage is what this file's "game" calls a map's run of rounds.** It is a
maximal run of identical rotation triples — same rule, map and options — so a
map played for three rounds is three consecutive copies of its entry, and the
briefing that follows its last round is the room waiting for the next map's
rounds.

The model this file supports, and that the host now follows:

- a **stage** is a maximal run of identical rotation triples, so
  `MatchSettings.IsLastRoundOfGame(n)` is "the entry after this round names a
  different rule or map";
- a round that is **not** its stage's last announces the next round
  21.192 s after its result (`MatchScreenTimingsUtils.RoundEndScreensMilliseconds`;
  ticket-limit capture: result t+74.571, `81 01` t+95.763) — later than that, the
  client leaves room state 6 for the stage result,
  and the round it opens is answered on the client's answer to the lobby-slot
  pair the open publishes: the state write goes out at the open, the pair
  (`85 NN`/`86 NN`) follows it, and the run — the vector, the spawn record and the
  clock — waits for the client's `82 NN`/`84 NN`. In the reference the pair is at
  t+96.497, the echo at t+97.320 and the run burst 0.196 s later; its synced-table request
  at t+95.765 is the record the client sends on its way into the room, and the
  `0x1001` `81 NN` beside it is the lobby-slot confirmation, not a round record.
  A state written over a screen the client is still showing is a round it never
  picks a weapon for and never spawns into. The
  capture measures the pace on a dedicated host: round 1's result at t+65.218 and
  the next round's full vector at t+88.163, 22.9 s later, with no client report in
  between. The 0.19 s in §66 is a client that reported inside the stretch, not a
  gate — the live client of 2026-11-27 reported 2 s after the bound opened round
  2, twice. The stretch itself carries one record beyond the result: the round's
  stopped clock, `01 c7 07` (1 991 units), rewritten byte for byte every four
  seconds and replaced by the next round's `01 60 09` at its open
  (`MatchRecordTimingUtils.ClockPeriodMilliseconds`), and so does the peer's round
  state on `0x1001` (`0b 03`, 29 bytes, every 1.14 s, its closed-round count
  stepping at each close). No briefing, no countdown and no briefing run
  (`MatchStartRunService.WriteBriefingRunAsync` returns between rounds); the
  ready set is cleared at the close either way, so the next round starts from its
  own reports and not from the played round's;
- a round that **is** its stage's last holds its next briefing for
  `MatchScreenTimingsUtils.StageEndMilliseconds` (44.8 s, again a measured client pace,
  not a reference timer) and only then arms it; the clock
  it is held on is `0` once one has played, and the briefing precedes the next
  map's first round;
- a round a **restart vote** ends (`RoundEndKind`) has no result and no screens.
  After `MatchScreenTimingsUtils.VotedEndMilliseconds` the room opens the same round
  again on the sibling set, or goes to the briefing of the same or the next stage;
- a player who joins once the round is **set** (`RoundSetUtils`, room state `5` or
  above) waits for the next round (`LateJoinerService`): the arrays leave the slot
  empty and no spawn entry is written for it.

## 7. Open

- whether a client inside a game is re-briefed when a player joins mid-game [U];
- the phase byte at `0x09` for a game boundary as opposed to a round boundary:
  the corpus shows `2`, `3`, `4` and `5` and none of them is tied to a boundary
  yet [U].
