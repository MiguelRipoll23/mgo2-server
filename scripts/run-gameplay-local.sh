#!/usr/bin/env bash
#
# Runs the gameplay server on this machine against the gameplay cluster on the
# Raspberry Pi.
#
# The settings and database credentials are read from the cluster itself, so a run
# always matches the deployed one: the mgo2-appsettings ConfigMap and the
# DATABASE_CONNECTION_STRING in the mgo2-secrets secret. Three things change for a
# local run, and nothing else:
#
#   * the server listens on GAMEPLAY_SERVER_PORT;
#   * it advertises this machine's LAN address, because the lobby hands it to the
#     console;
#   * postgres is reached at PI_DATABASE_HOST:PI_DATABASE_PORT, the node's
#     published port, because the database now runs outside the cluster.
#
# Anything already set in the environment wins over the ConfigMap, so a setting can
# be tried for one run without editing it. The host character and its game are named
# after the local port unless the environment names them.
#
# Three settings are this run's own and never the cluster's. GAMEPLAY_LOG_LEVEL is
# the level the run logs at — Debug by default, which is what a run is watched at,
# and Trace adds every datagram with its hex so a run's wire can be read back from
# its log without a capture — and it is exported as LOG_LEVEL before the ConfigMap
# is merged, so the level a pod logs at stays on the pod. GAMEPLAY_SERVER_ROTATION
# is one round, TDM on Blood Bath, because a local run is played to watch a round
# and not the deployed rotation of nine. GAMEPLAY_SERVER_RULE_TIMERS gives that
# round two minutes and five tickets, so a local run reaches a result quickly.
#
# The output is written to a log file as it arrives, through tee, so the run can be
# read back after the terminal has scrolled or the process has stopped. The file is
# truncated at the start of each run; set GAMEPLAY_SERVER_LOG to write it elsewhere.
#
# The server runs under dotnet watch, so an edit to a source file is rebuilt and
# loaded while the run is up: a change the runtime can apply keeps the process and
# its session, and one it cannot restarts it rather than ending the watch. Set
# GAMEPLAY_HOT_RELOAD=0 to run the project once instead, which is what a run of the
# built code — or a session that must not be interrupted by an edit — wants.
#
# Usage:
#   scripts/run-gameplay-local.sh
#   GAMEPLAY_SERVER_PORT=9999 scripts/run-gameplay-local.sh
#   PI_HOST=miguel@192.168.1.20 scripts/run-gameplay-local.sh
#   PI_DATABASE_HOST=192.168.1.20 scripts/run-gameplay-local.sh
#   GAMEPLAY_LOG_LEVEL=Trace scripts/run-gameplay-local.sh
#   GAMEPLAY_HOT_RELOAD=0 scripts/run-gameplay-local.sh
#   GAMEPLAY_SERVER_ROTATION='CAP@Coppertown Conflict, TDM@Blood Bath' scripts/run-gameplay-local.sh
#
# The rotation and the round the run is staged at are meant to be edited in
# scripts/gameplay-local-overrides.conf, which this run reads when it exists, so a
# round can be tried without editing this file. Set GAMEPLAY_LOCAL_OVERRIDES to
# read another file instead.

# Run under bash even when the file is started with sh. The run needs bash arrays,
# process substitution and pipefail, and a POSIX shell rejects the heredoc inside
# the process substitution as a syntax error before it reaches it.
if [ -z "${BASH_VERSION:-}" ]; then
    exec bash "$0" "$@"
fi

set -euo pipefail

project_directory="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
pi_host="${PI_HOST:-miguel@raspberrypi.local}"
pi_database_host="${PI_DATABASE_HOST:-192.168.1.15}"
pi_database_port="${PI_DATABASE_PORT:-5432}"
gameplay_port="${GAMEPLAY_SERVER_PORT:-9999}"
log_file="${GAMEPLAY_SERVER_LOG:-${TMPDIR:-/tmp}/mgo2-gameplay-server-${gameplay_port}.log}"
override_file="${GAMEPLAY_LOCAL_OVERRIDES:-$project_directory/scripts/gameplay-local-overrides.conf}"

abort() {
    printf '%s\n' "$*" >&2
    exit 1
}

database_reachable() {
    (exec 3<>"/dev/tcp/$pi_database_host/$pi_database_port") 2>/dev/null
}

