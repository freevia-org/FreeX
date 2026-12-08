"""HELD bounded runner: five selectors in separate native children; no compiler/SDK logic."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import resource
import shutil
import signal
import subprocess
import sys
import tempfile

CASES = ("set-marked-string", "set-marked-attributed", "unmark", "first-rect-output", "first-rect-null")
PROTOCOL = "nil-parent-text-context-v1"
VENDOR = "25062f638fc9e6446311a21fbcbfd9c08e1536e8"
VENDOR_SOURCE = "5a4909912e8ba73ca2186f922cf20f7c6afc0c4b55b199b8084f123148471493"


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def classify(text, code, name, library_hash):
    rows = [json.loads(line) for line in text.splitlines() if line.strip()]
    if len(rows) not in (3, 4) or any(not isinstance(row, dict) for row in rows):
        raise ValueError("Incomplete native inventory")
    metadata, before = rows[:2]
    if metadata.get("kind") != "metadata" or metadata.get("protocol") != PROTOCOL or metadata.get("case") != name:
        raise ValueError("Wrong native protocol/case")
    if metadata.get("librarySHA256") != library_hash or metadata.get("classAndMethodImagesMatch") is not True \
            or metadata.get("sourceVendor") != VENDOR or metadata.get("vendorAvnViewSHA256") != VENDOR_SOURCE \
            or metadata.get("coreLimitZero") is not True or metadata.get("faultTermination") != "SA_SIGINFO-handler-exit":
        raise ValueError("Native pins/image/fault protocol differ")
    if any(metadata.get(key) is not False for key in ("windowCreated", "activationRequested", "screenObserved", "physicalIme")):
        raise ValueError("Native scope differs")
    if before.get("kind") != "before-selector" or before.get("case") != name \
            or any(before.get(key) is not True for key in ("constructedWithNullParent", "realOnClosedReturned")) \
            or any(before.get(key) is not False for key in ("privateMemoryModified", "managedClientInstalled", "windowAttached")) \
            or before.get("selected") != {"found": True, "location": 1, "length": 2} or before.get("text") != "SAFE" \
            or before.get("hasMarked") is not False \
            or before.get("outPointer") is not (name == "first-rect-output"):
        raise ValueError("Absent-owner fixture/precall evidence differs")
    if len(rows) == 3:
        fault = rows[-1]
        numbers = {"SIGSEGV": signal.SIGSEGV, "SIGBUS": signal.SIGBUS}
        number = numbers.get(fault.get("signal"))
        if fault.get("kind") != "fault" or number is None or fault.get("selectorInProgress") is not True \
                or fault.get("termination") != "harness-handler-exit" or code != 128 + number \
                or type(fault.get("signalCode")) is not int or fault["signalCode"] <= 0:
            raise ValueError("Fault not proven inside the observed selector")
        return {"outcome": "real-fault-observed-handler-exit", "passed": False,
                "signal": fault["signal"], "signalCode": fault["signalCode"], "exitCode": code}
    after, result = rows[-2:]
    checks = result.get("checks")
    if after.get("kind") != "after-selector" or after.get("case") != name \
            or result.get("kind") != "result" or result.get("case") != name \
            or not isinstance(checks, list) or not checks \
            or any(not isinstance(check, dict) or type(check.get("passed")) is not bool for check in checks) \
            or type(result.get("passed")) is not bool or result["passed"] != all(check["passed"] for check in checks) \
            or code != (0 if result["passed"] else 1):
        raise ValueError("Native observations/assertions/exit disagree")
    return {"outcome": "returned", "passed": result["passed"], "checks": checks, "exitCode": code}


def reap(child):
    if child is None or child.poll() is not None:
        return
    try:
        os.killpg(child.pid, signal.SIGTERM)
    except ProcessLookupError:
        pass
    try:
        child.wait(timeout=5)
    except subprocess.TimeoutExpired:
        try:
            os.killpg(child.pid, signal.SIGKILL)
        except ProcessLookupError:
            pass
        child.wait(timeout=5)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--execute", action="store_true")
    parser.add_argument("--binary", type=Path, required=True)
    parser.add_argument("--binary-sha256", required=True)
    parser.add_argument("--source-sha256", required=True)
    parser.add_argument("--library", type=Path, required=True)
    parser.add_argument("--library-sha256", required=True)
    parser.add_argument("--scratch-root", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--timeout-seconds", type=int, default=30)
    args = parser.parse_args()
    if not args.execute:
        raise SystemExit("HELD: source preparation is not execution authorization")
    if sys.platform != "darwin" or not 1 <= args.timeout_seconds <= 60:
        raise SystemExit("Requires macOS and a1..60second child bound")
    external = Path("/Volumes/MacMini Work").resolve(strict=True)
    binary = args.binary.resolve(strict=True); library = args.library.resolve(strict=True)
    scratch_root = args.scratch_root.resolve(strict=True)
    source = Path(__file__).with_name("NilParentTextContextNativeTests.mm").resolve(strict=True)
    output = args.output.absolute()
    if any(not path.is_relative_to(external) for path in (binary, library, source, scratch_root, output.parent.resolve(strict=True))) \
            or not scratch_root.is_relative_to(external / "Tmp"):
        raise SystemExit("Inputs/outputs must be external and scratch within externalTmp")
    if args.binary.is_symlink() or args.library.is_symlink() or not binary.is_file() or not library.is_file() \
            or sha(binary) != args.binary_sha256 or sha(library) != args.library_sha256 or sha(source) != args.source_sha256:
        raise SystemExit("Regular source/executable/library pins differ")
    if output.exists() or output.is_symlink():
        raise SystemExit("Existing output cannot be overwritten")
    output.mkdir()
    executable = output / "nil-parent-executable"
    shutil.copy2(binary, executable); shutil.copyfile(source, output / source.name)
    receipt = {"protocol": PROTOCOL, "sourceSHA256": sha(source), "runnerSHA256": sha(Path(__file__)),
        "binarySHA256": sha(executable), "libraryBeforeSHA256": sha(library), "expectedCases": list(CASES),
        "caseResults": [], "qualification": "Absent-owner native unit, not live-window retirement, managed client, physical IME or Word proof."}
    child = None
    scratch = None
    def interrupted(_number, _frame):
        raise KeyboardInterrupt()
    signal.signal(signal.SIGTERM, interrupted)
    signal.signal(signal.SIGINT, interrupted)
    try:
        scratch = Path(tempfile.mkdtemp(prefix="freew-nil-parent-", dir=scratch_root)); identity = scratch.stat()
        env = {key: os.environ[key] for key in ("HOME", "USER", "LOGNAME", "LANG", "LC_ALL", "PATH") if key in os.environ}
        env.update(TMPDIR=str(scratch), TMP=str(scratch), TEMP=str(scratch), XDG_CACHE_HOME=str(scratch / "cache"))
        def limits():
            resource.setrlimit(resource.RLIMIT_CORE, (0, 0))
            resource.setrlimit(resource.RLIMIT_FSIZE, (1024 * 1024, 1024 * 1024))
        for name in CASES:
            if sha(executable) != args.binary_sha256 or sha(library) != args.library_sha256:
                raise ValueError("Executable/library changed before child")
            stdout = output / (name + ".jsonl"); stderr = output / (name + ".stderr.log")
            record = {"case": name, "argv": [str(executable), str(library), args.library_sha256, name]}
            receipt["caseResults"].append(record)
            with stdout.open("x") as out, stderr.open("x") as err:
                child = subprocess.Popen(record["argv"], stdout=out, stderr=err, cwd=output, env=env,
                    start_new_session=True, preexec_fn=limits)
                record["ownedPid"] = child.pid
                (output / "progress.json").write_text(json.dumps(receipt, indent=2) + "\n")
                child.wait(timeout=args.timeout_seconds)
            record["nativeExitCode"] = child.returncode
            record.update(classify(stdout.read_text(), child.returncode, name, args.library_sha256))
            record["reaped"] = child.poll() is not None
            record["libraryAfterSHA256"] = sha(library)
            if record["libraryAfterSHA256"] != args.library_sha256:
                raise ValueError("Library changed after child")
            print(name + ": " + record["outcome"], flush=True)
    except BaseException as error:
        receipt["failureType"] = type(error).__name__
        if type(error) is ValueError:
            receipt["protocolFailure"] = str(error)
    finally:
        signal.signal(signal.SIGTERM, signal.SIG_IGN)
        signal.signal(signal.SIGINT, signal.SIG_IGN)
        try:
            reap(child)
        except BaseException as error:
            receipt["ownedChildReapError"] = type(error).__name__
        receipt["lastOwnedChildReaped"] = child is None or child.poll() is not None
        receipt["binaryAfterSHA256"] = sha(executable)
        receipt["libraryAfterSHA256"] = sha(library)
        try:
            if scratch is not None:
                actual = scratch.stat()
                if scratch.is_symlink() or (actual.st_dev, actual.st_ino) != (identity.st_dev, identity.st_ino):
                    raise RuntimeError("Owned scratch identity changed")
                shutil.rmtree(scratch)
        except BaseException as error:
            receipt["scratchCleanupError"] = type(error).__name__
        receipt["scratchRemoved"] = scratch is None or not scratch.exists() and not scratch.is_symlink()
        receipt["inventoryComplete"] = len(receipt["caseResults"]) == len(CASES) and all("outcome" in row for row in receipt["caseResults"])
        receipt["outputs"] = {path.name: sha(path) for path in output.iterdir() if path.is_file()}
        (output / "receipt.json").write_text(json.dumps(receipt, indent=2) + "\n")
    clean = receipt["lastOwnedChildReaped"] and receipt["scratchRemoved"] \
        and receipt["libraryAfterSHA256"] == args.library_sha256 and receipt["binaryAfterSHA256"] == args.binary_sha256
    return 0 if clean and "failureType" not in receipt and receipt["inventoryComplete"] \
        and all(row.get("passed") for row in receipt["caseResults"]) else 1


if __name__ == "__main__":
    raise SystemExit(main())
