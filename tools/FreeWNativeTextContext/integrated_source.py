"""Offline qualification of a normal-built, already integrated native package leaf.

No patching, code generation, signing, native loading or SDK invocation occurs here.
The real family5 package pins are fixed below; missing runtime qualification refuses
activation. Historical family4 evidence is not current proof. CLI manifests cannot replace it.
"""
import collections
import hashlib
import io
import json
from pathlib import Path, PurePosixPath
import re
import shutil
import subprocess
import xml.etree.ElementTree as ET
import zipfile

MODE = "integrated-source-embedded-v1"
SOURCE = "ac1c7946221f90519a9c9923469514da39b1d5cd"
TREE = "ee1d60a330ce1429fee21c9378d8952ba40de77d"
VERSION = "12.0.5-freex.grid.8.freew.5"
VIEW = "e1604366ebff413889f887250f990e0464cd054010c4f49ec66fa59034d11516"
IDL = "06a5ebbec0207955291ec75e69dff000a436974155d959a481986b73f1a1c73c"
FAMILY4_PINS = {'mode': 'integrated-source-embedded-v1',
 'sourceCommit': '6259d929125afc52b4bc5f86ac282c3a8a0e244a',
 'sourceTree': 'eebbfca3fe740d095f0db37b84f8d4cd5214a604',
 'version': '12.0.5-freex.grid.8.freew.4',
 'viewSha256': 'e1604366ebff413889f887250f990e0464cd054010c4f49ec66fa59034d11516',
 'idlSha256': '06a5ebbec0207955291ec75e69dff000a436974155d959a481986b73f1a1c73c',
 'archiveSha256': '9c11da883db4a3ed0a6a7fa73ae72eafb084b56e94289840166617b04608076c',
 'archiveBytes': 15883919,
 'sourcePatchSha256': 'fd084229f3d0ae528af3f9e04885f4b804d162bb36ee60c23817da68654e7224',
 'nativeSha256': '332d3a4901a5efe4c273f8090a42d99328ef21af900a1f1bc165768b5e024b25',
 'managedSha256': '12a1cec181162a5eef9f073d33735ff9914ca461a908e7a2fbb425d1ce04218e',
 'managedVersion': '12.0.4+6259d929125afc52b4bc5f86ac282c3a8a0e244a',
 'headerSha256': '9ea6769ada280beec0652067e057269b4a35bbf9f613908aee9e325dc7687fbb',
 'packages': {'Avalonia': {'bytes': 9840870,
                           'sha256': '28b6c80aeb64ce8dd890bf22eca97e7ba0beaac8a29fae29bf7579746ed3912c'},
              'Avalonia.Controls.ColorPicker': {'bytes': 229720,
                                                'sha256': '8245f84ff3c7bb92d04dd7cd94e7bcff5793957375a9d8248a4ddfe905887194'},
              'Avalonia.Desktop': {'bytes': 25228,
                                   'sha256': 'd5e816087dde631ab875ac5a59a5eb917f4c5a5d0f4a506581562ebc66467243'},
              'Avalonia.Fonts.Inter': {'bytes': 1947505,
                                       'sha256': '4c5844755f0a24e012f613ea37149dacefd1ad47c2eb5d3419d100f8771742eb'},
              'Avalonia.FreeDesktop': {'bytes': 171142,
                                       'sha256': 'a33be86c7f4fdc58b7cce47184b1d63a289e7d98976a71a30678b37ab0527e16'},
              'Avalonia.FreeDesktop.AtSpi': {'bytes': 406983,
                                             'sha256': '13fa7ee5c67527dde550769e2f9f49afe85b41a1a2e403d7074eb1a597540931'},
              'Avalonia.HarfBuzz': {'bytes': 33664,
                                    'sha256': '339b4113edbbb42d88f4a73d56f733acfa29458a71d144017e4b70c06a9404cb'},
              'Avalonia.Headless': {'bytes': 80000,
                                    'sha256': '3301f9a9a4ff226db89cc9f93cb1309e1e9d43b3d568ecf663906f50130d7863'},
              'Avalonia.Headless.NUnit': {'bytes': 34170,
                                          'sha256': 'b1ad7661e123bec034bb177a942c541cb446ff301a6dfb5a6d409d7d186860b2'},
              'Avalonia.Headless.Vnc': {'bytes': 43665,
                                        'sha256': '6a773fd0c7d1570f4ffd037df4e0a827edaf4d57bac4607b7ef3a691fde1b5a8'},
              'Avalonia.Headless.XUnit': {'bytes': 43920,
                                          'sha256': '85fd98f27651137128a888a7cdd3a3610ad5b7604303159bfd8570a837bbbb00'},
              'Avalonia.LinuxFramebuffer': {'bytes': 103148,
                                            'sha256': '6a4278f6c84ace99b9b7e7f3ccd9bd1e63878db1e3d2e3e6e9cad9bad94d7d9a'},
              'Avalonia.Markup.Xaml.Loader': {'bytes': 420446,
                                              'sha256': '51624eab9ad4bace1abde3ef5c9d2f8b4f3dd70e188d969e0465774551d27017'},
              'Avalonia.Native': {'bytes': 705185,
                                  'sha256': '5a8faf0f41612ab92e1ce08118e56a441dfd3d901bfdce34552cbb4a58429f81'},
              'Avalonia.Remote.Protocol': {'bytes': 134906,
                                           'sha256': 'e3f8012eee750bda82fe701a4ae83ab85158c6f15d6d93d2f7ea8b90f8a2ba0c'},
              'Avalonia.Skia': {'bytes': 145595,
                                'sha256': '7a9b230b47122e02f87e0694502f643ffb656422c0ad535b2ba4abcb770f3156'},
              'Avalonia.Themes.Fluent': {'bytes': 253192,
                                         'sha256': 'ea8268943475396fe2a25a8453e460afd7e6ff08b45453189b490a460191c560'},
              'Avalonia.Themes.Simple': {'bytes': 164633,
                                         'sha256': '8b3d4064d270631a78b1f4f2074e5ac02ec9a469d3f0aa79cc8d05e92f116bbf'},
              'Avalonia.Win32': {'bytes': 745129,
                                 'sha256': 'e4400e27b5e793efaea5503a23da28b933fbcdcd809a53e9bb324b90d12a95e0'},
              'Avalonia.Win32.Interoperability': {'bytes': 31875,
                                                  'sha256': '5d1418a2f9f4eab795a604e1a1ce127efdbeff3a51511d535b019ff741d7b147'},
              'Avalonia.X11': {'bytes': 336872,
                               'sha256': 'bf343b2987094a6bb743b5586ee4390c99316f1aa3188bc9d802f4663b9dc5db'}},
 'managed59ReceiptSha256': '3c0d29f8c9b5307786ed5a9fb0830f37d639c94d1ea0e9d77c86d9a52c67e1cd',
 'managed59VerificationSha256': 'bdfcc5448025feb51415e4f4b8dbc26c264028bae0a38d8ea6be25a3ba3186d6',
 'legacy33BaselineSha256': 'bfe0cbb93b52b30d354a6768a13e3bedcc3371be89ec71f5008b019f3b42ffee',
 'componentReceiptSha256': '471474a703c13b5d7104d1a83ed62a124f25fa795a5bec99fc146410c8ca6c21',
 'componentMirrorSha256': '20258974fe9dd119227eca4111afa803114280acffd1a8d1c61a4242b7c25645',
 'componentTestsSha256': 'cee483ebc0e07b3bb80fa11d6be7a533237114b8f630ea319f0b7b1af5f4a703',
 'qualificationSha256': 'bfc1be0a2e4609fb0922ef565fdde3048d0ad16ea86ee04ea8209edc674587e9',
 'inspectionSha256': '8887aa1dad70af05e6e65ba5fc2a68878efc905bf5aac2d279fe6c12dc6c3e4d'}
