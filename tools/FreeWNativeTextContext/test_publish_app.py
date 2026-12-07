"""Pure-Python checks for the optional local-preview launch profile; no app is launched."""

import copy
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import plistlib
import tempfile
import unittest
from unittest import mock

import build_native as native_builder

spec = importlib.util.spec_from_file_location("freew_publish_app", Path(__file__).with_name("publish_app.py"))
publisher = importlib.util.module_from_spec(spec)
spec.loader.exec_module(publisher)


class ManagedBridgeIdentityTests(unittest.TestCase):
    def test_matching_hash_also_requires_one_exact_measured_informational_version(self):
        # Mock only the file digest to isolate the metadata parser; no assembly is loaded.
        blob = lambda version: b"\x01\x00" + publisher.ser_string(version) + b"\x00\x00"
        current = blob(publisher.MANAGED_NATIVE_VERSION)
        previous = blob("12.0.4+69230de91e1582f0402b61686eccbbe0d1dc3f4a")
        previous_fontfeatures = blob("12.0.4+ad23af581c0ba1eb5a22fe88c4fc2ef60f6f2bb9")
        package_tag = blob("12.0.5-freex.grid.6.fontfeatures.6")
        with tempfile.TemporaryDirectory(prefix="freew-managed-identity-") as directory:
            path = Path(directory) / "synthetic.dll"
            with mock.patch.object(publisher, "digest", return_value=publisher.MANAGED_NATIVE_SHA256):
                path.write_bytes(current)
                publisher.verify_managed_native(path)
                for data in [b"", previous, previous_fontfeatures, package_tag, current + current]:
                    with self.subTest(data=data), self.assertRaisesRegex(RuntimeError, "informational version"):
                        path.write_bytes(data)
                        publisher.verify_managed_native(path)

    def test_version_blob_cannot_substitute_for_exact_real_assembly_hash(self):
        with tempfile.TemporaryDirectory(prefix="freew-managed-identity-") as directory:
            path = Path(directory) / "synthetic.dll"
            path.write_bytes(b"\x01\x00" + publisher.ser_string(publisher.MANAGED_NATIVE_VERSION) + b"\x00\x00")
            self.assertNotEqual(publisher.MANAGED_NATIVE_SHA256, hashlib.sha256(path.read_bytes()).hexdigest())
            with self.assertRaisesRegex(RuntimeError, "pinned net10.0 asset"):
                publisher.verify_managed_native(path)


class NativeArchitectureTests(unittest.TestCase):
    def test_arm64_and_verified_universal_slices_support_the_arm64_app(self):
        for output, expected in [("arm64", ["arm64"]),
                ("x86_64 arm64", ["arm64", "x86_64"]),
                ("arm64  x86_64\n", ["arm64", "x86_64"])]:
            with self.subTest(output=output):
                self.assertEqual(expected, publisher.validate_native_architectures(output, "osx-arm64"))

    def test_missing_unsupported_or_duplicate_slices_are_rejected(self):
        for output in ["", "x86_64", "arm64e", "arm64 arm64e", "arm64 unknown", "arm64 arm64"]:
            with self.subTest(output=output):
                with self.assertRaisesRegex(RuntimeError, "ARM64 architecture"):
                    publisher.validate_native_architectures(output, "osx-arm64")
        with self.assertRaisesRegex(RuntimeError, "ARM64 architecture"):
            publisher.validate_native_architectures("arm64 x86_64", "osx-x64")


