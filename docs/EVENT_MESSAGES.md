# Survival and Tournament messages (client 1.36)

Where the event team screen's modals and ticker lines come from: from the lobby packet that
triggers one to the string shown. Addresses are the **1.36** `MGO2.ELF` in Ghidra. The release-day
addresses in `docs/proto/` are a different build. Function names below are the ones now in the
Ghidra project.

## The pipeline

```
lobby TCP packet
  -> Parse_XXXX_*                     (0xF11D58, 0xF2AFF0 .. 0xF2C4FC)
       reads the record into the session, then
       dispatch_ui_event(session, kind, arg)        0xEFFA0C
  -> EventTeamScreen_OnUiEvent(kind, arg)           0x9F0354  (immediate: ticker / small dialogs)
       registered for group 0x51 by EventTeamScreen_Init  0x9EC5C8
  -> the kind also stays "pending" until a screen tick consumes it:
       EventTeamScreen_ShowMatchEndModals           0x9EF388  (end-of-match modals)
       EventTeamScreen_ShowNextMatchModals          0x9F6330  (winner / next-opponent modals)
  -> LobbyText_GetByOrdinal(ordinal)                0xA0C930  = StringResource_Resolve(0xF914BF, ordinal)  0x23EBD8
  -> sprintf 0xFA1C08 -> LobbyInfoModal_Open(text, 1, 5)  0x9CD514   (the OK modal)
                      or LobbyStatusTicker_SetLines(...)  0x9D79A0   (up to three status lines)
     LobbyDialog_SetTitleAndBody 0xA0ED68 is the yes/no dialog helper used elsewhere in the lobby.
```

**Ordinal → text.** `resources.gcl` (`stage/lobby/scenerio/`) record index = `13376 + ordinal`,
where 13376 is the first record of the lobby set `[2f0293]`. The format specifiers prove it (`0x369`
takes a `%s` team name and is "Next match: vs. %s"). `python3 tools/gcl_text.py lobby <ordinal>`
prints all six languages. How the lookup works, and the in-game HUD notices, are in
[`IN_GAME_MESSAGES.md`](IN_GAME_MESSAGES.md).

## Packet → UI event

| Packet | Parser | UI event | Meaning |
| --- | --- | --- | --- |
| `0x4A00` | `Parse_4A00_ActiveEventStart` 0xF21A5C | 25 | opens the event; stores the event id at `session+0x22CF8`, zeroes `rec+0x88..0x98` |
| `0x491A` | `Parse_491A_EventTeamCleared` 0xF1C4A8 | 3 | team cleared: `0x35A` "The team has been disbanded."; also ends the wait after `0x36B` |
| `0x491D` | `Parse_491D_EventTeamLeaderAbsent` 0xF1C3B0 | 4 | as 3, but `0x35F` "The team has been disbanded because the team leader is no longer present." (`EventTeamScreen_ShowDisbanded` 0x9F4DEC) |
| `0x49B5` | `Parse_49B5_EventTeamDisbandSoon` 0xF1A698 | 22 | notice before `0x491A`: `0x35B` "Team will be disbanded shortly." |
| `0x49B6` | `Parse_49B6_EventEndedDisbandSoon` 0xF1A5C0 | 23 | the same with the event name, `0x35C`; not sent |
| `0x4961` | `parse_team_game_assigned` 0xF1B718 | 12 | room assigned; a Tournament client takes both team names from its entrant table here (0x9F0550) |
| `0x4A01` | `Parse_4A01_ActiveEventUpdate` 0xF20BFC | 27 | entrant count, rounds and current round |
| `0x4A12` | end of the entrant table | 30 | table filled |
| `0x4A13` | `Parse_4A13_EventNextMatchCard` 0xF11D58 | 33 | pairing card (both teams, their streaks at `rec+0x0C/+0x10`); ignored by the screen |
| `0x4E20` | `Parse_4E20_EventNextOpponent` 0xF2C144 | 45 | "Your next opponent has been determined … vs. %s" |
| `0x491C` | `Parse_491C_ConfirmAssignmentResult` 0xF1CA2C | — (slot 0x49) | confirmation reply; the **only** writer of the reward (`rec+0x8C`) and, when its first word names a team of the record, that team's streak |
| `0x4E12` | `Parse_4E12_EventEntryReply` 0xF2B7B4 | 46 | entry reply, releases slot 0x5F |
| `0x4E22` | `Parse_4E22_EventMatchWinnerContinue` 0xF2B210 | 48 | Survival winner goes on |
| `0x4E21` | `Parse_4E21_EventMatchLoserReturn` 0xF2B420 | 49 | Survival loser, run over |
| `0x4E23` | `Parse_4E23_EventFinalResultTeardown` 0xF2AFF0 | 50 | Survival final match, run complete |
| `0x4A20` | `Parse_4A20_EventRoundResult` 0xF22688 | 31 | Tournament round result (one bracket row) |
| `0x4A21` | `Parse_4A21_EventBracketRow` 0xF22328 | 32 | Tournament bracket row (one row per record) |
| `0x4A28` | `Parse_4A28_EventFinalStandings` 0xF21738 | 35 | Tournament final standings; also writes `rec+0x8C..0x98` |
| `0x4A29` | `Parse_4A29_EventTeamFinished` 0xF214EC | 36 | Tournament team finished all of its matches |
| `0x4A22` / `0x4F0A` | `Parse_4A22_EventEnded` 0xF220A0 / `Parse_4F0A_EventEnded` 0xF21F6C | 43 | "The tournament has ended.", then the client leaves the waiting room; not sent |
| `0x43F3` / `0x43F4` / `0x43F5` | 0xF2C4FC / 0xF2C488 / 0xF2C3DC | 56 / 57 / 66 | notices, handled outside the 1..51 switch |

