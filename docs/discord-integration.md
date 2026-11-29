# Internal coordination, flash news and Discord

The HTTP API is the coordinator of the deployment. Every gameplay lobby opens
one persistent gRPC connection to it, the lobby reports its players up that
connection, and the API pushes flash news back down the same connection. Discord
is an optional observer of the API: it relays the flash command and publishes
the global player count. None of it touches the MGO2 protocol, and none of it is
a dependency of a lobby or of a game.

## The shape of it

```
GameLobbyServer (one per lobby)                  Http (one)
  LobbyCoordinationClientService                   LobbyCoordinationGrpcService
   ├─ opens the stream, retries every minute       ├─ one stream per connected lobby
   ├─ reports connect / disconnect ───────────────▶├─ PlayerPresenceNotificationService
   ├─ reports games opened / joined ─────────────▶│  ├─ LobbyPresenceService (global count)
   └─ writes the ticker to its own clients ◀───────┤  └─ IPlayerPresenceObserver
                                                    │     └─ DiscordPlayerCountService
                                                    ├─ GameActivityNotificationService
                                                    │  └─ IGameActivityObserver
                                                    │     └─ DiscordGameEventService
                                                    └─ FlashNewsDispatcherService
                                                       ▲
                         Discord /flash command ────────┘

      Discord ──(gateway events)──▶ DiscordCommandService
        ├─ /flash   ──▶ FlashNewsDispatcherService
        └─ /official-message ──▶ IDiscordMessageService (channel message over REST)
```

* **Http owns the coordination.** It keeps the streams, the per-lobby counts and
  the global total. It does not hold the state of a lobby: that stays in the
  lobby process, which is the only thing that knows who is really connected.
* **The stream is initiated by the lobby**, which is the side that knows the
  endpoint (`INTERNAL_GRPC_URL`). One bidirectional stream serves both
  directions, so there is no second connection to keep and no polling.
* **gRPC is internal only.** It is served on `INTERNAL_GRPC_PORT` (5743 by
  default) over HTTP/2 without TLS, inside the network of the deployment. It is
  never published and no game client can reach it.
* **The lobby is never blocked by the API.** If the endpoint cannot be reached,
  the lobby keeps serving players and retries once a minute. While it is not
  coordinated, only the global count and the reception of flash news are
  affected, and a lobby that reconnects registers the players it holds, so the
  coordinator starts from the truth instead of from the deltas it missed.
* **The contract** is `src/Shared/InternalGrpc/Protos/lobby_coordination.proto`,
  compiled into the shared assembly so both sides speak exactly the same
  messages.

### What a lobby reports

Each connect and disconnect is an event that carries the lobby and the character
(`PlayerPresenceChange`). The character name is not part of it: the API reads it
from the database, and counts the character even when that read fails.

The first message of every stream is a registration that names the lobby and
carries the players connected at that moment. The coordinator replaces what it
knew about the lobby with it, which is what makes a reconnect (or an API
restart) converge on the truth. A stream that ends releases the players of its
lobby, because a lobby that is not connected cannot have anybody in it.

### The games a lobby reports

A game that is opened, and a player who enters one, travel up the same stream as
a `GameActivityChange` and nowhere else. The lobby names the character by its
identifier rather than by its name, for the same reason a presence change does:
the coordinator already reads names from the database, and two ways of naming a
character would be two ways of being wrong about it.

Nothing of the coordinator changes because of a game, so nothing is counted and
no state is kept: `GameActivityNotificationService` resolves the names and hands
the event to `DiscordGameEventService`, which writes the line. An announcement
lost to a lobby that is not coordinated costs a line in the channel rather than a
discrepancy in the count.

This is what the lobby-side announcements became. A gameplay lobby used to hold
a `DiscordGameEventService` of the HTTP API and post to the channel itself, which
resolved in neither container: the lobby never registered it, so the first
player to enter the room failed to activate a handler. The project reference
that made the dependency compile was removed with it, so the boundary holds on
its own rather than by convention.

### Flash news

Two commands relay ticker notices through `FlashNewsDispatcherService.Dispatch`.
They are separate because they ask different questions, the way the API's routes
are separate: a flash is something to say, a maintenance window is a time.