class StartupProfileTests(unittest.TestCase):
    def setUp(self):
        self.scratch = tempfile.TemporaryDirectory(prefix="freew-publisher-tests-")
        self.addCleanup(self.scratch.cleanup)
        self.root = Path(self.scratch.name)
        self.app = self.root / "Preview.app"
        (self.app / "Contents").mkdir(parents=True)
        self.plist = self.app / "Contents/Info.plist"

    def write_plist(self, info, encoding=plistlib.FMT_XML):
        self.plist.write_bytes(plistlib.dumps(info, fmt=encoding, sort_keys=False))
        return self.plist.read_bytes()

    def test_cli_is_opt_in(self):
        required = ["--expected-commit", "a" * 40, "--native-artifacts", "native",
            "--source-git", "upstream", "--output", "artifacts/preview", "--dotnet", "sdk/dotnet",
            "--sdk-version", "10.0.400", "--scratch-root", "scratch", "--packages", "packages",
            "--http-cache", "http-cache"]
        self.assertFalse(publisher.parse_args(required).disable_startup_diagnostic_transports)
        self.assertTrue(publisher.parse_args(required + ["--disable-startup-diagnostic-transports"])
            .disable_startup_diagnostic_transports)

    def test_stock_profile_preserves_exact_plist_bytes_and_existing_environment(self):
        for environment in [None, {"OTHER": "kept", "DOTNET_EnableDiagnostics_IPC": "1"}, "legacy"]:
            with self.subTest(environment=environment):
                info = {"CFBundleName": "Preview", "Custom": [1, True, b"data"]}
                if environment is not None:
                    info["LSEnvironment"] = environment
                original = self.write_plist(info)
                receipt = publisher.configure_startup_profile(self.app, False)
                self.assertEqual(original, self.plist.read_bytes())
                self.assertEqual("stock", receipt["profile"])
                self.assertFalse(receipt["optIn"])
                self.assertEqual(receipt["infoPlistBeforeSha256"], receipt["infoPlistSha256"])
                publisher.verify_startup_profile(self.app, receipt)

    def test_opt_in_preserves_other_metadata_environment_and_plist_encoding(self):
        for encoding in [plistlib.FMT_XML, plistlib.FMT_BINARY]:
            with self.subTest(encoding=encoding):
                original = {"CFBundleName": "Preview", "Custom": [1, True, b"data"],
                    "LSEnvironment": {"OTHER": "keep", "DOTNET_EnableDiagnostics": "1"}}
                self.write_plist(original, encoding)
                process_environment = dict(os.environ)
                receipt = publisher.configure_startup_profile(self.app, True)
                actual = plistlib.loads(self.plist.read_bytes())
                expected = copy.deepcopy(original)
                expected["LSEnvironment"].update(publisher.STARTUP_DIAGNOSTIC_ENVIRONMENT)
                self.assertEqual(expected, actual)
                self.assertEqual(encoding == plistlib.FMT_BINARY, self.plist.read_bytes().startswith(b"bplist00"))
                self.assertEqual(process_environment, dict(os.environ))
                # This is the exact JSON-compatible record embedded in publish-verification.json.
                record = json.loads(json.dumps({"startupDiagnosticTransports": receipt}))
                profile = record["startupDiagnosticTransports"]
                self.assertTrue(profile["optIn"])
                self.assertEqual("disable-startup-diagnostic-transports", profile["profile"])
                self.assertEqual({"DOTNET_EnableDiagnostics_IPC": "0",
                    "DOTNET_EnableDiagnostics_Debugger": "0"}, profile["effectiveEntries"])
                publisher.verify_startup_profile(self.app, profile)

    def test_opt_in_adds_missing_environment_and_accepts_existing_matching_entries(self):
        for environment in [None, {"DOTNET_EnableDiagnostics_IPC": "0"},
                dict(publisher.STARTUP_DIAGNOSTIC_ENVIRONMENT)]:
            with self.subTest(environment=environment):
                info = {"CFBundleName": "Preview"}
                if environment is not None:
                    info["LSEnvironment"] = environment
                self.write_plist(info)
                publisher.configure_startup_profile(self.app, True)
                first = self.plist.read_bytes()
                profile = publisher.configure_startup_profile(self.app, True)
                self.assertEqual(first, self.plist.read_bytes())
                self.assertEqual(publisher.STARTUP_DIAGNOSTIC_ENVIRONMENT,
                    plistlib.loads(first)["LSEnvironment"])
                publisher.verify_startup_profile(self.app, profile)

    def test_incompatible_opt_in_fails_before_any_plist_mutation(self):
        inputs = [["invalid root"], {"LSEnvironment": "invalid environment"},
            {"LSEnvironment": {"OTHER": 7}},
            {"LSEnvironment": {"DOTNET_EnableDiagnostics_IPC": "1"}},
            {"LSEnvironment": {"DOTNET_EnableDiagnostics_Debugger": False}}]
        for info in inputs:
            with self.subTest(info=info):
                before = self.write_plist(info)
                with self.assertRaisesRegex(RuntimeError, "dictionary|string|Conflicting"):
                    publisher.configure_startup_profile(self.app, True)
                self.assertEqual(before, self.plist.read_bytes())

    def test_symlink_is_rejected_without_changing_target(self):
        target = self.root / "original.plist"
        before = plistlib.dumps({"CFBundleName": "Original"})
        target.write_bytes(before)
        self.plist.symlink_to(target)
        with self.assertRaisesRegex(RuntimeError, "symlink"):
            publisher.configure_startup_profile(self.app, True)
        self.assertEqual(before, target.read_bytes())

    def test_roundtrip_verification_rejects_lost_profile_or_changed_metadata(self):
        self.write_plist({"CFBundleName": "Preview"})
        receipt = publisher.configure_startup_profile(self.app, True)
        packed_bytes = self.plist.read_bytes()
        # A byte-preserving archive extraction must pass the same check.
        extracted = self.root / "Extracted.app"
        (extracted / "Contents").mkdir(parents=True)
        extracted_plist = extracted / "Contents/Info.plist"
        extracted_plist.write_bytes(packed_bytes)
        publisher.verify_startup_profile(extracted, receipt)
        changed = plistlib.loads(packed_bytes)
        for key in ["CFBundleName", "LSEnvironment"]:
            with self.subTest(changed=key):
                bad = copy.deepcopy(changed)
                bad.pop(key)
                extracted_plist.write_bytes(plistlib.dumps(bad))
                with self.assertRaisesRegex(RuntimeError, "changed"):
                    publisher.verify_startup_profile(extracted, receipt)


