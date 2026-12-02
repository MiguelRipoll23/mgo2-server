# The host's rule object: carried targets, capture clocks, bases and judges

**What this file answers.** `RULE_WIRE_DATA.md` lists what each rule changes on the
wire and left the objective rules "not host-visible". This file records what the
host's own rule object does — read out of the native port's supervisor
(`system.dll`, RTTI classes `SupervisorH`, `TgtObj`, `SRCap`, `SRRes`, `SRTSne`,
`SRSne`, `SRDm`, `SRTdm`, `SRRepress`) and the PS3 image (`MGO2.ELF`) — and how
`src/GameplayServer/Rules` plays it. **[V]** measured or read, **[I]** inferred,
**[U]** unknown.

## 1. The host owns the objectives

`Gcl_SpawnRugbyTarget` (ELF `0x76CB00`) only spawns a target when `P2P_IsHost`
(`0x26D540`, `instance+0xBCC & 1`) is set, and every judge below starts with the
same host test. A dedicated host is the only host a room has, so nothing objective
happens unless the server plays this part. **[V]**

## 2. Carried targets (`TgtObj`, `online\ruleman\tgtobj.cc`)

| record | identifier | body | direction |
| --- | --- | --- | --- |
| holder | operations `+2` / `+3` (`0x1a56`/`0x1a57`, sibling `0x1256`/`0x1257`) | `00 <slot>` | host → all: the carrier; `ff` none; `fd` sent home |
| request | same | `00 <own slot>` | peer → host: "give it to me" |
| release | same | `00 ff` | peer → host: the target it carried is out of its hands |
| lying | same | `01 00 <x/10 s16> <y s16> <z/10 s16> <tail>` | host → all: where it lies |

* `TgtObj_SendHolderOrRequest` (`0x102E6CC0`): a host writes `00 <holder>` whenever
  the holder changes; a client writes `00 <requested slot>` while the target is
  free, or `00 <holder>` (= `ff`) once the target it held is gone. **[V]**
* `TgtObj_TickOwnership` (`0x102E7690`): the local player near a free target sets
  the request; a target left lying counts its drop timer down and the host sets the
  holder to `-3` (`0xfd`) at zero, raising script event `0x150028`. **[V]** The waits
  are the replays': Capture 60.0 s (9 of 9), Race 30.0 s (423 of 423). **[V]**
* `TgtObj_HolderMustRelease` (`0x102E75F0`) drops the target from a carrier that is
  gone or down; `TgtObj_DropAtHolder` (`0x102E6F40`) leaves it at the carrier. **[V]**

## 3. The rule's state and feed (ELF)

| ELF | effect | holder byte (write offset `40 + index`) | feed |
| --- | --- | --- | --- |
| `Rule_TakeTarget` `0x780200` | taken | `slot & 0x3f` | `04 00 <slot>` (Bomb `0c`) |
| `Rule_DropTarget` `0x781368` | let go | `0x3f` | `04 01 <slot>` (Bomb `0d`) |
| `Rule_HoldTargetInGoal` `0x780058` | put / planted | `slot \| 0x40` | `04 02 <slot>` (Bomb `0e`) |

The round opens with `0x18` (nobody) in both holder bytes, which is the value
`SRRes_Judge` tests for. The offsets are `0x02` write offsets: the replay decoder
reads holders at 40/41 and capture clocks at 42/43, and `briefing-then-solo-game`'s
Capture round opens with `02 2a 04 1e 1e 1e 1e`. **[V]** A received `04` only raises
script event `0x15000b` (`P2P_HandleQueuedOpcode04`), the HUD notice. **[V]**

## 4. The judges

