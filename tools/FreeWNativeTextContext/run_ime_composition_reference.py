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
ACTIVE_MARK_OVERLAP_CASES = (
    "marked-selection-left-partial-shorter", "marked-selection-left-partial-longer",
    "marked-selection-right-partial-shorter", "marked-selection-right-partial-longer",
    "marked-selection-interior-insert-shorter", "marked-selection-interior-insert-longer",
    "marked-selection-start-insert", "marked-selection-end-insert",
    "marked-combining-collapsed-selection-after-insert", "marked-combining-partial-selection-after-insert",
    "marked-zwj-collapsed-selection-after-insert", "marked-zwj-partial-selection-after-insert",
)
# Declared INPUTS only. No expected final storage, rebased selection or mark state.
OVERLAP_INPUTS = tuple(zip(ACTIVE_MARK_OVERLAP_CASES, (
    ("DRAFT", (1, 3), (11, 2), "X"), ("DRAFT", (1, 3), (11, 2), "LONGER"),
    ("DRAFT", (1, 3), (14, 2), "X"), ("DRAFT", (1, 3), (14, 2), "LONGER"),
    ("DRAFT", (1, 3), (13, 0), "X"), ("DRAFT", (1, 3), (13, 0), "LONGER"),
    ("DRAFT", (1, 3), (12, 0), "X"), ("DRAFT", (1, 3), (15, 0), "X"),
    ("a\u0301B", (1, 0), (19, 1), "Z"), ("a\u0301B", (1, 1), (19, 1), "Z"),
    ("\U0001F469\u200D\U0001F4BBX", (2, 0), (19, 1), "Z"),
    ("\U0001F469\u200D\U0001F4BBX", (2, 1), (19, 1), "Z"),
)))
ACTIVE_MARK_EDGE_CASES = (
    "marked-caret-replacement-start", "marked-caret-before-touch",
    "marked-collapsed-caret-insert", "marked-leading-combining-collapsed",
    "marked-leading-combining-selected", "marked-combining-final-end-inside-cluster",
    "marked-combining-only-replacement", "marked-zwj-final-end-before-joiner",
)
# Declared INPUTS only; no predicted normalization, replacement expansion or final selection.
EDGE_INPUTS = tuple(zip(ACTIVE_MARK_EDGE_CASES, (
    ("DRAFT", (0, 0), (11, 1), "X"), ("DRAFT", (0, 0), (10, 1), "LONGER"),
    ("DRAFT", (2, 0), (13, 0), "X"), ("\u0301B", (0, 0), (19, 1), "Z"),
    ("\u0301B", (0, 1), (19, 1), "Z"), ("a\u0301B", (0, 0), (11, 1), "Z"),
    ("a\u0301B", (0, 3), (12, 1), "Z"), ("\U0001F469\u200D\U0001F4BBX", (0, 0), (11, 2), "Z"),
)))
CASE_SETS = {"legacy": (PROTOCOL, CASES),
             "insert-rebase-v1": ("ime-insert-rebase-v1", INSERT_REBASE_CASES),
             "active-mark-insert-v1": ("ime-active-mark-insert-v1", ACTIVE_MARK_INSERT_CASES),
             "active-mark-overlap-v1": ("ime-active-mark-overlap-v1", ACTIVE_MARK_OVERLAP_CASES),
             "active-mark-edge-v1": ("ime-active-mark-edge-v1", ACTIVE_MARK_EDGE_CASES)}


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()



def _declared_range(value):
    return {"found": value is not None, "location": value[0] if value else None,
            "length": value[1] if value else 0}


def _utf16_units(text):
    raw = text.encode("utf-16-le", errors="surrogatepass")
    return [int.from_bytes(raw[i:i + 2], "little") for i in range(0, len(raw), 2)]


def _scalar_range(units, value):
    start, length = value
    def boundary(offset):
        return offset in (0, len(units)) or not (0xD800 <= units[offset - 1] <= 0xDBFF and 0xDC00 <= units[offset] <= 0xDFFF)
    return 0 <= start <= len(units) and 0 <= length <= len(units) - start and boundary(start) and boundary(start + length)


