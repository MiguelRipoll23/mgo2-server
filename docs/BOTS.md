# Bots

**What this is.** A server-side bot population for the gameplay host: configurable
sides, a centralized name sequence, a roster presence, and a decision stack that
reads the match as this host knows it. It is a foundation and not a playing
opponent — a bot perceives, decides and changes state, and sends nothing.

## What the evidence is, and what it is not

| fact | source |
| --- | --- |
| A dedicated host adds bots to its own room | `docs/GAMEPLAY_SERVER.md`, the ready-set reading: "a bot the host adds is ready in the record that adds it and never reports", over `mgo2-game-joined-when-red-team-then-briefing` |
| A fill holds every seat the players are not in unless `BOT_COUNT` names a count, gives a bot up at a join, and a room is the size the instance is configured for | `game-with-bots-workingserver.pcapng` answers a join with a count of `09` players in a room that holds more than nine; an eight-seat match that filled to eight wrote `08` and its client refused to place itself (capture of 2026-11-10 20:38), because a room advertised at eight cannot hold a host, seven bots and the player. The Free Battle room seats `GameplayServerMaxPlayers` players (16 by default) and states one more: **the host holds a slot it never plays**, which the client takes off the number it is told, so a room for sixteen is stated as seventeen. The fill is the table less the host's seat and less the players in it — fourteen bots beside one player — which the client admitted on 2026-11-11 13:52; a fill one bot larger put sixteen joiners in the room and the client called it full and went quiet (13:43), and the deployed room of 13:07 answered "game is full" the same way at seventeen slots — `MatchService.RoomCapacity`, `BotPopulationService.Capacity`, `BotPopulationUtils.TargetCount` |
| A fill's bots ride the **join answer**, not a run behind it | `game-with-bots-workingserver.pcapng` t+0.482: the host answers a join with its own entry, `BOT-01`…`BOT-07` at ordinals 1–7, the player at 8, the close at 9 and the room's count at 10, and adds nothing after it. Seating on the player's report instead wrote a second run 8 s into the briefing, and the client of 2026-11-10 answered none of its records — `BotPopulationService.MakeRoomForPlayerAsync` seats the fill in the pass that answers the profile |
| A death is announced by the **operations stream's kill feed**: `09 <killer> <victim>` under `0x1a54` | `game-with-bots-workingserver` writes `09 02 08` at t+311.03 against slot 8's health reaching `0` at t+310.81, `09 07 05` at t+313.75 against slot 5's at t+313.71, `09 06 01` at t+317.38 against slot 1's at t+317.34 — `MatchKillFeedBodiesUtils`; the room of 2026-11-10 21:00 wrote `02 <slot> <macro> 02` under `0x1a58` instead and the client announced **"Roger that"**, because that body is the **chat macro command** and not a kill feed |
| A dead actor's position record is **32 bytes and opens `0x22`**, with the three coordinates as 32-bit floats | `game-with-bots-workingserver` writes 15 810 of them over its two rounds, every one `22 1a 00 0b` then a counter and the floats — t+40.850 carries `24349.0`, `671.0`, `-6150.0` — where a living actor's record is 16 bytes and opens `0x21` or `0x41`; the room of 2026-11-11 wrote the living body for a corpse and the client drew it standing — `BotActorRecordUtils.BuildCorpseBody` |
| A corpse **takes no damage**: neither a bot's shot nor a client's own hit on it is relayed | `game-with-bots-workingserver` holds seven of the client's own hits on a body whose vitals already read `0` (t+41.25 slot 6, t+52.02/52.49/52.75 slot 3, t+83.35/83.59 slot 3, t+106.59 slot 2) and **not one is echoed**; `bots1.pcapng` relayed every hit after slot 1 fell at t+37.51, and a body that keeps taking damage is what the client drew — `BotActorPublishService.NoteDamageEcho` drops a hit whose victim is down, and a bot does not take a corpse as a target. **A blast is the one hit still written back to a corpse**, because it carries the victim's animation rather than a relay of damage (next row) |
| **A grenade's blast is answered with its own record, a fifth of a second behind it, and that answer is the animation the victim's client plays** | `.pcapngs/actions/actions.pcapng`: the client's 28-byte `13` record at t+160.68 names its own slot and the host writes the same record back at t+160.86; its t+167.38 blast lands on a victim the first one had already held at zero since 160.68 and is answered at t+167.57 all the same; the third blast, on slot 2 at t+376.77, is the capture's own client's and gets no answer because no other peer was near it. No other 28-byte class-`0x00` record exists in the dump. This host echoed a bullet on the next beat and dropped a blast outright, so the damage arrived and nothing played — `BotActorPublishService.NoteDamageEcho`, `BlastEchoDelayMilliseconds` |
| A death **spends a ticket**, and the side's remaining count is its own record | `game-with-bots-workingserver` answers every death with an eleven-byte `0x1001` body `0b 00 00 00 08 …` (raw team `0`) or `0b 00 00 00 40 …` (team `1`) whose count steps down one per death of that side: `19` at t+40.85, `18` at t+45.61, `17` at t+52.01, `16` at t+53.75 for team `0`, and `19` at t+55.26, `18` at t+80.75, `17` at t+87.88 for team `1`, against the twenty-ticket limit its room body states at `0x5a`/`0x5e`. The room of 2026-11-11 wrote none, so both sides stayed at forty for the whole round — `TeamTicketBodiesUtils`, published by `ScoreboardPublishService` |
| **Corrected on `working-server-v2`: subtype `0x12` is a headshot, not "the blow that kills" — twelve of twelve credited headshots end on it, and none of the thirty-two other kills does; they end on an ordinary `0x11` of about 56 points (`BotShotUtils`, `MatchScoreService.Kills.cs`).** The headshot blow is its own damage record: subtype `0x12`, and its damage word is a whole health bar's blow — `7d 02` (250.02) on a victim whose vitals record read `68` (104) one beat earlier, so the client's bar reaches zero whatever it held | `game-with-bots-workingserver` writes nine `0x12` hits against 341 `0x11`, each within a fifth of a second of the feed naming the same victim — t+40.83 slot 6 `7d 08` (250.1), t+45.59 slot 7 `07 7d` (125.1), t+89.01 slot 6, t+310.81 slot 8 — where an ordinary hit is 33.8 to 68.8 points; `bots1.pcapng` wrote every death as an ordinary 50-point `0x11` hit and **no `0x12` at all** — `BotActorRecordUtils.FatalDamageSubtype`, `BotActorRecordUtils.BuildShot`. The feed also follows the blow rather than riding it: the working host's lethal hit on slot 8 lands at t+310.81 and `09 02 08` follows at t+311.03, while `bots1.pcapng` (2026-11-11 13:54) wrote slot 15's lethal hit, its vitals zero and `09 04 15` in one beat — the client acknowledged that beat at 44.7526 s and never sent another frame, its kill-log writer reading a victim whose attacker it had not filed (crash at `system.dll+0x224D7B`). The feed now waits `BotActorPublishService.FeedDelayMilliseconds` behind the death. Its victim keeps naming its killer up to the blow: slot 5 writes `44 06 01 …` on six beats and stands with `00 ff 00` only after the fatal hit, so the state record the client reads a death from names both slots of each other — `BotDeathUtils` |
| A death is counted by the **host's own kill record**, for a player as well as a bot | the run of 2026-11-11 13:01 logs `Player in slot 4 killed the player in slot 8; 1 kill(s), 0 death(s)`: the victim's death was left to the client's own vitals report, which cannot count it, because the host had already put that player at zero when its hit landed and the report of zero then reads as "still dead" (`PlayerVitalsHandler`). No victim delta and no ticket went out, and team 1 stayed at `40` for the whole round, where the working capture answers a player's death with both — `0b 00 00 00 40 … 13 00` and the victim's delta at t+55.26 — `BotActorPublishService.Kills` |
| **A client's damage record says what the blow is by its subtype, and only one of them spends health per point: `11` a body hit, `12` a headshot, `42` a stun, `91` a knife, `13` a blast** | `.pcapngs/actions/actions.pcapng`, the working host's dump of one round, over every class-`0x00` record its client wrote. `11 01 f0 1b 18 …` is 55.9 points of a 250 bar and five or six of them put an actor down; `12 01 10 7d 18 …` is the whole bar; **`42 01 10 7d 02` is the Mk.2's stun — the same 250.1 in its damage word and no health spent at all**, so a host that read that word as damage killed the actor it had been told was knocked out and announced a kill for a stun; `91 00 10 7d 01` is the ST KNIFE's whole-bar blow; and `13 00 d0 5d 34 …` is a **28-byte blast**, weapon `34` (52, the grenade), 187.6 of damage, its own point as three `f32` at `+14`, and its low five bits name the thrower or the player who placed it, with the reporting peer only the fallback when they are zero — which is what makes friendly fire and a grenade suicide readable — `BotHitUtils` |
| **A knife blow carrying `00` in the marker byte is the stun stab, and takes no health** | `.pcapngs/actions/actions.pcapng` holds two knife blows, `91 00 10 7d 01` on slot 6 at t+409.36 and on slot 3 at t+421.05: a whole bar in the damage word, the host echoes each byte for byte, and **neither slot appears as a victim in any feed and neither body's vitals reach zero**, so the working host answers a knife with a knockdown. Every other hit in the capture writes `01` in that byte — body `11 01`, headshot `12 01`, tranquilliser `42 01` — so the byte is what tells the stun stab from the critical one. Read as a whole-bar kill, the knife put its victim down instead of knocking it out, which is the stun that did not work — `BotHitUtils.Decode` |
| **A held body writes the nine-byte aim form with `ff` for its target, and turns on its holder about 47° a beat** | the client's hold on slot 15 from t+392.19 is answered with one standing `00 ff 00` beat and then `42 ff 00 63 08 8c 00 d8 07` for the whole grab; the heading climbs `0x200c`, `0x2894`, `0x311c`, `0x3da4` — `+0x888` a beat — despite the body standing still, i.e. the victim turns to face the client holding it. This host kept the three-byte standing form for the entire hold, which is the shape the grab never settled on — `BotActorRecordUtils.BuildStateBody`, `BotSimulationService.TurnTowardsHolder` |
| **A death keeps naming its killer until the feed that credits it has been written** | slot 13 writes `44 0b 01 …` on the victim's state record from t+152.78 and the `09 0b 0d` feed lands at t+153.85, a second later; it stands with `00 ff 00` only after that. A corpse that dropped the name on the next beat left the feed — the only record that names both actors — arriving with the victim already a body naming nobody, which is the kill-log crash of 2026-11-11 13:54 — `BotSimulationService.Damage.ApplyDamage`, `BotBodyState.KillerNamedUntilMilliseconds` |
| **A hit is applied whichever side its victim stands on, and is credited to the slot that reported it — never to slot zero** | the same capture carries no "teammate" record: the client's hits name slots 1–15 and the only thing that says whether a victim was a friend is the side the room puts it on. Its feed names killers 1–16 (`09 08 07` at t+49.71, `09 0e 0a` at t+72.21) and never slot zero. This host dropped every hit whose reporting endpoint its roster had no row for — so an ordinary shot took no health and only the whole-bar headshot word could put a body down — and announced a death it could name nobody for with killer byte `00`, which the room draws on `server-99999`, the dedicated host's own character — `BotSimulationService.Damage`, `BotActorPublishService.Players`, `MatchScoreService.Kills`. **The killer byte is a lobby slot and nothing else**: the replay console reads byte +1 of the `09` record and resolves it through the roster's slot-to-player map built from the profile entries (`.gametools/replay-console/rpdt.js`, `slotPlayer`/`slot2idx`), so a byte no entry names resolves to no player and the kill is drawn on the host's row — a feed is therefore written only for a slot the room seats (`BotActorPublishService.Kills`) |
| **A CQC grab belongs to the grabber's client; the host's part is to stop writing the held actor as one that aims, fires or walks** | `.pcapngs/actions/actions.pcapng` writes `59 0f 00 33 01 61 00 c6 07` under its own state identifier from t+392.19 for about two seconds: the held actor's slot is at `+1` and the action is in the first byte's low six bits (`0x57`/`0x58`/`0x59` — 23/24/25 with the `0x40` acting bit, the same family the same client writes around t+157 and t+313), where the standing form puts `0xff` there. The host answers nothing, and its own records for the reference's actors stand. Our host kept simulating the grabbed bot — aiming at the player holding it, firing and walking out of the hold — so the grab never settled and the client refused it — `CqcHoldUtils`, `BotSimulationService.HoldSlot`; `HeldMilliseconds` is the one inferred number, the beat gap the hold has to survive |
| A hit that does not kill writes the **`c1 81` position head** for six or seven beats, about 200 ms | slot 6 at t+258.745–258.910 and every bot of the room at t+289.012–289.144, in `game-with-bots-workingserver`; `0xc1` is `0x41` with the `0x80` bit — `BotLocomotionService.NoteHit` |
| A bot **holding a target writes `0x44` on most beats and `0x47` on the shot's**, and the `41 81` head while engaged | `game-with-bots-workingserver`: slot 2 writes 292 `0x44`, 138 `0x47`, 70 `0x46` and 20 `0x48` over its round, and every one of its engaged position records is `41 81`; this host wrote `0x44` on every engaging beat and never a `0x47`, which is a bot that aims and never appears to shoot — `BotActorRecordUtils.BuildStateBody` |
| A bot **shoots like a real player**: bursts of 1–15 rounds (median 4–6) at its weapon's ~120 ms, 0.4–2.2 s between bursts, a semi-automatic's single rounds about a second apart, and each round lands on a chance that falls with range | Measured on the non-bot actors only: the capturing player's AK102 in `pcapng1` (Eastern Europe, 486 s) and `pcapng2` (Virtuous Vista, 726 s), and the all-human `pcapng3` (Hazard House). Rounds are the weapon pair's magazine stepping down (fifteen to a magazine), hits the client's own damage records carrying weapon `25`: 92 of 250 rounds land, 0.42 a round inside 6 000 falling to 0.23 by 20 000 and 0.10 past it, a fifth of hits are headshots, hits land at 4 200–36 000 units, and 2 of 260 rounds were fired walking. The bots, duelling a standing player on Blood Bath, land 0.41 / 0.35 / 0.31 a round at 5 000 / 10 000 / 15 000 with a headshot share of 0.18–0.25 and median burst 4 — `BotMarksmanshipUtils`, `BotBurstUtils`, `BotSimulationService.Firing`, `ShotRange` 20 000 |
| Bots **patrol the whole map** between engagements, each on its own tour | `game-with-bots-workingserver` slot 1 runs `x 20750..25160` and `z -23750..-14960` in 21.5 s in bursts of about 200 units, and every slot's range is its own. A patrol point is a placement or a floor level of the bot's own connected ground at least 6 000 units away, walked over the stage's walk grid — `BotMovementDestinationService.ChoosePatrol`, `BotSimulationService.Targeting.Wander` |
| The beat's vitals record rides the peer's **own actor identifier** in this room, so `fa fa` written there every 33 ms overwrites every hit | `bots1.pcapng` slot 9 falls `250 → 217 → 184 → 151 → 118` in 30 ms and is back at `250` 30 ms after — `MatchRecordService.HeldVitalsBody`, `PlayerVitalsService.NoteDamage` |
| A bot **holds its enemy at about 1 400 units and holds its trigger from up to 6 000** | `game-with-bots-workingserver` writes the firing byte on 70% of a bot's acting beats, at 282–6 043 units from the enemy it holds (median 1 414), and keeps that enemy at 1 233–1 525 (median 1 414); the room of 2026-11-10 21:00 fired once or twice a minute from 336 units and stood at 200 — `BotSimulationService.ShotRange`/`EngagementDistance` |
| A bot's **written height is its floor's plus 800, and plus 400 crouched** | A client writes its own standing and walking body 800 over the floor the stage's collision puts under it — median of 3 485 records on Blood Bath, tenth and ninetieth percentiles within ten units — and its prone body (`61 00`) 400 over it, 713 records (`switching-standing-crouching-prone`, `shooting-and-reloading`, against the extracted floor). The reference host's own bots float higher, 940–978, and the old cells were a lattice whose `Y` was no floor (`bots-out-of-bounds.pcapng` put every bot at `y = -1000`). A body is simulated 600 over its floor and its record adds 200, less 400 when written flat (`61`) — `BotPathfindingService.BodyAboveFloor`, `BotPositionBodiesUtils.WireHeightOffset`, `BotLocomotionService.Step` |
| A bot **walks at the working host's rate**: 150 stage units on each 33 ms beat | `game-with-bots-workingserver.pcapng` t+262.2–262.9 moves a bot fifteen wire units a beat without a gap, four and a half thousand stage units a second; `bots-out-of-bounds.pcapng` moved ten stage units a beat, a tenth of it, which reads as wading — `BotLocomotionService.WalkUnitsPerSecond` |
| A bot **fires only at what it can see**, after a player's reaction, stands to shoot, and turns on whoever shot it | A line from its eye to the enemy's chest or head must clear the stage's bullet collision (`BotLineOfSightUtils`). The measured player opens fire 0.9–3 s after its target comes into continuous line of sight (16 engagements, against the extracted sight grid), so a bot waits 0.9–2.4 s; it holds still through a burst and side-steps only in a pause, closing in only past 12 000. A hit or a near miss names the shooter as a threat it sees whichever way it faces, and an enemy that breaks sight is hunted at its last-seen spot for six seconds — `BotSimulationService.Targeting`, `BotSimulationService.Movement` |
| A bot **on its feet crouches when shots pass near its head** | Over every capture in `.pcapngs`, a headshot's impact (`0x12`) lands 500–800 over the victim's written height and a body hit's (`0x11`) 0–490, from the reference host and the client alike, and every impact sits the same −1000/−1000 off the victim on the ground. A client's firing beat is `04`/`06`/`07` **without** the acting bit, target `ff` and firing byte zero on all 1 076 of `shooting-and-reloading` and `switching-…-while-aiming-and-shooting`, and its aim point is where the crosshair's ray met the stage (a wall 2 297 away, or one 15 000 away). So a bot crouches (`41 00` at standing height — `61 00` is the prone body, which drew the bot lying down) when a client's impact on it is 500 or more over its written height or a head hit, when a client's shot line — eye 790 over its written height to that aim point — passes within 350 of the bot's head (650 over its written height), or when a bot's round misses high; it stays down 2.2–2.8 s after the last, neither walks nor strafes, aims from a lower eye and is a smaller target — `BotSimulationService.Crouch`, `BotIncomingFireUtils` |
| A **player's killing blow on a bot lands after its echo** | In `pcapng2` the client's headshot on slot 5 at t+72.81 is echoed at 72.99 and fed (`09 08 06`) at 73.01, and nothing between says the victim is dead; slot 17's at 53.11 is echoed at 53.28 and fed at 53.31. This host killed the bot on arrival, so the corpse and the feed reached the client ~150 ms before the `0x12` echo and every killing headshot was drawn as a body kill. The death is now held for the echo's 180 ms and one beat behind it, and the body takes nothing more meanwhile — `BotSimulationService.PendingDeaths` |
| A roster entry names its player by the room's **table slot**, at `0x04`, `0x05`, `0x07` and in the bot's `0x7f` character id | `game-with-bots-workingserver.pcapng`: `BOT-01`…`BOT-07` carry `01`…`07` at all four and the player `08`; `pcapng1`/`pcapng2` write the slot at `0x05`/`0x07` and a per-player id of their own at `0x04`; the host of 2026-11-10 wrote `0xe2`+roster index there and answered the bots as a second run — `RosterMember.BuildRecord` passes `SessionSlot` at all four |
| Bot roster entries are the short layout with `0x10` zero | `src/Shared/Utils/PlayerProfileRecordLayout.cs`: `0x00` on the 51 `BOT-01`…`BOT-11` entries and the ten name-less records |
| The recorded bots are named `BOT-01` … `BOT-11` | the same reading; this server writes the same shape, zero-padded to two digits |
| The recorded hosts add a bot to a live room as **one entry on the room's exchange counter**, then the close, then the room's count, then that bot's own loadout (`pcapng1` t+393.858: `BOT-11` entry ordinal 81, close 82, count 83, loadout 84; t+488.724: ten entries 21–30, close 31, count 32, loadouts 33–42) | `BotRosterPublishService`; a whole run restarting at zero is a run the client has already read and drops |
| A bot's look is a real character's appearance | `BotAppearanceUtils`: ten 23-byte blocks, the trailing block of `pcapng1`'s own bot loadouts at t+488.7, gender in field 12. The head and chest colours are not the block's: every bot carries `0xff` there (`UnresolvedHeadChestColor`), because the PS3 client holds a bot's head and chest part as 0 and part 0 with a colour resolves to a face row whose index overruns the colour tables, which overran the colour pools and crashed RPCS3 at round start (2026-11-30) |
| A bot's entry names it in the recorded `0x7f` slot family (`0x7F000000` or its slot), while its **row** supplies the look | `RosterMember.BuildRecord`; every captured bot entry writes `slot 00 00 7f` at `0x08` (`pcapng1` t+0.562). A real row id there is one the client has no model for — the run of 2026-11-09 13:08 announced rows and failed `netplayer/parts/pl_net_parts.cc:936: skel not found` with no bot in the map — so the row is read for the appearance only (`BotCharacterService`, `LobbyLoadoutService`) |
| A player in the match is an **actor block** on the tick channel: state at the slot's base, vitals at `+1`, position at `+2`, the weapon pair and byte at `+4`, aim at `+6`, and `0x0a` between one slot's base and the next | `game-with-bots-workingserver.pcapng`: the host writes actor records on the 33 ms match beat; slot 1's state is `0x084d` in the first generation and `0x004d` in its sibling |
| A bot that only holds a roster entry is on the briefing screen and not in the map | `BotActorPublishService` / `BotActorRecordUtils`; the reference's position bodies carry the map's spawn as a live client writes it — `x` at `+6`, stand height at `+8`, `z` at `+10`, each a tenth of a stage unit, and the heading at `+12` (`SpawnPointService`) — under the alive head `21 00 00 00`, and `fa fa` vitals |
| A bot's roster entries and loadouts are written **when it is seated**, never again at a round's start | `pcapng1` t+485.7 does append them where its own fill seats its bots; this host writes that append on the report that seats them, and repeating it at the round's start froze the client of 2026-11-09 12:48 — no frame for 15 s and no report, with the append the last thing it was sent |
| A bot is named in the round's **player list**, one two-byte record per player, before its blocks | `pcapng1` t+491.12, half a second before the run: ten records, ordinals 0–9, bodies `0007`, `0014`, `0012`, `000d`, `000b`, `0013`, `0006`, `0005`, `000f`, `0010` — every occupied key behind a zero byte, under the item-box stream with the `0x08` bit (`0x1a58`/`0x1258`); **not written here**: `game-with-bots-workingserver` writes no `0x1a58` at all in the four seconds around its round start, and its 29 records in ten minutes are `02 08 00 02` or `00 0f` — the round-start list this row measured on `pcapng1` is not the working host's shape, and a host that wrote it removed every player from the client's screen |
| A bot is given the round's own settings state, one record per bot, before its actor blocks | `pcapng1` t+485.74 writes sixteen `0b <key+1> 60 …` bodies, one per occupied key; the three whose keys are `BOT` entries (`01`, `03`, `07`) hold the same 34-byte body and differ only in the slot byte, so `BotRoundStateBodiesUtils.Build` writes it with the bot's key plus one — what the fields mean is not claimed |
| Every player of the room gets a **second settings body** behind its loadout — the one that carries its gear — and this host wrote none of them | `pcapng1` t+3.63: for each key both a fifty-byte `0b SS 02 …` body and a sixty-one- to ninety-one-byte `0b SS 62/42/60 … 50 02 <gear> …` body; the three keys that carry both shapes (`0x08`, `0x0e`, `0x13`) put the appearance block in the last twenty-three bytes and end the gear region on the `ff` before it, and nothing captured names the bytes between. `PlayerGearBodiesUtils.Build` writes the slot and the block into the recorded seventy-byte template; the gear list is the template's, since no capture maps saved gear onto it. The same body carries two stats blocks at `0x18` and `0x22`, five little-endian `u16` each, and the briefing table's three columns read kills, deaths and points from them: copied from the template they printed `009 010 0004` on **every** row of the 2026-11-09 13:25 screen, the template player's own `8`/`10`/`4` with the first column one above the byte it comes from (unexplained), so the builder clears both blocks and writes the caller's figures into them, every call starting a player from zero (`PlayerGearBodiesUtils.Build(…, PlayerStats)`); the LEVEL column is the same body's byte twenty-four from its end, written as half the character's level from `LevelUtils` — the record carries `0x07` and the client showed 14, and the host's fifty-byte body carries `0x05` where it showed 10 |
| A bot's stream starts after the peer's **opening run for that round**, never at the round's open alone | `pcapng1` writes the bot append six seconds before its run at t+491.58; the live run of 2026-11-09 had the round open at 12:45:21 and the run at 12:45:31, and the blocks written in between left the client on a black screen — `MatchRoundStateService.HasRunWritten` is the gate |
| The map's players come from the room's **entry records**, one per player, written when a client asks to be placed in a round | `pcapng1` t+10.19: fourteen 25-byte `07 12 00 04` entries with the close behind them, indices 0–13, one per slot the arrays mark; `TeamArrayService.EnterRoomAsync` writes one per member — the bot included, since no client asks for a bot's own |
| The game has its own bot AI, by mode and weapon | `docs/strings/codepaths.txt`: `pl_bot_loc_tdm_{ar,sm,sr,sg,rpg,mg,gr}.cc`, `pl_bot_mis_sne_{patrol,watch}.cc`, `pl_bot_mis_{def,mat,sup}.cc` and a `think_layer` per behaviour. It is the **port's**, and it names weapon classes and mission families rather than the five archetypes here |
| Weapon ids, and some classes | `docs/WEAPONS.md`: 141 rows at `0x1035834`, stride `0x2c`; the per-id category bitmask is in the table. The **ELF image** is not in this repository; the table and its layout are documented here. |
| The five roles | the task's design, not the game's — the port's families are evidence for roles existing, not for these five |

