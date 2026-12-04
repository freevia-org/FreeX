# FreeW Cocoa text-context and modifier safety bridge

The dependency retains known line and rectangle primitives, snapshots their geometry and transforms, and preserves native replay of complex rounded rectangles and shadows. It also retains the prior logical drawing-transform and owned Skia font-stream fixes. The native Cocoa patch and ABI are unchanged.

The text patch must be composed onto custom dependency `12.0.5-freex.grid.6.fontfeatures.7.bookmarks.1`, exact local source `0b2fff09b5983ea0e4d6c2d5ccb7aaf144a549d3` (official base `a8dd6417fd8918570edefdbecd92d16ac7620069`). It fixes native substring bounds/output handling, normalizes Cocoa selection ranges, rejects character-key dispatch from malformed modifier-only events, and adds `FreeW_AvaloniaNative_TextContext_V1`. The composition preserves v5 Grid/readonly optional interfaces and the original COM vtables. All 21 reviewed packages remain immutable; this creates an app-local native override. The package's grid.6/fontfeatures tag does not rename the unchanged native Grid V5 interfaces, verifier receipt contract or text-context marker ABI V1.

The review ZIP includes 21 packages plus source, recipes, dependency lock, LICENSE and NOTICE (29 entries); the generic bootstrap extracts only the pinned package set. The exact review ZIP is 15,873,866 bytes, SHA256 `7cb0690371c9ed580ee92327f72f08cf05f5aea223da88ff17047e90624fa371`. Its source tree is `a7a30fbbae83f4273ee24811196d36a1849957fa`, cumulative dependency patch SHA256 `00b184b8dbd81f7ff4c74213ad45545ca65d21e4ac8d1076acf2e896c89dbf98`. The measured net10.0 `Avalonia.Native.dll` SHA256 is `382be99dc5bc908426897f40b581823e851596bc162d8f7262ff8eb2bb841979`, with informational version `12.0.4+0b2fff09b5983ea0e4d6c2d5ccb7aaf144a549d3`; that assembly version is distinct from the package version. The freshly measured stock dependency native bytes are SHA256 `41461448e424fc81e5eeed8444988c44db81c98882ac5b8ccd508b005351f4e1`. This combined source retains the bookmark lifetime fixes and FreeW font-feature/note drawing changes. Packaging requires fresh matching native text-context, modifier, Grid/selection, and application verification receipts for this pair. Earlier dependency receipts cannot be relabeled; synthetic bookmark controls do not establish physical macOS permission behavior.

This is a text-context safety contract. Inline preedit, native replacement ranges and Cocoa reset behavior remain separate IME work.

## Build and verify

Use a reviewed read-only bare repository containing the exact private dependency commit and an expanded package cache. The official upstream cache alone does not contain this unpublished commit; the review archive's source bundle recovers it from the official base into a separately prepared repository. The helpers disable Git lazy fetching and fail if required objects are missing. The script validates the exact review ZIP, archives only v5 native source and IDL into owned external scratch, and applies the AvnView-only text patch. It regenerates the exact v5 header with MicroCom.CodeGenerator 0.11.4 and builds arm64+x86_64 with minimum macOS 12.0 using installed Xcode. Canonical v5 must reproduce the text/modifier failures and the signed composition must pass in separate ARM64 processes. No cached worktree, feed or library is modified.

```sh
TMPDIR='/Volumes/MacMini Work/Tmp' python3 tools/FreeWNativeTextContext/build_native.py \
  --source-git <reviewed-read-only-bare-repository-containing-0b2fff09> \
  --dotnet '/Volumes/MacMini Work/Internal Offload/dotnet-sdk-10.0.400/dotnet' \
  --packages '/Volumes/MacMini Work/Internal Offload/NuGet/packages' \
  --fallback-packages '/Volumes/MacMini Work/Internal Offload/Source Caches/Avalonia-grid-bridge-build/packages' \
  --fallback-packages "$HOME/.nuget/packages" \
  --review-archive <external-cached-fontfeatures.6-review.zip> \
  --stock-library <exact-canonical-v5-native-library> \
  --output artifacts/freew-native-fontfeatures6-build-attempt1
```

Heavy commands use the repository throttle. Scratch folders are removed on success, failure or interruption; child commands are reaped before removal. Compiled libraries, manifests and verification logs stay in ignored artifacts. Existing source/prototype and NuGet fallback caches are read only. The generator restores from cached packages with no package feed configured; a missing dependency fails the task.

When another coordinated application build is active, pass `--defer-build-server-shutdown` and arrange the final SDK400 shutdown with its owner. The tiny generator disables persistent build servers. The script records this explicit cleanup handoff rather than stopping an active application compiler.

## Publish the verified bytes

Require both `build-verification.json` with `result: passed` and a matching `v5-composition-verification.json`. Produce the latter with the separate strict verifier:

```sh
python3 tools/FreeWNativeTextContext/verify_v5_composition.py \
  --source-git <reviewed-read-only-bare-repository-containing-0b2fff09> \
  --review-archive <external-cached-fontfeatures.6-review.zip> \
  --native-artifacts artifacts/freew-native-fontfeatures6-build-attempt1 \
  --baseline-native <exact-frozen-v4-native-oracle> \
  --packaged-test-artifacts <completed-fontfeatures.6-package-consumer-artifacts> \
  --dotnet <external-sdk10.0.400>/dotnet \
  --packages <external-owned-consumer-package-cache> \
  --fallback-packages <existing-expanded-read-only-package-cache> \
  --output artifacts/freew-native-fontfeatures6-composition-attempt1
```

The immutable vendor source oracle predates the optional selection action and requires whole-body Press equality. `verify_selection_abi.py` preserves its three original base-interface/property/IID, identity/ownership, and shared-IDL/build checks; it permits only the exact additional selection IID/method, unchanged Invoke/Expand/Toggle prefix and exact role-limited live enabled/QI fallback. The original vendor script is not modified or reported green. Negative source controls reject unknown IIDs, base changes, reordered actions and broadened roles.

The historical V4 falsification uses the exact pinned pre-selection helper source from `ca888278` (SHA256 `73d4a7af9b56458692fa45fbc513905b1e065253a773fca122fa202110d80d3c`) and still requires its expected failure plus seven-node capability map. The unchanged selection-aware helper introduced at `ba1cba4b` retains every selection assertion and must pass against both the current stock and new composed libraries; both must match the independent V4 capability map. Helper binaries are retained separately from shipping output.

The verifier requires the schema-2 filename-keyed dictionary with the exact 21 package IDs, filenames and version, and checks every package's byte count and hash. It builds the original v5 native helpers and a fresh NuGet-only consumer, and checks actual loaded managed/composed-native hashes. It retains the three ABI controls, native Grid/readonly controls, all 33 managed/native cases (including 12 selection-action cases) and independent V4 capability oracle. Supply `--packaged-test-artifacts` pointing to the authenticated `.6` packaged-consumer directory. The test-only normal `Avalonia.UnitTests` fixture DLL/PDB is hash-bound; Core and other framework assemblies come exclusively from the immutable package feed. Raw TRX must be complete, all-passed, and match the actual packaged33 case identities. Actual loaded fixture and package-product paths/hashes are checked. The verifier retains test/fixture bytes; no fixture informational-version or SourceLink claim is inferred. The canonical packaged-pair recipe is unchanged. Runtime evidence is ARM64; x86_64 is build/structural/signature evidence only. These helpers establish no GUI, public AX or VoiceOver behavior. Heavy work uses the throttle; external scratch is removed on success/failure. The verifier disables persistent consumer servers; SDK shutdown stays coordinated with other sessions.

Pre-signing and signed hashes are separate evidence. `FreeW.NativeTextContext.json` pins the signed library, dependency source/tree/review archive/complete patch, exact managed bridge, v5 IDL, text patch, generator and marker ABI. The publisher requires the exact composition verifier source hash and its complete successful receipt.

`publish_app.py` implements the complete local packaging sequence below. Run it only after the application changes have passed verification and are committed. It refuses dirty source, a different full commit SHA, an existing output directory, mismatched native evidence or a different managed native dependency. All writable cache, SDK, scratch and artifact paths must be on the project's external volume. The existing upstream bare repository and fallback package caches are read only; no source checkout or operating-system font/library installation is performed.

```sh
python3 tools/FreeWNativeTextContext/publish_app.py \
  --expected-commit <verified-full-source-commit> \
  --native-artifacts <verified-native-artifacts-directory> \
  --source-git <reviewed-read-only-bare-repository-containing-0b2fff09> \
  --output artifacts/freew-local-preview-fontfeatures6-attempt1 \
  --dotnet <external-exact-sdk-directory>/dotnet \
  --sdk-version 10.0.400 \
  --runtime osx-arm64 \
  --scratch-root <external-temporary-root> \
  --packages <external-NuGet-package-cache> \
  --http-cache <external-NuGet-http-cache> \
  --fallback-packages <existing-expanded-package-cache>
```

Repeat `--fallback-packages` for additional existing caches. The publisher checks native source and IDL hashes in the exact cached v5 dependency commit. Every heavy publish/staging command uses the throttle internally. Do not wrap the whole script again. Use `--defer-build-server-shutdown` only when a coordinator has accepted the cleanup handoff.

