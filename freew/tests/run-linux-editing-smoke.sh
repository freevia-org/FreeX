#!/usr/bin/env bash
set -euo pipefail

app=${1:?Pass the published FreeW executable}
if [[ ${2:-} != --session ]]; then
  state=$(mktemp -d)
  trap 'rm -rf -- "$state"' EXIT
  mkdir -m 700 "$state/runtime"
  export XDG_CONFIG_HOME="$state/config" XDG_CACHE_HOME="$state/cache"
  export XDG_DATA_HOME="$state/data" XDG_RUNTIME_DIR="$state/runtime"
  export FREEW_EDIT_STATE="$state"
  timeout 120 xvfb-run -a dbus-run-session -- bash "$0" "$app" --session
  exit
fi

: "${DISPLAY:?An isolated display is required}"
: "${FREEW_EDIT_STATE:?An isolated state directory is required}"
app_pid=
cleanup() {
  status=$?
  if (( status != 0 )); then cat "$FREEW_EDIT_STATE/app.log" >&2 || true; fi
  [[ -z "$app_pid" ]] || kill "$app_pid" 2>/dev/null || true
  [[ -z "$app_pid" ]] || wait "$app_pid" 2>/dev/null || true
}
trap cleanup EXIT

check_document() {
  python3 -c '
import sys, zipfile, xml.etree.ElementTree as ET
with zipfile.ZipFile(sys.argv[1]) as archive:
    root = ET.fromstring(archive.read("word/document.xml"))
ns = {"w": "http://schemas.openxmlformats.org/wordprocessingml/2006/main"}
paragraphs = ["".join(t.text or "" for t in p.findall(".//w:t", ns))
              for p in root.findall("./w:body/w:p", ns)]
if paragraphs != sys.argv[2:]:
    raise SystemExit("Unexpected paragraphs: " + repr(paragraphs))
' "$FREEW_EDIT_STATE/probe.docx" "$@" 2>/dev/null
}

wait_document() {
  for _ in {1..100}; do
    if check_document "$@"; then return; fi
    sleep 0.2
  done
  echo "Saved DOCX did not contain expected paragraphs: $*" >&2
  if [[ -f "$FREEW_EDIT_STATE/probe.docx" ]]; then
    unzip -p "$FREEW_EDIT_STATE/probe.docx" word/document.xml >&2 || true
  else
    echo 'No DOCX was saved' >&2
  fi
  return 1
}

focus_window() {
  local window
  window=$(timeout 30 xdotool search --sync --onlyvisible --name 'FreeW' | head -n 1)
  xdotool windowfocus --sync "$window"
  xdotool mousemove --window "$window" 400 400 click 1
}

"$app" >"$FREEW_EDIT_STATE/app.log" 2>&1 &
app_pid=$!
focus_window
xdotool key --clearmodifiers ctrl+a
xdotool type --clearmodifiers --delay 80 Alpha
xdotool key Return
xdotool type --clearmodifiers --delay 80 Beta
xdotool key --clearmodifiers ctrl+s
dialog=$(timeout 30 xdotool search --sync --onlyvisible --name 'Save document' | head -n 1)
xdotool windowfocus --sync "$dialog"
xdotool key --clearmodifiers ctrl+a
xdotool type --clearmodifiers --delay 10 "$FREEW_EDIT_STATE/probe.docx"
xdotool key Return
wait_document Alpha Beta

kill "$app_pid"
wait "$app_pid" 2>/dev/null || true
app_pid=
"$app" "$FREEW_EDIT_STATE/probe.docx" >>"$FREEW_EDIT_STATE/app.log" 2>&1 &
app_pid=$!
focus_window
xdotool key --clearmodifiers ctrl+Home shift+End
xdotool type --clearmodifiers --delay 80 Gamma
xdotool key --clearmodifiers ctrl+s
wait_document Gamma Beta
xdotool key --clearmodifiers ctrl+z
xdotool key --clearmodifiers ctrl+s
wait_document Alpha Beta
xdotool key --clearmodifiers ctrl+y
xdotool key --clearmodifiers ctrl+s
wait_document Gamma Beta
xdotool key --clearmodifiers ctrl+Home shift+End ctrl+b
xdotool key --clearmodifiers ctrl+c
sleep 1
xdotool key --clearmodifiers ctrl+End Return
xdotool key --clearmodifiers ctrl+v
sleep 1
xdotool key --clearmodifiers ctrl+s
wait_document Gamma Beta Gamma

# Cut and paste must use the native clipboard without losing source formatting.
xdotool key --clearmodifiers shift+Home ctrl+x
sleep 1
xdotool key --clearmodifiers ctrl+s
wait_document Gamma Beta ''
xdotool key --clearmodifiers ctrl+v
sleep 1
xdotool key --clearmodifiers ctrl+s
wait_document Gamma Beta Gamma
python3 -c '
import sys, zipfile, xml.etree.ElementTree as ET
with zipfile.ZipFile(sys.argv[1]) as package:
    root = ET.fromstring(package.read("word/document.xml"))
ns = {"w": "http://schemas.openxmlformats.org/wordprocessingml/2006/main"}
paragraphs = root.findall("./w:body/w:p", ns)
for index in (0, 2):
    runs = paragraphs[index].findall("w:r", ns)
    if not any("".join(t.text or "" for t in run.findall("w:t", ns)) == "Gamma"
               and run.find("w:rPr/w:b", ns) is not None
               and run.find("w:rPr/w:b", ns).get("{http://schemas.openxmlformats.org/wordprocessingml/2006/main}val") not in ("0", "false", "off")
               for run in runs):
        raise SystemExit(f"Pasted bold text missing in paragraph {index}: {ET.tostring(paragraphs[index])!r}")
' "$FREEW_EDIT_STATE/probe.docx"
echo 'freew_native_editing_smoke=passed'