On 2026-12-31, the client crashed in Blood Bath round placement when a bot
combined Ballistic Helmet (Type A, part `0x22`, model `0x7eeab6`) with the
Psycho Mantis Gas Mask (part `0xf2`, model `0x6ae8ad`). Both models are present
in the SaveMGO slot files. The bot's head colour `0xff` skips loading the
helmet, but the client still matches both model hashes in its fit table.
`RoomPlacement_LoadGearAndApplyMeshFitRules` calls `Model_ShowMeshGroup` from
`0x8cf49c` with a null helmet pointer and group `0xb3bfae`. The first read
in that function is at offset `0xa4`. The two-part table also targets the
Snake-style Bandana (`0x4cc4e0`) when paired with Face 1 (`0x284b44`), another
captured bot look. Both genders have three-part rules that target suppressed
head models. When creating or reusing a bot appearance
row, the server selects the game's None entries for head (`0x1c`) and chest
(`0x44`) and retains the `0xff` colours. Both IDs resolve to model hash zero
in the male and female model tables, so the two- and three-part rules skip
the missing model. The other equipped pieces still load.

## Settings

| variable | default | values |
| --- | --- | --- |
| `BOT_TEAM` | `ENEMY` | `NONE`; `BOTH` fills both teams; `ENEMY` fills only the team the players are not on (players versus bots) |
| `BOT_COUNT` | `0` | bots the room holds beside its players under either policy, free seats permitting; `0` fills — every free seat under `BOTH`, half the room (one team) under `ENEMY` |
| `BOT_DIFFICULTY` | `MEDIUM` | `EASY`, `MEDIUM`, `HARD` or `ADAPTIVE`; shown as the bots' level: 1, 12, 22, or each bot's own from 1 to 22 |
| `BOT_POPULATION_INTERVAL_SECONDS` | `5` | interval between population passes |

