"""Bounded runner for a separately compiled Apple NSTextView reference. No compiler/SDK logic."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import resource
import shutil
import signal
import subprocess
import tempfile
from datetime import datetime, timezone

CASES = (
    "initial-mark-unspecified", "repeated-mark-utf16-selection",
    "explicit-replacement-unmarked", "explicit-replacement-existing-mark",
    "insert-explicit-replacement", "final-insert-after-mark", "unmark-accept-and-repeat",
    "context-discard-observation", "receiver-reset-then-discard", "substring-actual-range",
)
PROTOCOL = "ime-reference-v1"
INSERT_REBASE_CASES = (
    "insert-before-shorter", "insert-before-longer",
    "insert-overlap-left-shorter", "insert-overlap-left-longer",
    "insert-selection-shorter", "insert-selection-longer",
    "insert-after-shorter", "insert-after-longer",
)
ACTIVE_MARK_INSERT_CASES = (
    "marked-insert-before-shorter", "marked-insert-before-longer",
    "marked-insert-overlap-left-shorter", "marked-insert-overlap-left-longer",
    "marked-insert-exact-mark-shorter", "marked-insert-exact-mark-longer",
    "marked-insert-after-shorter", "marked-insert-after-longer",
)
CASE_SETS = {"legacy": (PROTOCOL, CASES),
             "insert-rebase-v1": ("ime-insert-rebase-v1", INSERT_REBASE_CASES),
             "active-mark-insert-v1": ("ime-active-mark-insert-v1", ACTIVE_MARK_INSERT_CASES)}


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def validate_protocol(text, exit_code, case_set="legacy"):
    protocol, cases = CASE_SETS[case_set]
    rows = [json.loads(line) for line in text.splitlines() if line.strip()]
    if any(not isinstance(row, dict) for row in rows):
        raise ValueError("Non-object protocol row")
    metadata = [r for r in rows if r.get("kind") == "metadata"]
    summary = [r for r in rows if r.get("kind") == "summary"]
    observations = [r for r in rows if r.get("kind") == "observation"]
    results = [r for r in rows if r.get("kind") == "result"]
    if len(metadata) != 1 or len(summary) != 1 or len(rows) != 2 + 2 * len(cases):
        raise ValueError("Incomplete/unexpected native protocol inventory")
    if metadata[0].get("protocol") != protocol or metadata[0].get("reference") != "NSTextView":
        raise ValueError("Unexpected reference/protocol")
    if any(metadata[0].get(k) is not False for k in ("windowCreated", "screenObserved", "physicalIme")):
        raise ValueError("Unexpected scope claim")
    if [r.get("case") for r in observations] != list(cases) or [r.get("case") for r in results] != list(cases):
        raise ValueError("Missing/duplicate/reordered reference cases")
    if [r.get("kind") for r in rows] != ["metadata"] + [k for _ in cases for k in ("observation", "result")] + ["summary"]:
        raise ValueError("Observations must precede their result assertions")
    for result in results:
        checks = result.get("checks")
        if not isinstance(checks, list) or not checks or any(type(c.get("passed")) is not bool for c in checks):
            raise ValueError("Malformed invariant result")
        if result.get("passed") is not all(c["passed"] for c in checks):
            raise ValueError("Inconsistent invariant verdict")
        if type(result.get("observedRangeRejection")) is not bool:
            raise ValueError("Malformed range-rejection observation")
        observation = next(r for r in observations if r["case"] == result["case"])
        data = observation["data"]
        for tag in ("rangeProbeStarted", "rangeProbeCompleted"):
            if tag in data and type(data[tag]) is not bool:
                raise ValueError("Malformed range-probe observation tag")
        expected_rejection = (result["case"] in ("explicit-replacement-unmarked", "explicit-replacement-existing-mark")
                              and data.get("exception") == "NSRangeException"
                              and data.get("rangeProbeStarted") is True
                              and data.get("rangeProbeCompleted") is not True)
        if result["observedRangeRejection"] is not expected_rejection:
            raise ValueError("Range-rejection verdict disagrees with exact selector observation")
    failed = sum(not r["passed"] for r in results)
    rejected = sum(bool(r.get("observedRangeRejection")) for r in results)
    if summary[0].get("protocol") != protocol or summary[0].get("cases") != len(cases) or summary[0].get("failed") != failed or summary[0].get("observedRangeRejections") != rejected:
        raise ValueError("Inconsistent summary")
    if exit_code != (1 if failed else 0):
        raise ValueError("Native exit does not agree with invariant summary")
    return {"protocolComplete": True, "cases": len(cases), "invariantFailures": failed,
            "observedRangeRejections": rejected, "results": results,
            "qualification": "Reference observations/invariants only, not FreeW, physical IME or screen proof."}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--execute", action="store_true", help="Use only after an explicit reviewed execution grant")
    parser.add_argument("--case-set", choices=tuple(CASE_SETS), default="legacy")
    parser.add_argument("--binary", type=Path, required=True)
    parser.add_argument("--binary-sha256", required=True)
    parser.add_argument("--source-sha256", required=True)
    parser.add_argument("--external-root", type=Path, required=True)
    parser.add_argument("--scratch-root", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True, help="New owned evidence directory; parent must exist")
    parser.add_argument("--timeout-seconds", type=int, default=60)
    args = parser.parse_args()
    if not args.execute:
        raise SystemExit("HELD: source preparation is not execution authorization")
    if not 1 <= args.timeout_seconds <= 120:
        raise SystemExit("Probe bound must be1..120seconds")
    external = args.external_root.resolve(strict=True)
    binary = args.binary.resolve(strict=True)
    scratch_root = args.scratch_root.resolve(strict=True)
    output = args.output.absolute()
    source = Path(__file__).with_name("ImeCompositionReferenceTests.mm").resolve(strict=True)
    for item in (binary, scratch_root, output.parent.resolve(strict=True), source):
        if not item.is_relative_to(external):
            raise SystemExit("Inputs/outputs/scratch must stay within the caller's external root")
    if args.binary.is_symlink() or not binary.is_file() or sha(binary) != args.binary_sha256 or sha(source) != args.source_sha256:
        raise SystemExit("Source/executable pins differ")
    if output.exists() or output.is_symlink():
        raise SystemExit("Existing output cannot be overwritten/adopted")
    output.mkdir()
    executable = output / "reference-executable"
    shutil.copy2(binary, executable)
    shutil.copyfile(source, output / source.name)
    if sha(executable) != args.binary_sha256:
        raise SystemExit("Retained executable pin differs")
    receipt = {"startedUtc": datetime.now(timezone.utc).isoformat(), "sourceSHA256": sha(source),
               "binarySHA256": sha(executable), "runnerSHA256": sha(Path(__file__)),
               "timeoutSeconds": args.timeout_seconds, "localOnly": True, "caseSet": args.case_set,
               "sourceBindingQualification": "Hashes do not replace the separately retained compiler command/provenance."}
    child = None
    scratch = Path(tempfile.mkdtemp(prefix="ime-reference-", dir=scratch_root))
    identity = scratch.stat()
    try:
        env = {k: os.environ[k] for k in ("HOME", "USER", "LOGNAME", "LANG", "LC_ALL", "PATH") if k in os.environ}
        env.update(TMPDIR=str(scratch), TMP=str(scratch), TEMP=str(scratch), XDG_CACHE_HOME=str(scratch / "cache"))
        def child_setup():
            resource.setrlimit(resource.RLIMIT_CORE, (0, 0))
            resource.setrlimit(resource.RLIMIT_FSIZE, (1024 * 1024, 1024 * 1024))
        with (output / "stdout.jsonl").open("x") as stdout, (output / "stderr.log").open("x") as stderr:
            command = [str(executable)] + ([] if args.case_set == "legacy" else ["--case-set", args.case_set])
            child = subprocess.Popen(command, env=env, stdout=stdout, stderr=stderr,
                                     cwd=output, start_new_session=True, preexec_fn=child_setup)
            receipt["ownedPid"] = child.pid
            child.wait(timeout=args.timeout_seconds)
        receipt["exitCode"] = child.returncode
        receipt["protocol"] = validate_protocol((output / "stdout.jsonl").read_text(), child.returncode, args.case_set)
    except BaseException as error:
        receipt["failureType"] = type(error).__name__
        if type(error) is ValueError:
            receipt["protocolFailure"] = str(error)  # Only the constant protocol reasons above.
        # Raw local stderr/stdout are preserved; never echo system details or host paths.
    finally:
        if child is not None and child.poll() is None:
            try:
                os.killpg(child.pid, signal.SIGTERM)
            except ProcessLookupError:
                pass
            try:
                child.wait(timeout=5)
            except subprocess.TimeoutExpired:
                os.killpg(child.pid, signal.SIGKILL)
                child.wait()
        receipt["ownedProcessReaped"] = child is None or child.poll() is not None
        receipt["executedBinaryUnchanged"] = executable.is_file() and sha(executable) == args.binary_sha256
        try:
            if scratch.exists() or scratch.is_symlink():
                actual = scratch.stat()
                if scratch.is_symlink() or (actual.st_dev, actual.st_ino) != (identity.st_dev, identity.st_ino):
                    raise RuntimeError("Owned scratch identity changed")
                shutil.rmtree(scratch)
        except BaseException as error:
            receipt["scratchCleanupError"] = type(error).__name__
        receipt["ownedScratchRemoved"] = not scratch.exists() and not scratch.is_symlink()
        receipt["endedUtc"] = datetime.now(timezone.utc).isoformat()
        receipt["outputs"] = {p.name: sha(p) for p in output.iterdir() if p.is_file()}
        (output / "receipt.json").write_text(json.dumps(receipt, indent=2) + "\n")
    clean = receipt["ownedProcessReaped"] and receipt["ownedScratchRemoved"] and receipt["executedBinaryUnchanged"]
    return 0 if clean and "failureType" not in receipt and receipt.get("exitCode") == 0 else 1


if __name__ == "__main__":
    raise SystemExit(main())
