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

### 2.1 The PS3 image's own `TgtObj` (ELF, 2026-12-16)

| ELF | name | what it does |
| --- | --- | --- |
| `0x798EE8` | `TgtObj_TickOwnership` | a client near a free target writes `00 <own slot>` every 2250 ms while `TgtObj_CanSlotTake` passes; a **carrier's own client that can no longer hold it writes `01 <own slot> <x/10> <y> <z/10> <yaw>`** (not `00 ff`); the host counts a lying target's return down and sends it home (`-3`) |
| `0x7903F8` | `TgtObj_CanSlotTake` | phase 3–5, a live actor, the rule's per-slot check and a 4.5 s cooldown since the last holder change |
| `0x7907F8` | `TgtObj_IsSlotOnAttackingSide` | the rule's per-slot check of Rescue and Team Sneaking: only the attackers take. The defenders never can |
| `0x791510` / `0x762390` | `TgtObj_CanSlotTakeBomb` / `Bomb_GetBombsLeft` | Bomb's: the attackers, while they have bombs left |
| `0x78F3E0` | `TgtObj_IsSlotOnPlayingTeam` | the other rules': either side |
| `0x78F780` | `TgtObj_IsPlayerFreeToCarry` | the actor's own half of the check |
| `0x7902D0` / `0x790200` | `TgtObj_HolderMustRelease` / `TgtObj_NoteHolderChange` | the carrier lost it; the change that starts the 4.5 s cooldown |
| `0x7972F8` | `TgtObj_OnHolderRecord` | host: a slot ≥ 0 is a request (`CanSlotTake`), a negative byte is applied as is; client: applied as is |
| `0x797DA0` | `TgtObj_OnLyingRecord` | host: taken only from the target's holder, then holder −1 at the given place |
| `0x796B68` | `TgtObj_SetHolder` | holder −1 → the host writes `01 <host slot> x y z yaw`; anything else → `00 <holder>`. **An unchanged holder still runs the lose and gain hooks on the carrier's client** |
| `0x790088` / `0x791348` / `0x791278` | `TgtObj_Send{Holder,Lying,Fall}Record` | `00 <b>`, `01 <b> x y z yaw`, `02 x y z` |

What the SaveMGO replays add (24 survival matches, `.gametools/replays/survival`, 2026-12-13):

* A drop is `01 …` + `04 01` + holder byte `0x3f`; no `00 ff` (Capture 121 of 121).
* A Capture put (`04 02`, holder `slot | 0x40`) writes **no** target record: the carrier keeps
  the target, and the flag stays until it loses it (52 of 52 puts end in a drop). `04 02`
  repeats with the holder unchanged when the carrier steps back into the goal.
* A Team Sneaking put and a Bomb plant write `00 fe` (holder −2, set down as an object).
* A Rescue put ends the round with no feed and no holder write.
* The holder record is written only on a change (132 takes, 132 records).
* Carrying changes neither the pose nor the weapon record: a carrier shoots as usual.
* A dead carrier's target is written about 1700 units above its feet and falls from there.
* A plant holds the bomb (`00 2e 00 00 01`) through the motions `0x046` (0.4 s), `0x047`
  (2.8 s) and `0x048` (0.5 s) on the idle state; the bomb stands about 3.7 s after it began.
* A defuse holds the coolant (`00 0c 00 00 00`) on the acting state `70`, after 70 ms `72`,
  with target `ff` and the point sprayed at.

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
| CAP | `SRCap_Judge` `0x101F5070` | a side's capture clock reaches 0 → that side | lower clock wins, equal draws (`1`); with the room's Capture extra time (body `0x97`), equal clocks play on until they part **[I]** |
| RES | `SRRes_Judge` `0x101F54F0` | GA-KO put in goal → attackers; a side whose players are all dead, stunned, asleep or surrendered loses, both sides at once → attackers (ELF `Rescue_ResolveRoundOver` `0x767340`) **[V]** | GA-KO held → attackers, else defenders |
| TSNE | `SRTSne_Judge` `0x101F3F90` | a target put in goal → attackers; elimination as RES | defenders **[I]** (tail of the judge unread) |
| BASE | ELF `P2P_ResolveBaseRoundOverVerdict` `0x7A58D0` | one side owns every base → it wins | more bases wins, equal draws |
| RACE | ELF `Race_TickAndJudge` `0x7719C8` | a side's counter reaches 0, or any goal in extra time | fewer goals left wins; equal counters with block `0x9d` set → extra time (`04 14`), else a draw |
| BOMB | ELF `Bomb_TickAndJudge` `0x764228` | fuse out → attackers; bombs used up → defenders | defenders; **a burning bomb holds the clock** (the fuse is swapped in for it) |
| TDM | `SRTdm_Judge` `0x101F5BC0` | tickets | more tickets wins (unchanged in this host) |
| DM / SDM | `SRDm_Judge` `0x101F6450` | — | result `1`, no side |
| SNE | `SRSne_Judge` `0x101F4C90` | `SneManager` (dog tags) **[U]** | team record compare; this host keeps its score verdict |

