"""Pure, fail-closed validation of retained absent-owner native safety evidence."""
import hashlib
import json
import re
from pathlib import Path

from run_nil_parent_text_context import CASES, PROTOCOL, classify

HARNESS = "NilParentTextContextNativeTests.mm"
RUNNER = "run_nil_parent_text_context.py"
BINARY = "nil-parent-executable"
HARNESS_SHA256 = "7c89274e3ede56b38e86bb156451aa06078c39488be8a18b0841a857d08566ab"
RUNNER_SHA256 = "79df139a99a68fa7e7a01083b14cdd359f04f7057ba92db8b237126d4aa744e6"
CONTRACT = "FreeW.NilParentSafety5.V1"
_METHODS = {"initWithParent:", "onClosed", "setText:", "setSelection::",
    "setMarkedText:selectedRange:replacementRange:", "unmarkText",
    "firstRectForCharacterRange:actualRange:", "selectedRange", "markedRange",
    "hasMarkedText", "attributedSubstringForProposedRange:actualRange:"}


def digest(path):
    path = Path(path)
    if path.is_symlink() or not path.is_file():
        raise RuntimeError("Nil-parent evidence must be a regular file: " + path.name)
    return hashlib.sha256(path.read_bytes()).hexdigest()


def require(condition, reason):
    if not condition:
        raise RuntimeError("Nil-parent safety evidence: " + reason)


def validate_sources(directory):
    directory = Path(directory)
    tool = Path(__file__).resolve().parent
    expected = {HARNESS: HARNESS_SHA256, RUNNER: RUNNER_SHA256,
        Path(__file__).name: digest(__file__)}
    for name, value in expected.items():
        require(digest(tool / name) == value and digest(directory / name) == value,
            "current/retained source differs: " + name)
    return expected


def _checks(name):
    result = ["returned-without-exception", "detached-source-text-unchanged", "detached-selection-unchanged"]
    if name.startswith("set-marked"):
        result.append("absent-owner-does-not-create-mark")
    elif name == "unmark":
        result.append("absent-owner-unmark-clears-local-mark")
    else:
        result.append("absent-owner-has-no-screen-rectangle")
        if name == "first-rect-output":
            result.append("absent-owner-initializes-out-range")
    return result + ["library-bytes-unchanged"]


