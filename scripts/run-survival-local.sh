#!/usr/bin/env bash
#
# Runs a Survival host on this machine, in place of the deployed one, so a Survival
# match is played against the local build.
#
# The matchmaker leases a Survival match to a free host in the Survival Hosts lobby,
# and a host room with a password is not free (EventHostEligibilityUtils.IsFreeHost).
# So for as long as this run is up, the deployed host's room carries a password of
# its own and only the local room is left to lease:
#
#   * on start, the deployed room is given SURVIVAL_LOCK_PASSWORD;
#   * every SURVIVAL_LOCK_INTERVAL_SECONDS the lock is written again, because the
#     deployed host clears its own password when its pod restarts;
#   * on exit, the lock is cleared, and only that lock: a room the lobby has since
#     marked "assigned" for a match is left alone.
#
# The lock is deliberately not the lobby's own "assigned" value, so the lobby's
# unlock after a match never clears it. Set SURVIVAL_KEEP_LOCK=1 to leave it in
# place when the run stops; a later run, or scripts/run-survival-local.sh --unlock,
# clears it.
#
# Everything else is scripts/run-gameplay-local.sh: the cluster's settings, the
# database on the Pi, the log file and hot reload. This script only names the room
# the way the deployed Survival host does (deploy/gameplay/survival-host-deployment.yaml)
# and runs on its own port, so it can be up beside a local Free Battle run. The
# Free Battle overrides file is not read; set GAMEPLAY_LOCAL_OVERRIDES to read one.
#
# Usage:
#   scripts/run-survival-local.sh
#   GAMEPLAY_HOT_RELOAD=0 scripts/run-survival-local.sh
#   GAMEPLAY_SERVER_ROTATION='TDM@Blood Bath, TDM@Blood Bath' scripts/run-survival-local.sh
#   scripts/run-survival-local.sh --unlock

if [ -z "${BASH_VERSION:-}" ]; then
    exec bash "$0" "$@"
fi

set -euo pipefail

project_directory="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
pi_host="${PI_HOST:-miguel@raspberrypi.local}"
postgres_container="${POSTGRES_CONTAINER:-mgo2-postgres}"
deployed_lobby="${SURVIVAL_LOBBY_NAME:-Survival Hosts}"
deployed_host="${SURVIVAL_DEPLOYED_HOST:-server-60190}"
lock_password="${SURVIVAL_LOCK_PASSWORD:-local-testing}"
lock_interval="${SURVIVAL_LOCK_INTERVAL_SECONDS:-30}"

abort() {
    printf '%s\n' "$*" >&2
    exit 1
}