Capture's clocks start at 30 and lose one a second while that side has a target
standing in its goal (63 of 63 replay ticks, 1.0 s apart). **[V]** **Two targets in one
goal drain it twice as fast**: the goal tick nets team 0's held targets as +1 each and
team 1's as −1 each, and drains only the netted side's clock by the net's size
(`CaptureGoal_DrainClockByHeldCount`, `0x78D6C0`: net × frame time; the goal test is
`CaptureGoal_ContainsPoint`, `0x78D698`). **[V]** **Both goals holding a
target sets both clocks back to 30** — the panel's "If both goals have a KEROTAN or
GA-KO, the timer is reset". `Capture_TickGoalHolds` (`0x7653A8`) counts team 0's
goal as +1 and team 1's as −1, and at a net of zero calls `Rule_ResetObjectiveClock`
(`0x7488C0`) with the `-time 30` × 3000 that `Gcl_CaptureSetParameters`
(`0x766CD8`) stored. The reset is gated by `Capture_ShouldResetClocks` (`0x748F00`):
for rules 3 and 15 it reads the round clock the `01` operations record keeps in sync
(`Operations_OnRoundClockRecord` `0x753B10` → `RuleManager_SetSyncedClock` `0x77BBD0`,
rule `+0xAC`) and skips the reset once that clock is at zero, so in extra time the
clocks run on. **[I]** that `+0xAC` is that clock: the setter's only callers are the
two `01` record handlers, which store `units × 50` there. In a game's
first round team 0 scores at goal A and team 1 at goal B; they swap every round
(328 of 328 puts). **[V]** The attacker is team 0 unless the round's sides are
swapped (`P2P_IsOperationStateSideSwapped`, state block byte `0xa4`). The host's round
advance (`P2P_HostAdvanceRoundState`, `0x7A8AD0`) toggles that byte on every round of
a game when the room's "Teams Switch Positions" switch (`0x20000`) is set, and clears
it for a new game. The byte is in the **room's** state-0 block, field 53, and travels on
`0x1001`: `swap-spawnpoint-side-between-rounds-enabled` opens round 2 with
`0b 00 01 20 00 00 00 00 28 07 01 02 01` (fields 0, 13, 51, 53). It must arrive before the
stage reloads, because `Gcl_CaptureSetParameters` places both goals once, through
`P2P_GetSideOfTeam` (`0x7502D8`). An operations write `02 a4 01 01` on `0x1254` does not
reach it: that handler (`Operations_OnStateWriteRecord`, `0x753A18`) writes the rule
object's own block, so the client kept round 1's goals while the host judged them
swapped. **[V]**

The teams stay as they are on a swapped round; what moves is each team's spawn, to the other
side's markers of the same rule. The host
writes it itself in the `0x1001` kind `04` entries: the same capture has team 0 at
(-23750, 20750) in round 1 and at (20750, -23750) in round 2 (t+72.422), beside the team
areas that swap owners. **[V]**

Base's gauges ride operations `+0x13`…`+0x17` as `03 <signed progress>`, negative
toward team 0 and positive toward team 1, from `0` at the open. **The clients step them,
the host keeps them** (`RepressBase_*`, ELF `0x73F658`–`0x741710`) **[V]**:

