# Actor pose and action

The two tick records that say what an actor looks like: the position record, whose
first two bytes name the motion the actor plays, and the state record's action byte.
Both are measured over the captures in `.pcapngs/actions/`, one capture per action,
decoded with `tools/pcap_action_map.py`, and the position's state word is read out of
`MGO2.ELF`. The codecs are `ActorPoseUtils`, `ActorMotion` and `ActorActionUtils`; the
bot writers are `BotPositionBodiesUtils` and `BotStateBodiesUtils`.

## Position record

The position record is class `0x02`. `Player_SendPositionRecord` (`0x811AB0`) writes it
and `Player_ReadPositionRecord` (`0x80F490`) reads it. It opens with one little-endian
`uint16`, the **state word**:

| Bits | Meaning |
| ---- | ------- |
| 0–2 | `ActorLifeState`: `0` not in play (a spawn placement), `1` alive, `2` dead |
| 3–4 | the emotion a coloured smoke left on the actor, otherwise `0` |
| 5–14 | the motion, `ActorMotion` |
| 15 | running |

So `21 00` is motion `0x001`, `41 81` motion `0x00A` with the run bit, and `22 1A`
motion `0x0D1` on a dead actor.

**An earlier reading split the word at the byte** into a "head" (a stance) and a "pose"
(an animation with a gait bit). The motion crosses that boundary, so the split named
things that do not exist: `C1 81` was "knocked down" and is moving with the weapon
ready, `81 81` was "prone" and is crawling, and the odd animations `1B`, `1F` and `37`
held a bit the split also called "moving". A bot that a throw knocked out was written
`01 1A` for that reason, where the capture has `01 1B`.

### Layout

Every one of the 866,000 position bodies in the captures reads with this layout.

| Part | Type | Present | Meaning |
| ---- | ---- | ------- | ------- |
| state word | `uint16` | always | above |
| direction | `uint8` | always | the last direction moved with the weapon ready, or of an evasion: `1` forward, `2` left, `3` back, `4` right. It keeps its value after the player stops; `0` until the first such move |
| start | 22 bytes | motions `0x013` and `0x018`, 38-byte body | where the move began: point `float32[3]`, heading `uint16`, 8 bytes not named |
| flags | `uint8` | always | `0x02`: a point and a heading follow the counter; `0x04`: a second point too |
| life counter | `uint16` | always | goes up by one when the body goes down and by one when it comes back: even on a living body, odd on a dead or thrown one |
| fix | 16 or 28 bytes | flag `0x02` | `uint16` `0`, one or two points `float32[3]`, heading `uint16` |
| place | `int16[3]`, `uint16` | always | X, Y, Z in tenths, and the heading |
| lean | `int8[2]` | always | how far the movement blends on each axis |
| extra | 0–2 bytes | some motions | the partner's slot in CQC and carrying, the side at a wall, the rung on a ladder |

The captured clients write four bytes, the direction to the counter, that the function in
the ELF does not: it goes from the state word straight to X. The rest agrees.

The plain body is 16 bytes and 17 or 18 with the extra, a dead or blast-thrown body is 32
(flags `0x0B`), an evasion is 38, and a body in its first moments back in play is 44
(flags `0x06`).

### Motions

The name is `ActorMotion`'s. The client numbers its motions by plug-in: `normal` from
`0x001`, `attack` `0x046`, `awake` `0x050`, `behind` `0x053`, `jump` `0x08E`, `ladder`
`0x09A`, `elude` `0x0AA`, `damage` `0x0BC`, `lean` `0x0F3`, `cqc` `0x0F9`, `cbox` `0x144`,
`carry` `0x154`, `water` `0x15F`, `hide` `0x179`, `book` `0x182`, `combi` `0x18D`,
`captured` `0x199`, `carried` `0x1CD`, `catapult` `0x1D4`, `gunpat` `0x1DF`, `holdup`
`0x1EB`, `scared` `0x1F3`, `disarm` `0x1FF` and `turret` `0x211`. The names come from how
long a motion lasts, what it moves, its neighbours and its partner's motion; a motion no
capture plays is not listed.

#### Moving about

