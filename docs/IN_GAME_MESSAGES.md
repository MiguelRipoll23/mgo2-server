# Game text: translations, the lobby info modal and the in-game notices (client 1.36)

This file covers three things:

1. **The translations.** Where every piece of on-screen text and its five translations is
   stored, and how to look one up.
2. **The lobby information modal.** How text such as "The match has ended. Your streak now
   stands at %d wins. Your reward: %d" reaches the OK modal. The packet-by-packet detail is in
   [`EVENT_MESSAGES.md`](EVENT_MESSAGES.md). This file adds the text lookup and the modal itself.
3. **The in-game notices.** For example "*Player* has captured the target! Head for the goal!",
   traced from the peer-to-peer packet handler to the HUD call that draws it.

Addresses are for the **1.36** `MGO2.ELF` in Ghidra. Function names are the ones now in the
Ghidra project. **[V]** means read in the code or the data, **[I]** means inferred.

## 1. Where the text lives

None of the text is in `MGO2.ELF`. It is in each stage's scenario script in the game folder:

```
game/stage/<stage>/scenerio.gcx                compiled script + resources
game/stage/<stage>/scenerio/script.gcl         decompiled script (gclc)
game/stage/<stage>/scenerio/resources.gcl      decompiled resource table
```

`resources.gcl` holds one row per resource, `index kind content`:

```
2573 v [86202d] [a3c74e] 959 960 961 962 963 964      <- a record (kind v)
3819 s "%s has captured the target! \\nHead for the goal!"   <- a string (kind s)
```

A **record** is `group tag, name hash, JP EN FR DE IT ES`. The six numbers are
**pool-relative**. A value of `0` means that language has no text, and two languages with the
same text share one string.

The script's first proc registers the record ranges as **sets**:

```
command [a83949] -set [a2e0fe] $res:2338 $res:2859    (every gameplay stage)
command [a83949] -set [2f0293] $res:13376 $res:14640  (lobby stage)
```

A set's records run from the first index to the last one. Its string **pool** starts right
after the last record. So `string index = last + value`.

### How the client resolves text: `StringResource_Resolve(tag, id)` at `0x23EBD8` [V]

* The function walks the registered sets. In each set it counts the records whose group tag
  equals `tag`, starting at 0 on the set's first record. The record where the count reaches
  `id` is the one it uses.
* It reads that record's six varints. It keeps the column for the console language (table
  `toc-0x7FD8`, indexed by the language setting).
* It returns the pool string, with each `\n` escape turned into a real newline.
* A small most-recently-used cache in front of the walk holds `(tag, id)` pairs.
* `StringResource_ResolveByNameHash(tag, hash)` (`0x23E4A0`) does the same lookup by the
  record's 24-bit name hash instead of `id`.

Every record in both sets below carries the set's tag, except 16 trailing records at the end of
the lobby set. So in practice: **`record index = set's first index + id`**.

| Text | Tag | Set | Record index | Read through |
| --- | --- | --- | --- | --- |
| Lobby (modals, ticker, menus) | `0xF914BF` (`h24("lobby")`) | `[2f0293]` in `stage/lobby` | `13376 + id` | `LobbyText_GetByOrdinal` `0xA0C930` |
| In-game HUD notices | `0x86202D` | `[a2e0fe]` in every gameplay stage (`n001a`…`n024a`, `sm_dd`, `sm_ll`) | `2338 + id` | `HudText_GetById` `0xB30B78` |

This is checked against the format specifiers. Lobby id `0x369` lands on the only lobby string
with a team-name `%s` ("Next match: vs. %s"). HUD id `0x10C` lands on "%s bought a %i!", which
`HudNotice_Show` calls with both a name and an item. The old "13377 + ordinal" note on
`LobbyText_GetByOrdinal` was off by one and has been corrected.

### Looking one up

```bash
python3 tools/gcl_text.py hud 0xEB
```

```bash
python3 tools/gcl_text.py lobby 0x366
```

The script prints the record and all six languages. `--stage` picks another stage, and
`MGO2_GAME` points at the game folder.

## 2. The lobby information modal

The whole chain, from packet parser to sprintf, is in [`EVENT_MESSAGES.md`](EVENT_MESSAGES.md).
In short:

```
Parse_4E21_EventMatchLoserReturn 0xF2B420 -> dispatch_ui_event(49) 0xEFFA0C
  -> EventTeamScreen_ShowMatchEndModals 0x9EF388
       LobbyText_GetByOrdinal(0x367)  = StringResource_Resolve(0xF914BF, 0x367)   -> lobby record 14247
       sprintf(buf, text, wins, reward)                                           0xFA1C08
       LobbyInfoModal_Open(buf, 1, 5)                                             0x9CD514
```

What `LobbyInfoModal_Open(text, flag, mode)` does [V]:

