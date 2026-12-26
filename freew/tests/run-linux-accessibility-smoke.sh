#!/usr/bin/env bash
set -euo pipefail

app=${1:?Pass the published FreeW executable}
if [[ ${2:-} != --session ]]; then
  state=$(mktemp -d)
  trap 'rm -rf -- "$state"' EXIT
  mkdir -m 700 "$state/runtime"
  export XDG_CONFIG_HOME="$state/config" XDG_CACHE_HOME="$state/cache"
  export XDG_DATA_HOME="$state/data" XDG_RUNTIME_DIR="$state/runtime"
  export FREEW_ATSPI_STATE="$state"
  timeout 90 xvfb-run -a dbus-run-session -- bash "$0" "$app" --session
  exit
fi

: "${DISPLAY:?An isolated display is required}"
: "${DBUS_SESSION_BUS_ADDRESS:?An isolated session bus is required}"
gdbus call --session --dest org.a11y.Bus --object-path /org/a11y/bus \
  --method org.freedesktop.DBus.Properties.Set org.a11y.Status IsEnabled '<true>' >/dev/null
gdbus call --session --dest org.a11y.Bus --object-path /org/a11y/bus \
  --method org.freedesktop.DBus.Properties.Set org.a11y.Status ScreenReaderEnabled '<true>' >/dev/null
/usr/bin/python3 "$(dirname "$0")/linux-accessibility-smoke.py" --fixture "$FREEW_ATSPI_STATE/nested.docx"
"$app" "$FREEW_ATSPI_STATE/nested.docx" >"$FREEW_ATSPI_STATE/app.log" 2>&1 &
app_pid=$!
cleanup() {
  status=$?
  if (( status != 0 )); then cat "$FREEW_ATSPI_STATE/app.log" >&2; fi
  kill "$app_pid" 2>/dev/null || true
  wait "$app_pid" 2>/dev/null || true
}
trap cleanup EXIT
/usr/bin/python3 "$(dirname "$0")/linux-accessibility-smoke.py"