The output contains `FreeW.app`, a ZIP and SHA256 sidecar, command logs, a copy of the native patch/license/regression evidence, and `publish-verification.json` with source commit/tree, SDK/runtime, unsigned and signed native hashes, managed dependency pins and ZIP-roundtrip verification. Scratch directories and owned child processes are cleaned on completion or interruption. This produces an ad-hoc-signed local preview; it performs no upload or notarization and does not establish full IME support.

For a local preview that blocks before managed startup while creating CoreCLR diagnostic transport endpoints, append `--disable-startup-diagnostic-transports`. This explicit opt-in sets only `DOTNET_EnableDiagnostics_IPC=0` and `DOTNET_EnableDiagnostics_Debugger=0` in the copied app's `Info.plist` `LSEnvironment`, before the final outer signature. It disables diagnostics IPC and debugger startup transports for that app launch; diagnostic/debugger attachment is unavailable. Other plist and environment entries are preserved; incompatible entries fail packaging. The default leaves the stock plist bytes unchanged. No shell environment, system setting, runtime configuration or release packaging path is changed. `publish-verification.json` records the selected profile, effective entries and plist hashes, which are checked after signing and ZIP extraction.

Run the pure-Python publisher checks with `python3 -m unittest discover -s tools/FreeWNativeTextContext -p test_publish_app.py`; no application or native build is performed.

The actual net10.0 `Avalonia.Native.dll` must match the measured SHA256 and informational version pinned above. The package version is a different identifier. The runtime gate checks both the already loaded managed assembly's version and file hash. Old official 12.0.4/FreeW 7a/grid.5 overrides and broad version matches are refused.

1. Pass the pre-signed library's SHA256 to `dotnet publish` as `-p:FreeWNativeTextContextSha256=<signed hash>`. The FreeW project emits the optional `FreeW.NativeTextContext.Sha256` assembly metadata.
2. Package the stock publish output and perform the normal deep ad-hoc signing of the app.
3. Replace only `FreeW.app/Contents/MacOS/libAvaloniaNative.dylib` with the exact pre-signed artifact. Put `FreeW.NativeTextContext.json` and the preserved `FreeW.NativeTextContext.LICENSE.txt` in `FreeW.app/Contents/Resources`; neither sidecar belongs in `Contents/MacOS`. Check that the copied library hash still matches the managed metadata and resource manifest.
4. Sign the outer app only (`codesign --force --sign - FreeW.app`), without `--deep`. A later deep signing would change the pinned nested library bytes.
5. Verify the app using `codesign --verify --deep --strict`, then verify again after ZIP extraction. Confirm the nested library hash remains unchanged and perform native app QA.

Apple's [macOS Code Signing In Depth](https://developer.apple.com/library/archive/technotes/tn2206/) and [Code Signing Guide](https://developer.apple.com/library/archive/documentation/Security/Conceptual/CodeSigningGuide/Procedures/Procedures.html) distinguish code from resources. The manifest and license are sealed as bundle resources; the signed native library stays in the executable directory. The publisher verifies these locations before outer signing, after signing, and after ZIP extraction.

For a `*.app/Contents/MacOS` executable directory, the product gate requires the manifest in the sibling `Contents/Resources` directory. A missing or invalid resource manifest cannot fall back to a copy beside the library. Deliberate standalone publish outputs and private probes outside an app bundle retain the flat layout, with the manifest beside the library.

The product gate applies only to actual Cocoa native handles. It validates the managed hash, manifest and file bytes once, then uses `RTLD_NOLOAD` to inspect the already loaded app-local library. It never loads a candidate library or changes global native exports. Stock or incomplete packages keep the Cocoa client detached; headless and other platform client plumbing remain testable.

## Upstream contract

The patched `attributedSubstringForProposedRange:actualRange:` treats `actualRange` as an output, intersects oversized requests with storage, returns `nil` for an outside location, and avoids unsigned addition before clipping. Empty ranges at storage end remain valid. `setSelection` clamps signed endpoints to storage bounds and converts either direction into a valid unsigned Cocoa range.

The modifier regression harness runs stock and patched libraries in separate processes, verifies the actual class/method image paths and library hashes, and exercises the compiled `flagsChanged:` handler. Its 20 cases cover nonmodifier event codes, left/right Command/Control/Option/Shift, Fn/Caps Lock forwarding, mixed modifiers and state updates after invalid packets. Only managed key dispatch is guarded; modifier-state updates, input-context forwarding and the superclass call always remain. Genuine letter key-down/up paths are unchanged. The original 19 text-context cases remain required, and the publisher also requires the paired modifier reports and exact harness source. End-to-end CmdA/CmdK behavior still needs native application QA; the null-parent harness does not claim that coverage.

The native harness uses the actual loaded `AvnView`, including null and non-null output pointers, out-of-bounds and overflowing requests, empty storage, UTF-16 surrogate/combining text, reversed selection and signed endpoint bounds. It catches the stock Objective-C range exceptions to retain a safe failing baseline.