| Motion | Bytes | Name | Meaning |
| --- | --- | --- | --- |
| `0x001` | `21 00` | `Stand` | Standing still, aiming and firing included. |
| `0x002` | `41 00` | `Crouch` | Crouched and still. |
| `0x003` | `61 00` | `Prone` | Flat on the stomach. |
| `0x004` | `81 00` | `ProneHold` | Flat on the stomach, a second held form entered from motion `0x003`. |
| `0x005` | `A1 00` | `CrouchToProne` | Going from a crouch down to the stomach. |
| `0x006` | `C1 00` | `ProneToCrouch` | Getting up from the stomach to a crouch. |
| `0x007` | `E1 00` | `ProneToStand` | Getting up from the stomach to the feet. |
| `0x008` | `01 01` | `CrawlToCrouchWalk` | Rising from a crawl into a crouched walk. |
| `0x009` | `21 01` | `CrawlToRun` | Rising from a crawl into a run. |
| `0x00A` | `41 01`, `41 81` | `Run` | Walking, or running with the run bit. |
| `0x00B` | `61 01`, `61 81` | `CrouchWalk` | Walking crouched. |
| `0x00C` | `81 01`, `81 81` | `Crawl` | Crawling. |
| `0x00E` | `C1 01`, `C1 81` | `AimWalk` | Moving with the weapon ready. |
| `0x00F` | `E1 01`, `E1 81` | `AimCrouchWalk` | Moving crouched with the weapon ready. |
| `0x010` | `01 02` | `ProneRollOntoBack` | Rolling from the stomach onto the back. |
| `0x011` | `21 02` | `RunStopFirstFoot` | Stopping from a run on one foot. |
| `0x012` | `41 02` | `RunStopSecondFoot` | Stopping from a run on the other foot. |
| `0x013` | `61 02` | `ForwardRoll` | The forward roll. |
| `0x014` | `81 02` | `ForwardRollEnd` | The forward roll's end on the feet. |
| `0x015` | `A1 02` | `ForwardRollEndProne` | The forward roll's end on the stomach. |
| `0x018` | `01 03` | `Evade` | A dive, side flip or back-step, by the direction byte. |
| `0x019` | `21 03` | `EvadeEnd` | The end of an evasion. |
| `0x01B` | `61 03` | `LieOnBack` | Lying on the back. |
| `0x01C` | `81 03` | `ThrowLanding` | The first beat after a throw's landing. |
| `0x01D` | `A1 03` | `RollOntoBack` | Rolling from the stomach onto the back. |
| `0x01E` | `C1 03` | `BackCrawlStart` | Starting to move on the back. |
| `0x020` | `01 04` | `BackToProne` | Turning over from the back to the stomach. |
| `0x022` | `41 04` | `BackCrawl` | Moving on the back. |
| `0x023` | `61 04` | `BackToStand` | Getting up from the back to the feet. |
| `0x02C` | `81 05` | `StepUp` | The step up before a climb. |
| `0x02E` | `C1 05` | `HeavyFire` | Firing a scoped or heavy weapon standing. |
| `0x02F` | `E1 05` | `HeavyFireCrouched` | Firing a scoped or heavy weapon crouched. |
| `0x030` | `01 06` | `BlastProne` | On the stomach after a blast; the client plays it as motion `0x003`. |
| `0x031` | `21 06` | `BlastOnBack` | On the back after a blast; the client plays it as motion `0x01B`. |
| `0x03F` | `E1 07` | `SopLinkStart` | Starting a SOP link. |
| `0x040` | `01 08` | `SopLinkHold` | Holding a SOP link, which is what links. |
| `0x041` | `21 08` | `SopLinkEnd` | Ending a SOP link. |

#### Setting things down and waking a team mate

| Motion | Bytes | Name | Meaning |
| --- | --- | --- | --- |
| `0x046` | `C1 08` | `PlaceItemStart` | Setting a mine, a magazine or C4 down. |
| `0x047` | `E1 08` | `PlaceItem` | The beat between setting an item down and rising. |
| `0x048` | `01 09` | `PlaceItemEnd` | Rising after setting an item down. |
| `0x04F` | `E1 09` | `Detonate` | Detonating C4. |
| `0x050` | `01 0A` | `WakeTeamMateStart` | Bending down to a team mate to wake them. |
| `0x051` | `21 0A` | `WakeTeamMate` | Waking a team mate. |
| `0x052` | `41 0A` | `WakeTeamMateEnd` | Rising after waking a team mate. |