| Function | Address | What it does |
|---|---|---|
| `RepressBase_SendLocalStep` | `0x7411B8` | A client whose living player stands in the base (and is not held, stunned or similar) writes a step request on the base's object every `0x5DC` ticks (0.5 s): `02 <slot>` from side 0, `01 <slot>` from side 1. It never looks for the enemy. |
| `RepressBase_Tick` | `0x741710` | Host: drains the requests (`01` +1, `02` −1, `00 <slot> <delta>`) into `RepressBase_ApplyStep`; settles the owner; writes `03 <progress>` whenever the value moved. Client: reads `03`. |
| `RepressBase_ApplyStep` | `0x73F658` | A step against the gauge's sign zeroes it first; a step by the owning side on a gauge short of the threshold starts from ±threshold. |
| `RepressBase_DrainStepRecords` | `0x740CA0` | The same drain as the tick's, kept apart. |
| `RepressBase_TickOccupantTimers` | `0x740248` | Host: per-player time in the base, for the lobby statistics. |
| `RepressBase_CreditSideInside`, `RepressBase_NoticeSideInside` | `0x740530`, `0x7406A0` | Host: statistics and notices for a side's players inside a base. |

The threshold is the object's `+0xF4`, twice `NewRepressBase -time`; every stage passes
19, so **38**. At ±38 the sign names the owner; at ±76 the gauge is clamped back to ±38
(the replays' `75 → 38`); below 38 the owner stays, so a base under attack is still its
owner's until the attacker fills it. In all 24 survival replays a round won on bases ends
on the beat its last base reaches ±38, all-negative rounds read result `2` (team 0) and
all-positive ones `3`, and a contested base flickers between the two sides' steps.
The rule's judge (`RepressBase_RuleTickAndJudge`, `0x7A5EF0`, with
`RepressBase_CountOwnedBy` `0x73E718` and `RepressBase_GetBaseCount` `0x73E6F8`) ends the
round for a side owning every base and, at time-up, for the side owning more (equal
draws, result `1`); it has no extra time.
`BaseCaptureService` does the same from the peers' requests (`BaseGaugeHandler`, not
relayed) and steps for a bot standing within 2 m of a base at the client's pace, one step
per 0.5 s, unless it is stunned, asleep or held. The 2 m circle is this host's **[I]**; the
client's box (`BaseArea_ContainsPoint`, `0x785BE0`) reaches 2 m to each side.

**What changes the pace.** Only the number of players stepping. `base-enemy-won-first-round`
shows one step per 0.5 s with one player on the base (t+29.08), two with two (t+37.08), a
gauge that keeps its value once the base is empty (nothing decays it), and a contested base
whose owner's step returns it to 39 and whose enemy's step takes it to −1 (t+233.0 to
t+237.9), so it never fills. **[V]**

## 5. What `src/GameplayServer/Rules` does

* `RuleEngineService` ticks on the room beat (`BotActorPublishService.TakeBeatAsync`),
  opens each round's objectives, runs Capture's clocks, Base's gauges and the bomb's
  60 s fuse, restates the standing state every 2 s for late peers, ends the round on
  the judge's early verdict, and leaves the clock verdict in
  `RuleClockVerdictService`, which `MatchResultService.ClockResultAsync` reads.
* `ObjectiveTargetService` is `TgtObj`'s host half; `TargetObjectHandler` hands it
  the peers' requests, their `00 ff` releases and their `01` drops (§2.1). The holder
  bytes are restated every 2 s; the target objects' `00 <holder>` is not. A put is detected when a carrier stands within
  3 m of its side's goal (puts land 0–3 m from the goal, 13 of 14). **[V]**
* `RuleJudgeUtils` holds the judges of §4.
* A box's item (drum can, ENVG) is dropped by its carrier's own client
  (`WorldObject_PublishDrop`, ELF `0x729888`: action 4, object id `slot << 11 | serial`).
  The client asks with event `0x04` (state 0, action 4); the host publishes the group as
  `0x64` (state 3), its head under the payload class bit, to every peer, the dropper included
  (`PlacedDevice_HostPublishEntry`, `0x7306C0`); `WorldObjectPickupHandler` does the same.
  `CarriedItemService` writes the group itself only for a carrier who left the round. **[V]**
* The host dispatches an object request on its event byte's low four bits, the action, and
  ignores the state bits (`PlacedDevice_HostDispatchAction`, `0x7321C0`): a dropped object
  the asker still holds at state 0 is taken with `03` and removed with `02`, the same
  requests as a box's `63`/`62`, and answered `83`/`a0` alike. `WorldObjectPickupHandler`
  matches on the action the same way. **[V]**

