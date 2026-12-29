# Scheduled database work

Every recurring job in this codebase, what it runs against PostgreSQL, how often
it runs, and which process hosts it. This is the list to read before changing a
table's write path, tuning an interval, or wondering what a statement in
`pg_stat_activity` is.

The database runs **in the cluster**, as the `mgo2-postgres` StatefulSet that
`deploy/postgres/` reconciles, so the work below spends this node's memory and
disk as well as the database's. `deploy/README.md` covers how it is deployed;
what follows is what it is asked to do and how often.

## The engine

Every worker below derives from `Shared/Utils/PeriodicWorker`, directly or
through `DailyWorker`, so the mechanics are shared and are worth knowing once:

- **The first run happens immediately**, not after one interval. A heartbeat
  registers the row it keeps alive before the first interval elapses. The daily
  cleanups are the exception, and the reason the rule is spelled out: they wait
  for their hour, because nothing they do is keeping a row alive.
- **The wait is measured from the end of the run**, never scheduled by a clock.
  A run slower than its interval delays the next one instead of collapsing into
  a back-to-back loop. A slow database therefore slows these down rather than
  turning every worker into a load generator. The daily cleanups are the other
  exception: they override the wait with the distance to their UTC time, which is
  the one place a clock reading is the cadence rather than a way of spacing runs.
- **The wait is jittered upward by up to 10%.** Every instance of a role starts
  together with the same interval, and without the drift they would all reach
  the database in the same instant.
- **A failing run is logged and the loop continues**, with a doubling delay up
  to a ceiling (5 minutes by default). `PeriodicWorker.NoBackoff` is passed where
  the cadence *is* the signal — a heartbeat whose own backoff would exceed the
  threshold that deletes the row it is keeping alive.
- **A run has no transaction of its own.** Only the training-time credit and the
  game delete share one, and that is stated where it happens.

## What a list shows, and what it costs to stop showing it

Every list a client or the HTTP API can ask for is filtered by the same stamp
this document's workers write, and by the same window the cleanup deletes within.
That is deliberate, and it is what lets the deletes be a daily batch: a row that
is no longer being written to stops being *shown* the moment it leaves the
window, whatever the cleanup has not yet got round to *removing*.

| Read | Kept only while | Where |
| --- | --- | --- |
| Gate lobby list (request `0x2005`, entries `0x2003`), player counts included | a gameplay lobby's `updated_at` is inside `LobbyStaleSeconds` (2 h) | `LobbyService.ReadLobbiesAsync`, `GetLobbiesAsync` |
| Lobby a dedicated host publishes its match in | the same window | `LobbyService.FindActiveGameLobbiesAsync` (`MatchService`) |
| Room browser (request `0x4300`, entries `0x4302`), automatch lookups | `games.updated_at` is inside `GameStaleSeconds` (60 s) | `GameService.FindByLobbyAsync` |
| Friend, search and clan rosters (location block) | `character_presence.last_seen` is inside `CharacterPresenceService.StaleAfter` (1 min); the room shown with it, `games.updated_at` inside `GameStaleSeconds` | `CharacterPresenceService.FindLocationsAsync`, `GameService.FindRoomsOfAsync` |
| The room a character is in (failed-join cleanup, host rating) | `games.updated_at` is inside `GameStaleSeconds` | `GameService.GameContainingAsync` |

The gate and the account server are the exception in the other direction: they
are permanent endpoints, carry no heartbeat of their own, and are always listed.

The gate's entry is the one that is not simply a query: it serves the list from an
in-memory cache for a minute and answers a failed read with the list it still
holds. The list is read only when a client asks for it, so an idle gate reads
nothing. Every other read above goes to the database each time.

Two writes keep the rows the windows filter from lingering where it matters:

- **A lobby that shuts down retires its own row.** When its listener closes, the
  lobby process stops its heartbeat and ages its row out of the window
  (`LobbyService.RetireGameLobbyAsync`), so it leaves the gate's list within the
  cache's minute instead of up to two hours later. It does so only while the row
  still carries the last stamp it wrote itself, so a stopping pod never hides the
  replacement a rolling update has already registered on the same port.
- **A player joining a room leaves the rosters of rooms that are no longer
  published** (`GameService.AddPlayerAsync`), crediting the training time each
  one held, so a leftover row from a room whose host died cannot make them a
  member of two rooms until midnight.

## Workers that write to the database

### Game lobby server — one process per lobby, nine of them

`deploy/game-lobby/` runs nine deployments of one image, so **every worker in
this section runs nine times concurrently, once per lobby process.**

