#!/usr/bin/env bash
# Waits until deploy/postgres pins a migration image that carries every migration
# the given commit was built with, so that a server is never rolled out ahead of
# its schema. It returns at once when the commit brings no new migration, which is
# nearly always.
#
# It fails when the pin does not arrive in time, because the postgres pipeline
# failed or was cancelled. The server then keeps its old pin, and its next push is
# compared against that one, so nothing is lost.
#
# Usage: wait-for-migration-pin.sh <commit> [timeout in seconds]
set -euo pipefail

commit="$1"
timeout="${2:-900}"
migrations="src/Shared/Persistence/Migrations"
job="deploy/postgres/migrate-job.yaml"

needed="$(git log -1 --format=%H "$commit" -- "$migrations")"

if [ -z "$needed" ]; then
  echo "$commit carries no migrations."
  exit 0
fi

while true; do
  git fetch --quiet origin main
  pinned="$(git show "FETCH_HEAD:$job" | sed -n 's|^ *image: .*/mgo2-migrate:\(.*\)$|\1|p' | head -n 1)"

  if git merge-base --is-ancestor "$needed" "${pinned:-none}" 2>/dev/null; then
    echo "The pinned migration image $pinned carries the migrations of $needed."
    exit 0
  fi

  if [ "$SECONDS" -ge "$timeout" ]; then
    echo "::error::The migrations of $needed were not pinned within ${timeout}s; check the Migration bundle workflow."
    exit 1
  fi

  echo "Waiting for the migrations of $needed; $pinned is pinned."
  sleep 10
done