**Past the clock.** `RuleJudgeUtils.HoldsAtTimeUp` names the rounds that play on once
their clock is out: a burning bomb, and a level Race or Capture round with its extra time
on. `RuleClockVerdictService.Holds` carries that to the round's time limit
(`MatchResultService.HoldsPastTimeUp`), which keeps waiting while the rule ends the round
itself. Race and Capture only get extra time on a stage whose placements are read. The
objective notices the server feeds are listed in `docs/IN_GAME_MESSAGES.md` §3.

**Still open.** Sneaking's tag objects and alert (§7.5).

## 6. Regenerating the stage tables

`RuleStagePointTableUtils` is generated from the client's stages: read each stage's
`.geom` with `tools/stage-navigation/Stage/StageGeomFileUtils`, name the props
through `.gametools/Haven/dictionary.txt`, and keep `PRP_RUGBY_GOAL_A0`,
`PRP_RUGBY_GOAL_B0`, `PRP_RES_GOAL_00`, `PRP_TEAM_SNEAKING_GOAL_01`,
`PRP_BOMB_AREA01`/`02` and `PRP_BASE01`…`05`, truncated toward zero, keyed by the map ids
of `docs/analysis/custom-points.md` §5. Each row also carries the stage's Bomb
`-resettime`, read from its decompiled script
(`node .gametools/gcl-vscode-0.1.7/bin/gcx.js decompile <stage>/scenerio.gcx <out> --key stage/<stage>`,
then the `[79146e]` line).

For a map that is not in the tables yet, `tools/extract_stage_tables.py` prints these rows and those of the area tables
below from the stage folder and its decompiled script.

**The bomb is planted in an area, not where it lies.** `PRP_TGT_BOMB` is the bomb's
start beside the attackers' spawn on every stage; the Bomb setup proc raises a
`NewRepressBase` (`Gcl_NewRepressBase` `0x73F950`) on `PRP_BOMB_AREA01` and on
`PRP_BOMB_AREA02`, and those two are the target areas the rule's panel names.

**A player plants by setting the bomb down as a device.** Every peer that learns of the
device builds the time bomb (`TimeBomb_Construct` `0x7E7A10`), which ends in
`Bomb_MarkPlantedIfBombRule` (`0x7639E0` → `Bomb_MarkPlanted` `0x762898`: planted flag
`0x80`, planter at `+0x70`, fuse × 10 at `+0x20`); on the host it then calls
`TargetManager_HoldTargetInGoal` (`0x748978`), which feeds `04 0e`. The area check is
the planter's own client's ("Bomb can only be placed in certain areas"). This host
reads the plant from the world-object stream: a set-down head `00 65 <n> <slot << 3> …`
followed by the item `01 2e …` (and the position record, which places the lying
target). Its own bots, which write no device, still plant by standing within 3 m of
an area.

