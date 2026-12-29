# The gameplay server: what it does, and how much of it is still a replay

**What this file is.** A map of the running UDP host: the lifecycle of a peer's
join, the briefing gate, the round, the beat, and — the question this file exists
to answer — **which of the bytes a client receives come out of the server's own
state and which are a replay of a capture**. It closes with what the findings
already supports building next — §5 is the list of what is not implemented yet.

Every claim below is read off the code named beside it, and the protocol findings
behind each record are in `docs/protocol/` — `UDP_GAME_CAPTURE.md` for the
byte-level record notes, `DATA_PHASE_DELIVERY.md` for what is gated on a client
record and what is not, `BRIEFING_FLOW.md` for the briefing and the round,
`GAME_SETTINGS_WIRE.md` for the room's rule, map and clock, and
`P2P_CONNECT_FSM.md` for the handshake and the acknowledgement window.

## 1. Where it sits

One process, one UDP port (`GameplayServerPort`, 5731 by default), one **room**.
The room is a row in `games`, published inside a gameplay lobby
(`GameplayLobbyName`, `Free Battle` by default) and named
`GameplayServerGameName` or `server-<port>`. `MatchService` creates it once and
then heartbeats it, so the row survives a restart of the container and a client
only ever joins a room whose heartbeat is inside `GameStaleSeconds`.

The room plays a **rotation** — `GameplayServerRotation`, one `RULE@Map` pair per
round, written the way the client's own room screen writes it — each half named
the way the replay console names it (`TDM`, `BASE`, `Blood Bath`, `n007a`) and
mapped to the id a rotation carries by `MatchRuleUtils` and `MatchMapUtils`
(`GAME_SETTINGS_WIRE.md`). A round may name its option with a `:DREBIN` or
`:HEADSHOTS` suffix, the triple's measured three-way radio. An option the game does not
offer for the rule is refused (`MatchRuleUtils.AllowsOption`): Sneaking has no Drebin
Points, and Interval has no option. A name neither table
holds stops the process at startup rather than opening a round no client can play,
and so does a rotation of fewer than two rounds: a game is at least two rounds, so
a single-entry rotation is refused instead of played as a one-round game
(`MatchRotationUtils.MinimumRoundCount`). The default is the recording's own nine
rounds, across five rules and seven maps.

**The rotation is one list and every reader takes it from there.**
`MatchSettingsUtils.Rotation` resolves the configured list once, `MatchService`
writes it into the room row — the column the lobby's `0x4313` reply hands a
browsing client — and `MatchSettingsService` answers each round out of the same
list, walking it one entry per round and starting again at the top
(`MatchSettings.Round`), so the rooms a client is listed and the round it plays
cannot disagree. Each entry's own length and kill limit come from
`GameplayServerRuleTimers`, the seventeen-word per-rule bank the reply states, so a
rotation that mixes rules plays each for its own time.

The host plays as a character of its own (`GameplayServerCharacterName`, derived
from the port when unset) whose identifier is the character id in the room and in
every roster record, and at startup its `characters_host_settings` row is written
whole (`CharacterService.EnsureDedicatedHostSettingsAsync`) — the dedicated flag,
the room name, its capacity, its briefing time, its level-limit base, its rotation,
its per-rule bank and its all-unlocked weapon restriction table. That row is what the lobby answers a browsing client's game
details from, and it is written **after** the character exists and **before** the
room is published, so no browser is ever told of a room whose rows are not there
yet. The dedicated flag is also what makes the room a *dedicated host* rather than
a player's room, and the event subsystem
leases exactly these rooms when it needs a host for a match
(`src/Shared/Domain/Events/EventHostRoomPoolService.cs`), which is why a
host-role room is sized to the event's player capacity rather than a room's own.

Nothing here is a simulation of the game. The host's job, as measured, is to be a
peer the clients can key against, answer their join, gate their round on their
own synced-table requests, and keep the channel moving underneath them.

## 2. The lifecycle

### 2.1 Startup

1. The account and its character are published, and the host settings row is
   written from this instance's own settings
   (`GameplayServerService.RunAsync`, `MatchSettingsUtils.HostSettings`).
2. The host's endpoint pair is registered against the character
   (`GameService.SaveConnectionInformationAsync`), which is what a lobby hands a
   joining client over TCP.
3. The UDP socket binds, the session reaper starts (`PeerSessionService`, 30 s of
   idle, checked every 5 s), and `MatchService` publishes/heartbeats the room row.
   The window is measured: a live client answers every five seconds and the
   longest silence any reference capture holds is 22.44 s, a client reading its
   map (`mgo2-started-on-solo-game`, t+60.41 → t+82.85).
4. On a stop request the host enters **drain mode**: it answers no new handshake
   (`GameplayServerService.FrameDispatch.cs`), keeps serving the peers it has,
   and returns once they have left.

### 2.2 A peer arrives

A joining client sends a handshake; `AcceptHandshakeHandler` records its
character id, counter base (the session key is the two bases XORed), its
advertised endpoint pairs and its capability/mode byte, then answers **the
keep-alive first and the handshake reply second, both pre-keyed** — the recorded
host's counters 0 and 1. The session is answerable at the endpoint that matches
the address the datagram came from when the peer advertised it, and at its first
valid pair otherwise, because behind a router the public pair is often the one
that cannot be dialled back.

From here the peer's traffic is keyed with the session key, carries a sixteen-bit
outbound counter per session, and has its bit 15 toggled only when the records in
it were compressed (`GameplayServerService.Outbound.cs`).

**A peer that comes back starts a session, not a conversation.** A handshake
arriving for an endpoint that already has a session is one of two things, and the
counter base it carries says which: the same base is the client re-sending a
handshake this host has not answered (the captures hold up to four, two seconds
apart), and a new base is the same client joining again — after a restart, or
after the reaper let it go. The second kind retires the session it replaces and
provisions a fresh one (`GameplayServerService.SessionRestart.cs`): the old
session's key, counter and acknowledgement window belong to a conversation the
client has forgotten, and every worker watching it ends on the retirement instead
of writing into it. The room state held for that peer — its roster entry, its
ready state, its vitals and the lobby-slot confirmation held for it — is dropped
the way a reap drops it, so the peer's join is the ordinary join of a new arrival,
and a room it left empty goes back to its first round exactly as it would have
when the reaper reached it.

### 2.3 The join

The client re-sends its profile until it is answered; `RoomRecordHandler` is
bound to both identifiers a joiner uses (`PlayerProfile`, `JoinRequest`) and
answers 0.2 s after the first copy, or at once on a re-send (`RosterAnswerService`;
`analysis/join-stall-after-mode2.md` §96):

1. The peer is filed on the room roster with a slot, a session slot, its
   character id, name, clan and endpoint pairs (`RoomRosterService.Register`).
2. The room's roster run is written — an empty head, the host's own entry, one
   entry per joined player, and a close record — **compressed**, then repeated
   without its head, then the trailer. The run is also broadcast to the peers
   already in the room.
3. 2.52 s later the **settings burst** goes out
   (`PlayerSettingsBurstSchedulerService`): the room's rotation, from this
   instance's own settings, and one loadout per player of the room, read from the
   room's rows, and a state blob.
   It is once per *host*, not per joiner — the capture holds one burst in the
   whole round and none for the peers that join later — so it reaches whichever
   peer first had its roster answered.
4. The **sparse phase** starts for that peer alone (`MatchRecordService`): 17
   steps of control records and state blobs at the capture's delays, 42.2 s in
   total.
5. The **round watcher** is armed (`MatchStartRunService.Start`), so the next
   round's opening run reaches this peer whether it reports ready first or last.

### 2.4 The briefing

A client in a briefing repeatedly sends a two-record datagram: a one-byte
join state record carrying the player's own lobby slot and, on the round's payload
identifier, `e1 <byte>` — the synced-table request. `SyncedTableRequestHandler` is bound to
the four payload identifiers
the report can arrive on, records the byte against the peer, and **publishes the
room's ready set back** as one `e0 <byte>` record per reporting player, each
under its own fourth byte. The publication goes out on every report, not only the
first: a client whose report changed nothing is still waiting to be answered. It
also **repeats while the briefing waits** (`BriefingReadyPublishService`), which
is what the captures show the host doing — `started-on-briefing` answers at
t+56.123 and repeats at t+60.383, answers at t+112.619 and repeats at t+114.978,
and so on for the other two reports, 2.4–4.3 s apart, with its round still 40 s
out. Without the repeat, a client whose report was heard and whose room is still
waiting on another player has nothing on the wire that says so.