`/flash` takes the message and three choices rather than free numbers, because
each one is a value of the client's own payload:

| Option | Choices | What it selects |
| --- | --- | --- |
| `notice` | Ticker message, Add to the 128-slot value list, Clear the pending notice | the payload's notice code |
| `text` | Long (256 bytes), Short (64 bytes), None | the fixed width of the text block |
| `value` | 0 to 65535 | the value the list notice adds to the client's 128-slot table; 0 clears the pending notice |

The message is required unless the notice is "Clear the pending notice". An
empty text selection wins over the `text` choice, so a notice with nothing to say
is 13 bytes rather than a block of padding.

`/maintenance` takes `hours` (0 to 99) and `minutes` (0 to 59) as required
options and nothing else. The client formats those two arguments as `%02d:%02d`
and never displays the packet text for a maintenance notice, so there is no
message or text-width option to offer. The values they map to live together in
`FlashNewsCommandOptionsService`.

There is no HTTP route for it. The API publishes no administrative surface at
all — the only authenticated endpoint it ever had was the game login, and the
dashboards and moderator tooling read the same database from outside this
service — so a flash is a Discord command and nothing else.

The payload of a ticker packet is the client protocol, so it is built where the
protocol lives: the lobby rebuilds the announcement and writes it to its own
sessions with the `FlashNewsService` it always had. An announcement queued for a
lobby that never reads it is dropped rather than kept forever; the queue of a
lobby holds 64 announcements.

## Discord

### The staff commands

Four commands are registered, all of them gated on the moderator or manager
role:

| Command | What it does |
| --- | --- |
| `/flash <message> [notice] [text] [value]` | Relays a ticker notice to every lobby. |
| `/maintenance <hours> <minutes>` | Relays the maintenance clock to every lobby. |
| `/official-message <body>` | Sends an official channel message. |
| `/event <action> …` | Schedules, changes, lists or withdraws a Survival or Tournament event. |

#### `/event`

Every option is something a person can read. The command used to ask for an
event identifier and a pair of epoch seconds, which put two numbers nobody can
check in front of the person scheduling the event; both are gone.

* `action` is one of `list`, `create`, `update` or `withdraw`.
* `event` is the **name** of the event, such as `Survival Night 3`. Names are
  unique, matched without regard to case, and a blank name on `create` is
  refused rather than composed: an operator who did not choose one will not
  remember which of "Survival 4" and "Survival 5" they meant. A name that names
  nothing is answered with the list, because that is the answer to "I do not know
  what to call it".
* `mode` is `Survival`, `Tournament` or `Registration`, not 4, 3 or 10.
* `from` and `until` are clock times — `20:00`, `23:00`, or `never`. An opening
  time that has already passed today means tomorrow, because that is what
  somebody scheduling an event for later tonight means. A closing time does not
  roll forward: an event that closes at 23:00 and is asked for at 23:30 has
  closed, and moving it would turn a finished event into a running one.

The window is still stored in epoch seconds, because that is what the protocol
carries, but the number is computed by the server and never asked for. The
`name` column and its unique index are migration `EventScheduleNames`.

## Discord

Discord is switched on with `DISCORD_ENABLED=true` and never becomes a
requirement of anything:

* The bot connects to the Discord gateway over a WebSocket, which is where the
  `/flash` and `/official-message` commands and the events arrive. The gateway only
  carries what Discord pushes down, so the command registration, the answers to
  the interactions and the channel messages go over the REST API.
* Every call to Discord is wrapped, and a failure is logged and forgotten. An
  unreachable Discord, a revoked token or a rate limit cannot fail a request of
  the API, a flash, or a game lobby.
* The integration runs its initialization in the background, so the API starts
  whether or not Discord answers.
* A gameplay lobby knows nothing about Discord. The integration lives in the
  HTTP API because the global player count is what it publishes, and no lobby
  has that count. The lobby reports a game over its coordination stream and the
  API writes it down, and it does not carry a project reference to the API that
  would let it reach past that.

### Settings