`Match/StageAreaTableUtils` and `Match/StageRaceAreaTableUtils` hold the areas the run writes
as kind `0x01`/`0x02` records (`Match/StageAreaUtils`). They come from the same `.geom` props,
but each name is hashed directly with `StageNameHashUtils.Hash` rather than looked up in
Haven's dictionary, which lacks some of them (`PRP_BOMB_AREA01`). Per stage: the ten
`PRP_<TDM|CAP|BOMB|CT>_SUPBASE_A/B`, `PRP_DM_SUPBASE` and `PRP_SCAP_SUPBASE`; `PRP_HOMEBASE_A/B`
with `PRP_RES_HOMEBASE_A01`…`04`/`B01`…`04`; `PRP_BASE01`…`05` with `PRP_RES_BASE0N_01`…`04`;
`PRP_BOMB_AREA01/02`; and for Race `PRP_HOMEGATE_A/B` and `PRP_GATE01`…`10` with their
`PRP_RES_*` corners, all truncated toward zero. Which rule raises which is each stage's
`proc 46`/`55`/`56`/`58`/`59`/`60`; every stage's script names the same props.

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
out. The replays agree on the spawn rule, 14 of 14. **The carrier keeps the target
through a goal and runs on to the next one**: the tick changes no holder for an ordinary
goal, and in the four survival Race replays no `04 12` is followed by a drop or a
return (one carrier scores twice in 17 s). Only the round's last goal sets the target
down (`TgtObj_SetHolderByIndex(i, −2)`, `00 fe`). **[V]** A counter at zero feeds `04 15`
and wins; at time-up the side with fewer goals left wins. Equal counters draw unless block
byte `0x9d` (room body `0x99`, `GameplayServerHostFlag2`, set by default) is set: then
`P2P_ResolveRoundOverByTeamCounters` (`0x7703E0`) feeds `04 14 00` once ("Entering Extra
Time!") and keeps the round open, and the next goal by either side feeds `04 15` and wins.
**[V]** The
goals a side needs: `-ticket` is unset on every stage, so this host uses the room's
checkpoint count, written big-endian at `0x5c + 4·team`. Race's own start
(`Race_InitTimeAndGoals`, `0x770700`) fills both counters from the room's byte at
block `0x99`, **5** when unset — the same default as the room's checkpoint count — and
writes them through `P2P_WriteOperationStateValue`, which copies the PS3's native
big-endian value into the block. **[V]** `-reset -1` on every stage: goals never move
unscored. The generic start (`Rule_InitTimeAndTicketsFromRoom`, `0x7A4A20`) reads the
round time from block `0x68 + 2·rule` (field 29) and the other rules' counters from
block `0x96` (33 when unset).

**A lost target does not move the checkpoints on any stage.** The rule's note
(lobby `0x061d5e`) says an unretrieved dropped target resets "and the checkpoint will
change", and `Race_TickAndJudge` has that path: once `+0x630` (time since the last
goal update) passes `+0x24`, the host redraws both goals unscored
(`Race_ApplyGoalUpdate(…, 0)`). `+0x24` is `Race_ConfigureFromStage`'s (`0x772A00`)
third option × 3000, and every stage writes `[75229f] -reset -1`, so the path never
runs. **[V]** the third option is `-reset`: `Race_ConfigureFromStage` reads `ticket`,
`time`, `reset`, `propA`, `propB` and `tgtReset` in that order. The lost target itself waits the sixth option, default
30 s (`Rule_SetTargetReturnWait`), which is the replays' 30.0 s.

### 7.4 Base's destabilizer

**Each side has a byte and a count.** The byte is at write offset `0x37 + team`, the
count at `0x3b + team`, four teams each. **[V]**

| Byte | Meaning |
|---|---|
| a slot | who carries it |
| `0xff` | the side may buy |
| `0xfe` | not earned: the count is above zero |
| `0xfd` | the side's wait runs |

`Supervisor_ResetTeamItemState` (`0x774F00`) opens the count at the stage's default (the
image's static is 40; real hosts write 60), or at 0 when bit 2 of the round's rule flags is
set, a Drebin Points round (`Rule_GetRoundRuleFlags`, `0x7501A8`). Three of the four Survival
replays under `.gametools/replays/survival/BASE` open on `fe fe` / `3c 3c`, match 73788 on
`ff ff` / `00 00`.

**Holding bases earns it.** While every living player in a base is on one side, the host
takes one off that side's count per player per second (`RepressBase_Tick`, `0x741710`,
through `Supervisor_StepTeamItemCount`, `0x7755D0`). At 0 the byte turns to `0xff`
(`Supervisor_TickTeamItemState`, `0x7752A8`). **[V]** with the replays' `02 3b 01 <n>` runs.

**The purchase.** The peer sends `1e <slot> <side>` when it reads `0xff`. The host
(`Supervisor_GrantTeamItem`, `0x775780`) writes the slot, starts the count over and answers
`0a <slot | 0x80>`; a refusal is `0a <slot>`. `13 <slot>` on the HUD stream (`0x1a58`)
announces it. Match 73771: `0a 8f`, `02 38 01 0f`, `02 3c 01 3c` at 247.38 s, `13 0f` at
247.69 s.

**The carrier falls.** The byte goes to `0xfe`, because the purchase put the count back to
60, or to `0xfd` while a wait runs; `16 <slot>` on the HUD stream names the carrier. The next
one has to be earned again.