# Historical family4 pins above are retained as data; they cannot qualify current family5.
FAMILY5_PINS = {'mode': 'integrated-source-embedded-v1',
 'sourceCommit': 'ac1c7946221f90519a9c9923469514da39b1d5cd',
 'sourceTree': 'ee1d60a330ce1429fee21c9378d8952ba40de77d',
 'version': '12.0.5-freex.grid.8.freew.5',
 'viewSha256': 'e1604366ebff413889f887250f990e0464cd054010c4f49ec66fa59034d11516',
 'idlSha256': '06a5ebbec0207955291ec75e69dff000a436974155d959a481986b73f1a1c73c',
 'archiveSha256': '760c28f12b1b6f63614cf25c948b1c723bbdb18a1dd65009e902562ed7c01de5',
 'archiveBytes': 15885561,
 'sourcePatchSha256': '4358468aa6f1eaad1b20a7edba65b0b33a86789a473c58ff5732434828917f6a',
 'nativeSha256': '68fd1d83681ff64253665ca72e4dda51f42eee16765645383c23d6cce2648353',
 'managedSha256': '426f339faabfa7ac50100f3cf98032f5d2abfab4ba107c4137de6db051e09c3c',
 'managedVersion': '12.0.4+ac1c7946221f90519a9c9923469514da39b1d5cd',
 'headerSha256': '9ea6769ada280beec0652067e057269b4a35bbf9f613908aee9e325dc7687fbb',
 'packages': {'Avalonia': {'bytes': 9840886,
                           'sha256': '8b626abaf4310afebbce4658e4af659fd025cae60a1c6c6a2cbc92fc936d28f6'},
              'Avalonia.Controls.ColorPicker': {'bytes': 229732,
                                                'sha256': '0512bdbbe69f0282ade98bb4773213baf66154088899d1ecd2c971e89c2a617c'},
              'Avalonia.Desktop': {'bytes': 25224,
                                   'sha256': '28071566d5e476545fa8b17105bfa5e773aff63f9c5ea02396f3f656ffc1ce77'},
              'Avalonia.Fonts.Inter': {'bytes': 1947520,
                                       'sha256': 'c77c43a7ce1d7408e809f9af212ad8530b1e02c01f52ba87449cb06c91e08b7b'},
              'Avalonia.FreeDesktop': {'bytes': 171136,
                                       'sha256': '5f98adff570aa13bbe7bf1dbe67a5bae964ea7decde87992b4defd41d1a2c75e'},
              'Avalonia.FreeDesktop.AtSpi': {'bytes': 406985,
                                             'sha256': '39922761332205bf6a10ac02d43326812d65a4046f281240873a20732132906c'},
              'Avalonia.HarfBuzz': {'bytes': 33665,
                                    'sha256': '3d9a587996b4d4b2a280207495c2269bd2de7f9daaa7d9ee54c1727176d662fc'},
              'Avalonia.Headless': {'bytes': 80002,
                                    'sha256': 'f4a7dfdcd2060f7427072ea049a8a7e76479c7194ec84abb2a61641ec3a919ef'},
              'Avalonia.Headless.NUnit': {'bytes': 34169,
                                          'sha256': '96b816252fc5e7e83ed8d281d1e13a6b0863b8577359e371b91bb8e2c16989cd'},
              'Avalonia.Headless.Vnc': {'bytes': 43666,
                                        'sha256': 'ae7cad7255abe6c15d87143008b575de066b93e37d7eec5ff4850d5bb110dd89'},
              'Avalonia.Headless.XUnit': {'bytes': 43936,
                                          'sha256': 'c5dbce42de790260c959a06d1757b72fac6aba78e9b6794bfb6d1242fb359099'},
              'Avalonia.LinuxFramebuffer': {'bytes': 103146,
                                            'sha256': '8ad21fca127d35e5103c4378bd5a4b0b4c42979865fafb378fc59b2ad9db75dd'},
              'Avalonia.Markup.Xaml.Loader': {'bytes': 420443,
                                              'sha256': '0b9bad0f0b289548b7ce898f37111f1796e3ad9eb53e74cf9e704ad4841a203c'},
              'Avalonia.Native': {'bytes': 705370,
                                  'sha256': '883c8655f4ba7add0c577ebb734db797a3df51ced3bf329f8e69509c46dc8be9'},
              'Avalonia.Remote.Protocol': {'bytes': 134901,
                                           'sha256': '48120c48d8c83fa7953de8a9904be1bec3ea791b784e06785adddd036a4a6f39'},
              'Avalonia.Skia': {'bytes': 145601,
                                'sha256': 'ea8beede286dd1f26d74549a3adad163ad18a68495a66f34102e8f2f51a345a8'},
              'Avalonia.Themes.Fluent': {'bytes': 253196,
                                         'sha256': '60c022a1d9dbe34bf4bea7d170d6c7735a90e769e0bf2f4b18ab1e0b3fafbd42'},
              'Avalonia.Themes.Simple': {'bytes': 164650,
                                         'sha256': '7ff51595ca09de8c24394abeb5864eed55b8c3d04c7d1557d7d9ae3f62583233'},
              'Avalonia.Win32': {'bytes': 745101,
                                 'sha256': '166d1cc7ab2d76d7d23b280a2c851d9b7ed9370a84dcd97fc41a4a1dc04b26e7'},
              'Avalonia.Win32.Interoperability': {'bytes': 31874,
                                                  'sha256': '31ff85a39c06864b5fe3a47f765d580bb8174e626482a837157940189611b0f9'},
              'Avalonia.X11': {'bytes': 336884,
                               'sha256': '8993f3801bb99c8bfcfc72672938a04e08addcb188333c0ed360ecf461a3be10'}},
 'managed60ReceiptSha256': 'e0f713f4020627e9b6ca06fbd23d47b9c4a89dbaccfd5cd3efd6a9ce23de6106',
 'managed60VerificationSha256': 'a059bd8cf1cdc35b55e458fdd8865e4c36a64e7f9f53508616330f30a209f0ff',
 'legacy33BaselineSha256': 'bfe0cbb93b52b30d354a6768a13e3bedcc3371be89ec71f5008b019f3b42ffee',
 'componentReceiptSha256': 'f94e922b83335d0136dab854de5b72be741d57de32c481ff8958f3031b9f5968',
 'componentMirrorSha256': 'c5a296e48a6286186cd73086f23476dcf91ea477e2630c8b0a9adafb9c532226',
 'componentTestsSha256': 'b9192ab88131d29c4c0ab8c09438517395f6b1d89910884b9001decc93311212',
 'qualificationSha256': 'de4dd907bc055fab1fb2a50002c1d5674b8f6f5fc7b9c999937b2ef6a4b25958',
 'inspectionSha256': 'f980c292b31f068e8078f599a63f29018323220e403bc4e9168047047645eaa4'}
