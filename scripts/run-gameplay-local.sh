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
#     published port, because the database now runs outside the cluster;
#   * the HTTP API's coordination stream is dialled at
#     PI_DATABASE_HOST:PI_COORDINATION_PORT, the port the mgo2-http LoadBalancer
#     publishes, because the cluster's name for it resolves only inside the cluster.
#
# What a run *is* — its port, its log level, its rotation, its bots, the Pi it reads
# from — is not in this script. Every one of those is an option in
# scripts/gameplay-local.conf, which the run reads before it does anything
# else, and that file documents each one. Set GAMEPLAY_LOCAL_CONFIG to read
# another file instead. A value already in the environment wins over the file, so a
# setting is tried for one run without editing either; nothing the cluster says
# fills a name the file or the environment has set.
#
# Telemetry is the one setting that is not an option. A local run sends nothing to
# an OpenTelemetry collector: OTEL_ENABLED is exported as false below, before the
# ConfigMap is merged, because the cluster's appsettings turns the exporter on and a
# match on this machine has no business appearing in the deployed series.
#
# The output is written to a log file as it arrives, through tee, so the run can be
# read back after the terminal has scrolled or the process has stopped. The file is
# truncated at the start of each run, and GAMEPLAY_SERVER_LOG names it.
#
# The server runs under dotnet watch, so an edit to a source file is rebuilt and
# loaded while the run is up: a change the runtime can apply keeps the process and
# its session, and one it cannot restarts it rather than ending the watch.
# GAMEPLAY_HOT_RELOAD=0 runs the project once instead, which is what a run of the
# built code — or a session that must not be interrupted by an edit — wants.
#
# Usage:
#   scripts/run-gameplay-local.sh
#   GAMEPLAY_SERVER_PORT=9999 scripts/run-gameplay-local.sh
#   PI_HOST=miguel@192.168.1.20 scripts/run-gameplay-local.sh
#   GAMEPLAY_LOG_LEVEL=Trace scripts/run-gameplay-local.sh
#   GAMEPLAY_HOT_RELOAD=0 scripts/run-gameplay-local.sh
#   GAMEPLAY_SERVER_ROTATION='CAP@Coppertown Conflict, TDM@Blood Bath' scripts/run-gameplay-local.sh
#   GAMEPLAY_LOCAL_CONFIG=/tmp/run.conf scripts/run-gameplay-local.sh

# Run under bash even when the file is started with sh. The run needs bash arrays,
# process substitution and pipefail, and a POSIX shell rejects the heredoc inside
# the process substitution as a syntax error before it reaches it.
if [ -z "${BASH_VERSION:-}" ]; then
    exec bash "$0" "$@"
fi

set -euo pipefail

project_directory="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
config_file="${GAMEPLAY_LOCAL_CONFIG:-$project_directory/scripts/gameplay-local.conf}"

abort() {
    printf '%s\n' "$*" >&2
    exit 1
}

# The run's options are the file's, not this script's. The file is read before
# anything uses a setting, and it is not optional: a run with no options has no port
# to listen on. The names it has to carry are listed once here, so a line someone
# removed is reported by name instead of surfacing as an empty setting much later.
[[ -f "$config_file" ]] ||
    abort "No run options at $config_file; restore scripts/gameplay-local.conf or set GAMEPLAY_LOCAL_CONFIG to another file."
# shellcheck source=/dev/null
. "$config_file"
printf 'Read the run options from %s.\n' "$config_file"

run_option_names="PI_HOST PI_DATABASE_HOST PI_DATABASE_PORT PI_COORDINATION_PORT GAMEPLAY_SERVER_PORT GAMEPLAY_LOG_LEVEL GAMEPLAY_SERVER_CHARACTER_NAME GAMEPLAY_SERVER_GAME_NAME BOT_TEAM BOT_POPULATION_MODE BOT_POPULATION_INTERVAL_SECONDS GAMEPLAY_SERVER_ROTATION GAMEPLAY_SERVER_RULE_TIMERS GAMEPLAY_SERVER_FRIENDLY_FIRE GAMEPLAY_SERVER_LOG GAMEPLAY_HOT_RELOAD DOTNET_WATCH_RESTART_ON_RUDE_EDIT"
for option_name in $run_option_names; do
    [[ -n "${!option_name:-}" ]] ||
        abort "The run options in $config_file do not name $option_name."
done
unset run_option_names option_name

pi_host="$PI_HOST"
pi_database_host="$PI_DATABASE_HOST"
pi_database_port="$PI_DATABASE_PORT"
gameplay_port="$GAMEPLAY_SERVER_PORT"
log_file="$GAMEPLAY_SERVER_LOG"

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
    --output 'jsonpath={.data.appsettings\\.json}'")" ||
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

# The level the run logs at is its own and never the cluster's: LOG_LEVEL is
# exported before the ConfigMap is merged, and the merge only fills names the
# environment has not set. Debug is what a run is read at — what each service made
# of a payload, and the decisions between them — and Trace adds the wire, every
# datagram in and out with its hex.
export LOG_LEVEL="$GAMEPLAY_LOG_LEVEL"

# Telemetry is this run's own too, and it is always off. The cluster's appsettings
# turns the OTLP exporter on, and a local run would otherwise send its metrics and
# log events to the collector that cluster reaches, mixing one machine's match into
# the deployed series. Exported before the merge so the ConfigMap's value cannot
# fill it, and the survival run inherits it from here.
export OTEL_ENABLED=false

# The coordination stream is dialled at the node, not at the in-cluster service name
# the ConfigMap gives, which this machine cannot resolve. Exported before the merge
# so the ConfigMap's value cannot fill it; a value already in the environment wins.
export INTERNAL_GRPC_URL="${INTERNAL_GRPC_URL:-http://$pi_database_host:$PI_COORDINATION_PORT}"

# The room the run hosts, as the options file names it, exported here so the merge
# below cannot fill any of it from the cluster. The local room is the bot room: bots
# on both sides, filling every seat the humans leave and giving one up when a human
# joins. No count is stated in the file, so the fill is the room's own size; a run
# that wants a smaller fill exports `BOT_COUNT`, and nothing in this script picks a
# number for it.
export GAMEPLAY_SERVER_CHARACTER_NAME GAMEPLAY_SERVER_GAME_NAME
export BOT_TEAM BOT_POPULATION_MODE BOT_POPULATION_INTERVAL_SECONDS
export GAMEPLAY_SERVER_ROTATION GAMEPLAY_SERVER_RULE_TIMERS GAMEPLAY_SERVER_FRIENDLY_FIRE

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
export DOTNET_WATCH_RESTART_ON_RUDE_EDIT

if [[ "$GAMEPLAY_HOT_RELOAD" == "0" ]]; then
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