**The set-down.** `Supervisor_SpendTeamItem` (`0x775630`) turns the byte to `0xfd` for at
least 5 s, and `15 <slot>` announces it. The device aims at the enemy's main base wherever it
lies (`Destabilizer_Construct`, `0x7DEC70`), and nothing stops its 5 s fuse
(`Destabilizer_TickFuse`, `0x7DD5D8`). This host reads the set-down as the time bomb's
(head `00 65`, item `01 44`) **[I]**.

**It goes off.** `HomeBase_PostAttackedNotice` (`0x743638`, host only) writes
`00 <planter>` on the **attacked side's main base**, object `0x265 + team` (`0x1a65`,
`0x1a66`). That record is the whole effect. Each client (`HomeBase_OnAttackedRecord_C`,
`0x7438E0`) shows "Your main base is under attack!", takes SOP down for the attacked side
(`Sop_StartOutage`, `0x75B5A8`, `[316b66]` × 3000, 25 s by default), starts the planter's
side's wait of the same length, and the planter's own client awards its points. The outage is
the client's: the host leaves the links in `0x0a61` alone, and a death ends it. The host also
steps the planter's counter at `0x84` (scoreboard bit 57), which BASE's score row pays at 10
(column 15 of `Match_RecomputePlayerScores`, `0x7619F0`, reads `+0x6a`). **[V]** No replay in the repository holds a detonation.

A Base stage places three bases below ten stage players and five otherwise (`proc56`); one
player fills a base's 38-step threshold in 19 s at one step per 0.5 s (see the gauge table
above).

**The other two Base counters.** `RepressBase_Tick` (host only, round running) also steps:

| Live counter | Scoreboard bit | Score column | When |
| --- | --- | --- | --- |
| `+0x66` capture time | 55 | 13, pays 1 | every 12000 ticks (4 s) a player stands on a base with one side on it, unless its side owns the base; stepping off starts the 4 s again, a contested base holds them |
| `+0x68` bases conquered | 56 | 14, pays 5 | the base changes hands: every living player of the new owner's side on it, contested or not |

**Who is on a base.** `BaseArea_ContainsPoint` (`0x785BE0`) tests a box turned with the
prop, ±2000 on both ground axes and −1000 to +2000 up. This host has the bases' points and
not their turn, so it takes a player's own step requests, which its client writes from
inside that box alone, as standing there for 1.25 s. A bot is on a base within 3000 of its
point **[I]**.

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
This server runs the tags itself (`DogTagService`): one falls out of a body search, a
carried body put down, or Snake's shake-down of a surrendered enemy, and Snake collects it
by standing on it. The round ends for raw side 2 (result `4`) once Snake's side holds the
room's count — `SRSne_Judge` asks the manager first; at time-up the score's verdict stands.
**[I]** The shake-down's tag falls at the motion's mark: the client wants a button press there,
which no record carries (`BodySearchUtils`).

**The alert.** `SneManager_RaiseAlert` (`0x78E850`, host) names a spotted player at
write offset `0x58` with a countdown at `0x57` and raises script event `0x160015` —
the replays' `02 57 02 <secs> <slot>`. The clients turn Snake's camouflage off until the
countdown, ten seconds, reaches zero. An enemy's hit or hold on Snake starts it; the
Mk. II never does. Team Sneaking has its own of five seconds for the whole sneaking team
(`TeamSneaking_OnHitRaiseAlert`, `0x76B3D0`) and Stealth Deathmatch one per player
(`StealthDeathmatch_OnHitReveal`, `0x769A08`). This server plays all three
(`SneakingDiscoveryService`).

**The CAUTION countdown is Team Sneaking's and Stealth Deathmatch's only.** The client
loads the panel (`tsm_timer.la2`, `CautionTimer_Create`, `0xB9D798`) when its HUD is built,
and only for rules 7 and 12 (`HudActor_Create`, `0xB31D60`). `CautionTimer_Tick`
(`0xB9D950`) opens it once the seconds of the alert, or of the reader's own reveal, are
above one, and counts them down; no record of its own is needed. `Supervisor_UpdateHudValues`
(`0x777140`) gives the HUD those seconds for the same two rules. In Sneaking the panel does
not exist, so a discovered Snake gets the "!" and no CAUTION text, whatever a
host sends. The clock's own CAUTION label (`HudClock_TickTime`, `0xB4A700`) is
something else: a side is about to lose. **[V]** from the image, not on a live client.