LIBRARY = "libAvaloniaNative.dylib"
MANIFEST = "FreeW.NativeTextContext.json"
NEW_METHOD_COUNTS = {
    "EmptySnapshotExposesAnActualNonNullAvnStringWithNullPointerAndZeroByteLength": 1,
    "FreshLegacyClientDoesNotAdvertiseOptionalProtocolAndKeepsPreeditAndSelectionRoute": 1,
    "ClaimedClientWithNoSnapshotStillAdvertisesOptionalProtocolAndRefusesWithoutLegacyReplay": 1,
    "OldNativeWithoutOptionalQueryKeepsLegacyCompatibilityUntilProtocolIsClaimed": 1,
    "SnapshotUsesVirtualUtf16StorageWithoutChangingCanonicalGetters": 1,
    "ActualAbsoluteReplacementAndRelativeNewMarkSelectionCrossTheBridgeUnchanged": 1,
    "ValidCombiningMarkSelectionIsNotExpandedToAnEntireGrapheme": 1,
    "InsertAcceptAndCancelAreIndependentSingleRequests": 3,
    "RefusedAndUnsupportedRemainTypedWithoutLegacyCallbacks": 2,
    "AcceptedCommitAfterReentrantRetirementKeepsItsAcknowledgement": 1,
    "ObservedReplacementAcknowledgementsKeepSelectionDistinctFromEditEnd": 8,
    "ChangedLeaseAndChangedRevisionAreRefusedBeforeClientWrites": 1,
    "StaleClientNeverCallsProviderOrLegacyPreedit": 1,
    "CallbackExceptionIsNotReclassifiedAsProvenRefusal": 1,
    "GeometryReportsActualFirstFragmentAndIndependentPointHitInOriginalVisual": 1,
    "GeometryAndPointCallbacksCannotPublishAfterClientRetirement": 1,
    "SnapshotsAndRangesDeclineLossyEncodingOrSurrogateCuts": 1,
}


def require(value, message):
    if not value:
        raise RuntimeError("Integrated native qualification: " + message)


