"""Pure Python synthetic witnesses. No fake file here is loaded, compiled or native proof."""
import collections
import copy
import hashlib
import io
import json
from pathlib import Path
import shutil
import unittest
from unittest import mock
import uuid
import xml.etree.ElementTree as ET
import zipfile

import build_native
import integrated_source as mode
import publish_app
import test_nil_parent_evidence as nil_fixtures
import test_publish_app as modifier_fixtures
from test_v5_composition import legacy_capability_repo
from validate_integrated_nil_parent import validate_integrated_nil_parent_evidence

sha = lambda p: hashlib.sha256(Path(p).read_bytes()).hexdigest()
NS = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"


def trx(path, names, salt):
    root = ET.Element("{" + NS + "}TestRun")
    rows = ET.SubElement(root, "{" + NS + "}Results")
    result = []
    for index, name in enumerate(names):
        identity = str(uuid.uuid5(uuid.NAMESPACE_URL, salt + str(index)))
        row = {"testId": identity, "executionId": str(uuid.uuid5(uuid.NAMESPACE_DNS, salt + str(index))),
            "testName": name, "outcome": "Passed"}
        ET.SubElement(rows, "{" + NS + "}UnitTestResult", row)
        result.append({"name": name, "id": identity, "outcome": "Passed"})
    summary = ET.SubElement(root, "{" + NS + "}ResultSummary", {"outcome": "Completed"})
    ET.SubElement(summary, "{" + NS + "}Counters", {"total": str(len(names)), "executed": str(len(names)),
        "passed": str(len(names)), "failed": "0"})
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(ET.tostring(root))
    return result


def write(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, indent=2) + "\n")


