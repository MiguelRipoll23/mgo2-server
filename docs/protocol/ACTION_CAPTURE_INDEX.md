# Action capture index

Every capture in `.pcapngs/actions/` and the wire signature it was recorded to
identify. The pose and action tables are in
[ACTOR_POSE_AND_ACTION.md](ACTOR_POSE_AND_ACTION.md); this page is the index that
keeps a capture from being dismissed because its action does not move a pose.

The actor block is the six tick records per slot ten identifiers apart: state at
the base, vitals at `+1`, position at `+2`, weapon pair at `+4`, aim at `+6`, with
a hit at the state's own owner (`BotActorRecordUtils`). A capture records the
joiner and the host, so the side a record came from matters: the host's own
bot-shaped records are the ones a simulated actor can reproduce.

The poses below are the first two bytes of the position record, which hold one motion
number; `ACTOR_POSE_AND_ACTION.md` names them all.

| Capture | Wire signature | What it identifies |
| ------- | -------------- | ------------------ |
| `sending-chat-macros` | `0x1a58`, four bytes `[kind, slot, macro, 0x02]`; client kind `0x01`, host kind `0x02`; macro `0x00` idle | **Chat macro.** The client sends `01 <slot> <macro> 02`; the host confirms the same slot and macro as `02 <slot> <macro> 02` to the sender and broadcasts it to the room. The third byte is the macro/phrase index (measured `0x05`, `0x10` and others), not a slot and not a kill. There is no actor pose or state action. The same identifier's **two-byte** body `00 <slot>` is the line for a player who joined. `HudChannelHandler` performs the confirmation. |
| `hiding-and-moving-wearing-box` | weapon pair `09 14 00 00 00` boxed, `00 14 00 00 0F` after; pose `A1 A8` boxed and moving, `A1 28` boxed and still; item `176` (`C BOX A`) | **Cardboard box.** The box is the weapon pair's first byte, `0x09` (`WeaponPairUtils.CardboardBoxFlag`), not a separate item-box body or animation. The pose is motion `0x145`, walking in the box, as `A1 A8` with the run bit; it walks normally once the flag returns to `0x00`. |
| `switching-between-weapons` | pairs `00 34 00 00 03` grenade, `00 14 00 00 0F` P90, `00 07 00 00 08` Five-seveN, `00 18 00 00 0F` M4; pose `21 12` / `01 12` | **Weapon switch.** The pair's weapon and ammo change and the body plays a weapon-change motion; there is no state-action byte for it. The actor is otherwise idle. |
| `magazine-to-teammate` | placer: pair `00 45 00 00 <3..0>`, seventeen-byte `c1 08 … 00` / `01 09 … 00`; victims: `41 30` 3.17 s → `a1 30` to 11.18 s → `e1 30` to 12.18 s | **Magazine trap.** The placer sets a magazine on the floor with the SG mine's set-down pose, and the only record that says so is its magazine count falling by one. The magazine lies about 66 tenths in front of the placer on its heading; an actor of either side within about 120 tenths turns to it and plays `0x30` for 12.18 s without moving, keeping its weapon pair and `00 ff 00`. A magazine catches again but never the same actor twice. No damage record. `Bots/MagazineTrapUtils.cs`. |
| `forward-roll-and-also-forward-roll-to-crouching` | pose `81 81` for nine records, then `21 01`; crouched finish `A1 02` then `61 00` | **Forward roll.** Motion `0x013` with the start point, then `0x014` and a run, or `0x015` and prone; no action byte and no damage record. |
| `backward-step-facing-forward` | pose `C1 01` one beat, then `C1 81` about 1.4 s | **Back-step.** Motion `0x018` with direction byte `3`, then moving with the weapon ready (`0x00E`); not a stun, no damage record. |
| `left-and-right-side-flip` | same `C1 01` → `C1 81` | **Side flip.** The back-step's motion `0x018`, told apart by the direction byte: `2` left, `4` right. No damage record. |
| `different-explosives-mines-grenades-on-me` | action `0A` for five beats with a fixed aim point; `14` → `16` (also `94`/`96`, `D4`/`D6`) then blasts | **Device placement and grenade throws.** `0A` is a mine/C4 set down, not a throw; `14` is the readied grenade and `16` its release, with the `0x80` throw bit and sometimes the `0x40` acting bit above the action. |
| `hitting-with-weapon-short-and-long-attack` | pose `41 18`, `41 19`; action `48 FF 00` closes a run; damage subtype `0x91` | **Melee with a weapon.** A short and long swing are the same animation and action family; the recovery `0x48` is the beat after the swing. |
| `damage-and-kill0-with-knife` | three-byte states `57 FF 00` / `58 FF 00` / `5A FF 00`; pose `01 1E`; damage `0xC1` | **Knife stun and CQC hold family.** The three-byte `57`/`58`/`5A` bodies name no victim, so they are the actor's own CQC animation; the stun is the separate `0xC1` damage record. |
| `cqc` | grabber: seventeen-byte position `x1 1F`/`20`/`21`/`23`/`24`/`2A`/`2B` + held slot (`ff` releases), state stays `00 ff 00`; victim: poses `41 37`, `01 35`, `21 36`, `01 3A`, `81 1A`; damage `0x21`/`0x24` | **CQC hold, choke and drag — a two-way exchange.** The grabber's client names the held slot as a 17th position byte; the victim's host answers ~180 ms later with `41 37` on the grabber's heading about 43 tenths in front, its state at `00 ff 00`. A choke (`21`, `24`) is answered with `01 35` while the host drains the victim's stamina `0x18` a beat to zero, then `81 1A`; a drag (`2A`/`2B`) with `01 3A`/`41 3A` turned about. No damage record carries the choke (`Bots/CqcGrabUtils.cs`). **The grabber's client picks hold or throw before it writes anything, from the victim's position head:** every hold (`a1 1f`, `a1 23`, `c1 23`) is on a victim writing `21 00`, even one aiming and firing; every throw (`81 1f`, `81 23`) on one writing `41 00`/`41 81`, even standing still. |
| `cqc-hold-emulator` | grabber: `a1 23`, `c1 23`, `e1 23`/`24`, `01 24`/`25`, `61 20` + held slot; victim answers from the working host | **Front hold and choke, as the working host answers them.** `c1 23` → `21 36` ~61 tenths ahead; `a1 23` → `01 36` turned about; `e1 24` → `41 36` for ~90 ms then `e1 36` at 43 (`81 36` once the grabber's head is `01`); `25` → `01 37`; `61 20` → `e1 35`, and every `35` beat stands 30° round from the grabber's heading (`Bots/CqcGrabUtils.cs`). |
| `stun-by-cqc-holding-strangling` | states `57`; poses `01 35`, `01 36`, `21 36`, `61 36`, `41 37` | **Strangle.** The choke `0x35` and hold `0x36` behind the grab `0x37`; the victim's head is the hold's, not a corpse. |
| `stun-by-hitting-and-kicking` | poses `21 1F`, `41 1F`; damage `0x21`/`0x24`; recovery `0x48` | **Punch and kick.** Animation `0x1F` on the attacker; the impact is the CQC damage record, and the body recovers on `0x48`. |
| `stun-by-knife` | poses `C1 1A`, `E1 1A`, `01 1E`; damage `0xC1`/`0xAD`/`0x2D` | **Knife stun.** The short stun animation `0x1A` and the lying `0x1E`; health stays intact. The host's condition record (class `0x06`) reads `a1` from the knock-out to the beat the body stands (`ActorConditionUtils`). |
| `stun-by-throwing-to-ground` | grabber: seventeen-byte position `81 1F`/`81 23` + held slot, `ff` releases; victim: `21 33`, then `81 03`, `01 04`, `81 01`, `01 01`, `61 81`, `c1 81`; or `c1 1a` then `01 1B` | **CQC ground throw.** A grab from the prone head `81` is a throw. The victim's host answers `21 33` turned about from the grabber's heading, about 43 tenths in front, and spends 219 stamina once. After the release it holds `21 33` for 0.7 s and plays the landing about five units behind the grabber, standing again 2.25 s after the release. A throw that empties the bar shows `c1 1a` in the hold and lies `01 1B` for the stun (`Bots/CqcGrabUtils.cs`). |
| `sleep-by-sgmines` | damage `0x40` (eleven or fifteen bytes); pose `01 1C`; health `250` | **Sleep device.** The only stun family that sleeps; about 26 s lying, no corpse and no health loss. The host's condition record (class `0x06`) reads `53` for the whole sleep. |
| `shooting-and-reloading` | states `02`/`04`/`06`/`07`, `0B` reload, `08` recovery; pair ammo `0F → 00 → 0F` | **Fire and reload.** Fifteen rounds, a 3.46 s reload, and the `0x48` recovery behind an attack; the pair reports the magazine. |
| `switching-standing-crouching-prone` | heads `21`, `41`, `61`, `81`, `A1`, `C1`, `E1`; state `25` spawn | **Postures.** Motions `0x001` standing, `0x002` crouched and `0x003` on the stomach, with a motion of its own for each change between them; `25 FF 00` is the SOP link made at the round's opening. Host bots in this capture stay standing or walking. |
| `switching-standing-crouching-prone-while-aiming-and-shooting` | pose animation `0x02` on the at-ease, ready, prone and lowering heads; firing states | **Aim while changing posture.** The host bots here never crouch or go prone, so this is joiner evidence rather than a bot rule. |

## What the captures say about bot behaviour

- **Implemented for bots:** the magazine trap (a bot is caught by a magazine a
  client sets down), reload (`0x0B`), post-attack recovery (`0x48`), the
  short stun and sleep poses, the corpse down body, hit reaction, firing and
  spawn. An infiltrator also writes the joiner's own records of the cardboard
  box, the standing CQC hold with its choke and cut throat, and the setting
  down of a trap (`Bots/Infiltration`); no host bot in a capture does.
- **Player-side only in these captures:** chat macros,
  weapon switching, rolls, back-steps, side flips and grenade use. Their records name the joiner's own action and no host
  bot repeats them, so they are identified here but not invented as bot
  behaviour.
- **Not a separate action:** the box flag, the weapon-switch animation and the
  evasion poses all live in the existing position
  or weapon-pair records. Adding an action enum for them would invent a field
  the capture does not carry.