| rule | class / entry | ends early | clock's end |
| --- | --- | --- | --- |
| CAP | `SRCap_Judge` `0x101F5070` | a side's capture clock reaches 0 → that side | lower clock wins, equal draws (`1`) |
| RES | `SRRes_Judge` `0x101F54F0` | GA-KO put in goal → attackers; a side with nobody standing loses | GA-KO held → attackers, else defenders |
| TSNE | `SRTSne_Judge` `0x101F3F90` | a target put in goal → attackers; elimination as RES | defenders **[I]** (tail of the judge unread) |
| BASE | ELF `P2P_ResolveBaseRoundOverVerdict` `0x7A58D0` | one side owns every base → it wins | more bases wins, equal draws |
| TDM | `SRTdm_Judge` `0x101F5BC0` | tickets | more tickets wins (unchanged in this host) |
| DM / SDM | `SRDm_Judge` `0x101F6450` | — | result `1`, no side |
| SNE | `SRSne_Judge` `0x101F4C90` | `SneManager` (dog tags) **[U]** | team record compare; this host keeps its score verdict |

Capture's clocks start at 30 and lose one a second while that side has a target
standing in its goal (63 of 63 replay ticks, 1.0 s apart). **[V]** In a game's
first round team 0 scores at goal A and team 1 at goal B; they swap every round
(328 of 328 puts). **[V]** The attacker is team 0 unless the round's sides are
swapped (`P2P_IsOperationStateSideSwapped`, state block byte `0xa4`). The host's round
advance (`P2P_HostAdvanceRoundState`, `0x7A8AD0`) toggles that byte on every round of
a game when the room's "Teams Switch Positions" switch (`0x20000`) is set, and clears
it for a new game; this server's rooms always set the switch, and the rule engine now
writes `02 a4 01 <0|1>` at each round's open and restates it. **[V]**

Base's gauges ride operations `+0x13`…`+0x17` as `03 <signed progress>`, positive
toward team 0, resting at `1`; a run reaching 37 changes the base's hands. **[V]**
The pace (one step per player per 250 ms) and the 3 m radius are this host's. **[I]**

## 5. What `src/GameplayServer/Rules` does

* `RuleEngineService` ticks on the room beat (`BotActorPublishService.TakeBeatAsync`),
  opens each round's objectives, runs Capture's clocks, Base's gauges and the bomb's
  60 s fuse, restates the standing state every 2 s for late peers, ends the round on
  the judge's early verdict, and leaves the clock verdict in
  `RuleClockVerdictService`, which `MatchResultService.ClockResultAsync` reads.
* `ObjectiveTargetService` is `TgtObj`'s host half; `TargetObjectHandler` hands it
  the peers' requests and releases. A put is detected when a carrier stands within
  3 m of its side's goal (puts land 0–3 m from the goal, 13 of 14). **[V]**
* `RuleJudgeUtils` holds the judges of §4.

**Still open.** Sneaking's tag objects and alert (§7.5) and what a destabilizer does
to a base (§7.4).

## 6. Regenerating the stage tables

`RuleStagePointTableUtils` is generated from the client's stages: read each stage's
`.geom` with `tools/stage-navigation/Stage/StageGeomFileUtils`, name the props
through `.gametools/Haven/dictionary.txt`, and keep `PRP_RUGBY_GOAL_A0`,
`PRP_RUGBY_GOAL_B0`, `PRP_RES_GOAL_00`, `PRP_TEAM_SNEAKING_GOAL_01`,
`PRP_TGT_BOMB` and `PRP_BASE01`…`05`, truncated toward zero, keyed by the map ids
of `docs/analysis/custom-points.md` §5.

`RuleRacePointTableUtils` comes from the same props plus each stage's decompiled
`scenerio/script.gcl` (the GCL extension's output beside `scenerio.gcx`): the Race
placement proc's `[2b1307]` order (`PRP_HOMEGATE_A`, `PRP_HOMEGATE_B`,
`PRP_GATE01`…`10` on every stage), `[e1a01c] -goalA -goalB`, and each
`[a52c7f] -base N -link …` as the mask `1 << N | links`.

## 7. The rest of the rules

### 7.1 The supervisor's fields are state write offsets