class IntegratedModeTests(unittest.TestCase):
    def setUp(self):
        # Existing fixtures already independently exercise the legacy raw schemas/oracles.
        self.nil = nil_fixtures.NilParentEvidenceTests("test_complete_retained_contract_passes_pure_validation")
        self.nil.setUp(); self.addCleanup(self.nil.doCleanups)
        self.modifier = modifier_fixtures.ModifierEvidenceTests("test_complete_paired_proof_is_accepted")
        self.modifier.setUp(); self.addCleanup(self.modifier.doCleanups)
        self.root = self.nil.root
        self.proof = self.root / "proof"; self.proof.mkdir()
        self.archive = self.root / "synthetic-review.zip"
        self.pins = copy.deepcopy(mode.FAMILY5_PINS)
        native = (self.root / "private.dylib").read_bytes()  # SYNTHETIC, never dlopen.
        managed = b"SYNTHETIC managed file, not a PE or runtime proof"
        self.asset_bytes = {"Avalonia.Native.dll": managed, "Avalonia.Base.dll": b"SYNTHETIC base", "Avalonia.Controls.dll": b"SYNTHETIC controls"}
        self.assets = {"Avalonia.Native.dll": hashlib.sha256(managed).hexdigest(),
            "Avalonia.Base.dll": hashlib.sha256(b"SYNTHETIC base").hexdigest(),
            "Avalonia.Controls.dll": hashlib.sha256(b"SYNTHETIC controls").hexdigest()}
        patch, header = b"SYNTHETIC source patch", b"SYNTHETIC generated header, never compiled"
        self.pins.update(nativeSha256=hashlib.sha256(native).hexdigest(), managedSha256=self.assets["Avalonia.Native.dll"],
            headerSha256=hashlib.sha256(header).hexdigest(), sourcePatchSha256=hashlib.sha256(patch).hexdigest())
        packages = {}; package_bytes = {}
        for identity in build_native.PACKAGE_IDS:
            stream = io.BytesIO()
            with zipfile.ZipFile(stream, "w") as z:
                z.writestr(identity + ".nuspec", '<package><metadata><id>' + identity + '</id><version>' + mode.VERSION +
                    '</version><repository commit="' + mode.SOURCE + '"/></metadata></package>')
                if identity == "Avalonia.Native":
                    z.writestr("runtimes/osx/native/" + mode.LIBRARY, native)
                    z.writestr("lib/net10.0/Avalonia.Native.dll", managed)
                if identity == "Avalonia":
                    z.writestr("lib/net10.0/Avalonia.Base.dll", b"SYNTHETIC base")
                    z.writestr("lib/net10.0/Avalonia.Controls.dll", b"SYNTHETIC controls")
            data = stream.getvalue(); self.pins["packages"][identity] = {"bytes": len(data), "sha256": hashlib.sha256(data).hexdigest()}
            filename = identity + "." + mode.VERSION + ".nupkg"
            package_bytes[filename] = data
            packages[filename] = {**self.pins["packages"][identity], "id": identity, "version": mode.VERSION}
        lock = {"schemaVersion": 2, "packageVersion": mode.VERSION, "buildSourceCommit": mode.SOURCE,
            "sourceTreeSha1": mode.TREE, "patchSha256": self.pins["sourcePatchSha256"],
            "nativeSha256": self.pins["nativeSha256"], "managedNativeSha256": self.pins["managedSha256"],
            "managedNativeVersion": self.pins["managedVersion"], "generatedHeaderSha256": self.pins["headerSha256"],
            "idlSha256": mode.IDL, "packages": packages}
        with zipfile.ZipFile(self.archive, "w") as z:
            z.writestr("dependency-lock.json", json.dumps(lock)); z.writestr("source.patch", patch)
            z.writestr("LICENSE.upstream.md", "SYNTHETIC license")
            for name, data in package_bytes.items(): z.writestr("packages/" + name, data)
        self.pins.update(archiveSha256=sha(self.archive), archiveBytes=self.archive.stat().st_size)
        (self.proof / "avalonia-native.h").write_bytes(header)
        write(self.proof / "normal-native-inspection.json", {"nativeSHA256": self.pins["nativeSha256"],
            "architectures": ["arm64", "x86_64"], "minimumMacOS": "12.0", "strictSignatureExit": 0,
            "markerSymbolObserved": True, "nativeCodeExecuted": False})
        self.pins["inspectionSha256"] = sha(self.proof / "normal-native-inspection.json")
        write(self.proof / "text-context19.json", {"contractVersion": 1, "cases": 19, "rangeFailures": 0,
            "selectionFailures": 0, "failures": []})
        modifier = copy.deepcopy(self.modifier.verification["patchedModifierRegression"])
        modifier["librarySha256"] = self.pins["nativeSha256"]
        write(self.proof / "modifier21.json", modifier)
        for source in ("TextContextNativeTests.mm", "ModifierKeyNativeTests.mm"):
            shutil.copyfile(Path(__file__).with_name(source), self.proof / source)
        for name in ("text-context-executable", "modifier-executable"):
            (self.proof / name).write_bytes(b"SYNTHETIC executable, NEVER EXECUTED")
        shutil.copytree(self.nil.evidence, self.proof / "nil-parent-safety")
        shutil.rmtree(self.proof / "nil-parent-safety/stock")
        positive = validate_integrated_nil_parent_evidence(self.proof / "nil-parent-safety", self.pins["nativeSha256"])
        write(self.proof / "nil-parent-safety/verification.json", positive)
        (self.proof / "native-composition.stdout").write_text("COMPOSITION_PROTOCOL checks=44 failures=0\n")
        component = {"nativeExitCode": 0, "generatedHeaderSHA256": self.pins["headerSha256"],
            "sourcePinsAfter": {"native/Avalonia.Native/src/OSX/AvnTextComposition.h": self.pins["componentMirrorSha256"],
                "native/Avalonia.Native/tests/TextCompositionProtocolTests.mm": self.pins["componentTestsSha256"]},
            "ownProcessesTerminal": True, "scratchRemoved": True, "sourceUnchanged": True}
        write(self.proof / "native-composition-receipt.json", component)
        self.pins["componentReceiptSha256"] = sha(self.proof / "native-composition-receipt.json")
        self.make_managed60()
        self.envelope = {"mode": mode.MODE, "sourceCommit": mode.SOURCE, "sourceTree": mode.TREE,
            "nativeSha256": self.pins["nativeSha256"], "managedSha256": self.pins["managedSha256"],
            "headerSha256": self.pins["headerSha256"], "idlSha256": mode.IDL, "patchApplied": False,
            "sdk": "10.0.400", "runtime": "osx-arm64", "tasks": {}}
        for task, source, binary in (("text19", "TextContextNativeTests.mm", "text-context-executable"),
                ("modifier21", "ModifierKeyNativeTests.mm", "modifier-executable")):
            self.envelope["tasks"][task] = {"exitCode": 0, "terminalReaped": True,
                "libraryBeforeSha256": self.pins["nativeSha256"], "libraryAfterSha256": self.pins["nativeSha256"],
                "binaryBeforeSha256": sha(self.proof / binary), "binaryAfterSha256": sha(self.proof / binary),
                "sourceSha256": sha(self.proof / source)}
        self.seal()

    def make_managed60(self):
        root = self.proof / "managed60"
        pairs = {"Avalonia.Native.UnitTests", "Avalonia.UnitTests", "Avalonia.Native", "Avalonia.Base", "Avalonia.Controls"}
        receipt = {"candidate": mode.SOURCE, "tree": mode.TREE, "result": "passed60",
            "nativeAfterSHA256": self.pins["nativeSha256"], "headerAfterSHA256": self.pins["headerSha256"],
            "sourceAfter": {"head": mode.SOURCE, "status": ""}, "shutdownExitCode": 0,
            **{k: True for k in ("sourceUnchanged", "ownProcessesTerminal", "scratchRemoved", "primaryFrameworkBytesIdentical")},
            "outputVsPackaged": {k: {"matches": True, "actualSHA256": v, "packageSHA256": v} for k, v in self.assets.items()},
            "retainedHashes": {}, "sourceBindingExits": {stem: 0 for stem in pairs}, "lanes": {}}
        summary = {"bindings": []}
        for stem in pairs:
            for extension in ("dll", "pdb"):
                name = "retained-binaries/" + stem + "/" + stem + "." + extension
                path = root / name; path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(self.asset_bytes[stem + ".dll"] if extension == "dll" and stem + ".dll" in self.asset_bytes else b"SYNTHETIC non-PE source-binding fixture")
                receipt["retainedHashes"][name] = sha(path)
            path = root / "bindings" / stem / "metadata-binding.json"
            write(path, {"sourceCommitForChecksumComparison": mode.SOURCE, "allTrackedDocumentChecksumsMatch": True,
                "trackedDocuments": [{"matches": True, "pdbHash": "synthetic", "actualHash": "synthetic"}],
                "pdbDebugBindings": [{"pdbGuidMatches": True, "pdbStampMatches": True}],
                "informationalVersions": [] if stem in {"Avalonia.Native.UnitTests", "Avalonia.UnitTests"} else [self.pins["managedVersion"]]})
            summary["bindings"].append({"stem": stem, "bindingSHA256": sha(path)})
        old_names = []
        for lane, count, klass in (("old9-GridBridgeTests", 9, "GridBridgeTests"),
                ("old12-ValueReadOnlyBridgeTests", 12, "ValueReadOnlyBridgeTests"),
                ("old12-SelectionActionBridgeTests", 12, "SelectionActionBridgeTests"),
                ("composition27", 27, "TextCompositionBridgeTests")):
            if count == 27:
                names = ["Avalonia.Native.UnitTests." + klass + "." + method + ("(synthetic: " + str(i) + ")" if n > 1 else "")
                    for method, n in mode.NEW_METHOD_COUNTS.items() for i in range(n)]
            else:
                names = ["Avalonia.Native.UnitTests." + klass + ".SyntheticCase" + str(i) for i in range(count)]
                old_names += names
            path = root / "trx" / (lane + ".trx"); rows = trx(path, names, "new-" + lane)
            receipt["lanes"][lane] = {"rows": rows, "trxSHA256": sha(path)}
        trx(root / "historical33.trx", old_names, "old-different-ids")
        self.pins["legacy33BaselineSha256"] = sha(root / "historical33.trx")
        write(root / "receipt.json", receipt); write(root / "VERIFICATION.json", summary)
        self.pins["managed60ReceiptSha256"] = sha(root / "receipt.json")
        self.pins["managed60VerificationSha256"] = sha(root / "VERIFICATION.json")
        write(root / "runtime-assembly-manifest.json", {"nativeSha256": self.pins["nativeSha256"],
            "assemblies": [{"name": stem, "sha256": value} for name, value in self.assets.items() for stem in [Path(name).stem]]})

    def seal(self):
        self.envelope["files"] = {str(p.relative_to(self.proof)): sha(p) for p in self.proof.rglob("*")
            if p.is_file() and p.name != "qualification.json"}
        write(self.proof / "qualification.json", self.envelope)
        self.pins["qualificationSha256"] = sha(self.proof / "qualification.json")

    def check(self):
        return mode.validate(self.proof, self.archive, self.pins)

    def test_synthetic_complete_positive_witness_parses_without_executing_any_file(self):
        with mock.patch("subprocess.Popen", side_effect=AssertionError("No native/SDK execution")):
            value = self.check()
        self.assertEqual(value[-1]["qualificationMode"], "positive-only-integrated")
        self.assertEqual(set(value[-1]["variants"]), {"private"})

    def test_missing_actual_runtime_qualification_refuses_even_with_real_package_pins(self):
        missing = copy.deepcopy(mode.FAMILY5_PINS); missing["qualificationSha256"] = None
        with mock.patch.object(mode, "FAMILY4_PINS", missing):
            with self.assertRaisesRegex(RuntimeError, "runtime proof is not adopted"):
                mode.configured_pins()
            with self.assertRaisesRegex(RuntimeError, "runtime proof is not adopted"):
                publish_app.read_current_pins(Path(__file__).parent, Path(__file__).parents[2], integrated=True)

    def test_cold_explicit_cli_has_no_output_or_fallback(self):
        output = self.root / "never-created"
        missing = copy.deepcopy(mode.FAMILY5_PINS); missing["qualificationSha256"] = None
        with mock.patch.object(mode, "FAMILY4_PINS", missing):
            with mock.patch("subprocess.Popen", side_effect=AssertionError("No fallback/native process")):
                with self.assertRaisesRegex(RuntimeError, "runtime proof is not adopted"):
                    mode.main(["qualify", "--source-git", "absent", "--output", str(output)])
        self.assertFalse(output.exists())

    def test_unknown_mode_source_tree_or_source_digest_refuses(self):
        for key in ("mode", "sourceCommit", "sourceTree", "viewSha256", "idlSha256"):
            bad = copy.deepcopy(self.pins); bad[key] = "unknown"
            with self.subTest(key=key), self.assertRaises(RuntimeError): mode.validate_pins(bad)

    def test_missing_package_or_archive_pin_refuses(self):
        bad = copy.deepcopy(self.pins); bad["packages"].pop("Avalonia.Native")
        with self.assertRaises(RuntimeError): mode.validate_pins(bad)
        bad = copy.deepcopy(self.pins); bad["archiveSha256"] = "0" * 64
        with self.assertRaisesRegex(RuntimeError, "archive size/hash"): mode.validate(self.proof, self.archive, bad)

    def test_no_second_patch_or_unsafe_task_result_is_accepted(self):
        self.envelope["patchApplied"] = True; self.seal()
        with self.assertRaisesRegex(RuntimeError, "patch provenance"): self.check()
        self.envelope["patchApplied"] = False
        self.envelope["tasks"]["text19"]["exitCode"] = 1; self.seal()
        with self.assertRaisesRegex(RuntimeError, "task binding"): self.check()

    def test_new_source_cannot_borrow_old_stock_text_failure(self):
        write(self.proof / "text-context19.json", {"contractVersion": 0, "cases": 19,
            "rangeFailures": 2, "selectionFailures": 3, "failures": []}); self.seal()
        with self.assertRaisesRegex(RuntimeError, "text19 positive"): self.check()

    def test_missing_modifier_or_wrong_header_refuses_even_resealed(self):
        del self.envelope["files"]["modifier21.json"]
        write(self.proof / "qualification.json", self.envelope)
        self.pins["qualificationSha256"] = sha(self.proof / "qualification.json")
        with self.assertRaisesRegex(RuntimeError, "proof inventory"): self.check()
        (self.proof / "avalonia-native.h").write_bytes(b"wrong family header"); self.seal()
        with self.assertRaisesRegex(RuntimeError, "inspection/header"): self.check()

    def test_printable_scan_code_cannot_replace_modifier_dispatch(self):
        path = self.proof / "modifier21.json"; report = json.loads(path.read_text())
        report["caseResults"][0]["actualRequests"][0]["selectedScanCode"] = 0
        write(path, report); self.seal()
        with self.assertRaisesRegex(RuntimeError, "scan-code"): self.check()

    def test_nil5_raw_output_range_cannot_be_waived_by_passed_flag(self):
        path = self.proof / "nil-parent-safety/private/first-rect-output.jsonl"
        rows = [json.loads(l) for l in path.read_text().splitlines()]
        rows[2]["actualRange"] = {"found": True, "location": 777, "length": 888}
        path.write_text("".join(json.dumps(r) + "\n" for r in rows))
        receipt_path = path.parent / "receipt.json"; receipt = json.loads(receipt_path.read_text())
        receipt["outputs"] = {p.name: sha(p) for p in path.parent.iterdir() if p.name != "receipt.json"}
        write(receipt_path, receipt)
        with self.assertRaisesRegex(RuntimeError, "output range"):
            validate_integrated_nil_parent_evidence(self.proof / "nil-parent-safety", self.pins["nativeSha256"])

    def test_unsealed_proof_file_or_symlink_is_not_staged(self):
        (self.proof / "managed60/extra").write_text("unsealed")
        with self.assertRaisesRegex(RuntimeError, "unsealed"): self.check()
        for path in ("../escape", "/absolute", "a/../b", "a/./b"):
            with self.subTest(path=path), self.assertRaises(RuntimeError): mode.file(self.proof, path)

    def test_unknown_mode_never_uses_legacy_artifact_verifier(self):
        with self.assertRaisesRegex(RuntimeError, "unknown native source mode"):
            publish_app.verify_native_artifact(self.root, {"NATIVE_MODE": "unknown"}, "osx-arm64", "10.0.400")

    def test_new_family_needs_its_own_runtime_and_capability_adoption(self):
        tool = Path(__file__).parent; repo = Path(__file__).parents[2]
        with mock.patch.object(mode, "FAMILY5_PINS", self.pins):
            with legacy_capability_repo() as legacy_repo:
                with self.assertRaisesRegex(RuntimeError, "managed capability adoption missing"):
                    mode.publisher_pins(tool, legacy_repo)
        missing = copy.deepcopy(mode.FAMILY5_PINS); missing["qualificationSha256"] = None
        with mock.patch.object(mode, "FAMILY5_PINS", missing):
            with self.assertRaisesRegex(RuntimeError, "runtime proof is not adopted"):
                publish_app.read_current_pins(tool, repo, integrated=True)
        with self.assertRaisesRegex(RuntimeError, "wrong source/mode pin"):
            mode.validate_pins(mode.FAMILY4_PINS)
        with self.assertRaisesRegex(RuntimeError, "Managed capability disagrees"):
            publish_app.read_current_pins(tool, repo)


    def test_source_bound_runtime_bytes_cannot_disagree_with_package_claims(self):
        path = self.proof / "managed60/retained-binaries/Avalonia.Native/Avalonia.Native.dll"
        path.write_bytes(b"SYNTHETIC wrong retained DLL")
        rpath = self.proof / "managed60/receipt.json"; receipt = json.loads(rpath.read_text())
        receipt["retainedHashes"]["retained-binaries/Avalonia.Native/Avalonia.Native.dll"] = sha(path)
        write(rpath, receipt); self.pins["managed60ReceiptSha256"] = sha(rpath); self.seal()
        with self.assertRaisesRegex(RuntimeError, "source-bound DLL/package differs"): self.check()

    def test_file_symlink_is_refused_before_any_copy(self):
        link = self.proof / "linked-header"; link.symlink_to(self.proof / "avalonia-native.h")
        with self.assertRaisesRegex(RuntimeError, "symlink"): mode.file(self.proof, "linked-header")

    def test_new_managed_identity_needs_explicit_pins_at_both_publisher_checkpoints(self):
        import ast
        data = b"\x01\x00" + publish_app.ser_string(mode.FAMILY5_PINS["managedVersion"]) + b"\x00\x00"
        path = self.root / "SYNTHETIC-identity.dll"; path.write_bytes(data)
        pins = {"MANAGED_NATIVE_SHA256": sha(path), "MANAGED_NATIVE_VERSION": mode.FAMILY5_PINS["managedVersion"]}
        publish_app.verify_managed_native(path, pins)
        with self.assertRaises(RuntimeError): publish_app.verify_managed_native(path)
        source = ast.parse(Path(publish_app.__file__).read_text())
        main = next(n for n in source.body if isinstance(n, ast.FunctionDef) and n.name == "main")
        calls = [n for n in ast.walk(main) if isinstance(n, ast.Call) and
            isinstance(n.func, ast.Name) and n.func.id == "verify_managed_native"]
        self.assertEqual(len(calls), 2)  # initial publish AND app/ZIP roundtrip
        self.assertTrue(all(len(n.args) == 2 and isinstance(n.args[1], ast.Name) and n.args[1].id == "pins" for n in calls))

    def test_legacy_proof_producers_and_oracles_remain_byte_identical(self):
        expected = {'build_native.py': '70ead40edc2a4ad65e42ccdcdad5320d8285d2f9fdfbf0359052b5ad7fa26c88', 'verify_v5_composition.py': 'e3afc515583b81b02ca0880132e79fb85dd7b3221c3fe768c53632eee9f93287', 'validate_nil_parent_evidence.py': 'fc75757eaca5168446caaa846b529e27d7d386d9fde3d21113e0815576d4ab94', 'TextContextNativeTests.mm': '678a4df5d4afd29d40fd22133e52c1ea1136d95b432781175374b27b81ae29d9', 'ModifierKeyNativeTests.mm': 'c261be72ccd1bd755e40a6a249159db80ae91d50c7194f0ea2b4fc4ee71d4774', 'run_nil_parent_text_context.py': '79df139a99a68fa7e7a01083b14cdd359f04f7057ba92db8b237126d4aa744e6'}
        for name, digest in expected.items():
            with self.subTest(name=name):
                self.assertEqual(sha(Path(__file__).with_name(name)), digest)


if __name__ == "__main__":
    unittest.main()