| Variable                           | Meaning                                                                |
| ---------------------------------- | ---------------------------------------------------------------------- |
| `DISCORD_ENABLED`                  | Switches the whole integration on.                                      |
| `DISCORD_BOT_TOKEN`                | Bot token of the application. Required for everything.                  |
| `DISCORD_GATEWAY_URL`              | WebSocket URL of the gateway; defaults to the public Discord gateway.   |
| `DISCORD_GUILD_ID`                 | Guild the commands are registered in, the channel lives in, and the guild the staff commands are honored in. |
| `DISCORD_PLAYER_COUNT_CHANNEL_ID`  | Channel of the player count; found by name and created when empty.      |
| `DISCORD_MODERATOR_ROLE_ID`        | Role that may use the staff commands.                                    |
| `DISCORD_MANAGER_ROLE_ID`          | Other role that may use the staff commands.                              |

The integration does nothing until `DISCORD_BOT_TOKEN` is set, and publishes no
count until `DISCORD_GUILD_ID` is set as well. Nothing else is needed: the
application identifier the command registration requires is read out of the bot
token.

### Preparing the application

1. Create an application in the Discord developer portal and a bot in it. Give
   the bot the `Manage Channels` and `Send Messages` permissions and invite it
   to the guild with those permissions.
2. Put the bot token in `DISCORD_BOT_TOKEN` and the guild identifier in
   `DISCORD_GUILD_ID`.
3. Set `DISCORD_MODERATOR_ROLE_ID` and `DISCORD_MANAGER_ROLE_ID` to the roles
   that may use the staff commands. Without them nobody may use them.
4. Start the deployment. The API registers `/flash`, `/official-message` and
   `/event` in the guild, removes any command of this application that the build
   no longer defines, connects the bot to the gateway and finds or creates the
   channel of the player count.

Registration is an upsert, so a command dropped from the code is simply never
re-sent and the copy Discord already holds stays in the guild. The removal pass
is what stops that: it lists this application's commands in the guild and deletes
the ones not in `DiscordOptions.RegisteredCommandNames`. Both the list and the
delete are scoped to the application, so it cannot touch a command of another bot
in the same guild. Without it a command whose handler is gone keeps offering a
moderator an interaction that answers nothing.

`/flash` and `/official-message` take one required option — a `message` and a
`body` respectively — and are registered per guild, so they are available
immediately instead of waiting for Discord to publish a global command. They arrive over the gateway
socket: a member runs one, the API sees the interaction and answers the member
alone, so the channel is not cluttered with the outcome. A command from a guild
that is not `DISCORD_GUILD_ID` is ignored.

### Sending messages

The bot has two ways to write a channel message:

* The Discord `/official-message` command writes an official message from the bot into
  the channel it was used in, with the text of its `body` option. It is only run
  for the moderator and manager roles, and the message is never allowed to ping
  a role or everyone in the guild.
* The dashboards write one from outside this service, by calling the Discord REST
  API themselves with a bot token of their own. The bot token this service holds
  is never published to them, so nothing here is reachable from outside.

### The player count channel

The channel is created once, when the integration is initialized, and is named
`players [n]` with the number of players connected across every game lobby.
Every connection and disconnection is also written in it as a message:

```
players [42]
**Snake** is online
**Snake** is offline
```

The channel is remembered by its name (`players [n]`), so a restart adopts the
channel it created instead of adding a second one; setting
`DISCORD_PLAYER_COUNT_CHANNEL_ID` skips the search entirely.

A player who moves from one lobby to another is reported by both lobbies, so
the move arrives as a departure and an arrival of the same character. The
integration holds an event back for a few seconds: when the opposite event
lands inside that window the two cancel out, so a move is neither written in the
channel nor allowed to flip its name through the transient count. A genuine
connection or disconnection still waits out the window and is then written.

Discord allows a channel to be renamed twice every ten minutes, and the count
moves far more often than that. The integration therefore spends those two
renames instead of asking for a third: every count that arrives inside the
window is folded into one rename, which carries the count the deployment has
when the window opens again. The name is published at once on startup, so a
fresh deployment never waits for a window to name its channel.

A rename Discord refuses is logged, and the count is applied again at the next
change or at the next window. Nothing else waits on it: the arrival and
departure messages are written whatever the name does, and the coordination
stream that reported a change is not held up by a call to Discord.