def sha(data):
    return hashlib.sha256(data).hexdigest()


def file(directory, name):
    relative = PurePosixPath(name)
    require(not relative.is_absolute() and relative.parts and
        all(p not in (".", "..") for p in relative.parts) and str(relative) == name and "\\" not in name, "unsafe evidence path")
    path = Path(directory)
    require(path.is_dir() and not path.is_symlink(), "nonregular evidence directory")
    for part in relative.parts:
        path /= part
        require(not path.is_symlink(), "symlink evidence")
    require(path.is_file(), "missing evidence: " + name)
    return path


def configured_pins(*, require_runtime=True):
    # No CLI/environment override and no truthy placeholder activation.
    validate_pins(FAMILY5_PINS, require_runtime=require_runtime)
    return dict(FAMILY5_PINS)


def validate_pins(pins, *, require_runtime=True):
    import build_native as legacy
    require(isinstance(pins, dict), "missing pin record")
    for key, value in {"mode": MODE, "sourceCommit": SOURCE, "sourceTree": TREE,
            "version": VERSION, "viewSha256": VIEW, "idlSha256": IDL,
            "managedVersion": "12.0.4+" + SOURCE}.items():
        require(pins.get(key) == value, "wrong source/mode pin: " + key)
    for key in ("archiveSha256", "sourcePatchSha256", "nativeSha256", "managedSha256",
            "headerSha256",
            "legacy33BaselineSha256", "componentReceiptSha256", "componentMirrorSha256", "componentTestsSha256", "inspectionSha256"):
        require(isinstance(pins.get(key), str) and re.fullmatch(r"[0-9a-f]{64}", pins[key]),
            "missing actual hash: " + key)
    if require_runtime:
        require(isinstance(pins.get("qualificationSha256"), str) and
            re.fullmatch(r"[0-9a-f]{64}", pins["qualificationSha256"]),
            "actual integrated runtime proof is not adopted (text19/modifier21/nil5 missing)")
    for key in ("managed60ReceiptSha256", "managed60VerificationSha256"):
        value = pins.get(key)
        require(value is None and not require_runtime or isinstance(value, str) and
            re.fullmatch(r"[0-9a-f]{64}", value), "missing actual hash: " + key)
    require(type(pins.get("archiveBytes")) is int and pins["archiveBytes"] > 0, "archive size")
    require(isinstance(pins.get("packages"), dict) and set(pins["packages"]) == legacy.PACKAGE_IDS,
        "not all21 package pins")
    for row in pins["packages"].values():
        require(isinstance(row, dict) and type(row.get("bytes")) is int and row["bytes"] > 0
            and isinstance(row.get("sha256"), str) and re.fullmatch(r"[0-9a-f]{64}", row["sha256"]),
            "invalid package pin")


def source_pins(pins, source_git):
    """Read exact cached objects; never fetch or check out a source tree."""
    import os
    command = ["git", "--git-dir", str(source_git)]
    env = dict(os.environ, GIT_NO_LAZY_FETCH="1")
    def read(*args):
        return subprocess.check_output(command + list(args), env=env)
    require(read("rev-parse", SOURCE + "^{tree}").decode().strip() == TREE, "cached source tree")
    for name, value in (("native/Avalonia.Native/src/OSX/AvnView.mm", VIEW),
            ("src/Avalonia.Native/avn.idl", IDL)):
        require(sha(read("show", SOURCE + ":" + name)) == value, "cached source: " + name)


def archive_inputs(path, pins):
    """Verify ALL packages and use the actual Native ZIP members, never loose overlays."""
    import build_native as legacy
    path = Path(path)
    require(not path.is_symlink() and path.is_file(), "nonregular review archive")
    require(path.stat().st_size == pins["archiveBytes"] and sha(path.read_bytes()) == pins["archiveSha256"],
        "archive size/hash")
    with zipfile.ZipFile(path) as archive:
        names = archive.namelist()
        require(len(names) == len(set(names)), "duplicate review ZIP members")
        lock = json.loads(archive.read("dependency-lock.json"))
        expected = {"schemaVersion": 2, "packageVersion": VERSION, "buildSourceCommit": SOURCE,
            "sourceTreeSha1": TREE, "patchSha256": pins["sourcePatchSha256"],
            "nativeSha256": pins["nativeSha256"], "managedNativeSha256": pins["managedSha256"],
            "managedNativeVersion": pins["managedVersion"], "generatedHeaderSha256": pins["headerSha256"],
            "idlSha256": IDL}
        require(all(lock.get(k) == v for k, v in expected.items()), "review lock source/native/header")
        require(sha(archive.read("source.patch")) == pins["sourcePatchSha256"], "cumulative source patch")
        package_names = {k + "." + VERSION + ".nupkg": k for k in legacy.PACKAGE_IDS}
        require(set(lock.get("packages", {})) == set(package_names), "lock package inventory")
        require({n for n in names if n.endswith(".nupkg")} == {"packages/" + n for n in package_names},
            "archive package inventory")
        native = managed = None
        assets = {}
        for name, identity in package_names.items():
            data = archive.read("packages/" + name)
            pin = pins["packages"][identity]
            require(len(data) == pin["bytes"] and sha(data) == pin["sha256"], "package bytes: " + identity)
            row = lock["packages"][name]
            require(all(row.get(k) == v for k, v in {**pin, "id": identity, "version": VERSION}.items()),
                "package lock: " + identity)
            with zipfile.ZipFile(io.BytesIO(data)) as package:
                members = package.namelist()
                require(len(members) == len(set(members)), "duplicate package member")
                nuspecs = [n for n in members if n.endswith(".nuspec")]
                require(len(nuspecs) == 1, "nuspec inventory")
                metadata = ET.fromstring(package.read(nuspecs[0]))
                def elements(local):
                    return [e for e in metadata.iter() if e.tag.rsplit("}", 1)[-1] == local]
                require([e.text for e in elements("id")] == [identity]
                    and [e.text for e in elements("version")] == [VERSION], "nuspec identity")
                require(len(elements("repository")) == 1 and elements("repository")[0].get("commit") == SOURCE,
                    "nuspec source commit")
                for dep in elements("dependency"):
                    if dep.get("id") in legacy.PACKAGE_IDS:
                        require(dep.get("version") in (VERSION, "[" + VERSION + "]"), "mixed family dependency")
                for member in members:
                    if member.startswith("lib/net10.0/") and member.endswith(".dll"):
                        digest = sha(package.read(member)); filename = PurePosixPath(member).name
                        require(filename not in assets or assets[filename] == digest, "conflicting runtime DLL")
                        assets[filename] = digest
                if identity == "Avalonia.Native":
                    native = package.read("runtimes/osx/native/" + LIBRARY)
                    managed = package.read("lib/net10.0/Avalonia.Native.dll")
        require(sha(native) == pins["nativeSha256"] and sha(managed) == pins["managedSha256"],
            "embedded managed/native bytes")
        return native, managed, archive.read("LICENSE.upstream.md"), assets