The bot navigation data is built, not configured: `tools/stage-navigation`
writes one `src/GameplayServer/Bots/Data/<stage>.botnav` per stage, which the
server embeds (`botnav/<stage>`). `scripts/run-gameplay-local.sh` turns the
room into a bot room — `BOT_TEAM=BOTH` and no `BOT_COUNT`, so the fill is the room's own size — and needs no stage directory at
all.

Players change the difficulty from the website's settings page as `botDifficulty` (1 easy,
2 medium, 3 hard, 4 adaptive). It scales the measured marksmanship (`BotDifficultyUtils`: reaction, hit
and headshot chances, aim spread) and how far a camouflaged enemy is made out. The hit chance is
not rolled apart from the aim: it sets how far to the side the gun strays, and a round lands only
when the line of fire crosses the body, so a miss is seen to go wide (`BotAimJitterUtils`). The factors
are design figures. The level is written to the bots' character rows, which every
dedicated server shares, so where two run different difficulties the website shows the one
that seated its bots last; the room itself always announces its own.

Adaptive gives every bot a rating of its own (`BotDifficultyService`): it starts at medium,
rises a step each time a player kills that bot and falls a step each time that bot kills a
player (`BotAdaptiveDifficultyService`). Kills between bots change nothing. The rating is the
bot's level, 1 to 22, and is kept by its character while the server runs. The room is told a
changed level between rounds (`BotSeatAnnouncementService`, the bot's gear body again), and the
character row takes it at the next population pass. The steps are design figures, a level or
two a kill.

A joining player is never refused for a bot: in a full room one bot leaves before
the roster and the count are written to that player. An empty room holds no bots.
There is no permanent mode; `BOT_POPULATION_MODE` was removed and is ignored if a
deployment still states it. Under `ENEMY` a joiner is put on the players' side
rather than balanced against them (`TeamBalanceUtils.PlayersVersusBotsSide`).
Invalid values stop the process at startup with a sentence naming the variable
(`BotOptionsUtils.Validate`). The web's switches are `botsEnabled`,
`botsEnemyTeamOnly` and `botCount`.

`NONE` wins over the count. `ENEMY` is resolved per pass from the sides the room's
human rows hold — no side number is written anywhere in the bot system, and the
two sides themselves come from `RoomSideUtils`, which reads the range
`LobbySlotService` already enforces. A room whose humans hold no side has no side
to oppose, and no bot is placed.

## The pieces

```
BotPopulationService        reconciles the room: count, sides, roster, ready state, ticks
  BotIdentityService        BOT-<nn>, monotonic; a released number is never reissued
  BotTeamAssignmentService  ENEMY/BOTH resolved against the sides the players hold
  BotDifficultyService      what each bot plays at, and the level that shows it
  BotAdaptiveDifficultyService  how each bot does against the players, which moves its rating
  BotRoleAssignmentService  a uniformly random archetype for each new bot
  BotWeaponSelectionService a loadout per life, from the rule's menu less the room's locks
  BotTrapService            the traps the bots set down, and who sets them off
  BotCharacterService       get-or-create the character a bot plays as, and its captured appearance
  RoomRosterService         RegisterBot: a member with the short layout and that character, no exchange ordinal
  BotRosterPublishService   the mid-briefing announcement: entry, close, count, the bot's own loadout
  BotActorPublishService    the round's writer: every bot's actor block, every 33 ms
  BriefingStateService      NoteBriefingReady under the bot's roster key

BotController               one tick for one bot
  BotPerceptionService      roster + lobby-slot sides; no positions, no health
  BotObjectiveService       rule → mode objective (TDM, RES, CAP, SNE, BASE, TSNE)
  BotDecisionService        highest utility, ties by action order
  BotStateMachineUtils      action → body state
  BotCombatService          weapon profile + target, and why it does not fire
  BotNavigationAgent        route request, or the provider's refusal
  BotGridNavigationService  A* over the stage's walk grid (BotPathfindingService)
  BotNavigationCatalogService  the embedded .botnav of each stage, loaded on first use
```

A bot with no enemy in sight salutes a team mate it is not linked with (SOP link):
state `25 FF 00`, players before bots, from 8 000 units, with a wait between tries
(`BotSimulationService.SopLink`). `Rules/SopLinkService` decides whom a salute links,
the same for a bot's and a player's, and writes the list as `0x0a61` class `0x00`.

### What weapon a bot carries

`BotWeaponSelectionService` chooses when a round gives the bot its body, and again if it
changes side; an infiltrator chooses again each life. The choice is limited to what a player there could pick:

* `Rules/WeaponMenuUtils`: the rule's list, complete on Drebin Points and limited
  otherwise, with Team Sneaking's own list for each side.
* `WeaponRestrictionUtils.IsLocked`: the room's restrictions, by weapon id.

Every weapon a bot can use belongs to one profile. A bot takes a random one of its own
profile's that is open, and never another profile's; with none open it is unarmed and does not
shoot. Each bot's profile is drawn at random when it is seated, one in five each.

| role | weapons |
| --- | --- |
| Assault | M4 CUSTOM, AK102, G3A3, MK.17, XM8 |
| Support | M60E4, M870 CUSTOM, SAIGA12, RPG-7 |
| Sniper | SVD, M14EBR, DSR-1, VSS |
| Recon | P90, MP5SD2, VZ.83, PATRIOT, OPERATOR, MK.23, GSR, DESERT EAGLE, G18C |
| Infiltrator | one stun weapon a life, in turn: Mk. 2, MOSIN-NAGANT, ST KNIFE. Nothing else |

A bot carries the PATRIOT only while the global setting `patriotForEveryone` is on, since a bot
is never one of the players chosen as a Patriot. The gameplay server reads the setting every ten
seconds, and a change applies from the next weapon a bot is given.

On Team Sneaking's sneaking side every profile uses the infiltrator's weapons, and never one
that kills. That side's shotguns and VSS are left to the players, whose stun rounds no bot loads.
So are the shield, the doll and grenades on any side.

The RPG-7 is on the menu in Drebin Points and Interval rounds alone. Its rocket is one round and
a reload; a hit writes `13 00` with the whole bar at the ordinary fifteen bytes, which is all the
client reads of a blast (`Player_ReadDamageRecord`, `0x810800`). A near miss hurts nobody here.

AN94, D. EAGLE L, THOR and M82A2 are on the menus but in no profile: the client loads no model
for them and crashes on a bot that holds one ([`WEAPONS.md`](WEAPONS.md), "Weapons with no model").

Drebin Points are not spent. No bot plays a unique character,
Snake included, so none gets their weapons.

### The infiltrator

`Bots/Infiltration` is the sneaking role. It stuns with its weapon, its traps and its CQC
hold, and kills with the stun knife and the cut throat alone.

* **Unseen.** Within 6 000 units of an enemy's back it runs up for a hold. Before an enemy
  that faces its way but has not made it out, it sits in the cardboard box for up to 8 s.
  Other bots do not notice a still box beyond 2 500 units. A bot enemy has seen it once it
  targets it; a player, once it looks within 12 degrees of it or hits it. **[I]** a player's
  screen is not known here.
* **Hold.** Reach, catch, hold, then a choke or a cut throat at even odds. The position
  record carries the held slot as its seventeenth byte, on the measured course of `cqc`. A
  player's client puts its own body in the hold for any holder the record names, with no check
  of who that is or how far off (`PlayerCqc_SelectStateFromMotion`, `0x85AB10`;
  `PlayerCaptured_SelectStateFromPair`, `0x85E9F0`), and lets the player struggle free. One
  whose client does not answer within 1.1 s, as when it is in another hold already, is let go
  unharmed. **[I]** read from the code; no capture has a bot holding a player.
* **Knife.** It walks up to a knocked-out enemy and stabs it dead. Where the room locks the
  knife it neither stabs nor cuts throats, and so kills nobody.
* **Traps.** Three of one kind a life, the next kind in the next: sleeping gas mine, empty
  magazine, sleeping gas satchel, of those the menu and the room leave open. The distances are
  the game's (`BotTrapService`): a mine goes off for a body on its feet within 1 500 units in
  clear sight, and its gas reaches 3 000. A satchel has no trigger of its own: the bot sets it
  off once an enemy is within 2 000 units of it, itself awake and more than 2 500 away. That
  choice is a design one. A dead bot's traps are cleared 3 s after its death.

The MOSIN-NAGANT's dart is the Mk. 2's record with its own id and points: 200 of the 250
stamina for the body against the Mk. 2's 61, and the whole bar for the head for both
(`WeaponDamage_GetBase`, `0xD3A3B8`; `pcapng1` holds nineteen of them). Its magazine is five and
its bolt takes 1.4 to 2.9 s a round, both measured there. The room has no restriction for the
cardboard box, so none is applied.

### What a bot does for the round's rule

`RuleEngineService.BriefBots` tells the bots who attacks, where the targets, goals and bases
are and whether an alert runs. `BotOrderUtils` shares that out over each team once a second and
whenever a target changes hands; `BotSimulationService.Objectives` walks it. The nearest free
bot gets each part, a bot without one patrols, and one no way leads to is left alone for 8 s.

| rule | attackers, or both sides | defenders |
| --- | --- | --- |
| Capture | take a target, bring it to the own goal and stay; escort; go after an enemy carrier | the same |
| Rescue, Team Sneaking | take the target, bring it to the goal, escort | guard the targets and the goal, go after the carrier |
| Bomb | take the bomb, escort, plant it in an area, guard it | guard the areas, go after the carrier, defuse |
| Base | stand on the bases the team does not hold, one bot on each it does | the same |
| Race | take a target, bring it to the team's current goal, escort, go after the enemy's | the same |
| Sneaking Capture | take the target and keep moving with it, escort, go after an enemy carrier | the same |
| Sneaking | | go after Snake while the alert gives him away |
| Deathmatch, Stealth Deathmatch | everybody else is an enemy, whatever side a row states | |

A client asks the host for a target, a plant or the cooling of a bomb; the host does it for a
bot (`BotObjectiveActionService`) and writes the records a player's request is answered with.
A plant takes 3.7 s and a defuse 4 s. A bot writes the motions, the item in hand and the
state a player's client writes for both (`BotObjectiveBodiesUtils`, measured on the Bomb
replays), and stops when it sees an enemy or is hit.

