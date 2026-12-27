#!/usr/bin/env bash
set -euo pipefail

tmp=$(mktemp -d)
audio_pid=
speech_pid=
capture_pid=
cleanup() {
  result=$?
  if (( result != 0 )); then
    cat "$tmp/audio.log" "$tmp/speech.log" 2>/dev/null || true
  fi
  [[ -z "$speech_pid" ]] || kill "$speech_pid" 2>/dev/null || true
  [[ -z "$capture_pid" ]] || kill "$capture_pid" 2>/dev/null || true
  [[ -z "$audio_pid" ]] || kill "$audio_pid" 2>/dev/null || true
  wait 2>/dev/null || true
  rm -rf -- "$tmp"
}
trap cleanup EXIT

export XDG_RUNTIME_DIR="$tmp/runtime"
mkdir -m 700 "$XDG_RUNTIME_DIR"
export PULSE_SERVER="unix:$tmp/pulse.sock"
export SPEECHD_ADDRESS="unix_socket:$tmp/speech.sock"
pulseaudio -n --daemonize=no --exit-idle-time=-1 \
  --load="module-native-protocol-unix socket=$tmp/pulse.sock auth-anonymous=1" \
  --load="module-null-sink sink_name=freew" >"$tmp/audio.log" 2>&1 &
audio_pid=$!
for _ in {1..100}; do
  [[ ! -S "$tmp/pulse.sock" ]] || break
  sleep 0.1
done
[[ -S "$tmp/pulse.sock" ]]
speech-dispatcher -s -S "$tmp/speech.sock" -P "$tmp/speech.pid" -L "$tmp" -t 0 >"$tmp/speech.log" 2>&1 &
speech_pid=$!
for _ in {1..100}; do
  [[ ! -S "$tmp/speech.sock" ]] || break
  sleep 0.1
done
[[ -S "$tmp/speech.sock" ]]
parec --device=freew.monitor --format=s16le --rate=22050 --channels=1 --raw \
  >"$tmp/samples" 2>"$tmp/capture.log" &
capture_pid=$!
FREEW_TEST_SPEECH_DISPATCHER=1 dotnet test \
  freew/FreeW.App.Avalonia.Tests/FreeW.App.Avalonia.Tests.csproj \
  --configuration Release --no-build --filter FullyQualifiedName~LinuxSpeechDispatcherNativeTests
sleep 1
kill "$capture_pid"
wait "$capture_pid" || true
capture_pid=
# A successful SSIP reply alone does not prove that the output module produced audio.
od -An -td2 "$tmp/samples" | awk '{ for (i=1; i<=NF; i++) if ($i != 0) audible=1 } END { exit !audible }'
