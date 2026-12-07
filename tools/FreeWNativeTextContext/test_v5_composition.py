"""Fail-closed composition identity checks, without loading native code or launching an app."""
from pathlib import Path
import copy
import hashlib
import tempfile
import xml.etree.ElementTree as ET
from unittest import mock
import unittest

import build_native as pins
import publish_app as publisher
import verify_v5_composition as verifier


class CompositionIdentityTests(unittest.TestCase):
    def setUp(self):
        self.library_hash = "a" * 64
        self.manifest = {**pins.dependency_manifest_fields(), "upstreamCommit": pins.COMMIT,
            "idlSha256": pins.IDL_SHA256, "patchSha256": pins.PATCH_SHA256, "librarySha256": self.library_hash}
        self.build = {**self.manifest, "result": "passed", "signedLibrarySha256": self.library_hash,
            "nativeArchitectures": ["arm64", "x86_64"], "minimumMacOS": "12.0",
            "generatedHeaderSha256": pins.HEADER_SHA256}

    def test_matching_composition_has_separate_dependency_and_text_patch_identity(self):
        verifier.validate_composition(self.manifest, self.build, self.library_hash)

    def test_old_official_or_7a_abi_cannot_be_relabeled_as_v5(self):
        for key, old in [("idlSha256", "e0c7b0e2b1155b38cb04306a91b992d7c89ccd78ef0905007bc1fd198fd76224"),
                ("dependencyCommit", pins.COMMIT), ("managedNativeVersion", "12.0.4+" + pins.COMMIT),
                ("managedNativeSha256", "bd80972b554098a50fb95395659fdd9bcc9d6dfb24ea856c5676e5f8444b45e9")]:
            with self.subTest(key=key):
                manifest = dict(self.manifest, **{key: old})
                build = dict(self.build, **{key: old})
                with self.assertRaisesRegex(RuntimeError, "provenance"):
                    verifier.validate_composition(manifest, build, self.library_hash)

    def test_previous_grid5_composition_is_not_the_font_features_dependency(self):
        previous = {"dependencyCommit": "69230de91e1582f0402b61686eccbbe0d1dc3f4a",
            "dependencyTree": "8f39179ba325db6d6bdada381cde138299f4e4a7",
            "dependencyPatchSha256": "b5b65f264a49a754b7d5a4a8fe3fe4ae81fe87bcd7060fb88fe53dbe25e73fb6",
            "dependencyArchiveSha256": "bb0f5cd9cc8068dd8e9ed0eb4e7dcc827360d44b66aeeb9a42068b17ffaf6a56",
            "managedNativeSha256": "fa456fa2c677be2bab21eb0fc0cf2385547fa58a7c8f32d72bad8df59a8d260f",
            "managedNativeVersion": "12.0.4+69230de91e1582f0402b61686eccbbe0d1dc3f4a"}
        with self.assertRaisesRegex(RuntimeError, "provenance"):
            verifier.validate_composition(dict(self.manifest, **previous), dict(self.build, **previous), self.library_hash)

    def test_previous_bookmarks_and_family1_sources_cannot_approve_family2(self):
        for source, bridge in [
                ("0b2fff09b5983ea0e4d6c2d5ccb7aaf144a549d3", "382be99dc5bc908426897f40b581823e851596bc162d8f7262ff8eb2bb841979"),
                ("9b73f4b0ab6bae3dae980aaf3e46c31dcca1f2e3", pins.MANAGED_NATIVE_SHA256)]:
            previous = {"dependencyCommit": source, "managedNativeVersion": "12.0.4+" + source,
                "managedNativeSha256": bridge}
            with self.subTest(source=source), self.assertRaisesRegex(RuntimeError, "provenance"):
                verifier.validate_composition(dict(self.manifest, **previous), dict(self.build, **previous), self.library_hash)

    def test_canonical_v5_binary_is_not_a_composed_text_patch(self):
        manifest = dict(self.manifest, librarySha256=pins.STOCK_SHA256)
        build = dict(self.build, signedLibrarySha256=pins.STOCK_SHA256)
        with self.assertRaisesRegex(RuntimeError, "distinct universal"):
            verifier.validate_composition(manifest, build, pins.STOCK_SHA256)

    def test_changed_signed_bytes_single_arch_old_header_or_failed_build_are_refused(self):
        for field, value in [("signedLibrarySha256", "b" * 64), ("nativeArchitectures", ["arm64"]),
                ("minimumMacOS", "10.13"), ("generatedHeaderSha256", "0" * 64), ("result", "failed")]:
            with self.subTest(field=field):
                build = dict(self.build, **{field: value})
                with self.assertRaises(RuntimeError):
                    verifier.validate_composition(self.manifest, build, self.library_hash)

    def test_unreviewed_archive_is_rejected_before_zip_or_build_access(self):
        with tempfile.TemporaryDirectory(prefix="freew-review-negative-") as directory:
            path = Path(directory) / "different.zip"
            path.write_bytes(b"not the reviewed dependency")
            with self.assertRaisesRegex(RuntimeError, "immutable v5"):
                pins.validate_review_archive(path)

    def test_publisher_pins_agree_with_builder_and_runtime(self):
        tool = Path(__file__).resolve().parent
        actual = publisher.read_current_pins(tool, tool.parents[1])
        self.assertEqual(pins.DEPENDENCY_COMMIT, actual["DEPENDENCY_COMMIT"])
        self.assertEqual(pins.MANAGED_NATIVE_SHA256, publisher.MANAGED_NATIVE_SHA256)

    def test_text_only_success_is_not_grid_readonly_composition_evidence(self):
        with self.assertRaisesRegex(RuntimeError, "composition evidence"):
            publisher.verify_composition_receipt({"passed": True, "nativeSha256": self.library_hash},
                publisher.read_current_pins(Path(__file__).resolve().parent, Path(__file__).resolve().parents[2]),
                self.library_hash)

    def test_verified_composition_receipt_is_bound_to_the_exact_signed_product_and_oracle(self):
        tool = Path(__file__).resolve().parent
        actual_pins = publisher.read_current_pins(tool, tool.parents[1])
        receipt = {**pins.dependency_manifest_fields(), "passed": True, "nativeSha256": self.library_hash,
            "managedCases": 33, "selectionActionCases": 12, "exactPackaged33CaseIdentities": True,
            "normalFixtureLoaded": True, "selectionAbiExtensionPassed": True,
            "historicalV4OracleScopeSeparated": True,
            "v4OracleHarnessSourceSha256": verifier.V4_ORACLE_HARNESS_SHA256,
            "abiCheckerSourceSha256": pins.digest(tool / "verify_selection_abi.py"),
            "failed": 0, "skipped": 0, "abiControls": 3,
            "nativeFakeCasesPassed": True, "independentV4CapabilityOraclePassed": True,
            "nativeArchitectures": ["arm64", "x86_64"], "runtimeArchitecture": "arm64", "scratchRemoved": True,
            "verifierSourceSha256": pins.digest(tool / "verify_v5_composition.py"),
            "expectedManagedSha256": {"Avalonia.Native": pins.MANAGED_NATIVE_SHA256}}
        publisher.verify_composition_receipt(receipt, actual_pins, self.library_hash)
        # A prior native product's successful receipt cannot approve another signed product.
        with self.assertRaises(RuntimeError):
            publisher.verify_composition_receipt(receipt, actual_pins, "b" * 64)
        # A partial suite or a missing independent baseline cannot substitute for the reviewed lane.
        for field, value in [("managedCases", 21), ("selectionActionCases", 0), ("normalFixtureLoaded", False),
                ("exactPackaged33CaseIdentities", False), ("selectionAbiExtensionPassed", False),
                ("historicalV4OracleScopeSeparated", False), ("v4OracleHarnessSourceSha256", "0" * 64),
                ("abiCheckerSourceSha256", "0" * 64), ("independentV4CapabilityOraclePassed", False),
                ("nativeFakeCasesPassed", False), ("verifierSourceSha256", "0" * 64)]:
            with self.subTest(field=field), self.assertRaises(RuntimeError):
                publisher.verify_composition_receipt(dict(receipt, **{field: value}), actual_pins, self.library_hash)