def read_trx(path, count):
    ns = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
    root = ET.fromstring(path.read_bytes())
    rows = root.findall("t:Results/t:UnitTestResult", ns)
    summary = root.find("t:ResultSummary", ns)
    require(summary is not None and summary.get("outcome") == "Completed", "TRX incomplete")
    counters = summary.find("t:Counters", ns)
    require(counters is not None and all(counters.get(k) == str(count) for k in ("total", "executed", "passed"))
        and counters.get("failed") == "0" and len(rows) == count and
        all(r.get("outcome") == "Passed" for r in rows), "TRX inventory/outcomes")
    require(not root.findall(".//t:ErrorInfo", ns), "TRX errors")
    for info in root.findall(".//t:RunInfo", ns):
        require(info.get("outcome", "").lower() not in {"error", "failed", "aborted", "timeout", "fatal"}
            and re.search(r"\b(fatal|aborted|timeout|timed out|unhandled exception)\b",
                " ".join(info.itertext()), re.I) is None, "unhealthy TRX run data")
    require(len({r.get("testId") for r in rows}) == count and
        len({r.get("executionId") for r in rows}) == count, "duplicate/missing TRX identity")
    require(all(r.get("testId") and r.get("executionId") and r.get("testName") for r in rows), "TRX identity absent")
    return [{"name": r.get("testName"), "id": r.get("testId"), "outcome": r.get("outcome")} for r in rows]


def managed60(directory, pins, assets):
    receipt_path = file(directory, "managed60/receipt.json")
    summary_path = file(directory, "managed60/VERIFICATION.json")
    require(sha(receipt_path.read_bytes()) == pins["managed60ReceiptSha256"] and
        sha(summary_path.read_bytes()) == pins["managed60VerificationSha256"], "managed60 proof pins")
    receipt, summary = json.loads(receipt_path.read_text()), json.loads(summary_path.read_text())
    require(receipt.get("candidate") == SOURCE and receipt.get("tree") == TREE and receipt.get("result") == "passed60"
        and receipt.get("nativeAfterSHA256") == pins["nativeSha256"]
        and receipt.get("headerAfterSHA256") == pins["headerSha256"]
        and receipt.get("sourceAfter") == {"head": SOURCE, "status": ""}
        and receipt.get("shutdownExitCode") == 0 and all(receipt.get(k) is True for k in
            ("sourceUnchanged", "ownProcessesTerminal", "scratchRemoved", "primaryFrameworkBytesIdentical")),
        "managed60 current-source/runtime/cleanup")
    outputs = receipt.get("outputVsPackaged", {})
    require({"Avalonia.Native.dll", "Avalonia.Base.dll", "Avalonia.Controls.dll"} <= outputs.keys(), "missing framework runtime")
    for name, row in outputs.items():
        require(name in assets and row.get("matches") is True and
            row.get("actualSHA256") == row.get("packageSHA256") == assets[name], "framework/package bytes")
    for name, value in receipt.get("retainedHashes", {}).items():
        require(sha(file(directory, "managed60/" + name).read_bytes()) == value, "retained managed bytes")
    baseline = file(directory, "managed60/historical33.trx")
    require(sha(baseline.read_bytes()) == pins["legacy33BaselineSha256"], "historical33 raw names/data baseline")
    original_names = collections.Counter(r["name"] for r in read_trx(baseline, 33))
    classes = {"composition27": (27, "TextCompositionBridgeTests"), "old9-GridBridgeTests": (9, "GridBridgeTests"),
        "old12-ValueReadOnlyBridgeTests": (12, "ValueReadOnlyBridgeTests"),
        "old12-SelectionActionBridgeTests": (12, "SelectionActionBridgeTests")}
    require(set(receipt.get("lanes", {})) == set(classes), "managed60 lane inventory")
    legacy_names = collections.Counter()
    for lane, (count, klass) in classes.items():
        path = file(directory, "managed60/trx/" + lane + ".trx")
        evidence = receipt["lanes"][lane]
        require(sha(path.read_bytes()) == evidence.get("trxSHA256"), "managed raw TRX differs")
        rows = read_trx(path, count)
        require(rows == evidence.get("rows") and all(r["name"].startswith("Avalonia.Native.UnitTests." + klass + ".")
            for r in rows), "managed raw identities/sourceclass")
        if count == 27:
            require(collections.Counter(r["name"].split("(", 1)[0].split(".")[-1] for r in rows) == NEW_METHOD_COUNTS,
                "new27 exact method/data inventory")
        else:
            legacy_names.update(r["name"] for r in rows)
    require(legacy_names == original_names, "old33 names/data changed")
    # Generated IDs are retained and compared in the actual receipt; stability is NOT required.
    pairs = {"Avalonia.Native.UnitTests", "Avalonia.UnitTests", "Avalonia.Native", "Avalonia.Base", "Avalonia.Controls"}
    require(set(receipt.get("sourceBindingExits", {})) == pairs and
        all(type(v) is int and v == 0 for v in receipt["sourceBindingExits"].values()), "managed source audit missing")
    require({b.get("stem") for b in summary.get("bindings", [])} == pairs, "source binding inventory")
    for binding in summary["bindings"]:
        stem = binding["stem"]
        path = file(directory, "managed60/bindings/" + stem + "/metadata-binding.json")
        require(sha(path.read_bytes()) == binding.get("bindingSHA256"), "binding bytes differ")
        value = json.loads(path.read_text())
        require(value.get("sourceCommitForChecksumComparison") == SOURCE and
            value.get("allTrackedDocumentChecksumsMatch") is True and value.get("trackedDocuments") and
            all(d.get("matches") is True and d.get("pdbHash") == d.get("actualHash") for d in value["trackedDocuments"])
            and value.get("pdbDebugBindings") and all(d.get("pdbGuidMatches") is True and d.get("pdbStampMatches") is True
                for d in value["pdbDebugBindings"]), "source/PDB binding failed")
        if stem not in {"Avalonia.Native.UnitTests", "Avalonia.UnitTests"}:
            require(value.get("informationalVersions") == [pins["managedVersion"]], "production informational version")
        for extension in ("dll", "pdb"):
            name = "retained-binaries/" + stem + "/" + stem + "." + extension
            require(name in receipt["retainedHashes"], "missing source-bound pair")
            if extension == "dll" and stem + ".dll" in assets:
                require(receipt["retainedHashes"][name] == assets[stem + ".dll"], "source-bound DLL/package differs")
    loaded = json.loads(file(directory, "managed60/runtime-assembly-manifest.json").read_text())
    require(loaded.get("nativeSha256") == pins["nativeSha256"] and
        {x.get("name") for x in loaded.get("assemblies", [])} == {"Avalonia.Native", "Avalonia.Base", "Avalonia.Controls"}
        and all(x.get("sha256") == assets[x["name"] + ".dll"] for x in loaded["assemblies"]), "loaded bridge/package proof")