| Worker | Interval | Default | Work against the database |
| --- | --- | --- | --- |
| `LobbyHeartbeatService` | `ServerOptions.LobbyHeartbeatIntervalSeconds` | 3600 s | `UPDATE lobbies SET updated_at` for this lobby, and nothing else. |
| `LobbyCleanupService` | `DailyWorker.MidnightUtc` | 00:00 UTC | Reads the gameplay lobbies whose `updated_at` is older than `LobbyStaleSeconds` (7200 s), then `DELETE`s them. The rooms of a deleted lobby cascade away with it. |
| `GameCleanupService` | `DailyWorker.MidnightUtc` | 00:00 UTC | In one transaction: credits `character_training_times` from the rosters of the rooms whose `updated_at` is older than `GameStaleSeconds` (60 s), then `DELETE`s those `games`. Then, per lobby it emptied, a `SELECT count(*) FROM games` to republish that lobby's match total — a read, not a write, and only while a telemetry collector is listening. |
| `CharacterPresenceTickerService` | `CharacterPresenceService.HeartbeatInterval` | 30 s | `UPDATE character_presence SET last_seen` for this lobby's connected characters; `INSERT`s any row that went missing. |
| `CharacterPresenceCleanupService` | `DailyWorker.MidnightUtc` | 00:00 UTC | `DELETE`s every presence row whose `last_seen` is older than `StaleAfter` (60 s) **cluster-wide**. |
| `AutomatchTickerService` | `AutomatchOptions.Tick` | 5 s | **None.** It drains an in-memory queue and pushes packets; the matchmaker holds no database rows. |
| `EventPairingTickerService` (event lobbies only) | `MatchmakingSweepMilliseconds` while a team waits, else `IdleSweepMilliseconds` | 1 s / 15 s | In the Tournament lobby, first reads the places its connected players hold without a team, and turns that of a player nobody joined within `BotFallbackMilliseconds` into a one-player team (`TournamentLoneEntryService`); with no such player connected this reads nothing. That team, or the only team that came (`TournamentLoneTeamService`), gets a bracket filled with bot teams (`TournamentDrawService`), or joins the queue when the event's bracket is already being played. Disbands the Tournament teams with no match left. Then removes the bot teams whose match or bracket is over; pairs the in-memory queue into `event_matches`. Whether a team waits is read from memory, so an empty field costs the one bot-team read per idle run. |
| `EventAssignmentTickerService` (event lobbies only) | `MatchmakingSweepMilliseconds` while the lobby has a live match, else `IdleSweepMilliseconds` | 1 s / 15 s | Keeps a Tournament event open, then reads the lobby's live matches once and stops there when there are none; otherwise releases abandoned rooms, attaches the sessions of players who entered a Tournament alone to the team they were formed into, and assigns hosts. |
| `EventOutcomeTickerService` (event lobbies only) | `OutcomeSweepMilliseconds` while the lobby has a live match or a bracket being played, else `IdleSweepMilliseconds` | 1 s / 15 s | Decides the fixtures nobody can play (`TournamentUnplayedFixtureService`: two bot teams, or a team gone for a minute), forms teams from the Tournament players without one (`TournamentFormationService`), draws the closed fields, pairs every bracket's ready fixtures, then decides the live matches whose reports have settled. |

The three event sweeps sleep on `IdleSweepMilliseconds` (`EVENT_IDLE_SWEEP_MILLISECONDS`)
while they have nothing in flight, and `EventSweepSignalService` wakes them at once
when this process queues a team or creates a match. Work another process creates —
a Tournament fixture paired by another lobby's draw — waits at most one idle run to
be noticed; from then on the sweep stays on its fast cadence for as long as it sees
work, and for one idle interval after.