**The room itself is written to a briefing too.** Two records carry it, and
neither is an answer: the rules-roster pair, which the beat writes as well once a
round is playing, and the room's own count — a two-byte record whose second byte
is how many players the room holds, written when a peer is answered and again
whenever that number moves. Both go out on the same tick as the ready set's
repeat, from the join until the round opens (`BriefingRoomPublishService`,
[`DATA_PHASE_DELIVERY.md`](protocol/DATA_PHASE_DELIVERY.md) and
[`BRIEFING_FLOW.md`](protocol/BRIEFING_FLOW.md) §1). A briefing sent neither left
the peer with nothing on the stream the room's own membership travels under, which
is the half of a watching client's screen — who else is in the room — that nothing
else on this channel states.

The round opens when the room is ready, and "ready" is a measure of the room's
membership rather than of a chosen interval:

```
AllReady  =  every peer on the roster has readied, which is the record a client
             sends when the player changes its briefing state (`1f <slot> 01`) and
             not the report it sends when it has loaded
             (BriefingStateService.AllReady, counted over RoomRosterService.Snapshot)
```

The ready records are also the set the briefing countdown carries, one bit per
player at the slot its own record named (`BriefingStateService.ReadyMask`), so the
room's readied players and its reported ones are different sets: a bot the host
adds is ready in the record that adds it and never reports.

**A room of one is briefed and then started, and it has no deadline.** Its sole
player readies like any other and the round opens on that ready:
`mgo2-started-briefing-then-solo-game` is exactly that room, its client readying at
t+165.780, its countdown closing on the zero at t+167.992 and its round asked for
at t+173.438 ([`BRIEFING_FLOW.md`](protocol/BRIEFING_FLOW.md) §2). Its count is
held at the room's whole briefing time until a second player reports
([`BRIEFING_FLOW.md`](protocol/BRIEFING_FLOW.md) §1), and nothing runs out: a
deadline armed on the sole report is a round the player never asked for
(`analysis/join-stall-after-mode2.md` §17).