def validate(directory, archive, pins):
    """Offline verification only. Unknown or still missing runtime proof pins refuse."""
    import build_native as legacy
    from validate_integrated_nil_parent import validate_integrated_nil_parent_evidence
    validate_pins(pins)
    native, managed, license_text, assets = archive_inputs(archive, pins)
    qualification = file(directory, "qualification.json")
    require(sha(qualification.read_bytes()) == pins["qualificationSha256"], "unpinned qualification")
    q = json.loads(qualification.read_text())
    expected = {"mode": MODE, "sourceCommit": SOURCE, "sourceTree": TREE, "nativeSha256": pins["nativeSha256"],
        "managedSha256": pins["managedSha256"], "headerSha256": pins["headerSha256"], "idlSha256": IDL,
        "sdk": "10.0.400", "runtime": "osx-arm64"}
    require(all(q.get(k) == v for k, v in expected.items()) and q.get("patchApplied") is False,
        "qualification source/mode/patch provenance")
    retained = q.get("files")
    required = {"text-context19.json", "modifier21.json", "avalonia-native.h", "normal-native-inspection.json",
        "TextContextNativeTests.mm", "ModifierKeyNativeTests.mm", "text-context-executable", "modifier-executable",
        "native-composition.stdout", "native-composition-receipt.json", "managed60/receipt.json"}
    require(isinstance(retained, dict) and required <= set(retained), "missing raw proof inventory")
    for name, value in retained.items():
        require(isinstance(value, str) and re.fullmatch(r"[0-9a-f]{64}", value) and
            sha(file(directory, name).read_bytes()) == value, "retained proof hash: " + name)
    require(retained["avalonia-native.h"] == pins["headerSha256"] and
        retained["normal-native-inspection.json"] == pins["inspectionSha256"], "normal producer inspection/header")
    inspection = json.loads(file(directory, "normal-native-inspection.json").read_text())
    require(inspection == {"nativeSHA256": pins["nativeSha256"], "architectures": ["arm64", "x86_64"],
        "minimumMacOS": "12.0", "strictSignatureExit": 0, "markerSymbolObserved": True, "nativeCodeExecuted": False},
        "native architecture/signature/marker provenance")
    tasks = q.get("tasks")
    require(isinstance(tasks, dict) and set(tasks) == {"text19", "modifier21"}, "runtime task inventory")
    for task, source_name, binary_name in ((tasks["text19"], "TextContextNativeTests.mm", "text-context-executable"),
            (tasks["modifier21"], "ModifierKeyNativeTests.mm", "modifier-executable")):
        require(type(task.get("exitCode")) is int and task["exitCode"] == 0 and task.get("terminalReaped") is True
            and task.get("libraryBeforeSha256") == task.get("libraryAfterSha256") == pins["nativeSha256"]
            and task.get("binaryBeforeSha256") == task.get("binaryAfterSha256") == retained[binary_name]
            and task.get("sourceSha256") == retained[source_name] == sha(Path(__file__).with_name(source_name).read_bytes()),
            "native runtime task binding")
    text = json.loads(file(directory, "text-context19.json").read_text())
    require(text == {"contractVersion": 1, "cases": 19, "rangeFailures": 0, "selectionFailures": 0, "failures": []},
        "text19 positive controls")
    modifier = json.loads(file(directory, "modifier21.json").read_text())
    require(isinstance(modifier.get("libraryPath"), str) and Path(modifier["libraryPath"]).is_absolute(), "modifier explicit leaf")
    legacy.validate_modifier_report(modifier, Path(modifier["libraryPath"]), pins["nativeSha256"])
    managed60(directory, pins, assets)
    require(file(directory, "native-composition.stdout").read_text().strip() == "COMPOSITION_PROTOCOL checks=44 failures=0",
        "actual native mirror component controls")
    component = file(directory, "native-composition-receipt.json")
    require(sha(component.read_bytes()) == pins["componentReceiptSha256"], "native component raw receipt")
    c = json.loads(component.read_text())
    require(c.get("nativeExitCode") == 0 and c.get("generatedHeaderSHA256") == pins["headerSha256"] and
        c.get("sourcePinsAfter", {}).get("native/Avalonia.Native/src/OSX/AvnTextComposition.h") == pins["componentMirrorSha256"] and
        c.get("sourcePinsAfter", {}).get("native/Avalonia.Native/tests/TextCompositionProtocolTests.mm") == pins["componentTestsSha256"] and
        c.get("ownProcessesTerminal") is True and c.get("scratchRemoved") is True and c.get("sourceUnchanged") is True,
        "component source/header equivalence (not production-dylib runtime)")
    for folder in ("managed60", "nil-parent-safety"):
        require((Path(directory) / folder).is_dir(), "missing proof directory: " + folder)
        for path in (Path(directory) / folder).rglob("*"):
            if path.is_file() or path.is_symlink():
                require(str(path.relative_to(directory)) in retained, "unsealed proof file")
    safety = validate_integrated_nil_parent_evidence(Path(directory) / "nil-parent-safety", pins["nativeSha256"])
    require(json.loads(file(directory, "nil-parent-safety/verification.json").read_text()) == safety,
        "positive nil5 summary differs from raw data")
    return q, native, managed, license_text, safety


