#!/usr/bin/env bash
set -euo pipefail

app=${1:?Pass the published FreeW executable}
state=$(mktemp -d)
trap 'rm -rf -- "$state"' EXIT
mkdir -m 700 "$state/runtime"
export XDG_CONFIG_HOME="$state/config" XDG_CACHE_HOME="$state/cache"
export XDG_DATA_HOME="$state/data" XDG_RUNTIME_DIR="$state/runtime"
export FREEW_DRAG_STATE="$state"
timeout 120 xvfb-run -a --server-args="-screen 0 1800x1000x24" dbus-run-session -- bash -c '
  set -e
  gdbus call --session --dest org.a11y.Bus --object-path /org/a11y/bus \
    --method org.freedesktop.DBus.Properties.Set org.a11y.Status IsEnabled "<true>" >/dev/null
  gdbus call --session --dest org.a11y.Bus --object-path /org/a11y/bus \
    --method org.freedesktop.DBus.Properties.Set org.a11y.Status ScreenReaderEnabled "<true>" >/dev/null
  exec /usr/bin/python3 "$1" "$2"
' _ "$(dirname "$0")/linux-drag-smoke.py" "$app"