### 1.36 layouts the server writes

- `0x491C`: `u4 result, u4 team identity, u4 reward, u4 wins, u4 ×3`. The client compares the
  team identity with `rec+0x14` / `rec+0x4C` to choose `rec+0x0C` / `rec+0x10` for `wins`.
- `0x4E21` / `0x4E22` / `0x4E23`: team header `u4 + u2`, `u1` team state, `u1 ×8` slot status (15 B).
- `0x4A29`: team header, `u4` event id (must equal `session+0x22CF8`), `u1` team state,
  `u1 ×8` (19 B).
- `0x4A20`: team header, `u4` event id, `u1` team state, `u1` phase, `u2`, `u2` round,
  `u4 ×8` bitmap, then one status byte per entrant.
  The phase byte (`session+0x22DE0`, also written by `0x4A00` and `0x4A01`) is what the
  waiting room prints its status from; see [Tournament phase](#tournament-phase).
- `0x49B5` / `0x49B6`: team header only (6 B).
- `0x4A21`: `u4` event id, `u2` row counted from 0 (the round of `0x4A20` counts from 1), `u4 ×8` bitmap, then the status bytes. One row per record.
- `0x4A28`: team header, `u4` event id, `u4 ×8` standings, `u4` reward, `u4 ×3` (58 B).

The client's own end of a game goes the other way: `Match_TickGameEndState` 0x7811D8 →
`P2P_EndSessionReportingEventTeams` 0x274188 → `Tcp_Send_43B0_EventMatchResult` 0xF11BB0, sent
only by the player who **hosts** the game, which then waits on slot 0x3B for `0x43B1`. On a dedicated
host nobody sends it: the gameplay server states the match's winner and ends the game on every
client with record `0x0001`, value `0x09`.

## End-of-match modals (`EventTeamScreen_ShowMatchEndModals` 0x9EF388)

`wins` is `rec+0x0C` when `rec+0x14` is the player's own team, else `rec+0x10`; `reward` is
`rec+0x8C` (`rec` = `get_event_record`).

| Pending event | Ordinal | Text |
| --- | --- | --- |
| 49 (`0x4E21`), wins < 2 | `0x367` | The match has ended. Your streak now stands at %d wins. Your reward: %d |
| 49 (`0x4E21`), otherwise | `0x366` | The match has ended. Your winning streak ends at %d wins. Your reward: %d |
| 50 (`0x4E23`) | `0x368` | The final match has ended. You have set a new record of %d wins in a row. Your reward: %d |
| 34 (team cleared), Survival | `0x365` | Entry into Survival has been canceled. |
| 34 (team cleared), Tournament | `0x36F` | Entry into the tournament has been canceled. |
| 36 | `0x35E` | Good job. Your team has finished all of its matches. Your reward: %d |
| 36, tournament placing | `0x3F0`–`0x3F5` | ranks in the top %d / placed second / won the tournament / next entry |

After event 49 the screen goes to state `0x28`, which rebuilds the team (members ready, team entry
again). This is the sequence in the bug report. The "join the game in progress again?" prompt
(`0x35D`) is shown when the player's room still has a live game. Before the fix it did, because the
room was never released.

## Winner and next-opponent modals (`EventTeamScreen_ShowNextMatchModals` 0x9F6330)

| Pending event | Ordinal | Text |
| --- | --- | --- |
| 48 (`0x4E22`) | `0x36A` | Match #%d has ended. Please wait until the next match begins. Your reward: %d |
| 45 | `0x369` | Your next opponent has been determined. … Next match: vs. %s |
| state entry, Survival | `0x361` | Your team has been formed. Please wait until an opposing team is found. |
| state entry, Tournament | `0x36B` | Your Tournament Entry is complete. … |

## Tournament phase

`EventTeamScreen_RefreshTournamentStatus` (0x9EE374) prints the status line of the waiting room
from the phase byte. It runs when the screen opens and when the byte changes, not per packet.

| Phase | Status line |
| --- | --- |
| 1 | Entry complete, team will be disbanded |
| 2–4 | A round is over: "qualified for …" when the team's bit is set in that round's row, its final placing otherwise |
| 5 | `0x3E4` "Now Battling." |
| 7–10 | The team is done: `0x3F3` won the tournament, `0x3F2` placed second, or its rank, then "We look forward to your next entry." |
| `0x32`–`0x34` | Inviting members / solo players |

With exactly one winner in a round's block, phases 2–4 announce a win by default (`0x392`), so the
server keeps 5 until the whole round is decided. The placing comes from the bracket rows: without
the winner's bit in the last row, a winner is told it placed second.

After `0x4A29` the client shows the result modal, then prints the line of the phase it holds, and
stays in the waiting room until `0x491A`. It cannot enter again from there.

## Immediate lines (`EventTeamScreen_OnUiEvent` 0x9F0354)

The switch is on `kind - 1 < 0x33`, jump table at 0x9F03D8 (relative words; `0x3174` is the
no-op default). Ghidra does not disassemble the case bodies. These pairs were decoded from the
bytes, so treat a kind whose body branches into another kind's code as approximate.

| Kind | Ordinals |
| --- | --- |
| 2 | `0x386` solo-player rule text |
| 13 | `0x388` "The host is not ready. Error code: %08X" |
| 16 | `0x395` "Solo Entry %s has joined the team." |
| 22 / 23 | `0x35B` "Team will be disbanded shortly." / `0x35C` "%s has ended. Team will be disbanded shortly." |
| 29 | `0x374` "Not enough teams have joined. The tournament has been canceled." |
| 30 | `0x392` "Team %s has won the match by default." |
| 31 | `0x38E` "Round %d … is complete" (`0x38D` is "All teams have finished entering the tournament.") |
| 34 | `0x370` "The team leader has canceled entry into the tournament." (Survival: `0x365`) |
| 35 | `0x38C`, `0x377` championship ended, then `0x3F0`/`0x3F1`/`0x3F5` |
| 36 | `0x35E` + placing lines |
| 37 / 38 | tournament start, pairings (`0x379`), solo players (`0x394`), leave-team confirm (`0x38F`) |
| 44 | `0x345`–`0x348` entry status and countdown |
| 45 | `0x369`, `0x38B` next opponent, `0x3E3` "Battle will commence shortly." |
| 48 | `0x3E1` "Your team has won the battle!", `0x3E5` searching, `0x3E6` "%d Consecutive Wins!" |
| 49 | `0x367` / `0x366` (see above) |
| 50 | `0x368` (see above) |
| 51 | `0x397` leader changed |

## What the server sends

`EventOutcomeService.FinishAsync` (`EventOutcomeService.Finish.cs`) runs in this order once a
match is decided:

1. The match is paid (`EventAssignmentService.CompleteAsync`), which moves both streaks.
2. A Tournament bracket is advanced and pushed (`0x4A20`, one `0x4A21` per round, and `0x4A28`
   once there is a champion), because the placing in the finished-all-matches modal is worked
   out from the bracket the client holds. A Tournament match outside a bracket is a final of
   its own: both teams get one `0x4A20` for round 1. The phase is 7 for a team with no match
   left, 3 for one that waits for its next round, and 5 while the round is still being played.
3. `EventOutcomePushService` sends each team its standing (`0x491C`), then its outcome:
   - **Survival winner:** `0x4E22`, or `0x4E23` once the streak reaches `Events:SurvivalRunLength`
     (default 5).
   - **Survival loser:** `0x4E21`, with the streak it carried into the match.
   - **Tournament loser and champion:** `0x4A29`. A winner still in the bracket gets nothing
     here, because the bracket push covers it.
   The standing is also kept on the session. A client coming back from the room sends `0x491B`
   (`EventReturnScreen_Tick`, `0xA25644`), which clears the reward it holds, and opens the team
   screen that raises the modal only on a success. The match is closed by then, so the reply is
   that kept standing. A refusal is shown as "Unable to update team information. (1484:…)".
4. **Tournament loser and champion:** the team is disbanded (`TournamentTeamFinishService`). Its
   places are released at once. Each member is sent `0x49B5` one phrase gap (6 s) after its
   `0x491B`, and `0x491A` one gap later; a member who never confirms is released after two
   minutes. `0x491A` wipes the record `0x491B` is sent from, so it must not come earlier. The
   team row is deleted once no member is attached to it.
5. **Tournament winner still in the bracket:** its next match is paired once both teams have rested
   for the bot fallback (30 s). Empty places of a bracket hold bot teams (`TournamentDrawService`).
   A fixture of two bot teams goes to one of them at random, and a team whose players are gone
   forfeits (`TournamentUnplayedFixtureService`), so neither holds the bracket up. Once decided, the
   event stays open and its next draw replaces the bracket. A team that arrives while a bracket is
   being played gets a single match outside it.
6. **Survival only:**
   - A winner whose run goes on is put back in the matchmaking queue without another "entered"
     push. The pairing sweep then sends it `0x4E20` for its next opponent.
   - A team whose run is over is set back to the joinable state, and its streak and run
     reward are reset.