With that gate met, `MatchStartRunService.OnSyncedTableRequest` resolves what the room is running
(`MatchSettingsService`, from this instance's settings), latches the round
(`MatchRoundStateService.Open`, once per round number) and arms the clock. A host
whose room is not published yet opens no round, and the client simply goes on
reporting — which is the state a host with nothing to serve should leave it in.

**The room does not wait for a report that never comes.** A client in a briefing
waits for the host's round *either* until every player is ready *or* until its own
briefing time is up, so the wait is a deadline and not a rule: the second player's
report arms one, and a briefing that runs out opens the
round for the players that did report — under the identifier set the last of their
reports arrived on (`MatchStartRunService.StartBriefingCount`,
`OnSyncedTableRequest`). A briefing no player has answered
opens nothing, and neither does one whose reporters have all since left: a round
is still something a report asks for, and a room nothing has answered has no set
to open one under. The player still to report is served the
round as a late joiner is (§4.1).

### 2.5 The round

**The opening run** is written per peer, one to three times — counted as whole
record sets in the peer's own flow: `mgo2-game1`'s first round one, its second
two, `mgo2-game2` three, both briefings one — in one frame (compressed in
`mgo2-game1` and `mgo2-started-briefing-then-solo-game`, and plain in
`mgo2-game-started-on-briefing`): the marker, the two empty roster heads, the operations
state block and the two-byte record behind it, the two lobby-slot arrays — which
name the room's own players, each in the slot it holds and on the side the room's
rows put it — the join state answer, the close pair, **one record per objective
point the round's rule places on its stage** (`CustomPointRunRecordsUtils`) and
the seven-byte roster close, the round's clock, the payload echoing
that peer's own reported byte, the lobby-slot pair once more behind it, and the
head and item of the box the round spawned with the state pair at its tail
(`MatchStartRunFramesUtils`, `ItemBoxFramesUtils.RunOpeningGroup`). The room's
phase record goes out **before** the run, and the `0xd001` the reference's run
frame opens on is not part of it: that is the answer to the peer's own `0x9001`
lobby-slot request, with the same ordinal
(`PeerAcknowledgementUtils.AcknowledgementOf`). Everything in it that is measured as an offset
is an offset **from this run**, which is why the beat waits for it. **The clock it
carries is what is left of the round**, not its whole length
(`MatchStartRunService.WriteRunAsync` → `MatchRoundStateService.RemainingUnits`),
so a peer that joins inside a round is handed the round it joined and the beat
behind it counts down from the same moment; at a round's own open the two values
are one, nothing having been spent in the first 125 ms tick.

**The run has two shapes, and the room's history picks one.** The one above is
the round's. A room that has **not played a round** is answered with the
briefing's own: the two heads, the state block and the two-byte record behind it,
the arrays with every slot free, the join state answer in its empty form, the
close pair and the round's objective points — no round clock, no payload and no
rules pair, and the closes take the counter values directly behind the points
(`MatchStartRunFramesUtils.BriefingRosterOrdinalCount(customPointCount)`).
`briefing-then-solo-game`'s first briefing is that run at t+9.780 — the close pair
at `09`/`0a`, Blood Bath's two Capture targets at `0b`/`0c` and the roster close at
`0d` — and it is the shape this host writes. Its arrays name nobody and the joining
player appears in the pair three seconds later (t+12.887), which is why this host
leaves the run's pair free; its join state answer is four zeros.
`mgo2-game-started-on-briefing` t+58.255 is the other reference briefing: it
leaves the points out and puts its roster close where the first point's value
would be — a rule that places no target is written none — and a room with one to
place writes them, as the capture above does. What tells a client a round exists
is the clock and the payload, and a fresh room sent those enters the game instead
of showing the briefing screen (`analysis/join-stall-after-mode2.md` §24);
dropping them for a mode that has no target is what kept KEROTAN and GA-KO out of
Team Deathmatch (`analysis/custom-points.md`).

**The marker is the report's answer, and whichever record carries it carries it
once.** This host answers every report beside it — the marker, the publication
and the companion in the report's own pass (`SyncedTableRequestHandler`) — so neither of
its runs repeats the marker: the briefing's run opens on the peer's entry answers
and the round's run carries the marker only because it is the answer to the
report that opened the round. A briefing whose run opened on the marker as well
handed the client a second round start three seconds after it entered, and the
client sat on the fade between its screens:
`analysis/join-stall-after-mode2.md` §26.

**The beat** (`MatchRecordService`) then runs per peer for as long as the peer is
there: a frame every 33 ms carrying the rules-roster pair, and, on the capture's
periods, an insertion at its head — the round's **clock, counted down**
(`RoundClockUtils` → `MatchRoundStateService.RemainingUnits`), a state blob
alternating zero/live, or a one-byte control — with the vitals record and the
item-box group in one frame in eight — the group in every playing round, Team
Deathmatch included, since the reference's ticket round writes it and its filler
is what keeps a box standing (`BeatFramePlan.CarriesItemBoxes`). The clock, the generation (which flips to
the sibling identifier set each round) and the round number are live, and so is
the vitals record's **onset**: it rides from the frame the round's spawn is written
on, which is the round's open. The offsets the captures show between their run and
their first vitals (+4.9 s, +6.1 s, +27.0 s) are those captures' run-to-spawn gaps,
not a delay the record waits out. The rest of the cadence is the capture's. **A fresh room's briefing gets no beat**:
the reference host writes its first beat when the round opens, not when the
briefing's run goes out — `mgo2-game-started-on-briefing` holds 3.8 frames a second
through a 140 s briefing and 42 a second in the round — so the beat waits for the
round there and a room between rounds keeps it through the briefing that follows
the round it played.

**The lobby-slot arrays** are a handshake of their own (`TeamArrayService`): the
pair goes out with the run, the client answers `82 NN`/`84 NN`, the host confirms
`81 NN`, names the next sequence in the `0b 00 01 … 08 07 NN+1` group beside the
confirmation, and republishes the pair under the next sequence. **Its first copy
belongs after the client's report and not at its join**: every reference host
writes the pair for the first time inside its run — `started-briefing-then-solo`
t+57.626, `started-on-briefing` t+58.255, `game2` t+62.181,
`failed-memoryviolation` t+60.871, 0.9 to 5.5 s behind the report — and a pair
published from the join draws the echo before the client has loaded its map,
which is the order no reference shows (`myserver32`: echo t+52.605, report
t+57.181, against the 0.4 and 0.5 s of the report-first order;
`analysis/join-stall-after-mode2.md` §53). Both the
confirmation and the group move the client on, so a host that writes the pair
without them gets one answer and then silence. **The confirmation is the
briefing's last handshake and not its first**: no capture writes it in the pass
that hears the echo — `started-briefing-then-solo` confirms 112 s behind the entry
it answers and 4 s before its round, `joined-when-red-team` 14.6 s behind, and
`game1` and `started-on-solo` never confirm at all — so the host notes the echoed
sequence at the entry and writes the confirmation when the round opens
(`MatchStartRunService.ConfirmEntryAsync`, `analysis/join-stall-after-mode2.md`
§19). **The confirmation, the group and
the pair are one run on the roster counter**: the confirmation takes its head and
the group the values behind it, so the fourth bytes read in order on the wire, and
a second answer of the same sequence repeats the confirmation and the group
unchanged rather than numbering a second group.

**The client's echo is also the entry the run answers, and not its report.** A
joining client's synced-table request arrives while it is still loading its map —
0.4 s before its echo in `mgo2-started-briefing-then-solo-game` and 0.5 s in
`mgo2-game-started-on-briefing` — and every run those captures write follows the
echo, 0.3 s to 4.7 s behind it; two of them in
`mgo2-game-joined-when-red-team-then-briefing` come 39 s and 75 s after that
room's last report and are explained by nothing but the entries they follow. So
the report names the set the run is written under and the byte its payload
echoes, and the echo is the instant it goes out
(`MatchStartRunService.OnRoomEntry`, `analysis/join-stall-after-mode2.md` §18).
A host that writes it on the report hands the room's state to a client that has
not entered yet, and that client reports again, readies nothing and never shows
its briefing screen — `myserver19.pcapng`, where the run went out 0.38 s before
the echo and the client wrote no `1d`, no `1f` and no `22` in 220 s.

**The echo is the run's preferred instant and no longer its gate.** A peer this
host never reads an echo from used to be answered nothing until the briefing's
deadline opened a round over it — the live session of 2026-10-29, whose map loaded
with the client still on the black screen (`analysis/join-stall-after-mode2.md`
§60). The run is now written after the dwell from the later of the entry and the
report, and the echo only selects the run's opening pair: heard, the pair is its
answers; not heard, the run opens on the recorded empty `0x5001` heads and the
room's state reaches the client either way.

**The 25-byte player entry is a round's record, and the answer to the client's
room-entry request carries it only while a round is playing.** The request is the
four-byte `83 NN SS FF` on the roster identifiers, and what it is answered with is
the lobby-slot pair plus — in a round — the requester's own `07 12 00 04 …` entry
and the roster close. The entry names the map's spawn and the player's side, and a
client handed one while it is still being briefed leaves the briefing screen for a
map whose round has not opened: `myserver26` took the entry at t+67.84, wrote its
first position record 0.9 s later and never wrote its `1d`/`22` operations, and
its RPCS3 froze 28 s later on a clear player pointer; `myserver25` is the same
join. Neither reference briefing's answer carries the entry
(`mgo2-game-started-on-briefing` t+93.13, `mgo2-game2` t+78.99) and all three
in-round answers do (game1 t+201.04, `started-on-solo-game` t+101.41,
`started-briefing-then-solo` t+180.49), so `TeamArrayService.EnterRoomAsync` gates
it on `MatchRoundStateService.IsOpen`
(`analysis/join-stall-after-mode2.md` §25).

**A briefing's answer carries what the briefing is made of instead: the countdown
and the player's own settings header.** Both reference briefings answer the same
request with the pair, then the seven-byte `0b 3c 00 00 00 00 00` countdown at
the count the room holds, then a twenty-four-byte `0b SS 02 00 …` whose `SS` is
the player's key plus one — `mgo2-game-started-on-briefing` t+93.13, `mgo2-game2`
t+78.99. The countdown is the one the briefing's tick writes, under the same
stream (`BriefingCountdownService.AnswerRecord`), and the header is
`SettingsHeaderBodiesUtils`.

**And the briefing is written for its whole length, not only up to the run.** The
rules-roster pair (`0x0261 fe`, `BriefingRoomPublishService`) used to stop at the
peer's run; the recording keeps it on the 2.0–2.6 s tick from the roster answer
through its briefing and into its round, so the publication now ends on the
round's open alone, and a briefing's window carries the pair beside the
countdown (`analysis/join-stall-after-mode2.md` §25).

### 2.6 The end of a round, and the next briefing

A round ends on whichever of its two limits comes first. The clock is the first:
`MatchStartRunService` waits the round's own time —
`MatchRotationEntry.TimeLimitMinutes`, which is the round's rule's own word in
`GAMEPLAY_SERVER_RULE_TIMERS` — and then ends it. The other is the round's **kill
limit**: with every death counted (`MatchScoreService`), the side that takes its
`MatchRotationEntry.Tickets`th death has run out of tickets and the other side
takes the round (`TicketsReachedAsync`).
That figure is the rule's own ticket word in the same bank — the fifty-ticket TDM
and thirty-ticket DM of the default — and is absent for every rule the bank states
none for, because nothing on this channel counts kills for a host (§3.3) and a
clock-only round is what a room with no limit to state plays.

Whichever ends it, the round now carries a **result**: `state[2]` of the
operations state block is written behind it as the `0x02` state write
`[0x02, offset, count, values]` the capture shows at every round end, from the
side that won — and, at the round that is a game's last, the game's own result at
`state[3]` in the same write (§5).

Ending a round clears the ready set (`BriefingStateService.BeginNextBriefing`), so
the next round waits for reports of its own rather than opening on the states of
the round before — under a fresh briefing deadline of its own — and the round walk
steps to the next entry of the room's rotation.

**The score is the game's.** Kills, deaths and score go on from one round of a game to
the next, as the client's host carries them (`P2P_HostAdvanceRoundState`, `0x7A8AD0`),
and start over with the next game (`MatchScoreService.BeginRound`). A round's tickets, its
clock result and its stat report count only what moved since that round opened. A round
restarted by a vote goes back to the score it opened on
(`P2P_HostRestoreRoundStartCounters`, `0x7A7DA0`). A player who takes a slot starts from
nothing, also one who left and came back (`Supervisor_TickPlayerSlots`, `0x776A00`;
`Player_ResetSlotCounters`, `0x27C648`), while the tickets its side has lost and the rounds
it has won stay (`MatchScoreService.SeatPlayer`).

At a stage's last round the room does not go straight back to its briefing. The
capture's client spends the next 44.8 s on its own round result, score graph and
stage result screens (`rounded-ended-by-reaching-tickets-limit.pcapng`: its result
at t+163.597, the next stage's `0x0b` count at t+208.389), and the host keeps
writing the played clock where it stopped through them. `MatchStartRunService.End`
arms the next briefing once `MatchScreenTimingsUtils.StageEndMilliseconds` has
passed; a round inside a stage holds the clock it stopped on while its clients
read the result screens — `01 c7 07`, 1 991 units, written unchanged every four
seconds from t+65.497 to t+85.495 (`MatchRecordTimingUtils.ClockPeriodMilliseconds`,
`MatchStartRunService.PublishRoundClockAsync`). Two more records hold the stretch: on
`0x1001`, the peer's own slot state — `0b`, the slot key plus one, the 21-byte presence
map naming fields 19, 20 and 55 (slot-state `0x38`, `0x3A` and `0x80`, all `u16`), and
the closed-round count three times, 29 bytes — is re-stated every 1.14 s from the
round's open and for as long as the peer is in the room, through the round, its
screens and the briefing behind them (`MatchStartRunService.PeerRoundState`), its
count stepping at each close
(t+74.571 `01 00 01 00 01 00` → t+163.597 `02 00 02 00 02 00`). A room's first
briefing gets none of it: the record is the round's state, and written into a
briefing the client draws no briefing at all — the live run of 2026-11-27 11:53
answered a joining client with the briefing's run and state, added this record in
front of the round, and the client showed no briefing screen and started no round.
So the beat begins where a round does, and the briefing a round closes into keeps
it. And the next round is
announced 21.192 s after the round's result, where the reference announces it
(`MatchScreenTimingsUtils.RoundEndScreensMilliseconds`); a client still on room
state 6 past that point shows the stage result, which a 24.0 s hold did to
Survival's round 1 on 2026-12-08. The dedicated capture
`rounded-ended-by-reaching-tickets-limit.pcapng` is the measurement: its first
round's result is written at t+65.218 and the next round's full vector at
t+88.163, 22.9 s later and with no client report in between. A post-screen
report shortens the wait when it lands inside it, but it cannot be the gate:
on 2026-11-27 the live client sent its synced-table request 2 s after the bound
had opened round 2, both against the 30 s bound and the 60 s one, because a
client reports a round only once it has been told the round exists.

## 3. What is live, and what is still a replay

### 3.1 Live

| what | where it comes from |
| --- | --- |
| frame cipher, session key, counter bases, tail digest, per-session counters | the peer's handshake |
| session lifecycle, reaper, roster and ready-state cleanup on a reaped peer | `PeerSessionService`, `GameplayServerService.DropReapedPeer` / `ForgetPeerState` |
| a peer starting its session over on a new handshake | `GameplayServerService.SessionRestart.cs` |
| handshake answer, host identity, advertised/private endpoints | `HostIdentityService` (character id from the database) |
| roster entries, their slots, names, clans, endpoint pairs, run ordinals | `RoomRosterService` + each peer's profile and handshake |
| the ready set: who reported, the byte, and the publication order | the clients' own reports |
| **the round gate, the round number, the rule, the map, the round's length and its kill limit** | `MatchSettingsService` → `MatchSettingsUtils` (this instance's settings) |
| **the briefing's deadline: how long the room waits for a report before opening a round without it** | `MatchStartRunService.BeginBriefing` → the room's own briefing time |
| **the round clock, counted down in real time** | `MatchRoundStateService` + `RoundClockUtils` |
| **the clock each peer's run carries: what is left of the round when that peer's run is written** | `MatchRoundStateService.RemainingUnits` → `MatchStartRunService.WriteRunAsync` |
| which identifier set a round plays under | the report the round opened on |
| the lobby-slot handshake loop | the client's answers |
| **the lobby-slot arrays: the room's own players, each in the slot it holds and on the side the room's rows put it** | `RoomRosterService.Snapshot` + `GameService.GetPlayerTeamsAsync` → `LobbySlotService` → `TeamArrayFramesUtils.BuildPair`; a fresh briefing's run publishes the pair all free, and the mark arrives in the pair behind it |
| relay of every record a client sends that this host has no handler for | `GameplayServerService.FrameDispatch` |
| record acknowledgements and the answer to a numbered record | `PeerAcknowledgementUtils` |
| the room row: name, mode, capacity, ping, heartbeat — and **the rotation, written from this instance's settings** | `MatchService` |
| **the rotation the settings burst carries: this instance's configured rounds, the field walked round when the room names fewer than fifteen** | `MatchSettingsService` → `PlayerSettingsBurstService.RoomRotationBody` |
| **the settings header each player is announced with: its own slot, and the join-time form of its slot state** (`0b <slot+1> <21-byte mask> <values>` in the join burst, where the recorded host writes it) | `RoomRosterService` (slot and host slot) → `SettingsHeaderBodiesUtils.BuildJoin` in `PlayerSettingsBurstService`, `Build` in `TeamArrayService.RoomEntry` |
| **the join's round-state transfer: state `0x00`, field 10, the room's population, the host counted** (`0b 00 00 04 00 00 00 00 00 <players>` — one field, read by the client's `0x27E8B0`) | `RoomRosterService` (joiner count) → `RoundStateBodiesUtils.JoinPlayerCountBody` in `PlayerSettingsBurstService` |
| **the room's state: state `0x00`, field 0, and not the round's number** (`0b 00 01 00 00 00 00 00 00 <state>` — `0` **not ready**, the placement machine's wait value, written as a briefing ends; `1` **transition**, the boundary both phases pass through, written as a briefing ends and as a round closes; `2` **briefing**; `3` **a solo round start** (one player, no bots, its clock held); `4` **a round start** with anybody else in the room; `5` unnamed, no capture in the tree holds a write; the client's placement machine waits on `0` and `7`) | `RoomRosterService.IsSolo` → `MatchRoundStateService.State` → `RoundStateBodiesUtils.RoomStateBody` in `MatchStartRunService` |
| **the loadout each player is announced under: its own appearance, its equipped skills, the slot it holds and the side the room puts it on** | `CharacterService` (appearance + equipped skills) and `GameService` (sides) → `LobbyLoadoutService` → `LoadoutFramesUtils.TryWrite` |
| **the vitals each player last reported: health and stamina, kept per player and cleared when it leaves** | `PlayerVitalsHandler` → `PlayerVitalsService`, cleared by the session reaper |
| **the round's score: a death when a player's health reaches zero, a kill and a death when a kill feed names one, and a side's total over the slots the room puts it on** | `PlayerVitalsHandler`/`OperationsStreamHandler` → `MatchScoreService`, reset when the round opens |
| **the scoreboard each player's own numbers changed for** (`0b <slot+1> <21-byte mask> <values>` on the roster identifier) | `MatchScoreService` → `MatchScoreboardFramesUtils` → `ScoreboardPublishService` |
| **the fourth byte of every session record: one counter per twelve-bit identifier, the class bits included, spent where the record is written** | `MatchRecordSequenceService`, whose `Take` the builder calls where it builds the record — the image's senders assign nothing (`docs/GHIDRA.md`, `P2P_SendRecord`); `RoomRosterService.TakeRunOrdinal` remains the route for the records whose value is taken at build because they are written more than once — the roster run's positions, the scoreboard's copies, the confirmation run — and a record written again carries the byte it was first given |
| **the briefing countdown** | `BriefingCountdownService`, `BriefingCountdownBodiesUtils`: the operations clock opened on 128 units, dropping 32 every four seconds and holding at zero from sixteen seconds in |
| **the ready set while a briefing waits** | `SyncedTableRequestHandler` on every report, and `BriefingReadyPublishService` repeating the room's set every briefing tick until the round opens |
| **how long each briefing writer sleeps** | `MatchRoundStateService.BriefingTickMilliseconds` (2.35 s, measured) is the rules pair's and the ready set's tick; the countdown has its own one-second period (`BriefingCountdownBodiesUtils.PublishPeriodMilliseconds`, the reference's 0.974 s median), because a count in remaining seconds skips on screen when it is written on a 2.35 s tick. Both waits end when the round opens, so no writer holds the beat behind a timer |
| **the round's result: `state[2]` written as the operations state write when the round ends** | `MatchStartRunService` (score → `MatchRecordBodiesUtils.StateWrite`) |
| **the vitals record's onset: the round's open, which is the spawn** | `BeatFramePlan.IncludeVitals` |

The room's rotation, map and clock were *not* live before this revision — they
were the recorded room's constants — so a host could serve a room whose rows said
one thing and whose round said another. That is what `GAME_SETTINGS_WIRE.md`
revises, and the direction of the fix is worth stating: they are this instance's
own settings now, and the room row is written *from* them rather than read back,
so the row a client is handed over TCP and the round the host plays are one
rotation with one source (`MatchSettingsUtils.StoredRotationJson`). A dedicated
host never receives the client's `0x4312` push that a player-hosted room's
settings come from, which is why a row read here could only ever return what the
host had put there itself. The burst's loadouts followed: their own fields are the
room's players' now, read from the character and game rows, and only the bytes
nothing names stay a recorded body's — so a joiner is told the room it joined
rather than the capture's room.

### 3.2 Replayed

Everything below is a capture's bytes or a capture's timing, and each is a
candidate for §5. The file names are the ones that own it.

| what | replayed from | note |
| --- | --- | --- |
| the sparse phase: 17 steps, their delays and bodies, its 42.2 s close | `SparsePhaseFramesUtils` | the whole pre-round draw is the recording |
| the beat's periods and phases (33 ms, 90/45/181/130 frames, blob alternation, item-box phase) | `MatchRecordFramesUtils`, `ItemBoxFramesUtils`, `BeatFramePlan` | the cadence is the recording, not a simulation; the vitals onset is the exception — it is the round's first vitals, with the recorded 818-frame offset as its floor |
| the control bodies (`02`, `03`, `04`, `25`) | `MatchRecordBodiesUtils` | unnamed on the wire |
| the host's vitals record: always full health and stamina (`fa fa`) | `MatchRecordBodiesUtils.Vitals` | the capture measures it constant while `0x0080` reports deaths, and says not to substitute a player's values into it; the players' own values are read and kept instead |
| the operations state block: an 89-byte vector, **49 bytes of which are constants of the layout** and are now written as named runs; the room's own seven offsets are written by name | `MatchStateBodiesUtils` | the two results, the two objective holders, the two capture clocks, the briefing seconds limit and the round clock. The block is byte-identical to the round-open vector of three of six working-server captures, and the three it differs from differ only at offsets named as the room's own — `docs/protocol/STATE_VECTOR.md` |
| the item-box group's bodies | `ItemBoxRecordBodiesUtils` | the round's opening event pair, then the filler, in every playing round: the reference's ticket round writes the same pair, and a client sent no group keeps the stage's own RES props standing; the pair is the generic ENVG and drum can, not an objective target (`BeatFramePlan.CarriesItemBoxes`); the later spawn events are not written at all, and §5 item 7 has what the capture settles about them |
| the match-start payload's trailing zeros and length | `MatchStartBodiesUtils` | the fresh-room briefing's eight-byte form (`e0 NN 00 00 00 00 00 00`), which is `mgo2-game-started-on-briefing`'s; game1's older six-byte form is one of the lengths the same record holds |
| the join state answer's first byte | `MatchStartBodiesUtils`, `BriefingStateService.JoinedMask` | **no longer a replay.** The set is the room's reporting players, one bit each in publication order: `02`, `06`, `0e`, `1e` as four players report and `16` when the third of them leaves are bits 1, 1–2, 1–3, 1–4 and 1,2,4. Read as lobby slots the bits do not fit — the same capture's arrays name slots `0x0b`, `0x0f` and `0x14`. The trailing three bytes are **[U]**. A fresh briefing's run writes the four zero bytes `briefing-then-solo-game` writes at t+9.780, nobody being placed yet |
| the close triple's two 18-byte remainders | `MatchRecordBodiesUtils` | the third record of the triple is the roster close, `07 00 00 00 00 00 03` (`PlayerProfileRecordUtility.BuildRosterClose`), which is read; nothing names the two remainders |
| the loadout bodies' unnamed bytes — the four at `0x12`, the two before the appearance block, the byte a no-pair region opens with — and the burst's closing blob's value 50 | `LoadoutBodiesUtils`, `PlayerSettingsBurstService` | the named fields are the room's; these are per-player values nothing names, so a recorded body of the player's own shape supplies them |

**How much, in one sentence.** The *channel* is live — who is here, what they
reported, how healthy they are, which round is playing, how long it has left,
who is on which side and what each of them looks like — while the *content of
the round* is still the recording: the beat's cadence and the bodies of
everything the client sees during it. A client joining today is told its own
room's rotation, its own room's slots, teams and loadouts, and then shown a round
that is genuinely timed.

**How much, in bytes.** Measured with `tools/udp_session_records.py` over one
peer's 100 s of a playing round (game1, t+50…150: 2 979 datagrams, 21 177 record
**body** bytes — the frame headers, the cipher and the tails are not counted, and
the record's own fourth byte is a header byte, so the counters §3.1 lists are a
byte per record and two orders of magnitude below the bodies):

| bucket | bytes | share | what is in it |
| --- | --- | --- | --- |
| **recorded bodies** | 20 266 | **95.7 %** | the rules pair `0x0a61` 56.3 %, the host's constant vitals record `0x090c` 32.5 %, the item-box group `0x1a50`/`0x9a50`/`0x1a5a` 5.1 %, the state blobs `0x0002` 1.7 %, the control byte `0xd001` 0.1 % |
| **the room's own** | 428 | **2.0 %** | the roster and array bytes `0x1001` 1.5 % and `0x9001` 0.4 %, the join payload `0x1ade` 0.1 %, the presence companion `0x0a5c` |
| **mixed** | 483 | **2.3 %** | the operations insertions `0x1a54` 1.8 % and `0x9a54` 0.5 %: the clock value is the round's own, and the 90-byte state block beside it is 49 of 89 bytes constants |

So **95.7 % of what a peer receives in a playing round is still a recorded body,
and 4.3 % is the room's own or the round's own value**. Two caveats keep that
figure from being the whole story, and both matter:

* **The share is weighted by bytes, and the two largest entries are deliberately
  constant.** The rules pair is a two-byte *empty list* per record and rides twice
  in every frame, and the vitals record is the one the capture measures constant
  (`fa fa`) while `0x0080` reports deaths — the file says not to substitute a
  player's values into it, and the live values are read into `PlayerVitalsService`
  instead. Delete those two from the numerator and the recorded share is **7 %**;
  that is what the unresolved bodies amount to — the item-box filler, the state
  blobs, the control bytes, the close triple's two remainders, the match-start
  payload's trailing zeros and the loadout burst's unnamed bytes, each of which is
  an item in §5 or an **[U]** in §7.
* **The bytes are the round's, and a join is a different mix.** The sparse phase
  and the burst are 42 s and a hundred-odd records of recorded bodies before a
  round exists, so a peer's first minute is recorded almost end to end.

**The direction of travel.** The bytes that were the recording and are now the
room's — the rotation, the slots, the sides, the loadouts, the health each player
reports, the clock, the score, the readiness set, the round's identifiers and the
fourth bytes of its records — are the ones a client can tell apart; the 95.7 % is
mostly the *shape* of the round, which is what a replay can carry until the
bodies behind it are read (§7).

**What this section overstates, and by how much.** The state block was the largest
block of recording here and it is now mostly **constants**: 49 of its 89
bytes hold one value in every round of all six captures of a working server and
are written as named runs rather than copied, and the block this host builds is
byte-identical to that server's round-open vector in three of six captures. Its
room's own offsets — the two results, the two holders, the two capture clocks, the
briefing seconds limit and the clock — are written by name. What is left unread
there is `state[0..1]`, `state[4..6]` and what the briefing seconds limit's
*length* tracks, all of which
rests on one decided match. The briefing countdown, the ready set's repeat and the
fourth byte of a session record have left this table since it was written, and the
§5 item that carried the countdown has gone with them: the clock is the capture's
own sixteen seconds and is written from its measurement, and the counters are one
per twelve-bit identifier rather than one per record type. The six-byte `0x0b`
record, read here as the briefing timer, is a recurring per-entity timer that
survives a round's open; it is not written — `docs/protocol/STATE_VECTOR.md` §4.
`docs/protocol/STATE_VECTOR.md` is the reading.

### 3.3 What a peer sees of another peer

Nothing is simulated between peers, but nothing is swallowed either: a record
this host has no handler for is relayed unchanged to the room's other established
peers — both below and above the gameplay tick threshold — which is how one
client sees another move. The synced-table request and its companion are relayed by
their own handlers, so the relay is a decision there rather than the default.

**What the relay gives a scoreboard, and what it does not.** The scoreboard the
live captures carry is the *host's*: every scoreboard record and every kill feed
in all three captures travels host → client, and a client sends only its own
position and state. The host is therefore the side that counts, and what it can
count from is what its players report — a death when a health reaches zero, and a
kill when a kill feed arrives. A hosted room whose clients write no feed still
has its deaths, and the scoreboard published from them is the host's own reading
rather than a replay of the capture's numbers.

## 4. Behaviour worth knowing

### 4.1 A second joiner arriving while a round is playing

**It does not get a briefing for that round — it is served the round already in
progress.** Concretely, with player A and player B:

1. A joins. `AllReady` is true the moment A's ready arrives, because the roster
   holds exactly one member and it has readied, so
   `OnSyncedTableRequest` opens round 1 for a one-player room.
2. B joins afterwards. `RoomRosterService.Register` adds B, `AllReady` becomes
   false, but the round is already open: `MatchRoundStateService.Open` returns
   `null` for a second open and no second round starts.
3. B is served the join (roster run, burst, sparse phase) and then **the current
   round's opening run and the beat**, because its round watcher waits on a
   round that is already open and writes the run for it. B is in the round, not
   in a briefing.
4. B's own briefing arrives at the **next** round boundary: the round ends, the
   ready set is cleared, and the round after that waits for A *and* B to ready.

That matches the captures: `mgo2-game-started-team-selection-selected-blue-then-game.pcapng`
is a join into a round already playing, and no capture shows a room holding a
round open while a late peer is briefed on its own.

The one rough edge that path had is closed: B's run carries **what is left of the
round** and not its whole length (`WriteRunAsync` → `MatchRoundStateService.RemainingUnits`),
so a peer joining six minutes into a seven-minute round is handed the minute that
is left, which is what the beat behind it counts down from. It is also how the
client is told it is in a round rather than a briefing — the client reads that
from the records it is sent, and the run's own clock is the one that says so.

### 4.2 A player who never leaves the briefing

The gate is not "every roster member has readied". A round opens on the report a
client sends once it has left its briefing screen — the weapon select the game shows
next, then its spawn — and every report before the room's briefing has written its
closing zero is that screen still being waited on. A peer that joins, stays alive and
never readies
therefore holds nothing shut: what it holds is its own round, for as long as it sits
on the screen, and the round opens for the room when it comes back off it.

**The client's timer is the room's briefing time, and the count is that same time.**
A client in a briefing waits out its own timer, which is the briefing time the
lobby's room details state (`protocol/GAME_SETTINGS_WIRE.md`), and the count the host
writes while the room waits is that time as well: held at the room's whole briefing
time for a room of one, started once the room has a second player. Neither the count
reaching zero nor the briefing's own time running out opens a round.

**Measured.** `working-server-4-sessions.pcapng` holds ninety seconds of briefing
with no ready record in it at all, and a round opening 0.2 s after the report that
followed the briefing (t+304.686 briefing, t+395.811 report, t+396.010 round; see
`protocol/BRIEFING_FLOW.md` §2). The rule this section used to state — every player
ready, or the briefing's deadline in a room of two or more — is what produced a live
solo briefing that never ended (`analysis/join-stall-after-mode2.md` §17) and a round
opened on a deadline no client was waiting on.

### 4.3 What ends a round

Three things now, in the order they were measured. The **clock** is first and
always was: the round's own time, counted down. The **ticket limit** is second:
every death spends a ticket from the side that took it, so a side whose deaths
reach the round's ticket limit ends the round
(`MatchResultService.TicketsReachedAsync`) and the other side's win is written. A
**goal** is still invisible on this channel as a cause — the objective
is scored in the round's state block and the end-of-round report travels over the
lobby's TCP channel — so `End(reason, result)` remains the seam a goal would
call, and no round ends early for one here.

### 4.4 The client's peer slot, and the one value that ends its session

The client keeps a fixed table of **24 peer slots**, `0x6d8` bytes apart, and each one
carries a byte at `+4` that its own vtable's slot 0 returns verbatim: `0` while the
entry is free, `1` once it is taken, and `8` when the slot has been torn down. Its
join screen allocates from that table at `0x261FE0` and reads that byte through a
virtual call; when the answer is `8` it rebuilds its session as **kind 2**
(`li r5,2` → `0x270E00`), and a kind-2 session never writes the client's `1d`
operations rows and never readies — which is the state a stalled client sits in.

Both routes to `8` are the client's own. One is a step function that fires when the
flag halfword at `+0x14` holds both the packet-verified bit (set when the buffer it
built compares equal to the expected bytes — `0xFA4E20` is `memcmp` — `0x267430`)
and the descriptor-matched bit (set when its own lookup compares equal,
`0x268608`). The other is a teardown block that clears its streams, sets
`+0x14 |= 7` and marks the slot (`0x285458`/`0x285628`). Neither is a
silence: the slot's own countdowns expire to zero and carry on (`0x2638D0`,
`0x2638E0`), so a client that is sent nothing keeps waiting rather than closing.

**Nothing this server writes sets or clears that byte**, so a peer whose slot reads
`8` has ended its own session, and no record added to the briefing brings it back.
What the host can still do is what §§2.3–2.5 do: keep the room's own records on the
wire — the phase, the arrays, the header, the count — so that a client still making
its decision makes it against a correct room. `analysis/join-stall-after-mode2.md`
§§42 and 45–51 carry the disassembly: §47 and §51 the two flag writes and the `memcmp`
behind the first, §48 rules the `0x1F400` at `+0x90` out as a timeout, §49 names the id
the match compares, and §50 the countdowns that expire without closing anything.

## 5. Suggested followups

What is left to build, in the order a player would notice it. Nothing below is
implemented; everything the sections above describe is, so those are the account of
what this host does and this is the account of what it does not. An item blocked on
a reading rather than on a decision says so, and the reading is in §7.

**Three items have left this list, and are in §3.1 where they belong.** The fourth
byte of every session record is now one counter per twelve-bit identifier
(`MatchRecordSequenceService`, §5.7 of `docs/analysis/replay-findings.md`); the
ready set is published on every report *and repeated* while a briefing waits
(`BriefingReadyPublishService`); and the briefing countdown is the capture's own
fixed sixteen seconds, `128 → 96 → 64 → 32 → 0` (`BriefingCountdownBodiesUtils`).
The countdown's item is gone from here rather than kept as a struck-through entry:
its measurement, and the clearing of the `0x0b` candidate, live in
`docs/protocol/STATE_VECTOR.md` §4, which is where a reader looking for that
record should be sent.

1. **A match rather than a round, in the result write.** The host writes the
   match's own result at `state[3]` in the *same* `0x02` write as the round's —
   `02 02 02 02 02` is "state[2] = 2, state[3] = 2" — at the round that is its
   game's last (`MatchSettings.IsLastRoundOfGame`, `MATCH_FLOW.md` §6), and a round
   inside a game writes `state[2]` alone. So the match's length is no longer open;
   its *value* is the side that took it, decided in the client host's own order
   (`Match_HostTickDecideMatchResult`, `0x783400`; `MatchResultService.DecideMatchResult`):
   the side with more rounds won, then the side with the higher total score over the
   game, then the side of the highest-scoring player, then the draw (`1`). The last
   round's win is paid into the score first (`Rule_HostAwardTeamRoundWin`, `0x774268`). A
   round Snake wins is credited to nobody (`Sneaking_OnRoundEndAwardWin`, `0x7A65D0`), so
   Snake never takes the match. Of the replays that
   decide a match, three were swept and each states the sweeping side; the fourth,
   `replay_360824_6`, splits its rounds one each and gives the match to the side that
   lost the last of them on the higher total. What is still open is the rest of the
   block: `state[0..1]` and
   `state[4..6]` move at a match's end as well, and one decided match is the whole
   of the evidence for them (`STATE_VECTOR.md` §3). No round report is stored
   (`game_rounds` is written by a lobby's own handlers, not by a dedicated host), and
   the end-of-match report the lobby reads over TCP is not produced.
2. **A rotation rather than one round.** The room's rotation is this instance's
   configuration (`GAMEPLAY_SERVER_ROTATION`) and is walked one entry per round
   (`MatchSettings.Round`); a stage — a map's run of rounds — is a run of identical
   consecutive entries (`MatchSettings.IsLastRoundOfGame`, `MATCH_FLOW.md` §6), and
   the deployment states `ServerOptions.DefaultRotation`'s nine maps. The room's own
   `games.current_game` column still exists and is unused: the walk is the round
   number, because a column can be written between two rounds.
3. **A score the host computes, over part of the table.** The host now computes
   each player's score from the kills and deaths it counts, through the rule's row
   of the game's own coefficient table — that table is settled and read off the
   disc (`PROTOCOL.md`, "SETTLED 2026-07-27") and the client's `[0, 65535]` clamp
   is applied (`MatchScoreRulesUtils`, `MatchScoreCounterUtils`). SOP hacks and
   Base's captures and capture time are counted too, and so are wakes. What is still not
   counted: some of the rules' own objective counters and the off-wire
   `OTHER` counter at column 36. The value is therefore exact for a round in which
   nothing else scored, and a floor in Rescue, Capture and Team Sneaking, where
   `OTHER` pays and cannot be seen.
4. **A shorter sparse phase.** The 17-step, 42.2 s close is the only thing that
   makes a join take that long, and nothing about the client gates on it — the phase
   is a keep-alive, and the ready report is what opens the round. Ending it when the
   peer reports, or when the round opens, would cut a join's wait without touching
   the round.
5. **A counter per session rather than per room.** The room's exchange, its
   round's operations stream and its item-box streams are one sequence each, shared
   by every peer's beat, because every counter in the captures is read out of one
   flow and each captured flow holds one peer. A room of two is unmeasured here, and
   if the recorded host numbers each peer's stream independently then the key
   belongs on the session: it is one line in `MatchRecordSequenceService.StreamOf`
   and one in each caller, and it should not be done before a capture says so.
6. **The sparse phase's control ordinals.** They are pinned to the capture's
   `02`…`09` rather than taken from the room's exchange, because those values
   *overlap* the ones the join's run and burst take from it (`00`–`06` under a
   one-player roster) — so a stream that took them from the counter would number a
   phase differently from the capture, and what they mean instead is **[U]**. The
   reading that would settle it is a second capture's sparse phase beside its own
   join numbering.
7. **The item-box group's later spawns.** The round's opening event pair and the
   filler are written; the later spawn events are not. The capture that holds them
   is `joined-when-red-team`, and it settles the *trigger* and not the body: 71
   later events, each a `02 <nine bytes>` position record and a `03 00 00 00 21 00
   21 00 21` tail, written under the round's own item-box identifier (the counter's
   next two values) within 0.0–4.3 s of a death. The tail is byte-identical in all
   71 and the positions are only 57 bodies, so the record names one of   the map's own box points and not the death; a host would need that point from somewhere
   this channel does not carry, so the group stays the opening pair and the filler.