#### Wall cover

| Motion | Bytes | Name | Meaning |
| --- | --- | --- | --- |
| `0x054` | `81 0A` | `CoverEnter` | Backing onto a wall standing. |
| `0x055` | `A1 0A` | `CoverEnterCrouched` | Backing onto a wall crouched. |
| `0x058` | `01 0B` | `Cover` | Against a wall standing. |
| `0x059` | `21 0B` | `CoverCrouched` | Against a wall crouched. |
| `0x05A` | `41 0B` | `CoverCrouchedHold` | Against a wall crouched, a second held form. |
| `0x05C` | `81 0B` | `CoverMove` | Moving along a wall. |
| `0x05D` | `A1 0B` | `CoverLeaveCrouched` | Leaving a wall crouched. |
| `0x062` | `41 0C` | `CoverLean` | Leaning out from a wall, on the side the trailing byte names. |

#### Climbing, falling, ladders and hanging

| Motion | Bytes | Name | Meaning |
| --- | --- | --- | --- |
| `0x08E` | `C1 11` | `ClimbUp` | Climbing up onto something. |
| `0x090` | `01 12` | `Fall` | Falling. |
| `0x091` | `21 12` | `Land` | Landing. |
| `0x092` | `41 12` | `LandHard` | Landing from a height that hurts. |
| `0x097` | `E1 12` | `DropOff` | Dropping off an edge. |
| `0x099` | `21 13` | `Vault` | Vaulting over something. |
| `0x09A` | `41 13` | `LadderEnter` | Getting onto a ladder. |
| `0x09B` | `61 13` | `LadderLeaveTop` | Getting off a ladder at the top. |
| `0x0A4` | `81 14` | `LadderHold` | Holding still on a ladder. |
| `0x0A5` | `A1 14` | `LadderClimb` | Climbing a ladder. |
| `0x0AB` | `61 15` | `HangRelease` | Letting go of an edge. |
| `0x0AD` | `A1 15` | `HangEnter` | Lowering into a hang from an edge. |
| `0x0AF` | `E1 15` | `Hang` | Hanging from an edge. |
| `0x0B0` | `01 16` | `HangPullUp` | Pulling up from a hang. |
| `0x0B3` | `61 16` | `HangMoveFirstSide` | Moving along an edge one way. |
| `0x0B4` | `81 16` | `HangMoveSecondSide` | Moving along an edge the other way. |
| `0x0B9` | `21 17` | `HangDrop` | Dropping from a hang. |

#### Taking damage

| Motion | Bytes | Name | Meaning |
| --- | --- | --- | --- |
| `0x0BC` | `81 17` | `Flinch` | Flinching from a hit standing. |
| `0x0BE` | `C1 17` | `FlinchCrouched` | Flinching from a hit crouched. |
| `0x0C0` | `01 18` | `FlinchProne` | Flinching from a hit on the stomach. |
| `0x0C1` | `21 18` | `FlinchOnBack` | Flinching from a hit on the back. |
| `0x0C2` | `41 18` | `KnockedOver` | Knocked over by a blow. |
| `0x0C5` | `A1 18` | `BlastThrown` | Thrown by a blast. |
| `0x0CA` | `41 19` | `KnockedOverDown` | On the floor after a blow, still conscious. |
| `0x0D1` | `22 1A` | `Dead` | Dead. |
| `0x0D3` | `61 1A` | `StunFall` | Falling stunned from a stab or a weapon butt. |
| `0x0D4` | `81 1A` | `StunFallFromHold` | Falling stunned out of a hold. |
| `0x0D6` | `C1 1A` | `StunThrown` | Stunned by a throw to the ground. |
| `0x0D7` | `E1 1A` | `StunnedProne` | Stunned on the stomach. |
| `0x0D8` | `01 1B` | `StunnedOnBack` | Stunned on the back. |
| `0x0DA` | `41 1B` | `StunRecoverProne` | Coming round from motion `0x0D7`. |
| `0x0DB` | `61 1B` | `StunRecoverOnBack` | Coming round from motion `0x0D8`. |
| `0x0DC` | `81 1B` | `FallAsleep` | Falling asleep standing. |
| `0x0DD` | `A1 1B` | `FallAsleepCrouched` | Falling asleep crouched. |
| `0x0E0` | `01 1C` | `Asleep` | Asleep. |
| `0x0E4` | `81 1C` | `WakeUp` | Waking up. |
| `0x0E6` | `C1 1C` | `SmokeReaction` | Reacting to coloured smoke. |
| `0x0EF` | `E1 1D` | `StunHit` | Hit by a stunning stab standing. |
| `0x0F0` | `01 1E` | `StunHitCrouched` | Hit by a stunning stab crouched. |