### Camouflage

The attackers of Team Sneaking (until the alert) and the players of Stealth Deathmatch (until
given away) wear stealth camouflage: bots write worn item `0x10` as the Team Sneaking replays'
players do, and a player's is read off its own weapon record (`PlayerEquipmentService`). Snake's
OctoCamo is not on the wire, so he counts as camouflaged until the alert. A bot makes such an
enemy out only from near — less when it is still, more when it runs, is already held or has
just shot at the bot — and then reacts later and hits less (`BotSkillUtils`). That Stealth
Deathmatch uses the same worn item is inferred: no replay of it was read.

Bots belong to the server account (`ServerAccountService`), the one that also owns the hosts.

A player or a bot that has just come into play is protected for five seconds or until it attacks
(`PlayerSpawnProtectionService`). A bot's protection is followed through the records this host writes
for it, as a player's is through its client's, and every round starts it again. Bots do not target a
protected actor, and a hit or a CQC grab on one is dropped. Tournament and Survival rooms get no bots when both team leaders are people
(`EventRoomService`).

Roles are weights over the same actions (`BotRoleCatalogUtils`), so a role changes
what a bot leans towards and never becomes a second implementation.

## What is not implemented, and why

* **Movement.** A route runs over the floors of the stage the map is played on,
  and the stage's files are **not** a runtime dependency. `tools/stage-navigation`
  reads each stage's GEOM once (Haven's layout, `Formats/Geo`) and reduces its
  collision to two grids; no triangle of a stage is shipped.

  - **The walk grid** (250-unit columns) comes from the triangles the GEOM flags
    as colliding with bodies (`Player`, `0x10`, as in `0x20A000834`). A floor
    level is an upward surface at a column's centre with nothing of that mesh
    between a step (300) and a standing body (1 600) above it; levels of
    neighbouring columns within a step of each other are linked, a diagonal
    only when both columns beside it are open; and only ground a placement
    stands on is kept, so roofs and the stage's outer shell are dropped.
  - **Doors and crates are ground, at a price.** An object the GEOM places by
    reference stands there in some rules or opens, so it blocks nothing: the levels
    inside it carry `PlacedFlag` and a route goes round it unless it is the only
    way. A reference nobody placed (its box covers the origin) is skipped.
  - **Hops** (`BotWalkHop`) join levels no step does: a ledge climbed (up to
    1 050), a wall vaulted (1 200) or a drop taken (7 000, the longest that did not
    hurt a player in 29 recorded matches). They are one way, and the walls that only
    keep a body from walking off a ledge (`0x20000`) do not stop them. A body crosses
    one at the pace players do (`BotHopUtils`), and lands even when it is shot on the
    way.
  - **The sight grid** (200-unit columns) comes from the triangles flagged as
    stopping bullets (`Bullet`, `0x40`, as in `0x100840DC2`), less those bullets
    pass through (`0x8000`): each column holds the merged vertical spans that
    mesh fills there.

  The GEOM's primitive word is little-endian in these files — its low byte holds
  the primitive type and its high byte the count — which Haven names in
  big-endian order, so Haven's little-endian mode reads every polygon as a line
  (`StageCollisionFileUtils`). `BotGridNavigationService` routes with A* over the
  walk grid and its hops and pulls the chain straight to its corners where the
  straight line costs no more (`BotRouteUtils`), a step onto a level beside a wall
  or a drop costs more so a route keeps to the middle of a corridor, and a patrol
  never sets out for ground no route reaches, nor for a pit it could not leave
  (`BotGroundReach`).
  A map the build carries no data for is `Unavailable` with the stage named, and
  never a straight line dressed as a route.