## 6. Where the code is

| file | what |
| --- | --- |
| `GameplayServerService*.cs` | the port, the sessions, the frame pipeline, dispatch, relay, outbound |
| `Commands/Peer/Connection/*` | handshake, keep-alive, join probe |
| `Commands/Peer/Room/*` | the profile (join), the synced-table request, its companion |
| `Match/MatchService.cs` | the room row (written from this instance's settings) and its heartbeat |
| `Match/MatchSettings{Service,Utils}.cs` | what the room runs, from this instance's settings |
| `Match/MatchRuleUtils.cs`, `MatchMapUtils.cs` | the rule and map names and the ids they map to, ported from `rpdt.js` |
| `Rooms/RoomRosterService.cs`, `RoomRosterFramesUtils.cs` | who is in the room, and the run and copies a join is answered with — the records split out so neither file passes the size limit |
| `Rooms/BriefingStateService.cs` | who has reported and who has readied, the publication, and the ready set the countdown carries |
| `Rooms/PlayerSettingsBurstService.cs` | the post-join burst |
| `Rooms/TeamArrayService.cs` | the lobby-slot handshake |
| `Rooms/LobbySlotService.cs` | the room's own players and sides, as that pair names them |
| `Rooms/LobbyLoadoutService.cs`, `LoadoutFramesUtils.cs` | the room's own players' appearances and skills, and the loadout records that name them |
| `Gameplay/PlayerVitalsService.cs`, `Commands/Peer/Gameplay/PlayerVitalsHandler.cs` | the health and stamina each player last reported, and the death when health reaches zero |
| `MatchRecords/MatchScoreService.cs`, `MatchScoreService.Teams.cs`, `MatchScoreService.Wins.cs`, `MatchScoreRulesUtils.cs`, `MatchScoreboardFramesUtils.cs`, `ScoreboardPublishService.cs` | the round's score (computed from the rule's table over the host's own kills, deaths, team wins, knock-outs, checkpoints and other tracked counters), the per-side totals, the winning side's rounds-won step at each round's end, the scoreboard body, and its publication |
| `MatchRecords/MatchResultService.cs`, `MatchResultService.StageResult.cs` | the round's winner, the kill-limit check, the result write — the round's, with the game's when the round decides it — and the stage's result pair 21.133 s behind it |
| `Commands/Peer/Gameplay/OperationsStreamHandler.cs` | the operations stream's records: the kill feed and the score it feeds, a client's briefing ready state, the `0x04` objective feed whose delivery counts a checkpoint, and the `0x12` Race goal update |
| `MatchRecords/MatchRecordSequenceService.cs` | the fourth byte of every session record: one counter per twelve-bit identifier, restarted where a round or a briefing opens the three streams it opens together (operations, item boxes, item-box state) |
| `MatchRecords/MatchStartRunService.cs`, `MatchStartRunService.Runs.cs` | the round opener, its briefing deadline and its clock, and the per-peer run watcher |
| `MatchRecords/BriefingCountdownService.cs`, `BriefingCountdownBodiesUtils.cs` | the briefing's countdown to each peer, and the 128-unit clock body it writes |
| `MatchRecords/BriefingReadyPublishService.cs` | the room's ready set repeated to a peer for as long as its briefing waits |
| `MatchRecords/MatchRoundStateService.cs`, `MatchRoundStateService.Waits.cs`, `RoundClockUtils.cs` | the room's round, how much of it is left, and the waits a writer takes — including the briefing tick that ends when the round opens |
| `MatchRecords/MatchRecordService.cs` | the per-peer beat |
| `MatchRecords/BeatFramePlan.cs`, `MatchRecordFramesUtils.cs`, `SparsePhaseFramesUtils.cs` | the frames the beat and the sparse phase write |
| `MatchRecords/ItemBoxFramesUtils.cs`, `MatchStateBodiesUtils.cs` | the item boxes and the state vector |

## 7. Open

* **[U]** which of two records the 16.2 s clock in `joined-when-red-team` is: the
  briefing's countdown, or the round-result screen's countdown for the round that
  had just ended. The capture's own note places the join in the moment the red team
  won and the briefing after it, and both readings would be this one record on this
  one operations stream. This host writes it as the briefing's, which is the only
  clock the capture holds for the wait before a round. `BRIEFING_FLOW.md` §3.

* **[U]** whether the recorded host numbers each peer's stream independently. Every
  counter in this file is read out of one flow and each captured flow holds one
  peer, so `MatchRecordSequenceService` keys a stream by its identifier alone and
  the room's peers share it (§5 item 5).

* **[U]** whether a client acts on the ready set at all: a report is answered and
  the set is now repeated every briefing tick while the briefing waits, and no capture
  shows what a client does with a set that has not changed. What it does when its
  own timer runs out in a room that has opened no round is the older **[I]** below.

* **[U]** why the captured burst writes the first joiner's loadout body **twice**,
  byte for byte identical, beside the host's own. The live burst writes each
  player of the room once; whether the second copy is a repeat the peer needs,
  as the roster run's second copy is, nothing measured says.

* **Resolved: `state[0..6]` is one result block.** `02` offsets are block
  offsets, and the `00` vector starts at block byte 2, so the write at offset 2
  lands in vector byte 0. The block is a sixteen-byte field at offset 1 that the
  scripts read through `P2P_GetStateField01Byte` (`0x8EAF88`): byte 1 round
  result, 2 match result, 3 stage winner, 4 its rounds, 5 the stage total in the
  older capture (offset 6) and 6 the same total in the modern ones (offset 7),
  7–15 zero. This host writes the modern position. The full vector and the writes
  agree once the two-byte base is applied. `STATE_VECTOR.md` §3.

* **[U]** what the briefing seconds limit's *length* tracks. `state[57..60]` holds four
  bytes in five captures and `state[57..84]` holds twenty-eight in the only
  30-minute room, and it is not the player count. The limit's value (`0x3c`
  against `0x28`) moves with `state[44]` (`0x18` against `1`) in the same capture,
  so the two are read together and neither is written as a constant.
  `STATE_VECTOR.md` §6.