#### CQC, on the attacker

| Motion | Bytes | Name | Meaning |
| --- | --- | --- | --- |
| `0x0F9` | `21 1F` | `CqcReach` | Reaching for a target. |
| `0x0FA` | `41 1F` | `CqcStrike` | A punch or kick. |
| `0x0FC` | `81 1F` | `CqcThrow` | Throwing the target to the ground. |
| `0x0FD` | `A1 1F` | `CqcCatch` | Catching the target. |
| `0x0FE` | `C1 1F` | `CqcPull` | Pulling the target into a hold. |
| `0x0FF` | `E1 1F` | `CqcPullSecond` | Pulling the target into a hold from another side. |
| `0x100` | `01 20` | `CqcCatchSecond` | Catching the target from another side. |
| `0x101` | `21 20` | `CqcPullEnd` | The second half of motion `0x0FE`. |
| `0x102` | `41 20` | `CqcPullSecondEnd` | The second half of motion `0x0FF`. |
| `0x103` | `61 20` | `CqcHold` | Holding the target. |
| `0x105` | `A1 20` | `CqcRelease` | Letting a choked-out body fall. |
| `0x10A` | `41 21` | `CqcFinish` | Cutting the target's throat (`ThroatCutUtils`): it dies about 1.07 s later. |
| `0x10D` | `A1 21` | `CqcChoke` | Choking the target. |
| `0x10E` | `C1 21` | `CqcChokePause` | The pause between chokes. |
| `0x112` | `41 22` | `CqcMiss` | A reach that caught nobody. |
| `0x11B` | `61 23` | `CqcCrouchedReach` | Reaching for a target crouched. |
| `0x11C` | `81 23` | `CqcCrouchedThrow` | Throwing the target to the ground crouched. |
| `0x11D` | `A1 23` | `CqcCrouchedCatchFront` | Catching a target that faces the attacker, crouched. |
| `0x11E` | `C1 23` | `CqcCrouchedCatchBehind` | Catching a target that faces away, crouched. |
| `0x11F` | `E1 23` | `CqcCrouchedHold` | Holding the target crouched. |
| `0x120` | `01 24` | `CqcCrouchedRelease` | Letting go of the target crouched. |
| `0x123` | `61 24` | `CqcCrouchedFinish` | Cutting the target's throat crouched (`ThroatCutUtils`): it dies about 0.65 s later. |
| `0x127` | `E1 24` | `CqcCrouchedChoke` | Choking the target crouched. |
| `0x128` | `01 25` | `CqcCrouchedChokePause` | The pause between crouched chokes. |
| `0x133` | `61 26` | `ButtStrike` | A blow with the weapon's butt. |
| `0x135` | `A1 26` | `ButtStrikeCatch` | A blow with the weapon's butt that catches the target. |

#### The cardboard box, and carrying a body

| Motion | Bytes | Name | Meaning |
| --- | --- | --- | --- |
| `0x144` | `81 28` | `BoxStill` | Still inside the cardboard box. |
| `0x145` | `A1 28`, `A1 A8` | `BoxMove` | Moving inside the cardboard box. |
| `0x146` | `C1 28` | `BoxStop` | Coming to a stop inside the cardboard box. |
| `0x14D` | `A1 29` | `BoxLeave` | Leaving the cardboard box. |
| `0x14E` | `C1 29` | `BoxLeaveMoving` | Leaving the cardboard box while moving. |
| `0x157` | `E1 2A` | `CarryLift` | Lifting a body. |
| `0x158` | `01 2B` | `CarryHold` | Standing with a body. |
| `0x159` | `21 2B` | `CarryMove` | Moving with a body. |
| `0x15A` | `41 2B` | `CarryPutDown` | Putting a body down. |