* It allocates a 0x480-byte task and loads the modal's UI layout. The layout handle goes in
  `+0x60`.
* It plays sound `0x60` (`0x482B0`, the sound-effect call [I]).
* It stores `mode` in `+0x468` and `flag` in `+0x474`.
* It copies the text into `+0x66`, up to 1024 bytes. If the text is shorter than three lines
  (`0x973C00`), it adds a leading line break first. It then sets the text on the body element.
* Empty text shows a fixed placeholder instead.
* The button label is `StringResource_ResolveByNameHash(0xF914BF, 0x46F0BA)`, the lobby's "OK".
  The modal then fades in (`0x24D078`).

The server never sends text. It sends the numbers (`wins` and `reward` in `0x491C`) and the
outcome packet that picks the template.

## 3. In-game notices: from the packet to the HUD

### The pipeline [V]

```
peer-to-peer record 04 <kind> <slot>   (host -> all)
  -> P2P_HandleQueuedOpcode04  0x756B20   (case 0x04 of the queued-record dispatcher)
     P2P_HandleOpcode04Record  0x753938   (same record, second dispatcher)
       kind 0x12/0x13: rewritten to 0x13 if the slot is on the local team, else 0x12
       Actor_PostMessage(Hud_GetActorHandle(), 0x15000B, &{kind, slot})   0x0C1208 / 0xB2F598
  -> HudActor_OnMessage  0xB32C18          (the HUD actor's message switch)
       0x15000B -> HudNotice_OnObjectiveEvent(ev)
       (it also builds notices itself: 0x15002D -> {0x0A, arg}, 0x15002E -> {0x0B, 0},
        0x150031 -> {0x0C, arg})
  -> HudNotice_OnObjectiveEvent  0xB9C408
       picks an id per rule and per ally/enemy (table below)
  -> HudNotice_Show(notice, id, name, team, item)  0xB9B3B8
       text = HudText_GetById(id) = StringResource_Resolve(0x86202D, id)
```

The sender, for the record example: `Rule_TakeTarget` `0x780200`, `Rule_DropTarget` `0x781368`
and `Rule_HoldTargetInGoal` `0x780058` call `P2P_PublishOpcode04` (`0x756718`). It sends
`04 <kind> <slot>` and also posts `0x15000B` locally, so the host sees its own notice.

* **Kinds 0 / 1 / 2** are take / drop / put a target in the goal.
* **Kinds 0x0C / 0x0D / 0x0E** are the same three actions under Bomb (rule 6).

Other local raisers of `0x15000B`:

* kind 3, no player: `Base_PostKind3Notice_A/B` (`0x7407E8`, `0x741710`)
* kind 4 `<slot>`: `HomeBase_PostAttackedNotice_A, HomeBase_PostAttackedNotice, HomeBase_OnAttackedRecord_C/D` (`0x742E98`, `0x743638`, `0x7438E0`, `0x743C28`).
  Each also sends `00 <slot>` and, under Base, counts statistic `0x84` [I: a base changing hands].
* `Bomb_OnDefused` (`0x764D30`) and `0x762560` (Bomb module, not named).

### Choosing the text: `HudNotice_OnObjectiveEvent` [V]

* `ev[0]` is the kind and `ev[1]` the slot.
* The function finds the slot's player and copies the name into a buffer.
* "Ally" means the local player's team byte (`entry+1`) equals the slot's team. A local team of
  `0xFE` always counts as "enemy" [I: spectator].
* Kind `3`, or slot `0xFF`, means no player. The name is then empty.
* `Hud_IsRule10Host` (`0xB1C7F0`): under rule 10 on the host, only kind 9 is shown. That is
  `0x13E` "%s - Approved for graduation" (training).
* Otherwise the function jumps on the rule id through the table at `0xB9C5B4`. Rules 0, 1, 4,
  8–11 and 13 show nothing.
* An id of `-1` means no notice.