class ManagedRunHealthTests(unittest.TestCase):
    def setUp(self):
        self.scratch = tempfile.TemporaryDirectory(prefix="freew-trx-proof-")
        self.addCleanup(self.scratch.cleanup)
        self.path = Path(self.scratch.name) / "run.trx"
        self.baseline = Path(self.scratch.name) / "baseline.trx"
        ns = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
        self.ns = ns
        self.root = ET.Element(ns + "TestRun")
        summary = ET.SubElement(self.root, ns + "ResultSummary", outcome="Completed")
        ET.SubElement(summary, ns + "Counters", total="33", executed="33", passed="33", failed="0")
        results = ET.SubElement(self.root, ns + "Results")
        for i in range(33):
            name = ("SelectionActionBridgeTests." if i < 12 else "GridBridgeTests.") + str(i)
            ET.SubElement(results, ns + "UnitTestResult", testName=name, outcome="Passed")
        self.write(); self.baseline.write_bytes(self.path.read_bytes())
        self.patch = mock.patch.object(verifier, "PACKAGED_BASELINE_TRX_SHA256", pins.digest(self.baseline))
        self.patch.start(); self.addCleanup(self.patch.stop)

    def write(self):
        ET.ElementTree(self.root).write(self.path, encoding="utf-8")

    def test_complete_run_matches_actual_case_identities(self):
        verifier.validate_managed_trx(self.path, self.baseline)

    def test_host_abort_skipped_case_and_fatal_run_info_are_refused(self):
        for mode in ["abort", "skip", "error", "failed", "timeout", "fatal"]:
            with self.subTest(mode=mode):
                original = self.path.read_bytes()
                if mode == "abort":
                    self.root.find(self.ns + "ResultSummary").set("outcome", "Failed")
                elif mode == "skip":
                    self.root.find(self.ns + "Results")[0].set("outcome", "NotExecuted")
                else:
                    info = ET.SubElement(self.root, self.ns + "RunInfo", outcome=mode.title())
                    info.text = "fatal host data" if mode == "fatal" else "unexpected run condition"
                self.write()
                with self.assertRaises(RuntimeError): verifier.validate_managed_trx(self.path, self.baseline)
                self.root = ET.fromstring(original); self.write()

    def test_different_case_with_same_total_is_refused(self):
        self.root.find(self.ns + "Results")[-1].set("testName", "different")
        self.write()
        with self.assertRaisesRegex(RuntimeError, "identities"):
            verifier.validate_managed_trx(self.path, self.baseline)