#### Caught by a magazine

| Motion | Bytes | Name | Meaning |
| --- | --- | --- | --- |
| `0x182` | `41 30` | `MagazineNotice` | Drawn to a magazine. |
| `0x183` | `61 30` | `MagazineNoticeSecond` | Drawn to a magazine, a second form. |
| `0x185` | `A1 30` | `MagazineRead` | Reading a magazine. |
| `0x187` | `E1 30` | `MagazineLeave` | Getting up from a magazine. |

#### CQC, on the target

| Motion | Bytes | Name | Meaning |
| --- | --- | --- | --- |
| `0x199` | `21 33` | `Thrown` | Thrown to the ground. |
| `0x19A` | `41 33` | `CaughtSecond` | Caught by motion `0x0FF`. |
| `0x19B` | `61 33` | `PulledSecond` | Pulled by motion `0x0FF`. |
| `0x19D` | `A1 33` | `CaughtThird` | Caught by motion `0x100`. |
| `0x19E` | `C1 33` | `PulledThird` | Pulled by motion `0x102`. |
| `0x1A0` | `01 34` | `PulledThirdEnd` | Settling into a hold after motion `0x19E`. |
| `0x1A8` | `01 35` | `Choked` | Choked. |
| `0x1AA` | `41 35` | `FinishedInHold` | Throat cut by motion `0x10A`; the corpse keeps it as `42 35`. |
| `0x1AF` | `E1 35` | `Held` | Held. |
| `0x1B0` | `01 36` | `CrouchedCaughtFront` | Caught crouched from the front. |
| `0x1B1` | `21 36` | `CrouchedCaughtBehind` | Caught crouched from behind. |
| `0x1B2` | `41 36` | `CrouchedHeld` | Held crouched. |
| `0x1B4` | `81 36` | `CrouchedReleased` | Let go from a crouched hold. |
| `0x1B7` | `E1 36` | `CrouchedChoked` | Choked crouched. |
| `0x1B8` | `01 37` | `CrouchedChokedPause` | The pause between crouched chokes. |
| `0x1B9` | `21 37` | `CrouchedFinishedInHold` | Throat cut by motion `0x123`; the corpse keeps it as `22 37`. Read from the client. |
| `0x1BA` | `41 37` | `Caught` | Caught and pulled into a hold. |
| `0x1C4` | `81 38` | `CqcStruck` | Shaken by a CQC blow. |
| `0x1D0` | `01 3A` | `CarriedLift` | Lifted by a carrier. |
| `0x1D1` | `21 3A` | `CarriedHold` | Held by a carrier. |
| `0x1D2` | `41 3A` | `CarriedMove` | Moved by a carrier. |
| `0x1D3` | `61 3A` | `CarriedPutDown` | Put down by a carrier. |

## Weapon pair flags

The five-byte pair is `[flag, weapon, 0, 0, ammo]`. The first byte is normally
`00`; `hiding-and-moving-wearing-box` writes `09 14 00 00 00` while the box is
worn and `00 14 00 00 0F` after it is put away. The flag is
`WeaponPairUtils.CardboardBoxFlag`; the box's item id is `176` (`C BOX A`).
The box has motions of its own, `0x144` to `0x146`, and putting it away is the flag
returning to `00`.

The other captures that put their action in a record rather than a pose — chat
macros, weapon switches, rolls/flips and device use — are
indexed in [ACTION_CAPTURE_INDEX.md](ACTION_CAPTURE_INDEX.md).

A roll is `0x013` into `0x014` and then a run, or into `0x015` and `0x003` when it ends on
the stomach. An evasion is `0x018` with the direction byte naming it: `1` forward dive,
`2` left side flip, `3` back-step, `4` right side flip.

### Death and blast body

A dead body and one a blast throws write thirty-two bytes
(`BotActorRecordUtils.CorpsePositionBodyLength`): flags `0x0B`, with a point as `float32`
at `+8`, `+12` and `+16`, and a heading at `+20`, before the ordinary place.