| Rule | Kind | Ally | Enemy |
| --- | --- | --- | --- |
| CAP (3) | 0 take | `0xEB` **%s has captured the target! Head for the goal!** | `0xEC` %s has captured your target! Get it back! |
| | 1 drop | `0xED` %s dropped the target! Get it back! | `0xEE` %s dropped the target! Capture it! |
| | 2 put | `0xEF` %s brought the target back to your goal! Defend it at all costs! | `0xF0` %s took the target back to their goal! Stop them! |
| RES (2) | 0 | `0xFE` %s has captured the target! Head for the goal! | `0xFF` Enemy team has captured your target! Get it back! |
| | 1 | `0x100` %s dropped the target! | `0x101` Enemy team dropped the target! |
| TSNE (7) | 0 / 1 | as RES | as RES |
| | 2 | `0x102` %s placed the target in the goal! | `0x103` %s placed the target in their goal! |
| SCAP (15) | 0 / 1, own slot | `0x125` Target captured! Protect it at all costs! / `0x126` Missed the target! Go retrieve it! | — |
| | 0 / 1 / 2, other slot | — | `0xEC` / `0xEE` / `0xF0` (as CAP enemy) |
| RACE (16) | 0 | `0xEB` | `0x12B` %s has captured the target! Stop them! |
| | 1 | `0x12A` %s dropped the target! | `0x12A` |
| | 0x12 / 0x13 | `0x128` %s has passed a checkpoint! Head for the next checkpoint! (own team) | `0x127` The enemy Team has passed a checkpoint! |
| | 0x14 / 0x15 | `0x12D` Entering Extra Time! … / `0x129` %s has scored a goal! | |
| BOMB (6) | 0x0C / 0x0D | `0x11D` %s has acquired the %i! / `0x11F` %s has lost the %i! (item `0x2E`) | |
| | 0x0E | `0x10E` A %i placed by %s! | `0x10F` A %i placed on %s! |
| | 0x0F / 0x10 / 0x11 | `0x116` A %i was removed! / `0x122`–`0x123` %i has been destroyed… / `0x121` %i has returned to its original position! | |
| SDM (12) | 0x0B | `0x11C` Battle Area has begun to constrict! | |
| BASE (5), rule 14 | 4 | — | `0xF6` Your main base is under attack! (the destabilizer going off; see §4) |
| | 5 | `0x10C` %s bought a %i! | `0x10D` A %i seen on enemy team! (item `0x44`) |
| | 6 / 7 / 8 | `0x10E`/`0x10F`, `0x110`/`0x111` Defeated %s, who has a %i!, `0x116`/`0x117` A %i was removed! | |
| | 0x0A, other team | `0x11B` (Japanese only: dog tags taken from the base; English is empty) | |

CAP and RES use different records for the same English line ("has captured the target"): `0xEB`
is record `[a3c74e]` and `0xFE` is record `[26c78b]`. Only the Spanish differs between them.

### Drawing it: `HudNotice_Show(notice, id, name, team, item)` [V]

* `id < 0` shows nothing, and so does a hidden HUD (`0xB17B68`).
* If a notice is already up (`notice+0x7C > 1`), only ids `0x10C`–`0x111` wait, in a queue of
  three at `notice+0x80` (`0x6C` bytes each). Every other id is dropped.
* The function builds the line from the template:
  * `%s` becomes the player name in its own element (`0xA29CC0`), in team colour `0x516054`
    or `0x516055`. CAP/RES ids `0x125`/`0x126` force the second colour.
  * `%i` becomes the name of item `0x2E` or `0x44` (`0xADF840`).
  * The rest goes to the main text element (`0xBBA8A5`).
* Text longer than the line limit (60, or 30 when the language word reads 7) goes onto a second
  element (`0xA29CC1`).
* The notice stays up for **12000 ms** (`notice+0x70`) and sets `notice+0x64 |= 1`.
* Sound: ids `0x10C`–`0x123` look a cue up in a table. Every other id plays `0x57` [I: the
  call is `0x482B0`].

### What this means for the server

The text is never on the wire. A notice appears when a peer receives `04 <kind> <slot>`: the
client looks up the rule and the team relation itself. To make "*X* has captured the target!"
show for everyone, the host sends `04 00 <slot of X>` while the rule is CAP. Teammates of `X`
see `0xEB` and the other team sees `0xEC`. The feed body and the holder bytes are in
[`protocol/RULE_HOST_OBJECTIVES.md`](protocol/RULE_HOST_OBJECTIVES.md) §3.

### The notices this server feeds

A reader drops a `04` record whose slot has no player entry (`P2P_HandleOpcode04Record`
`0x753938` checks `Match_GetPlayerEntryBySlot` first). So a notice that names nobody must still
carry a seated slot. The client's own host sends Race's extra time as `04 14 00` for this reason.
`RuleEngineService.NoticeSlot` picks the player the notice is about while that player is still
in the round. Otherwise it picks the lowest seated slot, people before bots.

| Rule | Record | When | Source |
| --- | --- | --- | --- |
| CAP, RES, TSNE, SCAP, RACE | `04 00/01/02 <carrier>` | take / drop / put | `Rule_TakeTarget` etc. [V] |
| BOMB | `04 0c/0d/0e <carrier>` | take / drop / plant | the same, Bomb kinds [V] |
| BOMB | `04 0f <defuser>` | the host counts a defuse | `Bomb_OnDefused` `0x764D30` posts `{0x0F, 0xFF}` on the host's HUD only [V]. Feeding it is this server's choice. |
| BOMB | `04 10 <last carrier>` | a bomb lay too long and is one of the round's bombs gone | `0x122` to attackers, `0x123` to defenders (`Hud_GetLocalObjectiveRole` `0xB1FCB0`) [I] |
| RACE | `04 12 <scorer>` / `04 15 <scorer>` | a goal / the last goal, or any goal in extra time | `Race_TickAndJudge` `0x7719C8` [V] |
| RACE | `04 14 <seated slot>` | time-up with level counters and block byte `0x9d` set | `P2P_ResolveRoundOverByTeamCounters` `0x7703E0` [V] |
| BASE | `04 05 <buyer>` | a destabilizer is bought | `0x10C` to the buyer's side, `0x10D` to the other [I]: no 1.36 caller of `P2P_PublishOpcode04Second` was found |
| BASE | `04 07 <carrier>` | the destabilizer's carrier falls | `0x111` to his side, `0x110` to the other [I] |