class DependencyPinTests(unittest.TestCase):
    def test_central_versions_archive_and_complete_package_family_agree(self):
        repo = Path(__file__).resolve().parents[2]
        props = ET.parse(repo / "eng/dependencies/AvaloniaGrid.Packages.props").getroot()
        self.assertEqual(pins.DEPENDENCY_PACKAGE_VERSION, props.findtext("PropertyGroup/AvaloniaGridVersion"))
        self.assertEqual(pins.DEPENDENCY_ARCHIVE_SHA256, props.findtext("PropertyGroup/AvaloniaGridArchiveSha256"))
        self.assertEqual(str(pins.DEPENDENCY_ARCHIVE_BYTES), props.findtext("PropertyGroup/AvaloniaGridArchiveBytes"))
        rows = props.findall("ItemGroup/_AvaloniaGridPinnedPackage")
        self.assertEqual({name + "." + pins.DEPENDENCY_PACKAGE_VERSION + ".nupkg" for name in pins.PACKAGE_IDS},
                         {row.get("Include") for row in rows})
        self.assertTrue(all(len(row.findtext("Sha256")) == 64 for row in rows))
        central = ET.parse(repo / "Directory.Packages.props").getroot()
        self.assertTrue(all(row.get("Version") == pins.DEPENDENCY_PACKAGE_VERSION
            for row in central.findall("ItemGroup/PackageVersion") if row.get("Include") in pins.PACKAGE_IDS))

    def test_previous_fontfeatures2_source_cannot_satisfy_selection_composition(self):
        manifest = {**pins.dependency_manifest_fields(), "upstreamCommit": pins.COMMIT,
            "idlSha256": pins.IDL_SHA256, "patchSha256": pins.PATCH_SHA256}
        manifest["dependencyCommit"] = "ca888278c0660dc092a09c4ec5c3533e73ab9b6d"
        with self.assertRaisesRegex(RuntimeError, "provenance"):
            verifier.validate_composition(manifest, manifest, "a" * 64)


