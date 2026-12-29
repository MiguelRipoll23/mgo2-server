#!/usr/bin/env bash
#
# Downloads the launcher files we self-host (latest.txt and mgo.zip) from
# mgo2pc.com into src/Http/Static/files, sending the same request the SaveMGO
# launcher sends: a plain libcurl GET with its fixed PS3 User-Agent
# (docs/code-injection/code-injection-fingerprint.md).
#
# Both files are downloaded and checked before either hosted copy is replaced.
#
# Usage: scripts/download-launcher-files.sh

set -euo pipefail

BASE_URL="http://mgo2pc.com/files"
USER_AGENT="Mozilla/5.0 (PLAYSTATION 3; 1.00)"

repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
target_directory="$repository_root/src/Http/Static/files"
download_directory="$(mktemp -d)"
trap 'rm -rf "$download_directory"' EXIT

fail() {
  echo "error: $*" >&2
  exit 1
}

download() {
  curl --fail --silent --show-error --location \
    --retry 3 --connect-timeout 15 --max-time 300 \
    --user-agent "$USER_AGENT" --header "Accept: */*" \
    --output "$download_directory/$1" "$BASE_URL/$1" \
    || fail "could not download $BASE_URL/$1"
}

download latest.txt
download mgo.zip

# An error page served with status 200 must not replace a working file.
version="$(tr -d '\r\n' < "$download_directory/latest.txt")"
[[ "$version" =~ ^[0-9]+\.[0-9]+$ ]] || fail "latest.txt does not hold a version"
unzip -tq "$download_directory/mgo.zip" >/dev/null || fail "mgo.zip is not a valid archive"
unzip -p "$download_directory/mgo.zip" mgo.json | python3 -I -m json.tool >/dev/null \
  || fail "mgo.zip does not hold a valid mgo.json"

mkdir -p "$target_directory"
for name in latest.txt mgo.zip; do
  if cmp -s "$download_directory/$name" "$target_directory/$name"; then
    echo "$name: unchanged"
  else
    # cat keeps the hosted file's permissions; mktemp files are private.
    cat "$download_directory/$name" > "$target_directory/$name"
    echo "$name: updated"
  fi
done
echo "launcher version: $version"
