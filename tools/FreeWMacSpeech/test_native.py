"""Quiet integration checks against the actual native speech helper (per-utterance volume zero)."""
import argparse
import hashlib
import json
from pathlib import Path
import queue
import signal
import subprocess
import threading
import time


class Child:
    def __init__(self, command):
        self.process = subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                        stderr=subprocess.PIPE, start_new_session=True)
        self.events = []
        self.pending = queue.Queue()
        self.reader = threading.Thread(target=self.read, daemon=True)
        self.reader.start()

    def read(self):
        for line in self.process.stdout:
            try:
                event = json.loads(line)
            except ValueError:
                event = {"event": "invalid-output", "line": line.decode(errors="replace")}
            self.events.append(event)
            self.pending.put(event)

    def input(self, payload):
        self.process.stdin.write(payload)
        self.process.stdin.close()

    def event(self, name, timeout=10):
        end = time.monotonic() + timeout
        while time.monotonic() < end:
            try:
                event = self.pending.get(timeout=max(.01, end - time.monotonic()))
            except queue.Empty:
                break
            if event["event"] == name:
                return event
        raise AssertionError((name, self.events, self.process.poll()))

    def finish(self, expected):
        assert self.process.wait(timeout=15) == expected, self.events
        self.reader.join(timeout=2)
        assert not self.reader.is_alive()
        assert not any(e["event"] == "invalid-output" for e in self.events), self.events
        self.process.stdout.close()
        self.process.stderr.close()

    def close(self):
        if self.process.poll() is None:
            self.process.terminate()  # Only this exact owned helper; never an image-wide kill.
            if self.process.stdin and not self.process.stdin.closed:
                self.process.stdin.close()
            try:
                self.process.wait(timeout=3)
            except subprocess.TimeoutExpired:
                self.process.kill()
                self.process.wait(timeout=3)
        self.reader.join(timeout=2)
        for stream in (self.process.stdout, self.process.stderr):
            if not stream.closed:
                stream.close()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--helper", type=Path, required=True)
    parser.add_argument("--evidence", type=Path, required=True)
    options = parser.parse_args()
    helper = str(options.helper.resolve())
    observations = []

    def check(name, arguments, action):
        child = Child([helper, *arguments])
        try:
            action(child)
            observations.append({"name": name, "result": "passed", "events": child.events,
                                 "exitCode": child.process.returncode})
        except BaseException:
            observations.append({"name": name, "result": "failed", "events": child.events})
            raise
        finally:
            child.close()
            options.evidence.parent.mkdir(parents=True, exist_ok=True)
            options.evidence.write_text(json.dumps(observations, ensure_ascii=False, indent=2) + "\n")

    def voices(child):
        event = child.event("voices")
        assert event["voices"], event
        assert all(v["identifier"] and v["name"] and v["language"] for v in event["voices"])
        child.finish(0)
    check("installed-voice-metadata", ["--list-voices"], voices)
    listed = observations[0]["events"][0]["voices"]
    voice = next((v["identifier"] for v in listed if v["language"] == "en-US"), listed[0]["identifier"])

    for text in ["Plain literal paragraph", "-v?", "--help", "Καλημέρα — café\nsecond \"quoted\" line \\ end."]:
        def literal(child, text=text):
            payload = text.encode()
            child.input(payload)
            child.event("completed")
            child.finish(0)
            assert [e["event"] for e in child.events].count("completed") == 1, child.events
            started = next(e for e in child.events if e["event"] == "started")
            assert started["textSHA256"] == hashlib.sha256(payload).hexdigest(), started
            assert started["utf16Length"] == len(text.encode("utf-16-le")) // 2, started
            assert started["volume"] == 0 and abs(started["rate"] - .75) < .001, started
            assert started["voice"] == voice, started
            ranges = [e for e in child.events if e["event"] == "range"]
            assert ranges, child.events
            units = [int.from_bytes(text.encode("utf-16-le")[i:i + 2], "little")
                     for i in range(0, len(text.encode("utf-16-le")), 2)]
            def splits_pair(offset):
                return (0 < offset < len(units) and 0xD800 <= units[offset - 1] <= 0xDBFF
                        and 0xDC00 <= units[offset] <= 0xDFFF)
            previous = 0
            for event in ranges:
                assert set(event) == {"event", "sequence", "start", "length"}, event
                assert all(isinstance(event[key], int) and not isinstance(event[key], bool)
                           for key in ("sequence", "start", "length")), event
                assert event["sequence"] > previous, event
                previous = event["sequence"]
                start, length = event["start"], event["length"]
                assert 0 <= start <= len(units) and 0 < length <= len(units) - start, event
                assert not splits_pair(start) and not splits_pair(start + length), event
            completed = next(i for i, event in enumerate(child.events) if event["event"] == "completed")
            assert not any(event["event"] == "range" for event in child.events[completed + 1:]), child.events
        check("literal-" + hashlib.sha256(text.encode()).hexdigest()[:8],
              ["--volume", "0", "--rate", ".75", "--voice", voice], literal)

    def lifecycle(child):
        child.input(("A long paragraph checks native pause and resume. " * 20).encode())
        child.event("started")
        child.process.send_signal(signal.SIGUSR1)
        assert child.event("paused")["nativePaused"]
        time.sleep(.2)
        assert not any(e["event"] == "completed" for e in child.events)
        child.process.send_signal(signal.SIGUSR2)
        assert not child.event("resumed")["nativePaused"]
        child.process.terminate()
        child.event("cancelled")
        child.finish(143)
        assert not any(e["event"] == "completed" for e in child.events)
    check("native-pause-resume-stop", ["--volume", "0", "--voice", voice], lifecycle)

    def early_stop(child):
        child.event("ready")
        child.process.terminate()
        child.input(b"Must not speak after cancellation")
        child.event("cancelled")
        child.finish(143)
        assert not any(e["event"] in ("started", "completed") for e in child.events)
    check("stop-before-enqueue", ["--volume", "0"], early_stop)

    def invalid(child):
        child.event("error")
        child.finish(2)
        assert not any(e["event"] == "started" for e in child.events)
    check("invalid-rate-is-rejected", ["--rate", "nan", "--volume", "0"], invalid)
    print(json.dumps({"passed": len(observations), "failed": 0}))


if __name__ == "__main__":
    main()