def qualify(directory, archive, source_git, output):
    """Stage already verified embedded bytes; never generate/sign/repatch a library."""
    pins = configured_pins()
    source_pins(pins, source_git)
    q, native, _, license_text, safety = validate(directory, archive, pins)
    output = Path(output).resolve()
    import build_native as legacy
    require(output.is_relative_to(legacy.EXTERNAL), "output is not external")
    ancestor = output.parent
    while not ancestor.exists():
        ancestor = ancestor.parent
    root = Path(subprocess.check_output(["git", "-C", str(ancestor), "rev-parse", "--show-toplevel"], text=True).strip()).resolve()
    relative = output.relative_to(root)
    require(relative.parts and relative.parts[0] == "artifacts", "output must be ignored artifacts")
    require(subprocess.run(["git", "-C", str(root), "check-ignore", "--quiet", "--", str(relative)]).returncode == 0,
        "output is not ignored")
    require(not output.exists(), "output already exists")
    output.mkdir(parents=True)
    # All user-selected input validation precedes creation of any output.
    target = output / "integrated-evidence"
    target.mkdir()
    for name, expected in {**q["files"], "qualification.json": pins["qualificationSha256"]}.items():
        dest = target / name
        dest.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(file(directory, name), dest)
        require(sha(dest.read_bytes()) == expected, "proof changed during staging")
    shutil.copy2(archive, output / "review.zip")
    (output / LIBRARY).write_bytes(native)
    (output / "Avalonia-LICENSE.txt").write_bytes(license_text)
    manifest = capability(pins)
    (output / MANIFEST).write_text(json.dumps(manifest, indent=2) + "\n")
    verification = {**manifest, "result": "passed", "signedLibrarySha256": pins["nativeSha256"],
        "runtime": q["runtime"], "sdk": q["sdk"], "nilParentSafety": safety,
        "nilParentSafetyEvidenceSha256": q["files"]["nil-parent-safety/verification.json"]}
    (output / "build-verification.json").write_text(json.dumps(verification, indent=2) + "\n")
    (output / "v5-composition-verification.json").write_bytes(file(directory, "managed60/VERIFICATION.json").read_bytes())
    verify_artifact(output, pins, q["runtime"], q["sdk"])


def capability(pins):
    import build_native as legacy
    return {"schemaVersion": 1, "contractVersion": 1, "nativeSourceMode": MODE,
        "upstreamCommit": legacy.COMMIT, "dependencyCommit": SOURCE, "dependencyTree": TREE,
        "dependencyPatchSha256": pins["sourcePatchSha256"], "dependencyArchiveSha256": pins["archiveSha256"],
        "managedNativeSha256": pins["managedSha256"], "managedNativeVersion": pins["managedVersion"],
        "patchSha256": legacy.PATCH_SHA256, "patchApplied": False, "idlSha256": IDL,
        "generatedHeaderSha256": pins["headerSha256"], "generatorVersion": "0.11.4",
        "libraryFile": LIBRARY, "librarySha256": pins["nativeSha256"],
        "embeddedNativeSha256": pins["nativeSha256"],
        "markerSymbol": legacy.MARKER, "markerAbi": "cdecl:int32(void)",
        "integratedQualificationSha256": pins["qualificationSha256"]}