def _overlap_snapshot(state):
    units = state.get("utf16Units")
    if not isinstance(units, list) or any(type(x) is not int or not 0 <= x <= 65535 for x in units):
        raise ValueError("Missing/malformed raw UTF16 storage")
    if state.get("utf16Length") != len(units) or state.get("windowAttached") is not False:
        raise ValueError("Raw storage length/scope differs")
    well_formed = all((i + 1 < len(units) and 0xDC00 <= units[i + 1] <= 0xDFFF) if 0xD800 <= x <= 0xDBFF
                      else (i > 0 and 0xD800 <= units[i - 1] <= 0xDBFF) if 0xDC00 <= x <= 0xDFFF else True
                      for i, x in enumerate(units))
    if state.get("utf16WellFormed") is not well_formed:
        raise ValueError("Raw UTF16 well-formedness observation differs")
    if (well_formed and (not isinstance(state.get("text"), str) or _utf16_units(state["text"]) != units)
            or not well_formed and state.get("text") is not None):
        raise ValueError("JSON storage differs from raw UTF16 observation")
    for key in ("selected", "marked"):
        r = state.get(key, {})
        if (type(r.get("found")) is not bool or type(r.get("rawLocation")) is not int
                or type(r.get("rawLength")) is not int or r["rawLocation"] < 0 or r["rawLength"] < 0
                or r.get("length") != r["rawLength"]
                or (r["found"] and r.get("location") != r["rawLocation"])
                or (not r["found"] and r.get("location") is not None)):
            raise ValueError("Raw selected/marked range is incomplete")
    return units


def _validate_overlap_observation(case, data, result, declared_inputs=OVERLAP_INPUTS):
    mark, selected, replacement, inserted = dict(declared_inputs)[case]
    expected = {"initialText": "0123456789ABCDEFGHIJ", "initialSelection": _declared_range((11, 2)),
                "markedText": mark, "selectedInNewMark": _declared_range(selected),
                "markedReplacement": _declared_range(None), "insertReplacement": _declared_range(replacement),
                "insertText": inserted}
    if data.get("inputs") != expected or data.get("verdictScope") != "observational-integrity-only" or result.get("verdictScope") != data["verdictScope"]:
        raise ValueError("Observed case inputs/scope differ from fully declared vector")
    _overlap_snapshot(data["initial"]); _overlap_snapshot(data["final"])
    calls = data.get("selectors", [])
    selectors = ["setSelectedRange:", "setMarkedText:selectedRange:replacementRange:", "insertText:replacementRange:"]
    arguments = [{"range": expected["initialSelection"]},
                 {"text": mark, "selectedInNewMark": expected["selectedInNewMark"], "replacement": expected["markedReplacement"]},
                 {"text": inserted, "replacement": expected["insertReplacement"]}]
    if len(calls) != 3 or [call.get("selector") for call in calls] != selectors:
        raise ValueError("Incomplete/reordered selector observations")
    exceptions = 0
    for index, call in enumerate(calls):
        before = _overlap_snapshot(call["before"]); _overlap_snapshot(call["after"])
        valid = _scalar_range(_utf16_units(mark), selected) if index == 1 else _scalar_range(before, (11, 2) if index == 0 else replacement)
        if call.get("arguments") != arguments[index] or call.get("inputScalarValid") is not valid:
            raise ValueError("Selector declaration/current-storage scalar check differs")
        if type(call.get("started")) is not bool or type(call.get("completed")) is not bool:
            raise ValueError("Missing selector start/completion observations")
        exception = call.get("exception")
        if exception is not None and not isinstance(exception, str):
            raise ValueError("Malformed caught selector exception")
        if exception is not None:
            exceptions += 1
    if result.get("selectorExceptions") != exceptions:
        raise ValueError("Caught selector exception inventory differs")
    return exceptions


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
        if case_set in ("active-mark-overlap-v1", "active-mark-edge-v1"):
            _validate_overlap_observation(result["case"], data, result,
                                          EDGE_INPUTS if case_set == "active-mark-edge-v1" else OVERLAP_INPUTS)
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
    qualification = "Reference observations/invariants only, not FreeW, physical IME or screen proof."
    extra = {}
    if case_set in ("active-mark-overlap-v1", "active-mark-edge-v1"):
        exceptions = sum(r["selectorExceptions"] for r in results)
        if summary[0].get("selectorExceptions") != exceptions or summary[0].get("verdictScope") != "observational-integrity-only":
            raise ValueError("Observational summary/exception count differs")
        extra = {"selectorExceptions": exceptions, "semanticVerdict": "not-evaluated"}
        qualification = "Recording integrity/noncrash only. Caught selector exceptions are observations, not successful API/semantic verdicts; no final goldens, FreeW, physical IME or screen proof."
    return {"protocolComplete": True, "cases": len(cases), "invariantFailures": failed,
            "observedRangeRejections": rejected, "results": results,
            "qualification": qualification, **extra}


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
