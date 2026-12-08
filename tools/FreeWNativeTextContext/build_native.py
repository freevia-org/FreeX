#!/usr/bin/env python3
"""Build and verify FreeW's pinned, package-local Cocoa text-context safety patch."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import signal
import subprocess
import sys
import tarfile
import tempfile
import zipfile
from xml.sax.saxutils import escape

EXTERNAL = Path("/Volumes/MacMini Work")
COMMIT = "a8dd6417fd8918570edefdbecd92d16ac7620069"
DEPENDENCY_COMMIT = "25062f638fc9e6446311a21fbcbfd9c08e1536e8"
DEPENDENCY_TREE = "722437248d4ede40bb8218010389340b8823c659"
DEPENDENCY_PATCH_SHA256 = "c2da5c566abc3bc29ba151fb9032ce2f6f2a5bcef2982b246ef222bbca604961"
DEPENDENCY_ARCHIVE_SHA256 = "4e91d0081bd4bf4558daad0c26c70546d4fb2f38bf51590a5124fdb52c8b5e7c"
DEPENDENCY_ARCHIVE_BYTES = 15896418
DEPENDENCY_PACKAGE_VERSION = "12.0.5-freex.grid.8.freew.3"
MANAGED_NATIVE_SHA256 = "4e15779c883557fb7163dae7790f95360a40379ebb8e63fbd20cfd1040dd5afb"
MANAGED_NATIVE_VERSION = "12.0.4+25062f638fc9e6446311a21fbcbfd9c08e1536e8"
STOCK_SHA256 = "fe903081f16cc4e7056a157454927ff6b8248017e350922d738dc1ae865ef1ff"
HEADER_SHA256 = "c2774d6f6eaa8cf4446859cb2b51ae3d9e61d4af73816f0e487083dc08592f7a"
AUTOMATION_SHA256 = "590c28b7a840ed31872541e1b7f6bf508c3b167c72de7197860f1aaaf1f1ab27"
SOURCE_SHA256 = "5a4909912e8ba73ca2186f922cf20f7c6afc0c4b55b199b8084f123148471493"
IDL_SHA256 = "80da9051949e0ea486ea68ba7ceeb6966b663118b5b562d2b8db683709334725"
PATCH_SHA256 = "a32ea93966412e1d7924ad404dee53b3f59a1f681278124eea6c830f766bb1b0"
MARKER = "FreeW_AvaloniaNative_TextContext_V1"
LIBRARY = "libAvaloniaNative.dylib"
PACKAGE_IDS = frozenset(("Avalonia", "Avalonia.Controls.ColorPicker", "Avalonia.Desktop",
    "Avalonia.Fonts.Inter", "Avalonia.FreeDesktop", "Avalonia.FreeDesktop.AtSpi", "Avalonia.HarfBuzz",
    "Avalonia.Headless", "Avalonia.Headless.NUnit", "Avalonia.Headless.Vnc", "Avalonia.Headless.XUnit",
    "Avalonia.LinuxFramebuffer", "Avalonia.Markup.Xaml.Loader", "Avalonia.Native", "Avalonia.Remote.Protocol",
    "Avalonia.Skia", "Avalonia.Themes.Fluent", "Avalonia.Themes.Simple", "Avalonia.Win32",
    "Avalonia.Win32.Interoperability", "Avalonia.X11"))


def digest(path):
    result = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            result.update(chunk)
    return result.hexdigest()


def external_path(value):
    path = Path(value).resolve()
    if not path.is_relative_to(EXTERNAL):
        raise ValueError("Task source, caches, outputs and scratch must be on the external drive: " + str(path))
    return path


def dependency_manifest_fields():
    return {"dependencyCommit": DEPENDENCY_COMMIT, "dependencyTree": DEPENDENCY_TREE,
        "dependencyPatchSha256": DEPENDENCY_PATCH_SHA256,
        "dependencyArchiveSha256": DEPENDENCY_ARCHIVE_SHA256,
        "managedNativeSha256": MANAGED_NATIVE_SHA256, "managedNativeVersion": MANAGED_NATIVE_VERSION}


def validate_review_packages(lock):
    packages = lock.get("packages")
    if type(lock.get("schemaVersion")) is not int or lock["schemaVersion"] != 2 \
            or lock.get("packageVersion") != DEPENDENCY_PACKAGE_VERSION \
            or not isinstance(packages, dict) or len(packages) != len(PACKAGE_IDS):
        raise RuntimeError("Invalid canonical schema-2 package set")
    expected_names = {name + "." + DEPENDENCY_PACKAGE_VERSION + ".nupkg": name for name in PACKAGE_IDS}
    if packages.keys() != expected_names.keys():
        raise RuntimeError("Invalid canonical package filenames")
    for name, package in packages.items():
        if not isinstance(package, dict) or package.get("id") != expected_names[name] \
                or package.get("version") != DEPENDENCY_PACKAGE_VERSION \
                or type(package.get("bytes")) is not int or package["bytes"] <= 0 \
                or not isinstance(package.get("sha256"), str) or len(package["sha256"]) != 64 \
                or any(c not in "0123456789abcdef" for c in package["sha256"]):
            raise RuntimeError("Invalid canonical package metadata: " + name)
    return packages


def validate_review_package_bytes(package, data):
    if len(data) != package["bytes"] or hashlib.sha256(data).hexdigest() != package["sha256"]:
        raise RuntimeError("Canonical package size/hash differs")


def validate_review_archive(path):
    if path.stat().st_size != DEPENDENCY_ARCHIVE_BYTES or digest(path) != DEPENDENCY_ARCHIVE_SHA256:
        raise RuntimeError("Review archive differs from the immutable v5 dependency")
    with zipfile.ZipFile(path) as archive:
        lock = json.loads(archive.read("dependency-lock.json"))
        expected = {"upstreamCommit": COMMIT, "buildSourceCommit": DEPENDENCY_COMMIT,
            "sourceTreeSha1": DEPENDENCY_TREE, "patchSha256": DEPENDENCY_PATCH_SHA256,
            "nativeSha256": STOCK_SHA256, "packageVersion": DEPENDENCY_PACKAGE_VERSION}
        if any(lock.get(key) != value for key, value in expected.items()) \
                or hashlib.sha256(archive.read("source.patch")).hexdigest() != DEPENDENCY_PATCH_SHA256:
            raise RuntimeError("Review archive source/native provenance differs from the v5 pins")
        validate_review_packages(lock)
        return lock


def modifier_case_expectations():
    """Independent manual V2 vectors, not the native modifier classifier as an oracle."""
    command, control, option, shift = 1 << 20, 1 << 18, 1 << 19, 1 << 17
    caps, function = 1 << 16, 1 << 23
    cases = []
    def add(name, initial, events, dispatches, ordinary=False):
        cases.append({"name": name, "initial": initial, "events": events,
            "dispatches": dispatches, "ordinary": ordinary})
    for name, code, flags in [("left-command", 55, command), ("right-command", 54, command),
            ("left-control", 59, control), ("right-control", 62, control),
            ("left-option", 58, option), ("right-option", 61, option),
            ("left-shift", 56, shift), ("right-shift", 60, shift)]:
        add(name, 0, [(code, flags), (code, 0)], [(code, 0, 0), (code, 1, 1)])
    for index, (flags, code) in enumerate([(command, 55), (control, 59), (option, 58), (shift, 56)]):
        add("nonmodifier-code0-" + str(index), 0, [(0, flags), (0, 0)], [(code, 0, 0), (code, 1, 1)])
    add("nonmodifier-codeK", 0, [(40, command), (40, 0)], [(55, 0, 0), (55, 1, 1)])
    add("unknown-code", 0, [(65535, shift), (65535, 0)], [(56, 0, 0), (56, 1, 1)])
    add("state-after-invalid-press", 0, [(0, command), (54, 0)], [(55, 0, 0), (55, 1, 1)])
    add("state-after-invalid-release", command, [(0, 0), (55, command)], [(55, 1, 0), (55, 0, 1)])
    add("caps-lock-forwarding", 0, [(57, caps), (57, 0)], [])
    add("function-forwarding", 0, [(63, function), (63, 0)], [])
    add("mixed-right-option-left-shift", 0, [(56, shift), (61, shift | option), (61, shift), (56, 0)],
        [(56, 0, 0), (61, 0, 1), (61, 1, 2), (56, 1, 3)])
    add("caps-function-with-command", command,
        [(63, command | function), (63, command), (57, command | caps), (57, command), (55, 0)], [(55, 1, 4)])
    add("ordinary-two-argument-forwarding", 0, [(0, 0), (0, 0)], [(0, 0, 0), (0, 1, 1)], ordinary=True)
    return cases


def validate_modifier_report(report, library, expected_hash):
    import re
    resolved = str(library.resolve())
    counters = ("invalidHintTransitionFailures", "validModifierFailures", "stateContinuityFailures",
        "contextForwardingFailures", "capsFunctionFailures", "mixedModifierFailures",
        "unexpectedFlagsDispatchFailures", "ordinaryForwardingFailures")
    if report.get("schemaVersion") != 2 or report.get("contract") != "AvnView.FlagsChanged.ScanCodeV2" \
            or report.get("cases") != 21 or report.get("imagesMatchExplicitLibrary") is not True \
            or report.get("librarySha256") != expected_hash \
            or any(report.get(key) != resolved for key in ("libraryPath", "classImage", "flagsChangedImage",
                "keyboardEventImage", "scanCodeMethodImage", "keyDownImage")) \
            or report.get("inheritedTwoArgumentWrapper") is not True \
            or report.get("scanCodeMethodArgumentCount") != 5 or report.get("scanCodeArgumentType") != "S" \
            or re.fullmatch(r"v32@0:8@16[iI]24S28", report.get("scanCodeMethodTypeEncoding", "")) is None \
            or re.fullmatch(r"v28@0:8@16[iI]24", report.get("keyboardEventTypeEncoding", "")) is None \
            or not isinstance(report.get("scanCodeCaptureImage"), str) \
            or not Path(report["scanCodeCaptureImage"]).is_absolute() \
            or report["scanCodeCaptureImage"] == resolved \
            or any(type(report.get(key)) is not int or report[key] != 0 for key in counters) \
            or report.get("failures") != []:
        raise RuntimeError("Modifier regression image/hash, selector ABI or positive controls are invalid")
    actual = report.get("caseResults")
    expected = modifier_case_expectations()
    if not isinstance(actual, list) or len(actual) != len(expected):
        raise RuntimeError("Modifier regression does not contain every V2 case")
    for row, vector in zip(actual, expected):
        inputs = [{"originalEventCode": code, "eventFlags": flags,
            "eventType": 10 + index if vector["ordinary"] else 12}
            for index, (code, flags) in enumerate(vector["events"])]
        dispatches = [{"selectedScanCode": code, "type": kind} for code, kind, _ in vector["dispatches"]]
        if not isinstance(row, dict) or row.get("name") != vector["name"] or row.get("passed") is not True \
                or row.get("inputEvents") != inputs or row.get("manualExpected") != dispatches:
            raise RuntimeError("Modifier regression case identity/input/manual vector differs")
        requests = row.get("actualRequests")
        if not isinstance(requests, list) or len(requests) != len(dispatches):
            raise RuntimeError("Modifier regression omitted or added dispatch requests")
        for request, (code, kind, event_index) in zip(requests, vector["dispatches"]):
            if not isinstance(request, dict) or any(request.get(key) != value for key, value in
                    {**inputs[event_index], "selectedScanCode": code, "type": kind,
                     "selector": "keyboardEvent:withType:scanCode:"}.items()):
                raise RuntimeError("Modifier regression selected/original scan-code request differs")
        if vector["ordinary"]:
            if row.get("contextForwardCount") != 0:
                raise RuntimeError("Modifier regression inherited-wrapper canary forwarded context")
        elif row.get("initialFlags") != vector["initial"] \
                or row.get("originalContextForwardOnceInOrder") is not True \
                or row.get("onlyModifierScanCodes") is not True:
            raise RuntimeError("Modifier regression state/context forwarding evidence differs")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source-git", required=True, help="Read-only cached upstream bare Git repository")
    parser.add_argument("--output", required=True, help="New ignored artifact directory; never overwritten")
    parser.add_argument("--dotnet", required=True, help="Installed external exact 10.0.400 dotnet executable")
    parser.add_argument("--packages", required=True, help="External global NuGet packages directory")
    parser.add_argument("--fallback-packages", action="append", default=[], help="Existing expanded read-only package cache; repeatable")
    parser.add_argument("--stock-library", required=True, help="Exact canonical native baseline (text-context failing, modifier passing; read only)")
    parser.add_argument("--review-archive", required=True, help="Immutable v5 review ZIP (read only)")
    parser.add_argument("--defer-build-server-shutdown", action="store_true",
        help="Coordinator will shut down SDK400 servers after concurrent application verification ends")
    args = parser.parse_args()
    if sys.platform != "darwin" or not EXTERNAL.is_dir():
        raise SystemExit("This task requires macOS and the mounted external drive.")
    (EXTERNAL / "Tmp").mkdir(exist_ok=True)

    tool = Path(__file__).resolve().parent
    repo = tool.parents[1]
    source_git = external_path(args.source_git)
    output = external_path(args.output)
    dotnet = external_path(args.dotnet)
    packages = external_path(args.packages)
    fallbacks = [Path(value).resolve() for value in args.fallback_packages]
    stock = Path(args.stock_library).resolve()  # Existing internal cache may be read, never modified.
    review = external_path(args.review_archive)
    validate_review_archive(review)
    if digest(stock) != STOCK_SHA256:
        raise SystemExit("Stock library must be the exact canonical v5 native")
    from validate_nil_parent_evidence import (HARNESS, RUNNER, BINARY, CONTRACT,
        HARNESS_SHA256, RUNNER_SHA256, validate_sources, validate_nil_parent_evidence)
    # Check the immutable safety harness/runner before any SDK/native operation.
    validate_sources(tool)
    patch = tool / "avalonia-12.0.4-text-context.patch"
    if output.parent == EXTERNAL:
        raise SystemExit("Use an ignored project artifacts folder, not the top of the external drive.")
    if output.exists():
        raise SystemExit("Refusing to overwrite an existing artifact directory: " + str(output))
    if digest(patch) != PATCH_SHA256:
        raise SystemExit("Native patch hash differs from the managed capability pin.")
    managed = (repo / "freew/FreeW.App.Avalonia/Editing/FreeWNativeTextContextCapability.cs").read_text()
    if 'PatchSha256 = "' + PATCH_SHA256 + '"' not in managed:
        raise SystemExit("Managed capability and native patch pins differ.")
    for path in [source_git, dotnet, packages, stock, *fallbacks]:
        if not path.exists():
            raise SystemExit("Required existing dependency is missing: " + str(path))

    output.mkdir(parents=True)
    commands = []
    env = dict(os.environ)
    env.update(DOTNET_ROOT_ARM64=str(dotnet.parent), DOTNET_HOST_PATH=str(dotnet), DOTNET_DbgEnableMiniDump="0", COMPlus_DbgEnableMiniDump="0", DOTNET_ROOT=str(dotnet.parent), PATH=str(dotnet.parent) + os.pathsep + env.get("PATH", ""),
        TMPDIR=str(EXTERNAL / "Tmp"), NUGET_PACKAGES=str(packages),
        NUGET_FALLBACK_PACKAGES=";".join(str(path) for path in fallbacks),
        NUGET_HTTP_CACHE_PATH=str(packages.parent / "v3-cache"),
        DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1", GIT_NO_LAZY_FETCH="1")
    throttle = ["pwsh", "-NoProfile", "-File", str(repo / "tools/Invoke-Throttled.ps1")]
    git = ["git", "--git-dir=" + str(source_git)]

    def run(label, arguments, cwd=None, expected=0, kind=None):
        arguments = [str(value) for value in arguments]
        if kind:
            arguments = throttle + ["-Kind", kind, "--", "/usr/bin/env",
                "DOTNET_ROOT=" + str(dotnet.parent), "DOTNET_ROOT_ARM64=" + str(dotnet.parent),
                "DOTNET_HOST_PATH=" + str(dotnet)] + arguments
        stdout = output / (label + ".stdout.log")
        stderr = output / (label + ".stderr.log")
        record = {"label": label, "arguments": arguments, "expected_exit": expected}
        commands.append(record)
        print(label + ": running", flush=True)
        with stdout.open("wb") as out, stderr.open("wb") as err:
            process = subprocess.Popen(arguments, cwd=cwd or repo, env=env, stdout=out, stderr=err,
                start_new_session=True)
            try:
                record.update(pid=process.pid, pgid=process.pid)
                code = process.wait(timeout=900)
            except BaseException:
                # Only this command's owned process group is stopped. Reap before scratch cleanup.
                if process.poll() is None:
                    try:
                        os.killpg(process.pid, signal.SIGTERM)
                    except ProcessLookupError:
                        pass
                    try:
                        process.wait(timeout=15)
                    except subprocess.TimeoutExpired:
                        os.killpg(process.pid, signal.SIGKILL)
                        process.wait()
                raise
        record["exit_code"] = code
        if code != expected:
            raise RuntimeError(label + " exited " + str(code) + "; see " + str(stdout) + " and " + str(stderr))
        print(label + ": exit " + str(code), flush=True)
        return stdout.read_text(errors="replace")

    def interrupted(_signal, _frame):
        raise KeyboardInterrupt()

    signal.signal(signal.SIGTERM, interrupted)
    signal.signal(signal.SIGINT, interrupted)
    result = {"upstreamCommit": COMMIT, **dependency_manifest_fields(), "patchSha256": PATCH_SHA256, "idlSha256": IDL_SHA256,
        "generatorVersion": "0.11.4", "runtime": "osx-arm64", "commands": commands, "result": "failed",
        "builderSourceSha256": digest(Path(__file__).resolve()),
        "modifierHarnessSha256": digest(tool / "ModifierKeyNativeTests.mm"),
        "nilParentSafetyContract": CONTRACT, "nilParentHarnessSha256": HARNESS_SHA256,
        "nilParentRunnerSha256": RUNNER_SHA256,
        "nilParentValidatorSha256": digest(tool / "validate_nil_parent_evidence.py")}
    dotnet_build_started = False
    try:
        sdk = run("sdk", [dotnet, "--version"]).strip()
        if sdk != "10.0.400":
            raise RuntimeError("Expected exact SDK 10.0.400, found " + sdk)
        result["sdk"] = sdk
        run("source-pin", git + ["cat-file", "-e", DEPENDENCY_COMMIT + "^{commit}"])
        if run("source-tree", git + ["rev-parse", DEPENDENCY_COMMIT + "^{tree}"]).strip() != DEPENDENCY_TREE:
            raise RuntimeError("Cached v5 source tree differs")
        with tempfile.TemporaryDirectory(prefix="freew-native-text-context-", dir=env["TMPDIR"]) as task:
            scratch = Path(task)
            source = scratch / "source"
            source.mkdir()
            archive = scratch / "native-source.tar"
            run("source-archive", git + ["archive", "--format=tar", "--output=" + str(archive), DEPENDENCY_COMMIT,
                "native/Avalonia.Native", "src/Avalonia.Native/avn.idl"])
            with tarfile.open(archive) as contents:
                for member in contents:
                    target = (source / member.name).resolve()
                    if not target.is_relative_to(source) or not (member.isdir() or member.isfile()):
                        raise RuntimeError("Unexpected upstream archive entry: " + member.name)
                    if member.isdir():
                        target.mkdir(parents=True, exist_ok=True)
                    else:
                        target.parent.mkdir(parents=True, exist_ok=True)
                        with contents.extractfile(member) as stream, target.open("wb") as dest:
                            shutil.copyfileobj(stream, dest)
            native_source = source / "native/Avalonia.Native/src/OSX/AvnView.mm"
            idl = source / "src/Avalonia.Native/avn.idl"
            automation = source / "native/Avalonia.Native/src/OSX/automation.mm"
            if digest(native_source) != SOURCE_SHA256 or digest(idl) != IDL_SHA256:
                raise RuntimeError("Extracted native source or IDL does not match the pinned upstream input.")
            if digest(automation) != AUTOMATION_SHA256:
                raise RuntimeError("Extracted Grid/readonly implementation differs from v5")
            run("patch-check", ["git", "apply", "--check", str(patch)], cwd=source)
            run("patch-apply", ["git", "apply", str(patch)], cwd=source)
            result["patchedAvnViewSha256"] = digest(native_source)
            if digest(automation) != AUTOMATION_SHA256 or digest(idl) != IDL_SHA256:
                raise RuntimeError("Text patch changed the v5 automation ABI/implementation")
            license_text = run("license", git + ["show", COMMIT + ":licence.md"])
            (output / "Avalonia-LICENSE.txt").write_text(license_text)
            shutil.copy2(patch, output / patch.name)

            generator = scratch / "generator"
            generator.mkdir()
            env["DOTNET_CLI_HOME"] = str(scratch / "cli-home")
            env["NUGET_SCRATCH"] = str(scratch / "nuget-scratch")
            (generator / "GenerateNativeHeader.csproj").write_text('''<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup>
  <ItemGroup><PackageReference Include="MicroCom.CodeGenerator" Version="0.11.4" /></ItemGroup>
</Project>
''')
            shutil.copy2(tool / "GenerateNativeHeader.cs", generator / "Program.cs")
            config = generator / "NuGet.Config"
            # Only already cached packages are used. A missing dependency fails without downloading
            # unexpected tools or changing the existing fallback caches.
            config.write_text('<configuration><packageSources><clear /></packageSources><fallbackPackageFolders><clear />'
                + ''.join('<add key="cache' + str(index) + '" value="' + escape(str(path), {'"': '&quot;'}) + '" />'
                    for index, path in enumerate(fallbacks)) + '</fallbackPackageFolders></configuration>')
            dotnet_build_started = True
            run("header-generator-build", [dotnet, "build", generator / "GenerateNativeHeader.csproj", "--configuration", "Release",
                "--configfile", config, "--disable-build-servers", "-p:UseSharedCompilation=false", "-p:NodeReuse=false", "/nr:false", "-m:1"], kind="Build")
            header = source / "native/Avalonia.Native/inc/avalonia-native.h"
            run("generate-header", [dotnet, generator / "bin/Release/net10.0/GenerateNativeHeader.dll", idl, header])
            result["generatedHeaderSha256"] = digest(header)
            if digest(header) != HEADER_SHA256:
                raise RuntimeError("Generated header differs from the exact v5 shared IDL header")
            shutil.copy2(header, output / "avalonia-native.h")
            xcconfig = scratch / "PathNormalization.xcconfig"
            intermediates = scratch / "xcode/Intermediates"
            xcconfig.write_text('OTHER_CFLAGS = $(inherited) "-ffile-prefix-map=' + str(source) + '=/_/Avalonia" "-fdebug-prefix-map='
                + str(source) + '=/_/Avalonia"\nOTHER_LDFLAGS = $(inherited) -Xlinker -oso_prefix -Xlinker "'
                + str(intermediates) + '/"\nDSYMUTIL_FLAGS = $(inherited) --oso-prepend-path "' + str(intermediates) + '/"\n')
            products = scratch / "native"
            run("native-build", ["xcodebuild", "-project", source / "native/Avalonia.Native/src/OSX/Avalonia.Native.OSX.xcodeproj",
                "-scheme", "Avalonia.Native.OSX", "-configuration", "Release", "-destination", "generic/platform=macOS",
                "-derivedDataPath", scratch / "xcode/DerivedData", "OBJROOT=" + str(intermediates),
                "CONFIGURATION_BUILD_DIR=" + str(products), "ARCHS=arm64 x86_64", "ONLY_ACTIVE_ARCH=NO",
                "MACOSX_DEPLOYMENT_TARGET=12.0", "CODE_SIGNING_ALLOWED=NO", "INDEX_ENABLE_DATA_STORE=NO",
                "-disableAutomaticPackageResolution", "-xcconfig", xcconfig], cwd=source, kind="Build")
            library = output / LIBRARY
            shutil.copy2(products / "libAvalonia.Native.OSX.dylib", library)
            result["preSigningLibrarySha256"] = digest(library)
            run("native-sign", ["codesign", "--force", "--sign", "-", "--identifier",
                "org.freesuite.freew.avalonia-native.text-context-v1", library])
            run("native-signature-verify", ["codesign", "--verify", "--strict", "--all-architectures", library])
            result["signedLibrarySha256"] = digest(library)
            architecture = run("native-architecture", ["lipo", "-archs", library]).strip()
            if set(architecture.split()) != {"arm64", "x86_64"}:
                raise RuntimeError("Unexpected native architecture: " + architecture)
            result["nativeArchitectures"] = sorted(architecture.split())
            build_info = run("native-minimum-os", ["xcrun", "vtool", "-show-build", library])
            import re
            if re.findall(r"\bminos\s+(\S+)", build_info) != ["12.0", "12.0"]:
                raise RuntimeError("Both native slices must require macOS12.0")
            result["minimumMacOS"] = "12.0"
            run("native-dependencies", ["otool", "-L", library])

            harness = scratch / "TextContextNativeTests"
            sdk_path = run("macos-sdk", ["xcrun", "--sdk", "macosx", "--show-sdk-path"]).strip()
            run("harness-build", ["xcrun", "clang++", "-std=c++17", "-fobjc-arc", "-arch", "arm64",
                "-isysroot", sdk_path, "-mmacosx-version-min=12.0", "-framework", "AppKit",
                tool / "TextContextNativeTests.mm", "-o", harness], kind="Build")
            stock_json = output / "stock-regression.json"
            patched_json = output / "patched-regression.json"
            run("stock-regression", [harness, stock, stock_json], expected=1, kind="Test")
            stock_report = json.loads(stock_json.read_text())
            if stock_report["rangeFailures"] <= 0 or stock_report["selectionFailures"] <= 0:
                raise RuntimeError("The existing stock binary did not reproduce both pinned native defects.")
            run("patched-regression", [harness, library, patched_json], kind="Test")
            patched_report = json.loads(patched_json.read_text())
            result["stockLibrarySha256"] = digest(stock)
            result["stockRegression"] = stock_report
            result["patchedRegression"] = patched_report
            modifier_harness = scratch / "ModifierKeyNativeTests"
            run("modifier-harness-build", ["xcrun", "clang++", "-std=c++17", "-fobjc-arc", "-arch", "arm64",
                "-isysroot", sdk_path, "-mmacosx-version-min=12.0", "-framework", "AppKit", "-framework", "Foundation",
                tool / "ModifierKeyNativeTests.mm", "-o", modifier_harness], kind="Build")
            result["modifierHarnessBinarySha256"] = digest(modifier_harness)
            stock_modifier_json = output / "stock-modifier-regression.json"
            patched_modifier_json = output / "patched-modifier-regression.json"
            # Each explicit leaf variant runs in a fresh process: Objective-C class registrations
            # cannot safely coexist for stock and patched AvnView in one test host.
            run("stock-modifier-regression", [modifier_harness, stock, stock_modifier_json], kind="Test")
            stock_modifier = json.loads(stock_modifier_json.read_text())
            validate_modifier_report(stock_modifier, stock, result["stockLibrarySha256"])
            if digest(stock) != result["stockLibrarySha256"]:
                raise RuntimeError("Stock modifier input bytes changed")
            run("patched-modifier-regression", [modifier_harness, library, patched_modifier_json], kind="Test")
            patched_modifier = json.loads(patched_modifier_json.read_text())
            validate_modifier_report(patched_modifier, library, result["signedLibrarySha256"])
            result["stockModifierRegression"] = stock_modifier
            result["patchedModifierRegression"] = patched_modifier
            shutil.copy2(tool / "ModifierKeyNativeTests.mm", output / "ModifierKeyNativeTests.mm")
            safety = output / "nil-parent-safety"
            safety.mkdir()
            for name in (HARNESS, RUNNER, "validate_nil_parent_evidence.py"):
                shutil.copy2(tool / name, safety / name)
            nil_harness = safety / BINARY
            run("nil-parent-harness-build", ["xcrun", "clang++", "-std=c++17", "-fobjc-arc", "-fblocks", "-arch", "arm64",
                "-isysroot", sdk_path, "-mmacosx-version-min=12.0", "-Wno-deprecated-declarations",
                "-framework", "AppKit", "-framework", "Foundation",
                safety / HARNESS, "-o", nil_harness], kind="Build")
            result["nilParentHarnessBinarySha256"] = digest(nil_harness)
            # The pinned runner isolates all five hazardous selectors and retains/reaps each child.
            # Stock exit1 is expected ONLY after validating five actual SIGSEGV/handler139 records.
            for variant, leaf, leaf_hash, expected in (
                    ("stock", stock, result["stockLibrarySha256"], 1),
                    ("private", library, result["signedLibrarySha256"], 0)):
                run("nil-parent-" + variant, [sys.executable, tool / RUNNER, "--execute",
                    "--binary", nil_harness, "--binary-sha256", result["nilParentHarnessBinarySha256"],
                    "--source-sha256", HARNESS_SHA256, "--library", leaf, "--library-sha256", leaf_hash,
                    "--scratch-root", env["TMPDIR"], "--output", safety / variant,
                    "--timeout-seconds", "30"], expected=expected, kind="Test")
            result["nilParentSafety"] = validate_nil_parent_evidence(
                safety, result["stockLibrarySha256"], result["signedLibrarySha256"])
            (safety / "verification.json").write_text(json.dumps(result["nilParentSafety"], indent=2) + "\n")
            result["nilParentSafetyEvidenceSha256"] = digest(safety / "verification.json")
            if digest(library) != result["signedLibrarySha256"] or digest(stock) != result["stockLibrarySha256"]:
                raise RuntimeError("Verified native library bytes changed after safety tests.")
            manifest = {"schemaVersion": 1, "contractVersion": 1, "upstreamCommit": COMMIT, **dependency_manifest_fields(),
                "patchSha256": PATCH_SHA256, "idlSha256": IDL_SHA256, "generatorVersion": "0.11.4",
                "libraryFile": LIBRARY, "librarySha256": result["signedLibrarySha256"],
                "markerSymbol": MARKER, "markerAbi": "cdecl:int32(void)",
                "nilParentSafetyContract": CONTRACT,
                "nilParentHarnessSha256": HARNESS_SHA256, "nilParentRunnerSha256": RUNNER_SHA256,
                "nilParentValidatorSha256": result["nilParentValidatorSha256"],
                "nilParentSafetyEvidenceSha256": result["nilParentSafetyEvidenceSha256"]}
            (output / "FreeW.NativeTextContext.json").write_text(json.dumps(manifest, indent=2) + "\n")
            result["result"] = "passed"
            print("Verified pre-signed library SHA256: " + result["signedLibrarySha256"], flush=True)
    except BaseException as error:
        result["error"] = type(error).__name__ + ": " + str(error)
        raise
    finally:
        # No persistent servers are requested for the generator. Still shut down after an attempted
        # build in this coordinator-granted slot. Use a separate temporary CLI home: the task's
        # original scratch was already removed, and cleanup must not recreate that deleted tree.
        try:
            if dotnet_build_started and args.defer_build_server_shutdown:
                result["buildServerShutdownDeferred"] = True
                print("SDK shutdown deferred to the coordinator; generator persistent servers were disabled.", flush=True)
            elif dotnet_build_started:
                with tempfile.TemporaryDirectory(prefix="freew-native-shutdown-", dir=env["TMPDIR"]) as shutdown:
                    env["DOTNET_CLI_HOME"] = str(Path(shutdown) / "cli-home")
                    env["NUGET_SCRATCH"] = str(Path(shutdown) / "nuget-scratch")
                    run("build-server-shutdown", [dotnet, "build-server", "shutdown"])
        finally:
            (output / "build-verification.json").write_text(json.dumps(result, indent=2) + "\n")


if __name__ == "__main__":
    main()