* **[U]** what twenty-four and sixty are. Seven bytes of `0x18` and a value of
  `0x3c` are in every room of every rule; they are the values, not a reading.
  `STATE_VECTOR.md` §2.

* **[U]** what `0x0b` is: a recurring per-entity countdown opening on sixty that
  a round does not stop, and not the one-per-second timer it was read as.
  `STATE_VECTOR.md` §4.

* **A Drebin Points round pays for kills and knock-outs with `26 <slot> <amount>`.**
  A kill of an enemy pays 3, one more for a headshot; a knock-out pays 6, one more for
  the head. The first, second and third of the victim's side by score, before the blow,
  add 3, 2 and 1, except in Capture, Base, Bomb and Race. One point is 250 DP on screen
  (`Supervisor_HostScoreKill` `0x74CF80`, the knock-out scorer `0x74BE98`,
  `Points_ApplyAward` `0x744208`; amounts from the stage script's `DP_SetActionPoint`,
  matched against `hitting-with-weapon-short-and-long` and
  `base-enemy-won-first-round`). Base captures, attacks on the main base and respawns
  are paid by each client to itself (`DrebinPointService`).
* **A knock-out is the blow that empties the stamina bar.** Every knock-out the captured
  hosts count rides the beat the victim's bar reaches zero; the hits before it count
  nothing.