def verify_artifact(directory, pins, runtime, sdk):
    directory = Path(directory)
    q, native, _, _, safety = validate(directory / "integrated-evidence", file(directory, "review.zip"), pins)
    manifest = json.loads(file(directory, MANIFEST).read_text())
    require(manifest == capability(pins), "capability manifest differs")
    require(file(directory, LIBRARY).read_bytes() == native, "staged native differs from embedded package leaf")
    verification = json.loads(file(directory, "build-verification.json").read_text())
    require(verification == {**manifest, "result": "passed", "signedLibrarySha256": pins["nativeSha256"],
        "runtime": q["runtime"], "sdk": q["sdk"], "nilParentSafety": safety,
        "nilParentSafetyEvidenceSha256": q["files"]["nil-parent-safety/verification.json"]}, "staged verification differs")
    require(runtime == q["runtime"] and sdk == q["sdk"], "runtime/SDK differs")
    require(file(directory, "v5-composition-verification.json").read_bytes() ==
        file(directory / "integrated-evidence", "managed60/VERIFICATION.json").read_bytes(), "staged ABI receipt differs")
    require(sha(file(directory, "Avalonia-LICENSE.txt").read_bytes()) == sha(archive_inputs(file(directory, "review.zip"), pins)[2]),
        "license differs")
    return verification, manifest, pins["nativeSha256"]


def publisher_pins(tool, repo):
    """Explicit mode only; current .3 app constants still refuse unadopted .4."""
    import build_native as legacy
    p = configured_pins()
    result = {"COMMIT": legacy.COMMIT, "SOURCE_SHA256": VIEW, "IDL_SHA256": IDL,
        "PATCH_SHA256": legacy.PATCH_SHA256, "MARKER": legacy.MARKER, "LIBRARY": LIBRARY,
        "STOCK_SHA256": legacy.STOCK_SHA256, "DEPENDENCY_COMMIT": SOURCE, "DEPENDENCY_TREE": TREE,
        "DEPENDENCY_PATCH_SHA256": p["sourcePatchSha256"], "DEPENDENCY_ARCHIVE_SHA256": p["archiveSha256"],
        "MANAGED_NATIVE_SHA256": p["managedSha256"], "MANAGED_NATIVE_VERSION": p["managedVersion"],
        "NATIVE_MODE": MODE, "INTEGRATED_PINS": p}
    # The historical patch remains lineage, and must not silently be replaced or applied.
    require(sha((tool / "avalonia-12.0.4-text-context.patch").read_bytes()) == legacy.PATCH_SHA256, "historical patch lineage")
    current = (repo / "freew/FreeW.App.Avalonia/Editing/FreeWNativeTextContextCapability.cs").read_text()
    for key, name in (("UpstreamCommit", "COMMIT"), ("PatchSha256", "PATCH_SHA256"), ("IdlSha256", "IDL_SHA256"),
            ("MarkerSymbol", "MARKER"), ("LibraryFileName", "LIBRARY"), ("DependencyCommit", "DEPENDENCY_COMMIT"),
            ("DependencyTree", "DEPENDENCY_TREE"), ("DependencyPatchSha256", "DEPENDENCY_PATCH_SHA256"),
            ("DependencyArchiveSha256", "DEPENDENCY_ARCHIVE_SHA256"), ("ManagedNativeSha256", "MANAGED_NATIVE_SHA256"),
            ("ManagedInformationalVersion", "MANAGED_NATIVE_VERSION")):
        require(key + ' = "' + result[name] + '"' in current, "managed capability adoption missing: " + key)
    # Require explicit executable VerifyPackage guards, not constants alone or comments.
    start = current.find("internal static bool VerifyPackage(")
    end = current.find("private static bool IsSha256", start)
    require(start >= 0 and end > start, "managed capability verifier shape changed")
    code = re.sub(r"//[^\n]*|/\*[\s\S]*?\*/", "", current[start:end])
    code = re.sub(r"\s+", "", code)
    for key, name, value in (("nativeSourceMode", "NativeSourceMode", MODE),
            ("generatedHeaderSha256", "GeneratedHeaderSha256", p["headerSha256"]),
            ("embeddedNativeSha256", "EmbeddedNativeSha256", p["nativeSha256"]),
            ("integratedQualificationSha256", "IntegratedQualificationSha256", p["qualificationSha256"])):
        require(name + ' = "' + value + '"' in current and
            '||root.GetProperty("' + key + '").GetString()!=' + name in code,
            "integrated managed capability guard missing: " + key)
    require('||root.GetProperty("patchApplied").GetBoolean()' in code, "managed capability must reject applied patch")
    return result


def main(argv=None):
    import argparse
    import build_native as legacy
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=("qualify", "verify"))
    parser.add_argument("--source-git", required=True)
    parser.add_argument("--review-archive")
    parser.add_argument("--integrated-evidence")
    parser.add_argument("--output")
    parser.add_argument("--native-artifacts")
    args = parser.parse_args(argv)
    pins = configured_pins()  # No output, SDK, signing or native loading before this guard.
    source_pins(pins, legacy.external_path(args.source_git))
    if args.action == "qualify":
        require(args.review_archive and args.integrated_evidence and args.output, "qualify inputs missing")
        qualify(legacy.external_path(args.integrated_evidence), legacy.external_path(args.review_archive),
            legacy.external_path(args.source_git), legacy.external_path(args.output))
    else:
        require(args.native_artifacts, "verify artifact missing")
        verify_artifact(legacy.external_path(args.native_artifacts), pins, "osx-arm64", "10.0.400")


if __name__ == "__main__":
    main()