### 7.6 Sneaking Capture (`SneakingCapture_TickAndJudge` `0x76EFB0`)

One frog. Every slot has a timer of `-time 60` seconds, published at write offset
`63 + slot`; the carrier's runs down, a new carrier loses `-getReduce 3` on pickup, an
empty slot is refilled, and the carrier whose timer reaches zero ends the round with
result `1`. **[V]** `STATE_VECTOR.md`'s "briefing seconds limit" of `0x3c` over vector
61–84 is this run in `mgo2-game2`, a Sneaking Capture round.

**A defeat away from the frog lowers the victim's timer.** The rule's second panel
reads, in all five languages, that defeating a player other than the carrier, while
not carrying, "will reduce time on the defeated opponent's counter". The host's defeat
handlers (`SneakingCapture_OnPlayerDefeated` `0x76E9D0` and its twin `0x76EB40`) take
`-timePenalty` × 3000 ticks (2 s) off a victim who is not the carrier, stopping at
3000 ticks (1 s). Neither handler looks at the killer. This host applies it to every
kill it counts. **[V]** The pickup charge is kept per slot (`+0xCC`, the last slot
charged): a player who drops the frog and takes it back is not charged again until
someone else has held it. **[V]** `-recovery`
and `-respPenalty` are zero on every stage and are not applied.

### 7.7 Bomb (`Bomb_TickAndJudge` `0x764228`)

`-resetcount 3` bombs; a lost one returns after the stage's `-resettime` — 20 s on
most stages, 30 s on Gronznyj Grad, Virtuous Vista, Jade Junction and Perilous
Palace, 15 s on Blood Bath and Silo Sunset (`Gcl_BombSetTarget` `0x7640C0` multiplies
it by 3000 into `Rule_SetTargetReturnWait` `0x790FE8`); a plant in either bomb area burns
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
(item `0x2e`) as continuous spraying while they arrive within 0.5 s, and does not yet
write the removal record, whose head and tail bytes are not read **[U]**. The bomb's
timings come from `Gcl_BombSetTimings` (`0x7E3EF8`) into one global block, all in the
1/300 s unit: `-put_time 1500` (5 s), `-time_to_blast`, `-time_to_defuse`,
`-defuse_help_rate` (a float: the factor for each extra sprayer, averaged in the tick),
`-defuse_keep_time 1500` and `-defuse_clear_time 2250`. **[V]** In the tick, progress is
held for the keep time (5 s) after the last cooling, then drains at
`time_to_defuse / clear_time` per unit of time — a full defuse empties in 7.5 s. The
host does the same. **[V]** `-put_time` paces the plant on the planter's own client
(`TrapItem_HandleSetDownEvent`, `0x3ABCE0`): the gauge runs down only while the button is
held, and letting go early plays the animation without placing a bomb or sending anything.

### 7.8 SOP hacks (`SopLink_HackLinkOf` `0x819D90`)

The second list of `0x0a61`/`0x0261`, class `0x01`: `<hacked link> <hacker's link>
<hacker's slot>` per hack, closed by `FE` (`SopLink_WriteHacks`, `0x819770`). The host makes
a hack out of the motion in a player's position record, which carries its victim's slot as
the last byte (`Player_SendPositionRecord`, `0x811AB0`). **[V]**

| Motion | Code | Duration |
| --- | --- | --- |
| `0x110`, `0x12a` in a hold, once per hold | `PlayerCqc_UpdateHold` `0x856BC0`, `PlayerCqc_UpdateHoldVariant` `0x85A240` | table `0xFDCD70`, `{0, 9000, 18000, 27000}` of 300 a second, by Scanning (16) less the victim's SOP Jamming (23); Scanning EX (22) takes the last |
| `0x20f` over a stunned enemy | `PlayerScan_OnScanState` `0x898618` | 27000, 90 s |

Roles 3 and 6 are not hacked. The hacks follow the links' numbers and end with their time,
with either link, or when the hacker spawns again (`SopLink_HostTick`, `0x81A028`). A new
hack raises event 5 of `Match_HandlePlayerEvent` (`0x74DEE0`), which steps the hacker's
`+0x4a`: scoreboard bit 41, score column 7. No capture holds a hack.