* **Streak notices are asked for and shown by the host.** A client counts its own
  player's runs and sends `28 <slot> <kind> <count>` at a threshold; the room shows the
  streak once the host writes the same bytes back as `29`. Bots have no client, so
  `StreakNoticeService` counts theirs the way `HudStreak_NoteKill` (`0xB2EF10`) does.
* **An assist is a knock-out or a hold somebody else finishes.** When an enemy is
  killed or knocked out, the player whose knock-out it was still in, and the player who
  had it in a CQC hold, each earn one unless they dealt the blow
  (`Supervisor_CreditKillAssists` `0x75D6A0`; `AssistService`). A client reports the
  assist of a SOP hack with `24 <slot>`, which only the host reads.
* **The wake-up animation fills a knocked-out player's stamina bar.** Kneeling down (motion
  `0x050`) does nothing by itself. The shake and call after it, motion `0x051`, name the
  player, and from a third of a second in the host adds 150, 225 or 450 points a second
  by the waker's Recover skill, or the whole bar at level 3
  (`PlayerAwake_WakeOrSearchState` `0x878DE0`; `WakeService`). Several wakers add up, and
  a searched enemy recovers too. A team mate who gets up during it is a wake (bit 42)
  when an enemy had knocked it out (`Supervisor_HostScoreWake` `0x74B670`).