The PS3 rule object's holder bytes sit at `+0x74` and are written at offset 40, so a
field at `+n` is write offset `n − 0x4c`. That one mapping lands every field read
here on a measured one: the vote's timer and counts at 8 and 13–15 (the `07`/`08`
samples' neighbours), the holders at 40/41, Capture's clocks — Bomb's defuse counts —
at 42/43, Base's destabilizer bytes at `0x37`/`0x38`, Sneaking Capture's 24 timers at
63–86, and the team counters at `0x5c`/`0x60`. **[V]**

### 7.2 The peers' requests (`P2P_DispatchQueuedRecordsSecond`, `0x757C58`)

| opcode | body | the host does |
| --- | --- | --- |
| `0x14` | — | sends the whole `00` state block back |
| `0x15` | team | steps the team's counter (`Rule_StepTeamCounter`, `0x77C2D0`): down, or up in Sneaking |
| `0x17` | slot, kind, u16 | kind 1: `0x7A24D0(slot, value)` **[U]** |
| `0x18` / `0x19` | index, slot | a per-slot item byte (`Rule_PublishSlotItemRequest`, `0x77EA78`) **[U]** |
| `0x1a` / `0x1b` / `0x1c` | — | the in-game vote (`Vote_Begin` `0x778688`, `Vote_Cast` `0x778428`; 15 s) |
| `0x1e` | slot, side | ask for the side's item (`Base_RequestDestabilizer`, `0x7758D0`; the same per-side byte rule 14 uses for its `-bombkill` count) |
| `0x21`, `0x24` | slot | step a player's statistic |
| `0x25` | byte | `0x77FB40` **[U]** |

A carried target's request is not here: it is the target object's own `00 <slot>`
(§2).

### 7.3 Race (`Race_TickAndJudge` `0x7719C8`, `Race_ApplyGoalUpdate` `0x7716E0`)

Twelve points per stage, two first goals, a link mask per point (§6). A carrier in its
side's goal (3 m; no stage sets `-sec`, so on arrival) scores: the side's counter
steps down, `04 12 <carrier>` is fed (the reader turns it into `0x12`/`0x13` by its own
side), and a new goal is drawn outside both goals, both spawns and the old goal's
links; the side's spawn becomes its old goal and `12 <team | 0x80> <goal> <spawn>` goes
out. The replays agree on the spawn rule, 14 of 14. A counter at zero feeds `04 15`
and wins; at time-up the side with fewer goals left wins, equal draws. **[V]** The
goals a side needs: `-ticket` is unset on every stage, so this host uses the room's
checkpoint count, written big-endian at `0x5c + 4·team`. Race's own start
(`Race_InitTimeAndGoals`, `0x770700`) fills both counters from the room's byte at
block `0x99`, **5** when unset — the same default as the room's checkpoint count — and
writes them through `P2P_WriteOperationStateValue`, which copies the PS3's native
big-endian value into the block. **[V]** `-reset -1` on every stage: goals never move
unscored. The generic start (`Rule_InitTimeAndTicketsFromRoom`, `0x7A4A20`) reads the
round time from block `0x68 + 2·rule` (field 29) and the other rules' counters from
block `0x96` (33 when unset).

### 7.4 Base's destabilizer