(( ${#lock_password} <= 15 )) || abort "SURVIVAL_LOCK_PASSWORD is longer than the 15 characters a room password holds."
[[ "$lock_password" != "assigned" ]] ||
    abort "SURVIVAL_LOCK_PASSWORD cannot be \"assigned\": that is the lobby's own lock, which it clears after a match."
[[ "$lock_password$deployed_lobby$deployed_host" != *"'"* ]] ||
    abort "The lock password, lobby and host names cannot contain a single quote."

# One statement against the database the deployed host uses, through the postgres
# container on the Pi, which carries its own credentials.
run_sql() {
    local statement="$1"
    printf '%s\n' "$statement" | ssh -o BatchMode=yes -o ConnectTimeout=10 "$pi_host" \
        "sudo -n docker exec -i $postgres_container sh -c 'psql -U \"\$POSTGRES_USER\" -d \"\$POSTGRES_DB\" -At -v ON_ERROR_STOP=1'"
}

deployed_room_filter="g.lobby_id = (select id from lobbies where name = '$deployed_lobby')
    and g.host_id = (select id from characters where name = '$deployed_host')"

lock_deployed_room() {
    run_sql "update games g set password = '$lock_password'
        where $deployed_room_filter and g.password = '' returning g.id;"
}

unlock_deployed_room() {
    run_sql "update games g set password = ''
        where $deployed_room_filter and g.password = '$lock_password' returning g.id;"
}

describe_deployed_room() {
    run_sql "select g.id || ' (' || g.name || '), password ' ||
            case when g.password = '' then 'none' else '\"' || g.password || '\"' end
        from games g where $deployed_room_filter;"
}

if [[ "${1:-}" == "--unlock" ]]; then
    unlock_deployed_room >/dev/null || abort "Cannot reach the database through $pi_host."
    printf 'Deployed Survival room: %s\n' "$(describe_deployed_room)"
    exit 0
fi

room="$(describe_deployed_room)" || abort "Cannot reach the database through $pi_host."
[[ -n "$room" ]] || abort "No room hosted by $deployed_host in the $deployed_lobby lobby; is the deployed host up?"

case "$room" in
    *'password "assigned"'*)
        abort "The deployed Survival room is leased to a match right now ($room); wait for it to end." ;;
esac

lock_deployed_room >/dev/null
printf 'Locked the deployed Survival room: %s\n' "$(describe_deployed_room)"

# The deployed pod clears its own password when it restarts, so the lock is written
# again while the run is up. The loop only fills an empty password, so it never
# overwrites the lobby's "assigned" or anything else.
(
    while sleep "$lock_interval"; do
        lock_deployed_room >/dev/null 2>&1 || true
    done
) &
relock_process=$!

release_lock() {
    kill "$relock_process" 2>/dev/null || true
    if [[ "${SURVIVAL_KEEP_LOCK:-0}" == "1" ]]; then
        printf 'Left the deployed Survival room locked; run %s --unlock to clear it.\n' "$0"
        return
    fi
    if unlock_deployed_room >/dev/null 2>&1; then
        printf 'Unlocked the deployed Survival room: %s\n' "$(describe_deployed_room 2>/dev/null || echo unknown)"
    else
        printf 'Could not unlock the deployed Survival room; run %s --unlock.\n' "$0" >&2
    fi
}
trap release_lock EXIT
trap 'exit 130' INT TERM

# The room as the deployed Survival host names it: the Survival Hosts lobby, which
# is what makes the room a Survival host, its rotation, friendly fire, and the zero
# peer id the Survival join expects in the handshake reply.
export GAMEPLAY_SERVER_PORT="${GAMEPLAY_SERVER_PORT:-9998}"
export GAMEPLAY_SERVER_LOBBY_NAME="$deployed_lobby"
export GAMEPLAY_SERVER_GAME_NAME="${GAMEPLAY_SERVER_GAME_NAME:-Survival Local}"
export GAMEPLAY_SERVER_HANDSHAKE_PEER_ID="${GAMEPLAY_SERVER_HANDSHAKE_PEER_ID:-0}"
export GAMEPLAY_SERVER_FRIENDLY_FIRE="${GAMEPLAY_SERVER_FRIENDLY_FIRE:-true}"
export GAMEPLAY_SERVER_ROTATION="${GAMEPLAY_SERVER_ROTATION:-TDM@Midtown Maelstrom:DREBIN, TDM@Gronznyj Grad:DREBIN, TDM@Coppertown Conflict:DREBIN, TDM@Ambush Alley:DREBIN, TDM@Blood Bath:DREBIN, TDM@Urban Ultimatum:DREBIN, TDM@Virtuous Vista:DREBIN, TDM@Forest Firefight:DREBIN, TDM@Hazard House:DREBIN}"
export GAMEPLAY_LOCAL_OVERRIDES="${GAMEPLAY_LOCAL_OVERRIDES:-/dev/null/none}"
export GAMEPLAY_SERVER_LOG="${GAMEPLAY_SERVER_LOG:-${TMPDIR:-/tmp}/mgo2-survival-server-${GAMEPLAY_SERVER_PORT}.log}"

set +e
"$project_directory/scripts/run-gameplay-local.sh"
server_status=$?
set -e
exit "$server_status"