class HistoricalOracleSourceTests(unittest.TestCase):
    def test_changed_historical_source_is_refused_before_compilation(self):
        data = b"historical helper stand-in"
        with mock.patch.object(verifier, "V4_ORACLE_HARNESS_SHA256", hashlib.sha256(data).hexdigest()):
            verifier.validate_v4_oracle_source(data)
            with self.assertRaises(RuntimeError): verifier.validate_v4_oracle_source(data + b" changed")


class ReviewPackageTests(unittest.TestCase):
    def setUp(self):
        # Synthetic package bytes exercise rejection paths; they are not vendor provenance evidence.
        self.data = b"synthetic canonical package"
        self.lock = {"schemaVersion": 2, "packageVersion": pins.DEPENDENCY_PACKAGE_VERSION,
            "packages": {name + "." + pins.DEPENDENCY_PACKAGE_VERSION + ".nupkg": {
                "id": name, "version": pins.DEPENDENCY_PACKAGE_VERSION, "bytes": len(self.data),
                "sha256": hashlib.sha256(self.data).hexdigest()} for name in pins.PACKAGE_IDS}}
        self.name = "Avalonia.Native." + pins.DEPENDENCY_PACKAGE_VERSION + ".nupkg"

    def test_schema2_dictionary_has_the_complete_exact_package_set_and_bound_bytes(self):
        packages = pins.validate_review_packages(self.lock)
        self.assertEqual(21, len(packages))
        for package in packages.values():
            pins.validate_review_package_bytes(package, self.data)

    def test_legacy_list_schema_and_incomplete_or_extra_package_sets_are_refused(self):
        for field, value in [("schemaVersion", 1), ("schemaVersion", True),
                ("packageVersion", "12.0.5-freex.grid.5"),
                ("packages", list(self.lock["packages"].values())), ("packages", None)]:
            with self.subTest(field=field, value=value), self.assertRaises(RuntimeError):
                pins.validate_review_packages(dict(self.lock, **{field: value}))
        for extra in [False, True]:
            lock = copy.deepcopy(self.lock)
            if extra:
                lock["packages"]["extra.nupkg"] = dict(lock["packages"][self.name])
            else:
                del lock["packages"][self.name]
            with self.subTest(extra=extra), self.assertRaises(RuntimeError):
                pins.validate_review_packages(lock)

    def test_renamed_traversal_or_wrong_id_version_size_and_hash_metadata_are_refused(self):
        for name in ["../" + self.name, "packages/" + self.name, self.name.lower(), "unknown.nupkg"]:
            lock = copy.deepcopy(self.lock)
            lock["packages"][name] = lock["packages"].pop(self.name)
            with self.subTest(name=name), self.assertRaises(RuntimeError):
                pins.validate_review_packages(lock)
        for field, value in [("id", "Avalonia"), ("version", "12.0.5-freex.grid.6.fontfeatures.1"),
                ("bytes", 0), ("bytes", -1), ("bytes", True), ("bytes", "25"),
                ("sha256", None), ("sha256", "a" * 63), ("sha256", "g" * 64)]:
            lock = copy.deepcopy(self.lock)
            lock["packages"][self.name][field] = value
            with self.subTest(field=field, value=value), self.assertRaises(RuntimeError):
                pins.validate_review_packages(lock)

    def test_same_size_tampering_and_size_mismatches_are_both_refused(self):
        package = self.lock["packages"][self.name]
        for data in [self.data + b"!", b"x" * len(self.data)]:
            with self.subTest(data=data), self.assertRaisesRegex(RuntimeError, "size/hash"):
                pins.validate_review_package_bytes(package, data)


if __name__ == "__main__":
    unittest.main()