The HUD channel (`0x1A58`) carries the notices that are records of their own. This server sends
`00 <slot>` one second after a player joins, `09 <name> <team>` when one leaves, `13`/`15`/`16`/`17`
for Base's destabilizer, and `25 <slot>` (text `0x13D`) to a player whose hit was not to the head in
a Headshots Only round. All its types are in `mgo2-docs`, `udp/records/0x1a58.md`.

The kind-0 slot in Sneaking Capture names the taker. The taker sees `0x125`/`0x126` and everyone
else sees CAP's enemy lines (`P2P_GetLocalSlot` `0x26D588` is compared with the slot).


## 4. What the texts settle about the rules

Every English line of the HUD set (`0x000`–`0x208`) and of the lobby's sets was read
against the rules this server hosts. Where a line decided a question, the code was read
to confirm it:

| Question | The text | What the code shows |
| --- | --- | --- |
| Where Bomb is planted | item `TIME BOMB`: "Bomb can only be placed in certain areas"; stats "%d bases destroyed in BOMB" | the areas are the two `NewRepressBase` actors on `PRP_BOMB_AREA01/02` (`Gcl_NewRepressBase` `0x73F950`), not `PRP_TGT_BOMB` |
| Capture with a target in each goal | panel: "If both goals have a KEROTAN or GA-KO, the timer is reset" | `Capture_TickGoalHolds` `0x7653A8` resets the clocks to `-time 30` at a net of zero |
| Rule 15's kill rule | panel `0x061379`: defeating a non-carrier "will reduce time on the defeated opponent's counter" (same in all five languages) | `SneakingCapture_OnPlayerDefeated` `0x76E9D0` takes `-timePenalty` 2 s off, down to 1 s |
| Which panel is rule 15 and which is Race | rule 15 is the free-for-all "keep the target" panel and HUD `0x17B`; Race is the checkpoints panel and HUD `0x17C`–`0x17E` | `docs/analysis/rule-instruction-texts.md` had them crossed; fixed |
| Race's checkpoint after a lost target | note `0x061d5e`: the checkpoint "will change" | the redraw is gated on `-reset`, `-1` on every stage: off |
| Base's "main base destroyed" (`0xFB`/`0xFD`) | Base's panel names only "capture all bases" or "most bases at time-up"; the destabilizer "renders opposing force's SOP system temporarily inoperative" | **[V]** never shown by a game the client hosts. The line is the round-over banner for reason **3**: `0e <reason>` (`P2P_PublishOpcode0E` `0x754F18`) raises actor message `0x160023`, which reaches `HudNotice_ShowRoundOverReason` (`0xB9C1C0`): 0 → `0xF8` enemy team gone, 1 and 4 → `0xF9` Time Up, 2 → `0xFA`/`0xFC` all bases captured, 3 → `0xFB`/`0xFD` main base destroyed, 5 → nothing, 6 → text `0x16` with item `0x2E`. `HudNotice_ShowBaseOutcomeLine` (`0xB9C090`) picks the "enemy" or "by the enemy" form from the local team and the round's winner (`0x748FE0`: 2 for team 0, 3 for team 1). The 13 calls to `P2P_PublishOpcode0E` pass 0, 1, 2, 4, 5, 6 and 7, never 3. **[V]** The main base itself is Base's: under rule 5 the stage's `proc 60` calls `proc 62`, which raises both home bases (`chara [bed7a5]`, `-life 32000`, `PRP_HOMEBASE_A`/`_B`) on every stage. Its one shipped line is kind 4, `0xF6` "Your main base is under attack!": the SOP destabilizer's device (`Destabilizer_Construct` `0x7DEC70`) aims itself at the enemy's home base wherever it is set down, and when its fuse runs out (`Destabilizer_TickFuse` `0x7DD5D8`) the host calls `HomeBase_PostAttackedNotice` (`0x743638`): kind 4 with the planter's slot, the planter's statistic `0x84`, and the side's wait (`Supervisor_StartTeamItemWait` `0x775220`). Only the "destroyed" round end (reason 3) is never sent |