The published population (`Lobby.PlayersCount`) is deliberately absent from that
table: it is written when it *changes* — on a join, on a leave, and once after a
burst of abrupt disconnects (`GameplayLobbyServer`'s coalescing timer, 5 s) —
rather than republished by a beat. It is the number a lobby list shows, and a
list is read rarely, so a worker that rewrote it every interval would be writing
a value nobody had asked for, over the count the transitions had just published.
The one startup write is the reset to zero in `GameLobbyServerRunner`, for the
same reason the presence rows are cleared there: the row a restart lands on
carries the count the previous instance published, and nobody is connected to a
process that has just started.

Three windows, each measured against the thing it is a window on, and the deletes
are not on an interval at all:

- **Lobby rows** leave the stale window at `LobbyStaleSeconds`, which is twice
  `LobbyHeartbeatIntervalSeconds` — an hour's beat, a two-hour window. A lobby
  container answers for itself and holds no player connection, so it is the slow
  one. The heartbeat does not back off, because a backoff longer than the interval
  would let the row it is keeping fall out of the window it is kept in.
- **Rooms** leave the room list at `GameStaleSeconds`, a minute, because the beat
  is the host's own ping report at half a minute and an hour of silence is a host
  that is gone. A room hosted by a dedicated server is stamped by
  `MatchService` every `MatchHeartbeatIntervalSeconds` — half the window, so its
  own beat lands inside it just as a lobby's does.
- **Presence rows** are the tight one at `StaleAfter`, a minute, because the
  client's own cadence is half a minute: the beat lands once inside the window, so
  a single missed beat is still survived and a live player is never hidden by the
  read filter, while a player who left is off every friend list within a minute.
  The heartbeat's failure backoff is capped at two beats (1 min) so its own
  absence cannot evict the players it is stamping.
- **The deletes are a fixed hour, once a day.** A row stops being *listed* when
  it leaves the window — see the table above — and is *deleted* at 00:00 UTC.
  Doing the delete on the same schedule as the window would be nine lobby
  processes repeating one statement every hour to remove rows that nobody can
  see; a daily batch removes the same rows for a ninth of the traffic, at the
  hour when a deployment is quietest.

A daily worker is a `DailyWorker` rather than a `PeriodicWorker`: it sleeps until
the next occurrence of its UTC time, never runs at startup, and retries a failed
run within the same day on a 5 min-to-1 h ladder instead of waiting a whole one.

### Gameplay server — one process per match host

| Worker | Interval | Default | Work against the database |
| --- | --- | --- | --- |
| `BotPopulationService` | `BotOptions.PopulationIntervalSeconds` | 5 s | Reads the room's teams and event lineup, and rewrites the bot seats when they changed. A Fill room with no player in it or on the way, no bot seated and an empty seat list already stored ends the pass before the database. |
| `MatchService` | `ServerOptions.MatchHeartbeatIntervalSeconds` | 30 s (half of `GameStaleSeconds`) | Ensures the host's account row exists, finds or creates its `games` row plus the host's `game_players` row, then `UPDATE`s `games.updated_at`. |

`MatchService` refuses to back off, for the same reason as the lobby heartbeat:
the row it stamps leaves the window it is listed within on the same order as the
interval, so any wait beyond the interval would take the match off the room list
before the next beat could put it back. Its first run retries every 5 s until the
game lobby it publishes in exists, since that lobby is owned by a different
process that may still be starting.

## Recurring work that never reaches the database

Listed so they are not mistaken for database load when reading thread or CPU
profiles:

- `PeerSessionService` — a 5 s timer that reaps UDP sessions idle for 30 s, in memory.
- `DiscordGatewayClientService` / `DiscordStartupService` — the HTTP server's
  hosted services. The gateway heartbeat is driven by Discord's own
  `heartbeat_interval` from the Hello frame, not by a fixed period.
- `LobbyCoordinationClientService` — a 60 s reconnect loop for the coordination
  stream, and the snapshot it registers on reconnect.
- `ConnectionDrainUtils` — polls the connection count every 1 s during
  shutdown, and reports progress every 60 s. Shutdown only.

## Startup-time database work (not scheduled)

These run once per process start and are easy to mistake for timers:

- **Removing the Survival lobby's orphaned teams**
  (`EventOrphanedTeamService.RemoveOrphanedSurvivalTeamsAsync`): teams of this
  lobby with no connected member and no live match, which a crashed lobby never
  got to remove on disconnect. It runs before the presence clear below, because
  presence is what keeps a team whose members are still on the instance a rolling
  update is replacing. Bot teams are left to their own idle sweep.
- **Clearing this lobby's presence rows** (`ClearLobbyAsync`) and resetting its
  published population to zero, both before the listener opens. The comment
  above the latter explains why: a restart lands on the previous instance's row,
  and nobody is connected to a process that has just started.
- **`StartupUtils.RetryAsync`** wraps a startup step in 5 attempts, waiting 2 s
  and doubling to a 20 s ceiling. It is a retry ladder, not a poll — the point
  is to ride out a database that is briefly away rather than crash-loop the
  whole deployment.
- **The EF Core migration bundle**, which the database pod runs on startup
  (`deploy/postgres/`) before it accepts a connection — so once per database
  roll, not on a schedule. See `deploy/README.md`.

## Reading the volumes

Two consequences of the design are worth holding in mind:

1. **The three sweeps are global, and once a day all nine copies run together.**
   Stale-lobby cleanup, stale-game cleanup and the presence reap are deliberately
   *not* scoped to the lobby that runs them — cleaning up after a process that
   died is exactly what a surviving process has to do — and every statement is
   idempotent, so whichever instance arrives first wins and the rest are no-ops.
   Nine copies of a statement at midnight is the price of the guarantee. The same
   nine copies every five minutes bought the same guarantee, because the read
   filters above are what stop a stale row being shown, and that was the trade
   this schedule was changed for.
2. **Application clocks stamp the rows, not `now()`.** Presence timestamps are
   taken from the process and passed as values, because a row written by one
   process is compared against a cutoff taken by another, and process skew would
   otherwise evict connected players. The one exception is the training-time
   credit, whose SQL computes the interval with the database's `now()`, since it
   is comparing two columns inside a single statement. It ends the interval at
   `least(now(), games.updated_at + GameStaleSeconds)`, so a room collected by the
   midnight cleanup is credited up to when it left the list, not up to midnight.