if ! [[ "$gameplay_port" =~ ^[0-9]+$ ]] || (( gameplay_port < 1 || gameplay_port > 65535 )); then
    abort "Invalid GAMEPLAY_SERVER_PORT: $gameplay_port"
fi

command -v dotnet >/dev/null 2>&1 || abort "The .NET SDK is required to run the gameplay server."
command -v python3 >/dev/null 2>&1 || abort "python3 is required to merge the ConfigMap settings into the run."
command -v ssh >/dev/null 2>&1 || abort "ssh is required to read the cluster settings from $pi_host."

if command -v lsof >/dev/null 2>&1; then
    lsof -nP -iUDP:"$gameplay_port" >/dev/null 2>&1 &&
        abort "UDP port $gameplay_port is already in use; stop that server or pick another port."
elif command -v ss >/dev/null 2>&1; then
    ss --udp --listening --numeric --no-header | grep -qE "[:.]${gameplay_port}[[:space:]]" &&
        abort "UDP port $gameplay_port is already in use; stop that server or pick another port."
fi

advertised_address="${ADVERTISED_ADDRESS:-}"
if [[ -z "$advertised_address" ]]; then
    if command -v ipconfig >/dev/null 2>&1; then
        for interface in en0 en1 en2; do
            advertised_address="$(ipconfig getifaddr "$interface" 2>/dev/null || true)"
            [[ -n "$advertised_address" ]] && break
        done
    else
        advertised_address="$(hostname -I 2>/dev/null | awk '{print $1}')"
    fi
fi
[[ -n "$advertised_address" ]] ||
    abort "Cannot determine this machine's LAN address; set ADVERTISED_ADDRESS."

remote_kubectl() {
    ssh -o BatchMode=yes -o ConnectTimeout=10 "$pi_host" "sudo -n kubectl $1"
}

settings_json="$(remote_kubectl "get configmap mgo2-appsettings --namespace mgo2 \
    --output 'jsonpath={.data.appsettings\.json}'")" ||
    abort "Cannot read mgo2-appsettings from the cluster on $pi_host."
database_connection_string="$(remote_kubectl "get secret mgo2-secrets --namespace mgo2 \
    --output 'jsonpath={.data.DATABASE_CONNECTION_STRING}'" | base64 --decode)" ||
    abort "Cannot read mgo2-secrets from the cluster on $pi_host."

[[ -n "$settings_json" ]] || abort "The mgo2-appsettings ConfigMap has no appsettings.json."
[[ -n "$database_connection_string" ]] ||
    abort "DATABASE_CONNECTION_STRING is missing from mgo2-secrets."

# The database is a container on the Pi's own network now, so the run dials it
# directly. The address is checked before the server starts, because the failure
# a run should report is "the database is not reachable at this address", not a
# connection timeout from inside a match.
database_reachable ||
    abort "Cannot reach the database at ${pi_database_host}:${pi_database_port}; check that the container is running and the port is published."
printf 'Postgres is reachable at %s:%s.\n' "$pi_database_host" "$pi_database_port"

export ADVERTISED_ADDRESS="$advertised_address"
export DEDICATED_ADVERTISED_ADDRESS="${DEDICATED_ADVERTISED_ADDRESS:-$advertised_address}"
export GAMEPLAY_SERVER_PORT="$gameplay_port"

# The log level is this run's own and not the cluster's. LOG_LEVEL is exported
# before the ConfigMap is merged, and the merge only fills names the environment
# has not set, so the level a pod logs at never reaches a local run. Debug is what
# a run is read at: what each service made of a payload, and the decisions between
# them. Trace adds the wire — every datagram in and out, with its hex.
export LOG_LEVEL="${GAMEPLAY_LOG_LEVEL:-Debug}"

export GAMEPLAY_SERVER_CHARACTER_NAME="${GAMEPLAY_SERVER_CHARACTER_NAME:-server-$gameplay_port}"
export GAMEPLAY_SERVER_GAME_NAME="${GAMEPLAY_SERVER_GAME_NAME:-server-$gameplay_port}"

