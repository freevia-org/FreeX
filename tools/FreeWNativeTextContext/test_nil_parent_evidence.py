"""Pure validator controls. Synthetic files are never executed or native proof."""
import copy
import json
import os
from pathlib import Path
import shutil
import tempfile
import unittest

import publish_app
import validate_nil_parent_evidence as validator
from run_nil_parent_text_context import CASES, PROTOCOL, VENDOR, VENDOR_SOURCE, classify


class NilParentEvidenceTests(unittest.TestCase):
    def setUp(self):
        root = Path(os.environ.get("TMPDIR", "/Volumes/MacMini Work/Tmp"))
        if not root.resolve().is_relative_to(Path("/Volumes/MacMini Work").resolve()):
            raise RuntimeError("Unit scratch must be external")
        self.scratch = tempfile.TemporaryDirectory(prefix="freew-nil-validator-", dir=root)
        self.addCleanup(self.scratch.cleanup)
        self.root = Path(self.scratch.name)
        self.evidence = self.root / "nil-parent-safety"
        self.evidence.mkdir()
        for name in (validator.HARNESS, validator.RUNNER, "validate_nil_parent_evidence.py"):
            shutil.copyfile(Path(__file__).with_name(name), self.evidence / name)
        (self.evidence / validator.BINARY).write_bytes(b"SYNTHETIC validator fixture, never executed")
        self.binary_hash = validator.digest(self.evidence / validator.BINARY)
        self.hashes = {}
        for variant in ("stock", "private"):
            leaf = self.root / (variant + ".dylib")
            leaf.write_bytes(("SYNTHETIC " + variant).encode())
            self.hashes[variant] = validator.digest(leaf)
            self.make_variant(variant, leaf)
        self.summary = validator.validate_nil_parent_evidence(self.evidence, self.hashes["stock"], self.hashes["private"])
        self.verification = {"stockLibrarySha256": self.hashes["stock"], "signedLibrarySha256": self.hashes["private"],
            "nilParentSafety": self.summary, "nilParentHarnessBinarySha256": self.binary_hash,
            "nilParentSafetyContract": validator.CONTRACT, "nilParentHarnessSha256": validator.HARNESS_SHA256,
            "nilParentRunnerSha256": validator.RUNNER_SHA256,
            "nilParentValidatorSha256": validator.digest(Path(validator.__file__))}
        self.seal()

    def seal(self):
        self.write(self.evidence / "verification.json", self.verification["nilParentSafety"])
        self.verification["nilParentSafetyEvidenceSha256"] = validator.digest(self.evidence / "verification.json")
        self.manifest = {key: value for key, value in self.verification.items()
            if key.startswith("nilParent") and key not in ("nilParentSafety", "nilParentHarnessBinarySha256")}

    @staticmethod
    def write(path, value):
        path.write_text(json.dumps(value, indent=2) + "\n")

    def make_variant(self, variant, leaf):
        folder = self.evidence / variant
        folder.mkdir()
        for name in (validator.HARNESS, validator.BINARY):
            shutil.copyfile(self.evidence / name, folder / name)
        leaf_hash = self.hashes[variant]
        receipt = {"protocol": PROTOCOL, "sourceSHA256": validator.HARNESS_SHA256,
            "runnerSHA256": validator.RUNNER_SHA256, "binarySHA256": self.binary_hash,
            "binaryAfterSHA256": self.binary_hash, "libraryBeforeSHA256": leaf_hash,
            "libraryAfterSHA256": leaf_hash, "expectedCases": list(CASES), "caseResults": [],
            "lastOwnedChildReaped": True, "scratchRemoved": True, "inventoryComplete": True}
        for index, name in enumerate(CASES):
            # Values here exercise schema checking only; the fixed native harness checks real ABI types.
            metadata = {"kind": "metadata", "protocol": PROTOCOL, "case": name,
                "librarySHA256": leaf_hash, "classAndMethodImagesMatch": True,
                "sourceVendor": VENDOR, "vendorAvnViewSHA256": VENDOR_SOURCE,
                "coreLimitZero": True, "faultTermination": "SA_SIGINFO-handler-exit",
                "methodEncodings": {key: "synthetic-unit-fixture" for key in validator._METHODS},
                **{key: False for key in ("windowCreated", "activationRequested", "screenObserved", "physicalIme")}}
            before = {"kind": "before-selector", "case": name, "constructedWithNullParent": True,
                "realOnClosedReturned": True, "privateMemoryModified": False, "managedClientInstalled": False,
                "windowAttached": False, "text": "SAFE", "selected": {"found": True, "location": 1, "length": 2},
                "marked": {"found": False, "location": None, "length": 0}, "hasMarked": False,
                "outPointer": name == "first-rect-output", "actualRangeSeed": {"found": True, "location": 777, "length": 888},
                "requestedRange": {"found": True, "location": 1, "length": 2}}
            code = 139 if variant == "stock" else 0
            if variant == "stock":
                tail = [{"kind": "fault", "signal": "SIGSEGV", "signalCode": 2,
                    "selectorInProgress": True, "termination": "harness-handler-exit"}]
            else:
                tail = [{"kind": "after-selector", "case": name, "text": "SAFE", "selected": before["selected"],
                    "marked": before["marked"], "hasMarked": False, "exception": None, "rect": [0, 0, 0, 0],
                    "actualRange": {"found": False, "location": None, "length": 0} if name == "first-rect-output" else None},
                    {"kind": "result", "case": name, "passed": True,
                    "checks": [{"invariant": key, "passed": True} for key in validator._checks(name)]}]
            raw = "".join(json.dumps(row) + "\n" for row in [metadata, before, *tail])
            (folder / (name + ".jsonl")).write_text(raw)
            (folder / (name + ".stderr.log")).write_text("")
            receipt["caseResults"].append({"case": name, "argv": [str(folder / validator.BINARY), str(leaf), leaf_hash, name],
                "ownedPid": 100 + index, "nativeExitCode": code, "reaped": True,
                "libraryAfterSHA256": leaf_hash, **classify(raw, code, name, leaf_hash)})
        self.write(folder / "progress.json", {"syntheticUnitFixture": True})
        self.write(folder / "receipt.json", receipt)
        self.refresh_outputs(variant)

    def refresh_outputs(self, variant):
        folder = self.evidence / variant
        path = folder / "receipt.json"
        receipt = json.loads(path.read_text())
        receipt["outputs"] = {p.name: validator.digest(p) for p in folder.iterdir() if p.name != "receipt.json"}
        self.write(path, receipt)

    def mutate_receipt(self, variant, change):
        path = self.evidence / variant / "receipt.json"
        receipt = json.loads(path.read_text()); change(receipt); self.write(path, receipt)

    def assert_rejected(self):
        with self.assertRaises((RuntimeError, ValueError, OSError, KeyError, TypeError)):
            publish_app.verify_nil_parent_evidence(self.root, self.verification, self.manifest, self.hashes["stock"])

    def test_complete_retained_contract_passes_pure_validation(self):
        publish_app.verify_nil_parent_evidence(self.root, self.verification, self.manifest, self.hashes["stock"])

    def test_old_build_and_manifest_cannot_supply_new_contract(self):
        self.verification = {"stockLibrarySha256": self.hashes["stock"], "signedLibrarySha256": self.hashes["private"]}
        self.manifest = {}; self.assert_rejected()

    def test_source_and_runner_and_validator_copies_are_each_required(self):
        for name in (validator.HARNESS, validator.RUNNER, "validate_nil_parent_evidence.py"):
            with self.subTest(name=name):
                path = self.evidence / name; original = path.read_bytes(); path.write_bytes(original + b"# stale")
                self.assert_rejected(); path.write_bytes(original)

    def test_missing_and_duplicate_case_are_rejected(self):
        path = self.evidence / "private" / "receipt.json"; original = path.read_bytes()
        for change in (lambda r: r["caseResults"].pop(), lambda r: r["caseResults"].__setitem__(1, r["caseResults"][0])):
            with self.subTest(change=change):
                self.mutate_receipt("private", change); self.assert_rejected(); path.write_bytes(original)

    def test_incomplete_or_unclean_runner_is_not_green(self):
        path = self.evidence / "private" / "receipt.json"; original = path.read_bytes()
        for key in ("inventoryComplete", "lastOwnedChildReaped", "scratchRemoved"):
            with self.subTest(key=key):
                self.mutate_receipt("private", lambda r: r.update({key: False})); self.assert_rejected(); path.write_bytes(original)

    def test_native_timeout_exit_and_fault_record_cannot_be_green(self):
        self.mutate_receipt("private", lambda r: r["caseResults"][0].update(nativeExitCode=139))
        self.assert_rejected()

    def test_raw_changed_even_with_updated_output_hash_is_rejected(self):
        path = self.evidence / "private" / (CASES[0] + ".jsonl")
        rows = [json.loads(line) for line in path.read_text().splitlines()]
        rows[2]["text"] = "WRONG"; path.write_text("".join(json.dumps(row) + "\n" for row in rows))
        self.refresh_outputs("private"); self.assert_rejected()

    def test_omitted_invariant_not_hidden_by_all_passed(self):
        path = self.evidence / "private" / (CASES[0] + ".jsonl")
        rows = [json.loads(line) for line in path.read_text().splitlines()]
        rows[-1]["checks"].pop(); path.write_text("".join(json.dumps(row) + "\n" for row in rows))
        self.mutate_receipt("private", lambda r: r["caseResults"][0].update(checks=rows[-1]["checks"]))
        self.refresh_outputs("private"); self.assert_rejected()

    def test_stock_fault_outside_selector_is_not_the_observed_red(self):
        path = self.evidence / "stock" / (CASES[0] + ".jsonl")
        rows = [json.loads(line) for line in path.read_text().splitlines()]
        rows[-1]["selectorInProgress"] = False; path.write_text("".join(json.dumps(row) + "\n" for row in rows))
        self.refresh_outputs("stock"); self.assert_rejected()

    def test_foreign_leaf_and_swapped_reports_are_rejected(self):
        self.verification["stockLibrarySha256"], self.verification["signedLibrarySha256"] = (
            self.verification["signedLibrarySha256"], self.verification["stockLibrarySha256"])
        self.assert_rejected()

    def test_baseline_must_match_the_callers_canonical_stock_pin(self):
        with self.assertRaises(RuntimeError):
            publish_app.verify_nil_parent_evidence(self.root, self.verification, self.manifest, "0" * 64)

    def test_missing_leaf_hash_cannot_be_a_valid_bound_image(self):
        with self.assertRaises(RuntimeError):
            validator.validate_nil_parent_evidence(self.evidence, None, self.hashes["private"])

    def test_binary_or_raw_file_tampering_is_rejected(self):
        (self.evidence / "private" / validator.BINARY).write_bytes(b"foreign")
        self.assert_rejected()

    def test_sealed_evidence_and_manifest_cannot_be_replaced(self):
        self.manifest["nilParentSafetyEvidenceSha256"] = "0" * 64
        self.assert_rejected()

    def test_old_semantically_equal_seal_with_different_native_receipt_is_rejected(self):
        self.verification["nilParentSafety"] = copy.deepcopy(self.summary)
        self.verification["nilParentSafety"]["variants"]["private"]["receiptSha256"] = "0" * 64
        self.seal(); self.assert_rejected()


if __name__ == "__main__":
    unittest.main()