`1e <slot> <side>` when the side's byte (`0x37 + side`) is `0xff`; the host writes the
slot there. The supervisor's own reset (`Supervisor_ResetTeamItemState`, `0x774F00`)
gives each side a value at `0x3b + side` — 40 by default (`0x123E2B4`'s static
`0x28`), 0 when a room flag clears it — and sets the byte to `0xff` while that value
is non-zero, `0x00` when it is zero, and **`0xfd` while a per-side timer runs**: `253`
is the side's wait after its destabilizer went off, not the blast itself. The replays
read `254` lost (5 of 6 at the carrier's death). This host loses it at the carrier's
death and frees it a second later **[I]**; the wait's length and the device's effect
on a base are **[U]**. A Base stage places
three bases below ten stage players and five otherwise (`proc56`); one player fills a
base's 37-step meter in the `-time 19` seconds at one step per 0.5 s **[I]**.

### 7.5 Sneaking

**Who is Snake.** The host places every player through `P2P_HostPlacePlayer`
(`0x7A3728`), which runs `Sneaking_AssignSnake` (`0x7A9038`) for rule 4: the slot in the
supervisor's Snake byte (`+0x7a`, write offset **46**, `0x18` at construction) keeps raw
side **2** and role **0**; with no Snake named and two or more players in the room, the
player being placed becomes Snake. A second sneaker (role 1, write offset 49) is added
at twelve players behind a flag that is not read. The host then publishes the two
per-slot tables: `0x85` the side, and `0x86` **the role** — `0x07` for an ordinary
player, `0x7f` vacant — which this server had called "occupancy". **[V]**

This server seats the Snake where the room's sides are read
(`LobbySlotService.ReadAsync` → `SneakingRuleService.Apply`), so every table of a
Sneaking round, the opening run's included, carries side 2 and role 0 for him, and the
rule engine writes `02 2e 01 <slot>` at the open, on a change and with every
restatement. It names the lowest seated player when no Snake is seated **[I]** — the
image names the first player it places — and never a bot.

**Dog tags.** `-SneDogTagComplete 3` is the count that wins; the room states its own
(body `0x8e`), which this server prefers. A team player who takes Snake's tag steps the
team's counter (`Sneaking_OnDogTagCollected`, `0x7A6310`), and the host keeps at most
five tags on the field (`SneManager_sneDogTagAppend`, port `0x1031F5A0`), claimed
through the object-request channel (`ObjReqManager_SendRequest`, port `0x1031BF50`).
This server counts the Snake's tags from the CQC hold-up on a knocked-out enemy it
already reads (`MatchScoreService.NoteDogTag`), and ends the round for raw side 2
(result `4`) once the Snake holds the room's count — `SRSne_Judge` asks the manager
first. **[U]** the tag object's own records, so a tag taken from a player rather than a
bot is not seen; at time-up the score's verdict stands.

**The alert.** `SneManager_RaiseAlert` (`0x78E850`, host) names a spotted player at
write offset `0x58` with a countdown at `0x57` and raises script event `0x160015` —
the replays' `02 57 02 <secs> <slot>`. Not played here.

### 7.6 Sneaking Capture (`SneakingCapture_TickAndJudge` `0x76EFB0`)

One frog. Every slot has a timer of `-time 60` seconds, published at write offset
`63 + slot`; the carrier's runs down, a new carrier loses `-getReduce 3` on pickup, an
empty slot is refilled, and the carrier whose timer reaches zero ends the round with
result `1`. **[V]** `STATE_VECTOR.md`'s "briefing seconds limit" of `0x3c` over vector
61–84 is this run in `mgo2-game2`, a Sneaking Capture round. `-timePenalty` and
`-recovery` are not applied **[U]**.

### 7.7 Bomb (`Bomb_TickAndJudge` `0x764228`)

`-resetcount 3` bombs; a lost one returns after `-resettime 15`; a plant burns
`-time_to_blast 18000` (60 s). The fuse running out is the attackers' round (`0e 05`);
the round's bombs used up — lost or defused — with none burning is the defenders'
(`0e 06/07`); the clock running out with nothing planted is the defenders' (`0e 04`).
Defuses are counted at write offset `42 + side`. **[V]** **The host decides the
defuse** (`TimeBomb_TickFuseAndDefuse`, `0x7E6270`): peers spraying coolant report it
through the device's update (`PlacedDevice_PublishUpdate`, `0x735828`), the host sums
it against `-time_to_defuse 1200` (4 s in the bomb's 1/300 s unit, the unit that makes
`-time_to_blast 18000` the measured 60 s), then counts it (`Bomb_OnDefused`,
`0x764D30`: defused +1, defender statistics, the next bomb sent home with `fd`) and
announces the device's removal (`PlacedDevice_PublishRemoved`, `0x736318`) — the
replays' `0xa0` reason-3 record, 5 of 5. This host sums defenders' bomb updates
(item `0x2e`) as continuous spraying while they arrive within 0.5 s, resets after
`-defuse_clear_time` (7.5 s) without one **[I]**, and does not yet write the removal
record, whose head and tail bytes are not read **[U]**.