* **A lock-on blow is the damage flag `0x0080` without `0x0100`, and never a headshot**
  (`PlayerHealth_AnnounceDowned` `0x823D18`). On an enemy it moves bits 7 and 16 for a
  kill, 15 and 17 for a knock-out.
* **The scoreboard also carries** knock-outs dealt and taken (bits 9, 10), headshot
  deaths and knock-outs (12-14), rounds played and flawless ones (18, 19), suicides,
  self and team defeats (25-28), assists (48) and Team Deathmatch's best run of rounds
  survived (55). A round survived counts for the losing side too: the round ends of
  `spawnpoints-maps` step 19 and 55 for players who get no 20.
* **Four score columns:** 8 pays the wakes, 4 pays headshot kills and headshot knock-outs alike, 6 charges
  5 for a team kill in Rescue and Base, and 10 pays the assists
  (`Match_RecomputePlayerScores` `0x7619F0`).
* **The `0x0e` round-over record says how a Base or Bomb round ended.** The judges
  call `P2P_PublishOpcode0E` (`0x754F18`) with a literal: `0` a side has nobody left in the room (`0x7749F8`, `0x7748B8`); Base's `1` clock and `2` all bases held (`0x7A58D0`, `0x7A5EF0`); Bomb's `4` clock, `5` bomb gone off, `6` bombs lost and `7` last bomb defused (`0x762F38`, `0x764228`).
  Team Deathmatch's clock and tickets, and Race's, Capture's, Rescue's and Team
  Sneaking's objectives, call nothing, and no capture of those round ends has the
  record. Actor message `0x160023` is the HUD's, not a stage script: a reader keeps
  the byte and draws its banner once it has the round's result
  (`HudNotice_ShowRoundOverReason` `0xB9C1C0`, `HudNotice_Tick` `0xB9D1E0`). The host
  draws its own at the same point and writes the text id to the room as HUD record
  `0x1d`. This host sends `0e`, the result, then `1d`
  (`MatchResultService.WriteResultAsync`): the reader words the bases line from the
  result it holds (`HudNotice_ShowBaseOutcomeLine` `0xB9C090`). It never sends `0`,
  because it does not end a round whose side has left. `STATE_VECTOR.md` §1.