class ModifierEvidenceTests(unittest.TestCase):
    def setUp(self):
        self.scratch = tempfile.TemporaryDirectory(prefix="freew-modifier-evidence-tests-")
        self.addCleanup(self.scratch.cleanup)
        self.directory = Path(self.scratch.name)
        harness = Path(publisher.__file__).with_name("ModifierKeyNativeTests.mm")
        (self.directory / harness.name).write_bytes(harness.read_bytes())
        self.verification = {"modifierHarnessSha256": publisher.digest(harness),
            "stockLibrarySha256": "a" * 64, "signedLibrarySha256": "b" * 64}
        for key, filename, sha in [
                ("stockModifierRegression", "stock-modifier-regression.json", "a" * 64),
                ("patchedModifierRegression", "patched-modifier-regression.json", "b" * 64)]:
            path = "/sanitized/" + filename + "/native.dylib"
            # Synthetic serialization fixture only; actual selector/code behavior is proved
            # independently by the compiled V2 harness's manual vectors against both leaves.
            rows = []
            for vector in native_builder.modifier_case_expectations():
                inputs = [{"originalEventCode": code, "eventFlags": flags,
                    "eventType": 10 + index if vector["ordinary"] else 12}
                    for index, (code, flags) in enumerate(vector["events"])]
                row = {"name": vector["name"], "inputEvents": inputs, "passed": True,
                    "manualExpected": [{"selectedScanCode": code, "type": kind}
                        for code, kind, _ in vector["dispatches"]],
                    "actualRequests": [{**inputs[event_index], "selectedScanCode": code, "type": kind,
                        "selector": "keyboardEvent:withType:scanCode:"}
                        for code, kind, event_index in vector["dispatches"]]}
                if vector["ordinary"]:
                    row["contextForwardCount"] = 0
                else:
                    row.update(initialFlags=vector["initial"], originalContextForwardOnceInOrder=True,
                        onlyModifierScanCodes=True)
                rows.append(row)
            self.verification[key] = {"schemaVersion": 2, "contract": "AvnView.FlagsChanged.ScanCodeV2",
                "cases": 21, "libraryPath": path, "classImage": path, "flagsChangedImage": path,
                "keyboardEventImage": path, "keyDownImage": path, "scanCodeMethodImage": path,
                "librarySha256": sha, "imagesMatchExplicitLibrary": True,
                "inheritedTwoArgumentWrapper": True, "scanCodeMethodArgumentCount": 5,
                "scanCodeArgumentType": "S", "scanCodeMethodTypeEncoding": "v32@0:8@16i24S28",
                "keyboardEventTypeEncoding": "v28@0:8@16i24", "scanCodeCaptureImage": "/sanitized/harness",
                "invalidHintTransitionFailures": 0, "validModifierFailures": 0,
                "stateContinuityFailures": 0, "contextForwardingFailures": 0,
                "capsFunctionFailures": 0, "mixedModifierFailures": 0,
                "unexpectedFlagsDispatchFailures": 0, "ordinaryForwardingFailures": 0,
                "caseResults": rows, "failures": []}
        self.write_reports()

    def write_reports(self):
        for key, filename in [("stockModifierRegression", "stock-modifier-regression.json"),
                ("patchedModifierRegression", "patched-modifier-regression.json")]:
            (self.directory / filename).write_text(json.dumps(self.verification[key]))

    def test_complete_paired_proof_is_accepted(self):
        publisher.verify_modifier_evidence(self.directory, self.verification)

    def test_legacy_artifact_without_new_modifier_proof_is_rejected(self):
        del self.verification["patchedModifierRegression"]
        with self.assertRaisesRegex(RuntimeError, "modifier regression"):
            publisher.verify_modifier_evidence(self.directory, self.verification)

    def test_report_substitution_is_rejected(self):
        path = self.directory / "patched-modifier-regression.json"
        altered = json.loads(path.read_text())
        altered["cases"] = 19
        path.write_text(json.dumps(altered))
        with self.assertRaisesRegex(RuntimeError, "report file differs"):
            publisher.verify_modifier_evidence(self.directory, self.verification)

    def test_other_library_image_or_hash_is_rejected(self):
        for field, value in [("classImage", "/sanitized/other.dylib"), ("librarySha256", "c" * 64)]:
            with self.subTest(field=field):
                previous = self.verification["patchedModifierRegression"][field]
                self.verification["patchedModifierRegression"][field] = value
                self.write_reports()
                with self.assertRaisesRegex(RuntimeError, "matching image/hash"):
                    publisher.verify_modifier_evidence(self.directory, self.verification)
                self.verification["patchedModifierRegression"][field] = previous

    def test_positive_control_regression_is_rejected(self):
        for field in ["validModifierFailures", "stateContinuityFailures", "contextForwardingFailures",
                "capsFunctionFailures", "mixedModifierFailures", "invalidHintTransitionFailures",
                "unexpectedFlagsDispatchFailures", "ordinaryForwardingFailures"]:
            with self.subTest(field=field):
                self.verification["patchedModifierRegression"][field] = 1
                self.write_reports()
                with self.assertRaisesRegex(RuntimeError, "matching image/hash"):
                    publisher.verify_modifier_evidence(self.directory, self.verification)
                self.verification["patchedModifierRegression"][field] = 0

    def test_stock_modifier_controls_must_pass_independently_of_text_context_red(self):
        self.verification["stockModifierRegression"]["invalidHintTransitionFailures"] = 1
        self.verification["stockModifierRegression"]["failures"] = ["logical modifier transition missing"]
        self.write_reports()
        with self.assertRaisesRegex(RuntimeError, "positive controls"):
            publisher.verify_modifier_evidence(self.directory, self.verification)

    def test_legacy_or_incomplete_selector_and_wrapper_evidence_is_rejected(self):
        for field, value in [("schemaVersion", 1), ("cases", 20), ("scanCodeMethodImage", "/other/native"),
                ("inheritedTwoArgumentWrapper", False), ("scanCodeMethodArgumentCount", 4),
                ("scanCodeArgumentType", "I"), ("scanCodeMethodTypeEncoding", "v28@0:8@16i24"),
                ("scanCodeCaptureImage", self.verification["patchedModifierRegression"]["libraryPath"])]:
            with self.subTest(field=field):
                before = copy.deepcopy(self.verification["patchedModifierRegression"])
                self.verification["patchedModifierRegression"][field] = value
                self.write_reports()
                with self.assertRaisesRegex(RuntimeError, "matching image/hash"):
                    publisher.verify_modifier_evidence(self.directory, self.verification)
                self.verification["patchedModifierRegression"] = before

    def test_every_case_input_dispatch_and_forwarding_assertion_is_required(self):
        changes = [lambda rows: rows.pop(),
            lambda rows: rows[0].update(name=rows[1]["name"]),
            lambda rows: rows[0].update(passed=False),
            lambda rows: rows[0]["inputEvents"][0].update(originalEventCode=0),
            lambda rows: rows[8]["actualRequests"][0].update(selectedScanCode=0),
            lambda rows: rows[8]["actualRequests"][0].update(originalEventCode=55),
            lambda rows: rows[0]["actualRequests"][0].update(selector="keyboardEvent:withType:"),
            lambda rows: rows[0]["actualRequests"].pop(),
            lambda rows: rows[0].update(originalContextForwardOnceInOrder=False),
            lambda rows: rows[-1].update(contextForwardCount=2),
            lambda rows: rows[-1]["actualRequests"].clear()]
        for index, change in enumerate(changes):
            with self.subTest(change=index):
                before = copy.deepcopy(self.verification["patchedModifierRegression"])
                change(self.verification["patchedModifierRegression"]["caseResults"])
                self.write_reports()
                with self.assertRaisesRegex(RuntimeError, "matching image/hash"):
                    publisher.verify_modifier_evidence(self.directory, self.verification)
                self.verification["patchedModifierRegression"] = before

    def test_changed_harness_source_is_rejected(self):
        path = self.directory / "ModifierKeyNativeTests.mm"
        path.write_bytes(path.read_bytes() + b"\n// changed evidence source\n")
        with self.assertRaisesRegex(RuntimeError, "harness source"):
            publisher.verify_modifier_evidence(self.directory, self.verification)


if __name__ == "__main__":
    unittest.main()
