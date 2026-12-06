# macOS speech helper

This AVSpeechSynthesizer helper is the native component for voice, rate, volume,
pause, resume and cancellation. macOS app builds copy it to the app's output and
publish folders. Voice/reading-speed UI integration is still pending.

Build using the installed Apple SDK, with explicit output and scratch locations:

```sh
python3 tools/FreeWMacSpeech/build.py --output "$OUTPUT/FreeWMacSpeech" --scratch-root "$SCRATCH"
python3 tools/FreeWMacSpeech/test_native.py --helper "$OUTPUT/FreeWMacSpeech" --evidence "$OUTPUT/native-speech-tests.json"
```

The helper targets macOS 12 or later. Pass `--arch arm64` or `--arch x86_64` when
cross-publishing; ordinary builds use the host architecture.

Run heavy work through `tools/Invoke-Throttled.ps1`. The integration checks use
per-utterance volume zero. They never alter system volume or request microphone,
speech recognition, or Personal Voice authorization.

The host writes the exact UTF-8 document segment to standard input and closes
input. Document text is never a command-line argument. Options are separate:

- `--voice <installed identifier>` selects a voice returned by `--list-voices`.
- `--rate <0..1>` uses AVSpeechUtterance's native rate range; omitted uses Apple's default.
- `--volume <0..1>` changes only the current utterance; omitted uses volume one.

Standard output contains one JSON event per line. `ready` confirms protocol version
one and installed signal handlers. `started` reports the actual native utterance's
voice, rate, volume, UTF-16 length and SHA-256 of its UTF-8 text. It never echoes the
document. `paused` and `resumed` originate from native delegate callbacks and include
the native paused state.

The additive `range` event reports a unit about to be spoken, generally a word:
`{"event":"range","sequence":1,"start":0,"length":5}`. The positive sequence is
local to this helper utterance; start and length address its exact input string in
zero-based UTF-16 code units. Events carry no substring or source path, and are not
finished-audio positions. Older callers can ignore them. The managed adapter
validates bounds and surrogate boundaries, coalesces delayed visual progress to
the latest pending range, and rejects paused, cancelled, terminal or stale reports.

After `ready`, SIGUSR1 requests pause and SIGUSR2 requests resume. Requests made
before speech starts are carried into its start event. SIGTERM/SIGINT stop native
speech and exit 143; the caller must close input if it has not done so already.
Only `didFinishSpeechUtterance` emits natural `completed`, exactly once. Native
initial `isSpeaking == false` is not completion. Cancellation emits `cancelled`
and must not complete the segment. Empty input completes without speaking.

The managed adapter serializes pause/resume signals against native delegate
acknowledgements. A new requested state replaces the desired state while a previous
transition is in flight, then is applied after that transition's acknowledgement.

The caller owns and reaps this exact child, waits for graceful native cancellation,
and uses a bounded exact-PID kill only if cancellation fails. No process-wide or
voice-service termination is needed. Invalid options/voice/input emit `error` and
exit 2. Installed voice metadata excludes Personal Voice entries.