* **Where a bot's position comes from.** It is simulated. `BotLocomotionService`
  owns the body, starts it on the marker its rule deals it, as a player's is
  (`SpawnPointService`: a shared, shuffled set of 32 in the deathmatch rules, its side's
  own set in the others), and draws a new one from the rule's respawn set after a death.
  It stands on the floor nearest the marker's height, since some markers hang over the
  ground (`BotMovementDestinationService.StandOn`), and walks it along a route at the
  working-server capture's pace (fifteen tenths of a stage unit per 33 ms beat),
  and the beat writes that pose. A player's position is read back from the
  client's own record (`PlayerPositionService`), which is what a bot walks
  towards.
* **Aiming, firing, reloading.** Aiming and firing are on the wire now, measured
  from `.pcapngs/game-with-bots-workingserver.pcapng`: the nine-byte state record
  (`0x40 | action`, the target slot, a one when firing, the aim point),
  the six-byte aim point, and the fifteen-byte damage record **three below the state
  record**, which is the same identifier as the next slot's `state + 7` — the client's
  own state target byte is what says which, and `DAMAGE_AND_KILL_HANDLERS.md` §1 reads
  it out of `myserver.pcapng` — and the
  victim's state identifier. `BotSimulationService` holds one enemy per bot and
  lands a hit about every twelve seconds within 336 stage units — the working
  host's 362 hits over its 640 s round, none beyond 336 units, about five a
  minute on a given victim — and applies a client's damage record to the bot it
  names (`BotSimulationService.NoteIncomingDamage`) so a bot's vitals fall and it
  goes down. The actor block carries the weapon pair for the weapon id the
  bot was given for the round, from the ELF weapon table; `00 18 00 00 0f` is the M4 the capture's own
  bots carry. The item table's ids are not used anywhere a bot writes a weapon:
  its knife rows name different things (`AK KNIFE` is item `89`/`LIGHT`, weapon
  `96`), and an id that names an attachment asks the client for a model that is
  not a weapon. The damage record carries the same weapon id as the pair for that
  reason. Reloading has no measured record and is not written.