* **[U]** the state blob's only varying field (a 16-bit value that runs 100, 0,
  94, 98, 99, 50 through a round). `joined-when-red-team`'s 754 steady blobs are
  all zero, so the live round's own reading of the field is the constant one —
  what moves it in the other captures is still unestablished.
* **[U]** the rotation triple's third byte, whose meaning is still unestablished;
  zero is what fifteen of the sixteen recorded triples hold and zero is what this
  host writes. The u8 timer bank at `0x166` — SDM, INTERVAL, DM, SCAP, RACE — is
  unread as well, and no longer anything this host needs: a dedicated host's round
  length is its own setting for every rule (`GAME_SETTINGS_WIRE.md`).
* **[U]** the `0x0b` briefing countdown's unit and its `0x40`/`0xc0` flag. What
  the client itself registers under the key `0B` is not this: it is the state
  dispatcher `0x27E8B0` (`udp-handlers-and-senders.md` §3), and no sender in the
  client's per-phase tick writes an `0x0b` body (`§5.2`).
* **[U]** the two 18-byte remainders of the close **triple** (its third record,
  the seven-byte roster close, is read — `PlayerProfileRecordUtility.BuildRosterClose`),
  and the trailing zeros of the match-start payload.
* **Measured: one counter per roster identifier, and every record under it takes
  a value.** `joined-when-red-team`'s live rounds carry every `0x1001` record in
  one ascending sequence — the lobby-slot arrays take the pair 23 and 24, then
  the pair 28 and 29, and the scoreboard deltas take 25, 26 and 27 between them —
  so the run's measured 7 and 8 are *where the counter is* after a join's own
  records and its burst, not values to pin, and a republished pair takes the next
  two. `RoomRosterService.TakeRunOrdinal` is the counter, seeded at a join and
  consumed by the burst, the run's pair, each republished pair and each scoreboard
  delta.
* **Answered: the round's own records are not the only thing under that counter.**
  The same capture carries 2 606 `0x1001` records against 57 and 38 under the two
  payload identifiers, so a host that numbered the payloads and the roster apart
  would repeat values inside the one stream the peer answers.
* **[U]** the pair's publication at a round boundary, and why. game1 un-marks
  every slot at t+442.7 — 396 s into its round, with players still in the room —
  re-marks the room with `e0` sides at t+449.0, and names the sides at t+517.5.
  This server marks the room's members on every publication and drops a slot only
  when its player is reaped, so it never writes that empty or `e0` pair.
* **[U]** what ends a round that spends a side's last ticket, because no capture
  holds one. This host ends it when that side's deaths reach the ticket limit it is
  configured with — the same count its panel steps down — and writes the other
  side's win; the write it produces (`state[2]`) is the measured shape, and the
  round it ends is not a measured one.
* **Measured: what a host writes when a round decides its match.**
  `joined-when-red-team` ends its third round at t+754.040 with
  `02 02 02 02 02` — a *count of two*, so `state[2]` and `state[3]` together, both
  `2` — and follows it 22.75 s later with `02 04 03 00 02 02`, three values at
  `state[4]` (a `0`, then the match's two `2`s). The first two rounds write
  `02 02 01 02`, the count-one form this host already sends, so the count-two write
  and the triple behind it are the *match's* and arrive once the match is decided.
  `state[4]` is the winning raw team and `state[5]` its rounds won in the newer
  stage-end captures: `rounded-ended-by-reaching-tickets-limit` and
  `swap-spawnpoint-side-between-rounds-enabled` write `02 04 02 01 02` and
  `02 07 01 02` 21.133 s and 21.136 s after their team-1 result. `state[7]`
  repeats the rounds as the stage's total, and this host writes that pair
  (`MatchResultService.WriteStageResultAsync`); the older `pcapng1` sample's
  third value at `state[6]` is left as measured rather than written, because the
  two shapes are not reconciled.
* **Measured: the scoreboard's index byte is the roster counter's next value.**
  Its fourth byte is not its own numbering and not the roster run's: in
  `joined-when-red-team` the 2 606 `0x1001` records carry one ascending sequence,
  and the scoreboard's deltas take the values between the lobby-slot arrays' pairs
  (25, 26 and 27 between 23–24 and 28–29). `ScoreboardPublishService` takes one
  per delta; the parser still reads a scoreboard's slot from its body, never from
  the index.
* **[U]** the formula behind the scoreboard's `score` bit: measured, it climbs
  3, 7, 13, 20, 28 as a player's kills step 1…5, which is not a function of the
  kills alone, so the host writes a score only when a peer states one.
* **[U]** whether the host can attribute a kill at all. Every kill feed in every
  capture travels host → client, and a client sends only its own position, state
  and health — the kill a feed names is the host's own count and not a client's
  report. This host counts a death from the vitals it reads and takes a side's
  kill total from the opponents' deaths until a feed names one.
* **Measured: a kill is two records, and the second one is unread.**
  `joined-when-red-team` carries 385 `0x09 <killer> <victim>` records and 188
  `0x26 <slot> <value>` ones, the two travelling together (a `09 02 01` beside a
  `26 02 06` in one datagram at t+160.298) and each resent until answered — which
  is why the counts are roughly double the kills the capture holds. The second
  record's `<slot>` is the killer's own and its `<value>` never leaves 3…7, so it
  is a per-kill number the host keeps; nothing measured says which number, and this
  host writes no `0x26` record rather than a value it cannot derive.
* **[I]** how a client in a briefing decides its wait is over: it is waiting for
  the host's round, and it waits either until every player is ready or until its own
  briefing time is up. The second half is what the room's deadline is set to (§2.4),
  and what a client does at the end of its own timer in a room that has not opened a
  round is not captured.

## The timed exchange, and the cadence it paces

A record whose identifier carries the `0x8000` class bit opens a round-trip
measurement, and its answer closes it. Both halves are `decode_p2p_datagram`
(`0x2666c8`), and `TimedExchangeService` is the implementation:

- **The stamp.** A sequenced record carrying the bit is stamped with the time base
  when it is written (`session + 0x18`; a received one is stamped at `session + 0x1a`),
  with its fourth byte copied to `session + 0x55` and its handle to `session + 0x20`.
  The image does this only while `P2P_SessionTickNumber()` is under `200`; this host's
  analogue is the session's inbound frame counter.
- **The answer.** Same identifier with `0x4000` set, the same fourth byte, a one-byte
  body that is not `0xff`. `P2P_ElapsedMillisecondsSince` gives the elapsed
  milliseconds, the answer's byte is subtracted, and the remainder lands at
  `session + 0xc2`. That byte is the peer's own duration, which is why the exchange is
  timed at all: the wire carries the peer's clock, not this host's.
- **What the margin buys.** A remainder of `600` ms or less is a peer keeping up and
  changes nothing. Above it, the image either sets `session[5] |= 0x20` (remainder
  under `0x3e9`) or shrinks the interval at `session[0x24]` by two `750/1000` steps,
  clamped to `16 000` of its unit. Here the flag is `RetransmitPacingService`'s fast
  cadence (50 ms, the receive path's own age) and the shrink floors at 16 ms. The
  default interval is the recorded host's 0.6 s delta cadence, 700 ms.

Every `0x8000` record in the working captures is answered with exactly one body byte
(`0x9001` → `0xd001`, `0x92de` → `0xd2de`). The record's *own* body is never read by
either branch, so what it carries is not part of the measurement — the timing rides on
the fourth byte and the answer alone.
