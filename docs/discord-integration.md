# Internal coordination, flash news and Discord

The HTTP API is the coordinator of the deployment. Every gameplay lobby opens
one persistent gRPC connection to it, the lobby reports its players up that
connection, and the API pushes flash news back down the same connection. Discord
is an optional observer of the API: it relays the flash command and publishes
the global player count and the open games. None of it touches the MGO2 protocol, and none of it is
a dependency of a lobby or of a game.

## The shape of it

```
GameLobbyServer (one per lobby)                  Http (one)
  LobbyCoordinationClientService                   LobbyCoordinationGrpcService
   ├─ opens the stream, retries every minute       ├─ one stream per connected lobby
   ├─ reports connect / disconnect ───────────────▶├─ PlayerPresenceNotificationService
   │                                               │  ├─ LobbyPresenceService (global count)
   └─ writes the ticker to its own clients ◀───────┤  └─ IPlayerPresenceObserver
                                                    │     └─ DiscordPlayerCountService
                                                    └─ FlashNewsDispatcherService
                                                       ▲
                         Discord /flash command ────────┘

      Discord ──(gateway events)──▶ DiscordCommandService
        ├─ /flash   ──▶ FlashNewsDispatcherService
        ├─ /patriot ──▶ GlobalSettingsService (patriotForEveryone)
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
  messages. The dedicated gameplay servers keep a stream of their own
  (`gameplay_coordination.proto`).

### What changes in a game

`GameRosterNotice` (`game_roster.proto`) travels on both streams: a player joined, a player left, or
the game closed, with the game and the character. It is sent by the process that wrote the change to
the database, so a joiner that both a lobby and a gameplay server add is reported once.

### What a lobby reports

Each connect and disconnect is an event that carries the character and whether
it connected (`PlayerPresenceChange`). The lobby is not part of it: the
registration of the stream names it once, and the coordinator counts the events
of that stream against that lobby. The character name is not part of it either:
the API reads it from the database, and counts the character even when that read
fails.

The first message of every stream is a registration that names the lobby by its
identifier and carries the players connected at that moment. The coordinator
replaces what it knew about the lobby with it, which is what makes a reconnect
(or an API restart) converge on the truth. A stream that ends releases the
players of its lobby, because a lobby that is not connected cannot have anybody
in it.

The name a lobby serves under is not part of the registration: it is the
lobby's own to log, and the lobby logs it when it opens and loses its stream, so
the coordinator keeps no second copy of something only a human reads.

### Flash news

Two commands relay ticker notices through `FlashNewsDispatcherService.Dispatch`.
They are separate because they ask different questions, the way the API's routes
are separate: a flash is something to say, a maintenance window is a time.

`/flash` takes the message and nothing else: it is always a ticker message with
the long text block. The other notice codes of the client's parser are reachable
through `FlashNewsDispatcherService.Dispatch(FlashNewsAnnouncement)`, which
`/maintenance` uses.

`/maintenance` takes `hours` (0 to 23) and `minutes` (0 to 59) as required
options and nothing else: how long is left until the maintenance. The server sends
the moment as a Unix timestamp, and every client shows it as `hh:mm` in its own
time zone. The client never displays the packet text for a maintenance notice, so
there is no message or text-width option to offer. The values they map to live together in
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

### The games channel

`DISCORD_GAMES_CHANNEL_ID` names the channel the open games are published in; left empty, they are
not. `DiscordGameChannelService` writes a card each time somebody creates, joins or leaves one, and when
one closes. Nothing is polled: `GameService` queues each change it writes
(`GameRosterChangeQueueService`), and the process that made it, a gameplay server or a game lobby,
sends it as a `GameRosterNotice` up the coordination stream it already keeps open. The API then reads
the room from the database for the card, which holds what the games page of the website shows.
Changes that arrive together share one card per game. A change waits in its server while the stream
is down. A game whose server crashed reports nothing, so its closing is published with the next
change of any game. The channel is named `games-<number of open games>`, and Discord
allows two renames in ten minutes, so the name can lag behind the cards. The bot needs the *View
Channel*, *Send Messages*, *Embed Links* and *Manage Channels* permissions there.

### The staff commands

Five commands are registered, all of them gated on the moderator or manager
role:

| Command | What it does |
| --- | --- |
| `/flash <message>` | Relays a ticker notice to every lobby. |
| `/maintenance <hours> <minutes>` | Tells every lobby when the maintenance begins, counted from now. |
| `/official-message <body>` | Sends an official channel message. |
| `/event <action> …` | Schedules, changes, lists or withdraws a Survival or Tournament event. |
| `/patriot <enabled>` | Enables or disables the Patriot for every player. |

#### `/patriot`

`enabled` is written to the global setting `patriotForEveryone`, the one the web's admin page also
changes. Players get it the next time they enter a lobby. A Discord member is not an account of the
game, so the change is stored without one.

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
  has that count. A lobby or gameplay server reports what changed in a game over
  its coordination stream and the API writes the card, and it does not carry a project reference to the API that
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
4. Start the deployment. The API registers `/flash`, `/maintenance`,
   `/official-message`, `/event` and `/patriot` in the guild, removes any command of this application that the build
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

The channel carries that count and nothing else. No message is ever written in
it, so a deployment reads the population of the server from its name alone:

```
players [42]
```

The channel is remembered by its name (`players [n]`), so a restart adopts the
channel it created instead of adding a second one; setting
`DISCORD_PLAYER_COUNT_CHANNEL_ID` skips the search entirely.

A player who moves from one lobby to another reports a departure and an arrival
in quick succession, which is why the name follows the total the coordinator
holds rather than each event: the transient count of a move is folded into the
next rename instead of being published.

Discord allows a channel to be renamed twice every ten minutes, and the count
moves far more often than that. The integration therefore spends those two
renames instead of asking for a third: every count that arrives inside the
window is folded into one rename, which carries the count the deployment has
when the window opens again. The name is published at once on startup, so a
fresh deployment never waits for a window to name its channel.

A rename Discord refuses is logged, and the count is applied again at the next
change or at the next window. Nothing else waits on it: the coordination stream
that reported a change is not held up by a call to Discord.
