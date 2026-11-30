#!/usr/bin/env python3
"""Verify an app-local native composition against immutable v5 packaged managed assets.

The upstream packaged-pair verifier remains unchanged: this separate consumer verifies
both its canonical baseline and the distinct, hash-bound FreeW override.
"""
import argparse
import base64
import hashlib
import io
import json
import os
from pathlib import Path
import re
import shutil
import signal
import subprocess
import tarfile
import tempfile
import xml.etree.ElementTree as ET
import zipfile

import build_native as pins

V4_SHA256 = "f494027f9a5825ca503854febd3046e7fbbf3aa2a8f7eb390d5aa545152f4b6e"
VERSION = "12.0.5-freex.grid.5"


def validate_composition(manifest, build, library_hash):
    expected = {**pins.dependency_manifest_fields(), "upstreamCommit": pins.COMMIT,
        "idlSha256": pins.IDL_SHA256, "patchSha256": pins.PATCH_SHA256}
    if any(manifest.get(k) != v or build.get(k) != v for k, v in expected.items()):
        raise RuntimeError("Composition source/managed/IDL provenance differs")
    if build.get("result") != "passed" or build.get("signedLibrarySha256") != library_hash \
            or manifest.get("librarySha256") != library_hash or library_hash == pins.STOCK_SHA256 \
            or build.get("nativeArchitectures") != ["arm64", "x86_64"] \
            or build.get("minimumMacOS") != "12.0" \
            or build.get("generatedHeaderSha256") != pins.HEADER_SHA256:
        raise RuntimeError("Composition is not a verified distinct universal macOS12 native build")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ["source-git", "review-archive", "native-artifacts", "baseline-native", "dotnet", "packages", "output"]:
        parser.add_argument("--" + name, required=True)
    parser.add_argument("--fallback-packages", action="append", default=[])
    args = parser.parse_args()
    bare, review, artifact, baseline, sdk, packages, output = [pins.external_path(getattr(args, n))
        for n in ["source_git", "review_archive", "native_artifacts", "baseline_native", "dotnet", "packages", "output"]]
    fallbacks = [pins.external_path(p) for p in args.fallback_packages]
    lock = pins.validate_review_archive(review)
    if pins.digest(baseline) != V4_SHA256:
        raise RuntimeError("Independent V4 oracle differs")
    manifest = json.loads((artifact / "FreeW.NativeTextContext.json").read_text())
    build = json.loads((artifact / "build-verification.json").read_text())
    library = artifact / pins.LIBRARY
    signed_hash = pins.digest(library)
    validate_composition(manifest, build, signed_hash)
    if pins.digest(artifact / "avalonia-native.h") != pins.HEADER_SHA256:
        raise RuntimeError("Composition header differs from v5")
    output.mkdir(parents=True, exist_ok=False)
    tool = Path(__file__).resolve().parent
    repo = tool.parents[1]
    throttle = ["pwsh", "-NoProfile", "-File", str(repo / "tools/Invoke-Throttled.ps1")]
    git = ["git", "--git-dir=" + str(bare)]
    commands = []
    result = {"passed": False, "nativeSha256": signed_hash, **pins.dependency_manifest_fields(),
        "verifierSourceSha256": pins.digest(Path(__file__).resolve()), "commands": commands}
    env = dict(os.environ)
    env.update(DOTNET_ROOT=str(sdk.parent), PATH=str(sdk.parent) + os.pathsep + env.get("PATH", ""),
        NUGET_PACKAGES=str(packages), DOTNET_CLI_USE_MSBUILD_SERVER="0",
        DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1")

    def run(label, kind, argv, cwd, expected=0):
        command = (throttle + ["-Kind", kind, "--"] if kind else []) + list(map(str, argv))
        record = {"label": label, "argv": command, "expected": expected}
        commands.append(record)
        print(label + ": running", flush=True)
        with (output / (label + ".log")).open("w") as log:
            child = subprocess.Popen(command, cwd=cwd, env=env, stdout=log, stderr=subprocess.STDOUT,
                start_new_session=True)
            try:
                code = child.wait(timeout=900)
            except BaseException:
                if child.poll() is None:
                    os.killpg(child.pid, signal.SIGTERM)
                    try:
                        child.wait(timeout=15)
                    except subprocess.TimeoutExpired:
                        os.killpg(child.pid, signal.SIGKILL)
                        child.wait()
                raise
        record["exit"] = code
        if code != expected:
            raise RuntimeError(label + " failed; see " + str(output / (label + ".log")))
        print(label + ": exit " + str(code), flush=True)

    def interrupted(_signal, _frame):
        raise KeyboardInterrupt()
    signal.signal(signal.SIGTERM, interrupted)
    signal.signal(signal.SIGINT, interrupted)
    try:
        with tempfile.TemporaryDirectory(prefix="freew-v5-composition-", dir=pins.EXTERNAL / "Tmp") as task:
            owned = Path(task)
            source = owned / "source"
            source.mkdir()
            env.update(TMPDIR=str(owned / "tmp"), DOTNET_CLI_HOME=str(owned / "cli-home"),
                NUGET_HTTP_CACHE_PATH=str(owned / "http-cache"),
                NUGET_PLUGINS_CACHE_PATH=str(owned / "plugins-cache"), XDG_CACHE_HOME=str(owned / "cache"))
            (owned / "tmp").mkdir()
            archive = owned / "source.tar"
            run("source-archive", None, git + ["archive", "--output=" + str(archive), pins.DEPENDENCY_COMMIT,
                "native/Avalonia.Native", "src/Avalonia.Native/avn.idl", "src/Avalonia.Native/Avalonia.Native.csproj",
                "nukebuild/Build.cs", "tests/Avalonia.Native.UnitTests", "build/avalonia.snk"], owned)
            with tarfile.open(archive) as tar:
                for member in tar:
                    destination = (source / member.name).resolve()
                    if not destination.is_relative_to(source) or not (member.isdir() or member.isfile()):
                        raise RuntimeError("Unexpected cached source archive entry")
                    if member.isdir():
                        destination.mkdir(parents=True, exist_ok=True)
                    else:
                        destination.parent.mkdir(parents=True, exist_ok=True)
                        with tar.extractfile(member) as stream, destination.open("wb") as target:
                            shutil.copyfileobj(stream, target)
            run("text-patch", None, ["git", "apply", str(tool / "avalonia-12.0.4-text-context.patch")], source)
            if pins.digest(source / "native/Avalonia.Native/src/OSX/AvnView.mm") != build.get("patchedAvnViewSha256") \
                    or pins.digest(source / "native/Avalonia.Native/src/OSX/automation.mm") != pins.AUTOMATION_SHA256 \
                    or pins.digest(source / "src/Avalonia.Native/avn.idl") != pins.IDL_SHA256:
                raise RuntimeError("Composed native source is not v5 plus the exact text patch")
            shutil.copy2(artifact / "avalonia-native.h", source / "native/Avalonia.Native/inc/avalonia-native.h")
            # The original ABI fixture's git-show calls read only the existing bare object store.
            env.update(GIT_DIR=str(bare), GIT_WORK_TREE=str(source), GIT_OPTIONAL_LOCKS="0")
            run("abi-source-controls", "Preflight", ["python3", source / "native/Avalonia.Native/tests/test_grid_bridge_contract.py"], source)
            env.pop("GIT_DIR"); env.pop("GIT_WORK_TREE")
            helpers = source / "native/Avalonia.Native/tests"
            fake = owned / "GridBridgeNativeTests"
            interop = owned / "libGridBridgeManagedInterop.dylib"
            common = ["xcrun", "clang++", "-std=c++17", "-fobjc-arc", "-arch", "arm64", "-mmacosx-version-min=12.0",
                "-Wno-deprecated-declarations", "-fmodules-cache-path=" + str(owned / "clang-cache"),
                "-framework", "AppKit", "-framework", "Foundation", "-I", source / "native/Avalonia.Native/inc",
                "-I", source / "native/Avalonia.Native/src/OSX"]
            run("fake-helper-build", "Build", common + [helpers / "GridBridgeNativeTests.mm", "-o", fake], owned)
            run("interop-helper-build", "Build", common + ["-dynamiclib", helpers / "GridBridgeManagedInterop.mm", "-o", interop], owned)
            feed = owned / "feed"
            feed.mkdir()
            package_paths = {}
            with zipfile.ZipFile(review) as zip:
                if len(lock["packages"]) != 21:
                    raise RuntimeError("Incomplete canonical package set")
                for package in lock["packages"]:
                    name = package["file"]
                    if Path(name).name != name or package["version"] != VERSION:
                        raise RuntimeError("Invalid canonical package identity")
                    data = zip.read("packages/" + name)
                    if hashlib.sha256(data).hexdigest() != package["sha256"]:
                        raise RuntimeError("Canonical package bytes differ")
                    path = feed / name
                    path.write_bytes(data)
                    package_paths[package["id"]] = path
            expected_managed = {}
            canonical = owned / "canonical-v5.dylib"
            for name, entries in {"Avalonia.Native": ["Avalonia.Native"], "Avalonia": ["Avalonia.Controls", "Avalonia.Base"]}.items():
                with zipfile.ZipFile(package_paths[name]) as zip:
                    for assembly in entries:
                        expected_managed[assembly] = hashlib.sha256(zip.read("lib/net10.0/" + assembly + ".dll")).hexdigest()
                    if name == "Avalonia.Native":
                        canonical.write_bytes(zip.read("runtimes/osx/native/libAvaloniaNative.dylib"))
            if pins.digest(canonical) != pins.STOCK_SHA256 or expected_managed["Avalonia.Native"] != pins.MANAGED_NATIVE_SHA256:
                raise RuntimeError("Canonical v5 managed/native pair differs")
            native = owned / pins.LIBRARY
            shutil.copy2(library, native)
            if pins.digest(native) != signed_hash:
                raise RuntimeError("Composed native copy differs")
            for name in ["GridBridgeTests.cs", "ValueReadOnlyBridgeTests.cs"]:
                shutil.copy2(source / "tests/Avalonia.Native.UnitTests" / name, owned / name)
            (owned / "global.json").write_text(json.dumps({"sdk": {"version": "10.0.400", "rollForward": "disable"}}))
            project = ET.Element("Project", Sdk="Microsoft.NET.Sdk")
            properties = ET.SubElement(project, "PropertyGroup")
            for key, value in {"TargetFramework": "net10.0", "OutputType": "Exe", "IsTestProject": "true",
                "UseMicrosoftTestingPlatformRunner": "true", "Nullable": "enable", "AllowUnsafeBlocks": "true",
                "AssemblyName": "Avalonia.Native.UnitTests", "SignAssembly": "true", "PublicSign": "true",
                "AssemblyOriginatorKeyFile": str(source / "build/avalonia.snk"), "TreatWarningsAsErrors": "true",
                "EnableDefaultCompileItems": "false", "RestoreFallbackFolders": ";".join(map(str, fallbacks))}.items():
                ET.SubElement(properties, key).text = value
            items = ET.SubElement(project, "ItemGroup")
            for name in ["GridBridgeTests.cs", "ValueReadOnlyBridgeTests.cs"]:
                ET.SubElement(items, "Compile", Include=name)
            for name, version in [("Avalonia", VERSION), ("Avalonia.Native", VERSION), ("xunit.v3.mtp-v2", "3.2.2")]:
                ET.SubElement(items, "PackageReference", Include=name, Version=version)
            ET.ElementTree(project).write(owned / "BridgeTests.csproj", encoding="unicode")
            config = ET.Element("configuration")
            sources = ET.SubElement(config, "packageSources"); ET.SubElement(sources, "clear")
            ET.SubElement(sources, "add", key="canonical", value=str(feed))
            ET.SubElement(sources, "add", key="nuget.org", value="https://api.nuget.org/v3/index.json")
            mapping = ET.SubElement(config, "packageSourceMapping")
            local = ET.SubElement(mapping, "packageSource", key="canonical")
            for name in sorted(package_paths): ET.SubElement(local, "package", pattern=name)
            remote = ET.SubElement(mapping, "packageSource", key="nuget.org"); ET.SubElement(remote, "package", pattern="*")
            ET.ElementTree(config).write(owned / "NuGet.Config", encoding="unicode")
            run("managed-consumer-build", "Build", [sdk, "build", owned / "BridgeTests.csproj", "--configuration", "Release",
                "--configfile", owned / "NuGet.Config", "--disable-build-servers", "-p:UseSharedCompilation=false",
                "-p:NodeReuse=false", "/nr:false", "-m:1"], owned)
            assets = json.loads((owned / "obj/project.assets.json").read_text())
            if any(v.get("type") == "project" for v in assets["libraries"].values()):
                raise RuntimeError("Consumer used source project references")
            restored = {}
            for key, value in assets["libraries"].items():
                name, version = key.rsplit("/", 1)
                if version == VERSION:
                    digest = base64.b64encode(hashlib.sha512(package_paths[name].read_bytes()).digest()).decode()
                    if value.get("sha512") != digest:
                        raise RuntimeError("Restored custom package differs from canonical ZIP")
                    restored[name] = digest
            binary = owned / "bin/Release/net10.0"
            for name, digest in expected_managed.items():
                if pins.digest(binary / (name + ".dll")) != digest:
                    raise RuntimeError("Consumer managed output differs")
            env["AVALONIA_GRID_CAPABILITY_REPORT"] = str(output / "v4-oracle.json")
            env.pop("AVALONIA_GRID_CAPABILITY_BASELINE", None)
            run("v4-oracle", "Test", [fake, baseline], owned, expected=3)
            env["AVALONIA_GRID_CAPABILITY_BASELINE"] = str(output / "v4-oracle.json")
            for name, path in [("canonical-v5", canonical), ("composition", native)]:
                env["AVALONIA_GRID_CAPABILITY_REPORT"] = str(output / (name + "-capabilities.json"))
                run(name + "-fake-controls", "Test", [fake, path], owned)
            oracle = json.loads((output / "v4-oracle.json").read_text())
            if len(oracle) != 7 or any(row["legacySettableQueryPresent"] for row in oracle.values()) \
                    or any(json.loads((output / (n + "-capabilities.json")).read_text()) != oracle for n in ["canonical-v5", "composition"]):
                raise RuntimeError("Independent selector capability oracle differs")
            env.update(AVALONIA_GRID_NATIVE_LIBRARY=str(native), AVALONIA_GRID_INTEROP_LIBRARY=str(interop),
                AVALONIA_GRID_ASSEMBLY_MANIFEST=str(output / "loaded-assemblies.json"))
            run("managed-native-controls", "Test", [sdk, binary / "Avalonia.Native.UnitTests.dll"], owned)
            text = (output / "managed-native-controls.log").read_text()
            if not all(re.search(pattern, text) for pattern in [r"total:\s*21\b", r"failed:\s*0\b", r"skipped:\s*0\b"]):
                raise RuntimeError("Expected all21 managed/native controls with no skips")
            loaded = json.loads((output / "loaded-assemblies.json").read_text())
            if {a["name"]: a["sha256"] for a in loaded["assemblies"]} != expected_managed \
                    or any(not Path(a["location"]).is_relative_to(binary) for a in loaded["assemblies"]) \
                    or loaded["nativeSha256"] != signed_hash or loaded["nativeLibrary"] != str(native):
                raise RuntimeError("Actual loaded managed/native images differ")
            if pins.digest(library) != signed_hash or pins.digest(baseline) != V4_SHA256:
                raise RuntimeError("Native input bytes changed")
            result.update(passed=True, managedCases=21, failed=0, skipped=0, abiControls=3,
                canonicalV5NativeSha256=pins.STOCK_SHA256, independentV4NativeSha256=V4_SHA256,
                independentV4CapabilityOraclePassed=True, nativeFakeCasesPassed=True,
                expectedManagedSha256=expected_managed, restoredCanonicalPackages=restored,
                nativeArchitectures=["arm64", "x86_64"], runtimeArchitecture="arm64",
                x64Qualification="structural/build/signature only; no x64 runtime",
                guiOrPublicAxVerified=False)
        result["scratchRemoved"] = not Path(task).exists()
    except BaseException as error:
        result["error"] = type(error).__name__ + ": " + str(error)
        raise
    finally:
        (output / "verification.json").write_text(json.dumps(result, indent=2) + "\n")
    # The app publisher requires this exact successful receipt as well as the text controls.
    (artifact / "v5-composition-verification.json").write_text(json.dumps(result, indent=2) + "\n")


if __name__ == "__main__":
    main()