def validate_nil_parent_evidence(directory, stock_hash, signed_hash):
    """Reparse raw observations; never trust a count or a producer's passed flag alone.

    Stock policy is the actual five SIGSEGV/handler139 observations, not the old
    text19 failures. Positive hardware si_code is retained, not an address oracle.
    No executable or native code is loaded by this function.
    """
    directory = Path(directory)
    require(directory.is_dir() and not directory.is_symlink(), "retained evidence directory is not regular")
    require(all(isinstance(value, str) and re.fullmatch(r"[0-9a-f]{64}", value)
        for value in (stock_hash, signed_hash)), "leaf hashes are absent or malformed")
    sources = validate_sources(directory)
    binary_hash = digest(directory / BINARY)
    require(stock_hash != signed_hash, "stock/private leaves are not distinct")
    encodings = None
    summary = {"contract": CONTRACT, "sourceSha256": sources,
        "binarySha256": binary_hash, "expectedCases": list(CASES), "variants": {}}
    for variant, leaf_hash in (("stock", stock_hash), ("private", signed_hash)):
        folder = directory / variant
        require(folder.is_dir() and not folder.is_symlink(), variant + " retained directory is not regular")
        receipt = json.loads((folder / "receipt.json").read_text())
        require(receipt.get("protocol") == PROTOCOL and receipt.get("sourceSHA256") == HARNESS_SHA256
            and receipt.get("runnerSHA256") == RUNNER_SHA256
            and receipt.get("binarySHA256") == receipt.get("binaryAfterSHA256") == binary_hash
            and receipt.get("libraryBeforeSHA256") == receipt.get("libraryAfterSHA256") == leaf_hash
            and receipt.get("expectedCases") == list(CASES), variant + " source/leaf/inventory pins differ")
        require(all(receipt.get(key) is True for key in
            ("lastOwnedChildReaped", "scratchRemoved", "inventoryComplete"))
            and not any(key in receipt for key in ("failureType", "protocolFailure", "ownedChildReapError", "scratchCleanupError")),
            variant + " incomplete or unclean runner")
        require(digest(folder / BINARY) == binary_hash and digest(folder / HARNESS) == HARNESS_SHA256,
            variant + " retained executable/source differs")
        outputs = receipt.get("outputs")
        required = {BINARY, HARNESS, "progress.json"} | {
            name + suffix for name in CASES for suffix in (".jsonl", ".stderr.log")}
        require(isinstance(outputs, dict) and set(outputs) == required, variant + " output inventory differs")
        for name, value in outputs.items():
            require(digest(folder / name) == value, variant + " output hash differs: " + name)
        rows = receipt.get("caseResults")
        require(isinstance(rows, list) and len(rows) == len(CASES), variant + " case count differs")
        cases = []
        library_path = None
        for name, row in zip(CASES, rows):
            require(isinstance(row, dict) and row.get("case") == name and row.get("reaped") is True
                and type(row.get("ownedPid")) is int and row["ownedPid"] > 0
                and row.get("libraryAfterSHA256") == leaf_hash, variant + " case identity/reap differs")
            argv = row.get("argv")
            require(isinstance(argv, list) and len(argv) == 4 and all(isinstance(item, str) for item in argv)
                and Path(argv[0]).is_absolute() and Path(argv[0]).name == BINARY
                and Path(argv[1]).is_absolute() and argv[2:] == [leaf_hash, name], variant + " explicit invocation differs")
            if library_path is None:
                library_path = argv[1]
            require(argv[1] == library_path, variant + " cases load different paths")
            raw = (folder / (name + ".jsonl")).read_text()
            parsed = [json.loads(line) for line in raw.splitlines() if line.strip()]
            code = row.get("nativeExitCode")
            require(type(code) is int, variant + " native exit absent")
            classified = classify(raw, code, name, leaf_hash)
            require(all(row.get(key) == value for key, value in classified.items()), variant + " receipt/raw mismatch")
            metadata, before = parsed[:2]
            actual_encodings = metadata.get("methodEncodings")
            require(isinstance(actual_encodings, dict) and set(actual_encodings) == _METHODS
                and all(isinstance(value, str) and value for value in actual_encodings.values()), "selector ABI inventory differs")
            if encodings is None:
                encodings = actual_encodings
            require(actual_encodings == encodings, "stock/private selector ABI differs")
            require(before.get("actualRangeSeed") == {"found": True, "location": 777, "length": 888}
                and before.get("requestedRange") == {"found": True, "location": 1, "length": 2}, "raw request/output seed differs")
            if variant == "stock":
                require(classified.get("outcome") == "real-fault-observed-handler-exit"
                    and classified.get("signal") == "SIGSEGV" and code == 139, "stock did not reproduce the observed five real faults")
            else:
                require(classified.get("outcome") == "returned" and classified.get("passed") is True
                    and code == 0 and classified.get("checks") == [{"invariant": key, "passed": True} for key in _checks(name)],
                    "private did not return every exact green invariant")
                after = parsed[2]
                require(after.get("text") == "SAFE" and after.get("selected") == {"found": True, "location": 1, "length": 2}
                    and after.get("exception") is None and after.get("hasMarked") is False, "private source/selection/mark changed")
                if name.startswith("set-marked"):
                    require(after.get("marked") == before.get("marked"), "private marking changed detached mark")
                elif name == "unmark":
                    require(isinstance(after.get("marked"), dict) and after["marked"].get("length") == 0, "private unmark retained mark")
                else:
                    require(after.get("rect") == [0, 0, 0, 0], "private returned screen geometry")
                    require(after.get("actualRange") == ({"found": False, "location": None, "length": 0}
                        if name == "first-rect-output" else None), "private output range differs")
            cases.append({"case": name, **classified, "ownedPid": row["ownedPid"], "reaped": True,
                "rawSha256": outputs[name + ".jsonl"]})
        summary["variants"][variant] = {"librarySha256": leaf_hash, "libraryPath": library_path,
            "receiptSha256": digest(folder / "receipt.json"), "caseResults": cases,
            "lastOwnedChildReaped": True, "scratchRemoved": True, "inventoryComplete": True}
    return summary
