#!/usr/bin/env bash
# Give each native input smoke its own desktop state and session bus.
set -euo pipefail

app=${1:?Pass the published FreeW executable}
state=$(mktemp -d)
trap 'rm -rf -- "$state"' EXIT
mkdir -m 700 "$state/runtime"
export XDG_CONFIG_HOME="$state/config"
export XDG_CACHE_HOME="$state/cache"
export XDG_DATA_HOME="$state/data"
export XDG_RUNTIME_DIR="$state/runtime"
timeout 120 xvfb-run -a dbus-run-session -- bash "$(dirname "$0")/linux-ime-smoke.sh" "$app"