* **Positions and health in perception.** Not read on this path, so
  `BotPerceptionSnapshot.PositionsKnown` is false and `OwnHealth` is null.
* **Most weapon classes.** Few ids are classified; the rest are `Unknown` until
  the ELF's master table is read. Ammunition and range are unread for every id.
* **How long a stun lasts.** The stun's record says what it costs and not how long
  it holds: the capture's `42` spends the whole bar in its damage word, the victim's
  vitals never move, and no record carries "up".
  `ActorStunUtils.StunMilliseconds` is three seconds, and it is the one number
  in this path a capture here does not state.
* **The Base destabilizer.** Bots neither buy it nor set it down.
* **Spawns by rule.** `MapSpawnUtils` has one pair of spawns per stage. In Rescue and Team
  Sneaking several stages' goal lies by the other pair (Forest Firefight: the attackers start
  2 000 units from the target and 69 000 from their goal). Players start there as well.
* **A bot's body is published every beat.** The block carries the simulated
  pose: the walking head `41 81 00 00` or the standing `21 00 00 00`, the three
  coordinates at a tenth of a stage unit, the heading, the aim point, and the
  vitals the simulation holds — `fa fa` alive, health falling by each hit, zero on
  a death, and whole again eight seconds later. A hit the bot lands on a player is
  written as that player's damage record and vitals, which is the pair the
  working-server host writes.
* **Bot peer sessions.** A bot has no endpoint and receives no state records of
  its own; it exists in the roster, the sides, the ready set and — once it is
  seated on the briefing report, where the client that was answered the roster is
  already listening — its own loadout record, which is what the recorded hosts'
  bots do and all this host writes.

## Tests

`tests/Mgo2Server.Tests/BotFoundationTests.cs`: the two settings' parsing and
validation, the name sequence, which reuses the lowest free number, side resolution for `ENEMY`
and `BOTH`, objective distribution, and role distribution. They are the pieces the
project's test rule keeps — data and identity — and not the decision scores, which
are design parameters rather than protocol facts.
