"""Fail-closed composition identity checks, without loading native code or launching an app."""
from pathlib import Path
import tempfile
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
            "managedCases": 21, "failed": 0, "skipped": 0, "abiControls": 3,
            "nativeFakeCasesPassed": True, "independentV4CapabilityOraclePassed": True,
            "nativeArchitectures": ["arm64", "x86_64"], "runtimeArchitecture": "arm64", "scratchRemoved": True,
            "verifierSourceSha256": pins.digest(tool / "verify_v5_composition.py"),
            "expectedManagedSha256": {"Avalonia.Native": pins.MANAGED_NATIVE_SHA256}}
        publisher.verify_composition_receipt(receipt, actual_pins, self.library_hash)
        # A prior native product's successful receipt cannot approve another signed product.
        with self.assertRaises(RuntimeError):
            publisher.verify_composition_receipt(receipt, actual_pins, "b" * 64)
        # A partial suite or a missing independent baseline cannot substitute for the reviewed lane.
        for field, value in [("managedCases", 20), ("independentV4CapabilityOraclePassed", False),
                ("nativeFakeCasesPassed", False), ("verifierSourceSha256", "0" * 64)]:
            with self.subTest(field=field), self.assertRaises(RuntimeError):
                publisher.verify_composition_receipt(dict(receipt, **{field: value}), actual_pins, self.library_hash)


if __name__ == "__main__":
    unittest.main()