# The local room is the bot room: bots on both sides, filling every seat the humans
# leave and giving one up when a human joins. No count is stated here, so the fill
# is the room's own size; a run that wants a smaller fill exports `BOT_COUNT`, and
# nothing in this script picks a number for it. The stage directory is the client's
# install, so navigation reads the stage the round is played on out of its own GEOM.
# A run that points the directory elsewhere gets navigation that says it has no
# data, rather than a route nothing measured.
export BOT_TEAM="${BOT_TEAM:-BOTH}"
export BOT_POPULATION_MODE="${BOT_POPULATION_MODE:-FILL}"
export BOT_POPULATION_INTERVAL_SECONDS="${BOT_POPULATION_INTERVAL_SECONDS:-5}"

# The rotation the room plays is read from the overrides file when there is one,
# so a rotation is tried by editing that file and never this one. What the file
# leaves out falls back to the run's own default: two rounds, TDM on Blood Bath,
# because a game is at least two rounds and a local run is played to watch a game
# and not the deployed nine.
if [[ -f "$override_file" ]]; then
    # shellcheck source=/dev/null
    . "$override_file"
    printf 'Read the round overrides from %s.\n' "$override_file"
fi

export GAMEPLAY_SERVER_ROTATION="${GAMEPLAY_SERVER_ROTATION:-TDM@Blood Bath, TDM@Blood Bath}"
export GAMEPLAY_SERVER_RULE_TIMERS="${GAMEPLAY_SERVER_RULE_TIMERS:-5,2,5,2,5,2,2,2,5,5,30,5,2,5,2,5,2}"
export GAMEPLAY_SERVER_FRIENDLY_FIRE="${GAMEPLAY_SERVER_FRIENDLY_FIRE:-true}"

export DATABASE_CONNECTION_STRING="$database_connection_string"
unset database_connection_string

printf 'Starting the gameplay server on UDP %s, advertising %s, playing %s, logging at %s.\n' \
    "$gameplay_port" "$advertised_address" \
    "$GAMEPLAY_SERVER_ROTATION" "$LOG_LEVEL"
printf 'Writing output to %s; press Control-C to stop the server.\n' "$log_file"

# The ConfigMap's settings become the environment, except where the environment
# already named one, and the connection string is pointed at the node's
# published database address rather than at the in-cluster service name. Each
# assignment is read back as a NUL-terminated pair so a value's spaces and
# quotes survive intact.
while IFS= read -r -d '' assignment; do
    export "$assignment"
done < <(python3 - "$settings_json" "$pi_database_host" "$pi_database_port" <<'PY'
import json
import os
import sys

settings = json.loads(sys.argv[1])
database_host = sys.argv[2]
database_port = sys.argv[3]
environment = os.environ.copy()

for name, value in settings.items():
    if value is not None:
        if isinstance(value, bool):
            value = str(value).lower()
        environment.setdefault(name, str(value))

connection = environment.get("DATABASE_CONNECTION_STRING", "")
if connection:
    pairs = []
    for pair in connection.split(";"):
        key, separator, _ = pair.partition("=")
        if separator and key.strip().lower() == "host":
            pair = "Host=" + database_host
        elif separator and key.strip().lower() == "port":
            pair = "Port=" + database_port
        if pair:
            pairs.append(pair)
    environment["DATABASE_CONNECTION_STRING"] = ";".join(pairs)

for name in sorted(environment):
    sys.stdout.write("%s=%s\0" % (name, environment[name]))
PY
)

cd "$project_directory"

# A rude edit — one the runtime cannot patch into the running process, such as a new
# method on a type it has already loaded — restarts the server instead of stopping
# the watch. That is what a local run wants: the console reaches the same room on its
# next datagram, where a stopped watch leaves it waiting on a port nothing answers.
export DOTNET_WATCH_RESTART_ON_RUDE_EDIT="${DOTNET_WATCH_RESTART_ON_RUDE_EDIT:-1}"

if [[ "${GAMEPLAY_HOT_RELOAD:-1}" == "0" ]]; then
    command_to_run=(
        dotnet run --project src/GameplayServer/Mgo2Server.GameplayServer.csproj --no-launch-profile
    )
    printf 'Running the built server once, with hot reload off.\n'
else
    command_to_run=(
        dotnet watch --project src/GameplayServer/Mgo2Server.GameplayServer.csproj run --no-launch-profile
    )
    printf 'Running under dotnet watch: save a source file to reload it, Control-C to stop.\n'
fi

set +e
"${command_to_run[@]}" 2>&1 |
    tee "$log_file"
server_status=${PIPESTATUS[0]}
set -e
exit "$server_status"