Measured on `working-server-log.pcapng`:

| Bytes | Vitals | Motion | Samples |
| ------ | ------ | ------- | ------- |
| `22 1A 0X 0B` | `0` | `Dead` | slot 20 t+20.96, slot 10 t+58.07, slot 9 t+326.43 |
| `21 1A 0X 0B` | `0` | `Dead`, on the beat before the life state changes | slot 2 t+12.37, slot 15 t+49.96, slot 1 t+60.25 |
| `A1 18 0X 0B` | 81–196 | `BlastThrown`, still alive | slot 22 t+18.21, slot 16 t+31.98, slot 3 t+54.85 |

The third byte is the direction, `00`–`04`. The vitals record reads `0` within
0.01–0.24 s of the first `22`/`21 1A` body.

`BotPositionBodiesUtils.BuildDown` writes `22 1A 00 0B` for a bot whose health
has reached zero, and the counter at `+4` steps `1, 3, 5 …` two a down. A
player's death body is the client's own record: this host relays it unchanged
and does not decode it into `PlayerPosition`, which is the sixteen-byte living
body.

## Condition record

The actor block's `+4` identifier carries a one-byte record of class `0x06`
beside the weapon pair. It is the knock-out state every client reads, and the
working host changes it only on the beat a knock-out starts and the beat the body
stands again (`ActorConditionUtils`):

| Byte | Meaning | Capture |
| ---- | ------- | ------- |
| `00` | on its feet | every capture |
| `a1` | an emptied-bar stun, until stamina reaches 250 | `stun-by-knife` slot 1 t+76.68 to 92.55; `stun-by-hitting-and-kicking` 41.07 to 56.04, 64.44 to 79.41; `stun-by-throwing-to-ground` 59.22 to 73.94; each choke-out in `cqc` |
| `53` | asleep | `sleep-by-sgmines` slot 2 t+119.06 to 145.26, slot 1 from t+133.46 |

A blow that leaves stamina above zero does not touch it: the first ground throw
in `stun-by-throwing-to-ground` lands and gets up with the byte at `00`. The low
three bits are the kind and the rest a level — a sleeping client writes its own
as `0x03 | level << 3` (`different-explosives-mines-grenades-on-me` slot 7 from
t+83.29), sharing the host's `53` low bits. This host wrote `00` on every beat
for every bot, so a stunned or sleeping bot was drawn down but never reported
down. No capture here records another condition.

## State record, action byte

The state record is class `0x01`, three bytes while standing and nine while
acting. The first byte is the action; players write it with and without `0x40`.
The second is the slot this beat's round struck, with a one in the third, and
`FF 00` on most other beats; the last six are the aim point at a tenth of a unit,
which is what the client points the gun at.

**The aim point is written from the stage's origin, not from zero** (`StageOriginUtils`):
`world = value × 10 + origin`. The class-`0x05` aim point and a damage record's impact are
too; positions are not. The origin is the marker `0x07B6AA` of the stage's GEOM file. Blood
Bath's is `(1000, 0, 1000)`, Gronznyj Grad's `(20500, 0, -63000)`: written without it, every
bot on that map was drawn aiming at a point 66 000 units from its target. With it, the aim
points of 24 real matches lie 2 to 7 degrees (median) off the shooters' headings.

| Action | First byte | Meaning |
| ------ | ---------- | ------- |
| `Idle` | `00` | the three-byte `00 FF 00` |
| `RaiseWeapon` | `02`, `42` | the weapon coming up, for about 100 ms |
| `Aim` | `04`, `44` | the weapon held on its aim point, between rounds too |
| `Fire` | `06`, `46` | a round leaving the weapon, one beat for each |
| `FireBeat` | `07`, `47` | the kick behind it, two beats at automatic rate |
| `Recover` | `08`, `48` | the three-byte beat as the body leaves an attack |
| `PlaceDevice` | `0A`, `4A` | a mine or C4 set down: one aim point held |
| `Reload` | `0B`, `4B` | a reload's run of beats |
| `ThrowReady` | `14`, `94`, `D4` | a grenade readied, its aim point tracking |
| `ThrowRelease` | `16`, `96`, `D6` | the grenade leaving the hand, then the three-byte tail |
| `CqcHold` | `17`, `57` | a CQC grab holding an enemy |
| `CqcStrike` | `18`, `58` | a blow landed in the hold |
| `CqcFinish` | `19`, `59` | a finish in the hold |
| `CqcThrow` | `1A`, `5A` | a throw out of the hold |
| `SopLink` | `25` | linking team mates (`SopLinkBodiesUtils`), while motion `0x040` plays |

