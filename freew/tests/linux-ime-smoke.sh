#!/usr/bin/env bash
# Run inside an isolated display and session bus:
# xvfb-run -a dbus-run-session -- bash freew/tests/linux-ime-smoke.sh /path/to/FreeW
set -euo pipefail

app=${1:?Pass the published FreeW executable}
: "${DISPLAY:?An isolated X display is required}"
: "${DBUS_SESSION_BUS_ADDRESS:?An isolated session bus is required}"
tmp=$(mktemp -d)
app_pid=
ibus_pid=
cleanup() {
  status=$?
  if (( status != 0 )); then
    cat "$tmp/app.log" "$tmp/ibus.log" "$tmp/engine.log" 2>/dev/null || true
  fi
  [[ -z "$app_pid" ]] || kill "$app_pid" 2>/dev/null || true
  [[ -z "$ibus_pid" ]] || kill "$ibus_pid" 2>/dev/null || true
  wait 2>/dev/null || true
  rm -rf -- "$tmp"
}
trap cleanup EXIT

export XMODIFIERS=@im=ibus GTK_IM_MODULE=ibus LC_ALL=C.UTF-8
# A focused XIM client otherwise starts with input disabled by default. This session
# has its own XDG config and bus, so the setting cannot affect the user's desktop.
gsettings set org.freedesktop.ibus.general enable-by-default true
[[ $(gsettings get org.freedesktop.ibus.general enable-by-default) == true ]]
ibus-daemon --single --xim >"$tmp/ibus.log" 2>&1 &
ibus_pid=$!
ready=false
for _ in {1..50}; do
  ibus engine m17n:hi:itrans >"$tmp/engine.log" 2>&1 || true
  if [[ $(ibus engine 2>/dev/null || true) == m17n:hi:itrans ]]; then ready=true; break; fi
  sleep 0.2
done
[[ "$ready" == true ]] || { echo 'IBus transliteration engine unavailable'; ibus address; ibus list-engine | grep m17n:hi || true; ibus engine || true; exit 1; }

# The D-Bus engine can be ready before ibus-x11 registers its XIM selection.
ready=false
for _ in {1..100}; do
  if xprop -root XIM_SERVERS 2>/dev/null | grep -q '@server=ibus'; then ready=true; break; fi
  sleep 0.1
done
[[ "$ready" == true ]] || { echo 'IBus XIM server did not register'; exit 1; }

"$app" >"$tmp/app.log" 2>&1 &
app_pid=$!
window=$(timeout 30 xdotool search --sync --onlyvisible --name 'FreeW' | head -n 1)
xdotool windowfocus --sync "$window"
# Window visibility precedes editor creation on slower hosts. Focus the actual
# document peer rather than clicking a coordinate that may still be ribbon chrome.
python3 - <<'PY'
import time
import pyatspi

def descendants(root):
    pending = [root]
    for _ in range(10000):
        if not pending:
            break
        node = pending.pop()
        try:
            yield node
            pending.extend(node.getChildAtIndex(i) for i in range(node.childCount))
        except Exception:
            continue

deadline = time.monotonic() + 30
while time.monotonic() < deadline:
    for node in descendants(pyatspi.Registry.getDesktop(0)):
        try:
            if node.name == 'Document editor' and node.queryComponent().grabFocus():
                if node.getState().contains(pyatspi.STATE_FOCUSED):
                    break
        except Exception:
            continue
    else:
        time.sleep(0.2)
        continue
    break
else:
    raise SystemExit('Could not focus the document editor through AT-SPI')
PY
xdotool key --clearmodifiers ctrl+a
sleep 1
ibus engine m17n:hi:itrans || true
sleep 1
[[ $(ibus engine 2>/dev/null || true) == m17n:hi:itrans ]] || { echo 'IBus engine lost after editor focus'; exit 1; }
# XIM clients can start with input mode either enabled or disabled. Exercise both
# states and require a transliterated commit from at least one in the saved file.
xdotool type --clearmodifiers --delay 180 namaste
xdotool key space
sleep 1
xdotool key --clearmodifiers ctrl+space
sleep 1
xdotool type --clearmodifiers --delay 180 namaste
xdotool key space
sleep 1
ibus engine xkb:us::eng || true
xdotool key --clearmodifiers ctrl+s
dialog=$(timeout 30 xdotool search --sync --onlyvisible --name 'Save document' | head -n 1)
xdotool windowfocus --sync "$dialog"
xdotool key --clearmodifiers ctrl+a
xdotool type --clearmodifiers --delay 10 "$tmp/probe.docx"
xdotool key Return
for _ in {1..100}; do
  [[ ! -s "$tmp/probe.docx" ]] || break
  sleep 0.2
done
unzip -p "$tmp/probe.docx" word/document.xml >"$tmp/document.xml"
grep -Fq $'\u0928\u092e\u0938\u094d\u0924\u0947' "$tmp/document.xml" || {
  echo 'Expected IBus commit missing from saved document'; head -c 1500 "$tmp/document.xml"; exit 1;
}
echo 'freew_native_ibus_smoke=passed'
