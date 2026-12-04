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
DEPENDENCY_COMMIT = "0b2fff09b5983ea0e4d6c2d5ccb7aaf144a549d3"
DEPENDENCY_TREE = "a7a30fbbae83f4273ee24811196d36a1849957fa"
DEPENDENCY_PATCH_SHA256 = "00b184b8dbd81f7ff4c74213ad45545ca65d21e4ac8d1076acf2e896c89dbf98"
DEPENDENCY_ARCHIVE_SHA256 = "7cb0690371c9ed580ee92327f72f08cf05f5aea223da88ff17047e90624fa371"
DEPENDENCY_ARCHIVE_BYTES = 15873866
DEPENDENCY_PACKAGE_VERSION = "12.0.5-freex.grid.6.fontfeatures.7.bookmarks.1"
MANAGED_NATIVE_SHA256 = "382be99dc5bc908426897f40b581823e851596bc162d8f7262ff8eb2bb841979"
MANAGED_NATIVE_VERSION = "12.0.4+0b2fff09b5983ea0e4d6c2d5ccb7aaf144a549d3"
STOCK_SHA256 = "41461448e424fc81e5eeed8444988c44db81c98882ac5b8ccd508b005351f4e1"
HEADER_SHA256 = "c2774d6f6eaa8cf4446859cb2b51ae3d9e61d4af73816f0e487083dc08592f7a"
AUTOMATION_SHA256 = "590c28b7a840ed31872541e1b7f6bf508c3b167c72de7197860f1aaaf1f1ab27"
SOURCE_SHA256 = "d435fc8c18e9f6259786a8c5c09bc5f528754a215c9ab97996505f1eb6aa4206"
IDL_SHA256 = "80da9051949e0ea486ea68ba7ceeb6966b663118b5b562d2b8db683709334725"
PATCH_SHA256 = "bc4cee2a467a0fd2efd8c749f249f4b1ecc2ee395d11b84d4f03c69767ce8561"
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


def validate_modifier_report(report, library, expected_hash, passing):
    positive = ("validModifierFailures", "stateContinuityFailures", "contextForwardingFailures",
        "capsFunctionFailures", "mixedModifierFailures")
    resolved = str(library.resolve())
    if report.get("schemaVersion") != 1 or report.get("cases") != 20 \
            or report.get("imagesMatchExplicitLibrary") is not True \
            or report.get("librarySha256") != expected_hash \
            or any(report.get(key) != resolved for key in
                ("libraryPath", "classImage", "flagsChangedImage", "keyboardEventImage", "keyDownImage")) \
            or any(report.get(key) != 0 for key in positive):
        raise RuntimeError("Modifier regression image/hash or positive controls are invalid")
    invalid = report.get("invalidDispatchFailures")
    if passing and (invalid != 0 or report.get("failures") != []) \
            or not passing and (invalid != 6 or not isinstance(report.get("failures"), list)
                or len(report["failures"]) != 6):
        raise RuntimeError("Modifier regression did not establish the expected RED/GREEN result")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source-git", required=True, help="Read-only cached upstream bare Git repository")
    parser.add_argument("--output", required=True, help="New ignored artifact directory; never overwritten")
    parser.add_argument("--dotnet", required=True, help="Installed external exact 10.0.400 dotnet executable")
    parser.add_argument("--packages", required=True, help="External global NuGet packages directory")
    parser.add_argument("--fallback-packages", action="append", default=[], help="Existing expanded read-only package cache; repeatable")
    parser.add_argument("--stock-library", required=True, help="Exact canonical v5 native failing baseline (read only)")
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
        "modifierHarnessSha256": digest(tool / "ModifierKeyNativeTests.mm")}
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
            run("stock-modifier-regression", [modifier_harness, stock, stock_modifier_json], expected=1, kind="Test")
            stock_modifier = json.loads(stock_modifier_json.read_text())
            validate_modifier_report(stock_modifier, stock, result["stockLibrarySha256"], passing=False)
            if digest(stock) != result["stockLibrarySha256"]:
                raise RuntimeError("Stock modifier input bytes changed")
            run("patched-modifier-regression", [modifier_harness, library, patched_modifier_json], kind="Test")
            patched_modifier = json.loads(patched_modifier_json.read_text())
            validate_modifier_report(patched_modifier, library, result["signedLibrarySha256"], passing=True)
            result["stockModifierRegression"] = stock_modifier
            result["patchedModifierRegression"] = patched_modifier
            shutil.copy2(tool / "ModifierKeyNativeTests.mm", output / "ModifierKeyNativeTests.mm")
            if digest(library) != result["signedLibrarySha256"]:
                raise RuntimeError("Verified native library bytes changed after signing.")
            manifest = {"schemaVersion": 1, "contractVersion": 1, "upstreamCommit": COMMIT, **dependency_manifest_fields(),
                "patchSha256": PATCH_SHA256, "idlSha256": IDL_SHA256, "generatorVersion": "0.11.4",
                "libraryFile": LIBRARY, "librarySha256": result["signedLibrarySha256"],
                "markerSymbol": MARKER, "markerAbi": "cdecl:int32(void)"}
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