The throw family also sets `0x80`, which is above the action's six bits and not
the acting bit (`ActorActionUtils.ThrowBit`): `Of(0x94)` is `ThrowReady` just as
`Of(0x14)` is, and `Of(0xD6)` is `ThrowRelease`.

The capture evidence, in timeline order:

* `shooting-and-reloading.pcapng` writes `02 FF 00` at t+17.31, the nine-byte
  `02` at t+17.34, `04` at t+17.41, then alternating `06`/`07` while the
  weapon's magazine falls `0F → 0E → 0D → 0C → 0B → 0A`.
* `hitting-with-weapon-short-and-long-attack.pcapng` closes each melee run on a
  single `48 FF 00` before `00 FF 00`.
* `switching-standing-crouching-prone.pcapng` writes `25 FF 00` as team mates link at
  the round's opening.
* `damage-and-kill0-with-knife.pcapng` writes the `57`/`58`/`5A` hold family;
  `cqc.pcapng` writes `57`/`59`.
* `different-explosives-mines-grenades-on-me.pcapng` places a device with `0A`
  at t+202.12, one fixed aim point over five beats. Its three grenades are the
  `14`→`16` runs at t+180, 284 and 310; the first writes them `94`/`96` and the
  other two `D4`/`D6`. `Throw` was the old name for `0A`, which read a placement
  as a throw.


### A client's firing beat

A client's own shots do not carry the bits a host bot's do. On the 1 076 firing
beats of `shooting-and-reloading` and
`switching-standing-crouching-prone-while-aiming-and-shooting` the client writes
`04`, `06` and `07` **without** the `0x40` acting bit, the target byte `FF` and the
firing byte `00`. Its aim point is where the crosshair's ray met the stage, not a
point near a target: the client standing at `(20750, 800, -23750)` aims at
`(18470, 1580, -24030)`, a wall 2 297 units off, and later at
`(6000, 1590, -26550)`, 15 000 off — both 790 over its written height, which is the
eye the reference's pitch states. `BotIncomingFireUtils` reads it.

**A client fires on the move from `C1 81`.** In `pcapng1` and `pcapng2` about two in
three of the capturing player's rounds are fired from motion `0x00E`, moving with the
weapon ready, and the rest from `21 00`. The reference host's bots also write it for the
200 ms after a hit; the bots here do not, because the client then turns a body that stands
still (below). A client's own reaction to a hit is `0x0BC` to `0x0C1`.

**A body moving with the weapon ready is written ahead of itself.** In `0x00E` the receiving
client does not use the record's heading. It turns the body by the line from where it draws
the body to the received position, less the quarter turn of the direction
(`RemoteBody_SteerToReceivedPosition`, `0x8353F8`, and the walk's own handler at `0x41CE70`).
`Player_SendPositionRecord` (`0x811AB0`) therefore writes a point 150 units ahead along the
walk, and the body's own place in `0x001`. In the recorded matches a player's position steps
by 155 units on the beat the walk starts and back when it ends. A position written at the
body itself leaves that line without a direction, and the body aims anywhere.

The same function decides how a remote body catches up, by the ground distance between the
drawn and the received place: over 3 000 units it is put there, over 250 it runs there facing
its way even when the record says it stands, and below that a standing body takes the
record's heading.

### Heights against the floor

Measured on Blood Bath against the floor extracted from the stage's collision
(`src/GameplayServer/Bots/Data/n007a.botnav`): a client writes its standing,
crouched, walking and running body 800 over the
floor, with the tenth and ninetieth percentiles within ten units, and its body on the
stomach 400 over it. A crouch is therefore not visible in the height, only in the motion
(`ActorMotionUtils.PostureOf`). A spawn
placement (`20`) is 800 over the floor too. A damage record's impact sits 500–800
over the victim's written height for a headshot (`0x12`) and 0–490 for a body hit
(`0x11`), for the reference host's records and the client's alike.

## Reload cycle

Measured on `shooting-and-reloading.pcapng`, slot 8, weapon `0x17`:

* The weapon pair is `[00, weapon, 00, 00, ammo]`; the magazine is `0F` (15
  rounds) and falls `0F → 0E → … → 00` as the trigger spends it. The bots report
  the same byte from `BotBodyState.MagazineRounds`.
* A spent magazine opens the nine-byte `0B FF 00 <aim>` run: t+19.88 to 23.34
  (3.47 s), t+25.48 to 28.94 (3.46 s) and t+41.81 to 45.27 (3.46 s). One run
  splits into a 0.46 s nine-byte opening and a 2.96 s three-byte `0B FF 00` tail,
  so both forms are the same reload.
* The pair refills to `0F` on the reload's last beat, never mid-run.
* `0x48 FF 00` follows one firing run for six three-byte records, 0.17 s
  (t+35.71 to 35.87), and is interleaved as single beats elsewhere; it is the
  recovery beat behind an attack, not a second reload. `stun-by-throwing-to-ground`
  slot 6 holds `44` on target 8 from t+45.07 to 46.17 and writes the same
  three-byte `48 FF 00` standing from t+46.22, before it walks off at 46.46.

`BotReloadService` runs the cycle: fifteen rounds, 3 460 ms of reload and 170 ms
of recovery; `BotStateBodiesUtils` writes the `0x4B` beats and the `0x48` beat,
and `BotActorRecordUtils.BuildWeaponPair` reports the magazine. The same 170 ms
window follows the firing beat an engagement ends on, which is the second place
the capture writes `0x48`; `BotBodyState.WasFiring` marks that beat.

## Stun family: sleep and stun

The non-lethal damage subtypes (`DamageKind`) and what the latest capture shows
each does to the body:

| Subtype | Kind | Behaviour |
| ------- | ---- | --------- |
| `0x40` | `ExplosiveStun` | a sleeping claymore, sleep C4 or S.G. mine: spends stamina, and an emptied bar **sleeps** the body for about 26 s (`sleep-by-sgmines.pcapng`: slot 1 down t+133.46, up t+160.66; slot 2 t+119.06 to t+146.26). Health stays 250 and the body writes the sixteen-byte lying pose `01 1C`, never the thirty-two-byte corpse. The blast arrives at eleven **or** fifteen bytes. |
| `0x41`, `0x42` | `Stun` | a tranquilliser hit: spends the stun bar; an emptied bar **sleeps** while stamina refills (`01 1C`), like the device but without its 26 s floor |
| `0xC1` | `Stun` | the non-lethal knife hit: an emptied bar shows the `C1 1A` stun animation while stamina refills, not a sleep |
| `0xAD`, `0x2D` | `Stun` | the stun stab: the same `C1 1A` stun pose, not a sleep |
| `0x21`, `0x24` | `Knockout` | a CQC reach and throw impact, at eleven or fifteen bytes: spends stamina; an emptied bar shows the `C1 1A` stun animation while stamina refills, not a sleep |

Both the `0x40` device and the tranquilliser call `Sleeping`; CQC and the knife
show the stun pose. The blow that empties the bar decides, and the last such blow
wins: a tranquilliser sleeps the body until stamina refills, a device sleeps it
for its measured 26 s, and CQC or a knife holds `C1 1A` for the recovery time. A fifteen-byte
`0x40` record is a real shape (three of them in `sleep-by-sgmines.pcapng`) and
was previously refused by the codec, so the sleep device's blast had no effect.

The CQC throw to the ground is not a damage subtype at all. `stun-by-throwing-to-ground`
shows two of them: the first at t+54.02 lands `81 03` → `01 04` and the body is
up at t+56.07; the second at t+58.67 runs `C1 1A` for 0.8 s and then `01 1B`
lying from t+60.07 to 73.92 — about 13.8 s — before `61 1B` and `61 00` bring it
up. The short stun and its climb out are the `C1 1A`/`E1 1A` poses; none of them
is the sleep's `01 1C`, and the sleep device is measured at about 26 s.
