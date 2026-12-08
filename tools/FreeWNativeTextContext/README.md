# FreeW Cocoa text-context and modifier safety bridge

The app-local text-context patch composes onto the complete custom dependency family `12.0.5-freex.grid.8.freew.3`, exact source `25062f638fc9e6446311a21fbcbfd9c08e1536e8`, tree `722437248d4ede40bb8218010389340b8823c659`, official base `a8dd6417fd8918570edefdbecd92d16ac7620069`. All 21 package identities belong to that same family. The package version differs from the measured assembly informational version `12.0.4+25062f638fc9e6446311a21fbcbfd9c08e1536e8`.

The immutable local review ZIP is 15,896,418 bytes, SHA256 `4e91d0081bd4bf4558daad0c26c70546d4fb2f38bf51590a5124fdb52c8b5e7c`. Its cumulative vendor `source.patch` SHA256 is `c2da5c566abc3bc29ba151fb9032ce2f6f2a5bcef2982b246ef222bbca604961`. The schema-2 lock describes the exact filename-keyed 21-package set; package bytes/sizes/hashes are checked before consumer restore. Source bundles/recipes are provenance material, not extra NuGet packages.

The actual net10.0 `Avalonia.Native.dll` SHA256 is `4e15779c883557fb7163dae7790f95360a40379ebb8e63fbd20cfd1040dd5afb`; the unmodified stock native SHA256 is `fe903081f16cc4e7056a157454927ff6b8248017e350922d738dc1ae865ef1ff`. Neither an old grid6/bookmark bridge nor a family1 assembly can substitute, even when native bytes happen to match. The runtime gate requires the exact managed version AND hash.

## Separate native contracts

The private patch SHA256 is `a32ea93966412e1d7924ad404dee53b3f59a1f681278124eea6c830f766bb1b0`. This is a different patch from the cumulative vendor patch above. The original three effects add `FreeW_AvaloniaNative_TextContext_V1`, bound native attributed-substring requests/output ranges, and normalize selection endpoints. Three additional guards make marked-text update, unmark and rectangle lookup safe when the native view has no owner; rectangle lookup initializes a supplied output range before returning no screen rectangle. No old modifier implementation or old6 native overlay is applied. The new dependency's logical modifier classifier, IME handling, ControlTab and input fixes remain intact. Grid/readonly/selection interfaces, IDL, generated header and original COM vtables are unchanged; Grid V5 and text-context marker V1 describe ABI contracts, not the package tag.

The original 19 text-context cases remain mandatory. Stock must reproduce BOTH range and selection defects (exit 1, no marker); the newly built private leaf must pass all 19 (exit 0, marker 1). The actual loaded AvnView cases exercise null/non-null output pointers, outside/overflowing requests, empty storage, UTF-16 surrogate/combining text, reversed selections and signed endpoint bounds. Stock Objective-C range exceptions are caught to retain a bounded failing baseline.

Modifier V2 is a separate **positive** contract for BOTH stock and private leaves. Its 21 cases retain all 20 original names/events plus one ordinary two-argument-wrapper forwarding canary. The capture overrides `keyboardEvent:withType:scanCode:` with uint16_t selected scan code, records the original NSEvent code separately, and leaves the real two-argument wrapper inherited. The actual class, flagsChanged, both keyboard methods and keyDown must originate in the explicit library; the exact selector ABI is checked. All requests are checked without state-only/printable filtering, including original-context forwarding once in order. Manual vectors cover valid left/right modifiers, invalid original hints, side continuity, caps/function and mixed modifiers. The new logical classifier correctly synthesizes modifier scan codes from invalid hints; the older stock6 six-failure expectation is obsolete and must not be manufactured. Raw reports preserve selected/original codes, flags and per-case assertions. These null-parent controls do not establish actual managed TopLevel reception or foreground shortcuts.

The five absent-owner controls run each hazardous selector in a fresh native child. The stock baseline records real hardware faults inside the observed selector; a signal handler writes the observation and exits without a core dump. The private leaf must return safely for all five. These controls construct an ownerless view and call its production `onClosed`; they do not prove a formerly live window retirement race, active-mark teardown, managed callback count or physical IME.

## Build and verify

Use the reviewed read-only cached Git repository containing the exact private family3 commit. An official-only cache cannot provide that unpublished commit; recover the review bundle into a separately prepared cache first. Helpers disable lazy fetching, fail on missing inputs, and never modify a cached source checkout/feed/library. No operating-system installation or downloads are required by the cached generator restore.

```sh
TMPDIR='/Volumes/MacMini Work/Tmp' python3 tools/FreeWNativeTextContext/build_native.py \
  --source-git <reviewed-read-only-bare-repository-containing-25062f63> \
  --dotnet '/Volumes/MacMini Work/Internal Offload/dotnet-sdk-10.0.400/dotnet' \
  --packages <regular-external-generator-package-cache> \
  --fallback-packages <existing-read-only-expanded-cache> \
  --review-archive <exact-family3-review.zip> \
  --stock-library <exact-fe903081-stock-native-leaf> \
  --output artifacts/freew-native-textcontext-family3-build-attempt1
```

The script validates review/source/native pins, archives only native source/IDL into owned external scratch, applies the complete private safety patch, regenerates the exact header using MicroCom.CodeGenerator 0.11.4 and SDK10.0.400, then builds universal arm64+x86_64 with minimum macOS12.0. Signed and pre-signing hashes remain separate. Both text-context contrasts and both modifier positives run in separate fresh ARM64 processes. Heavy commands use the repository throttle; owned children are reaped before scratch cleanup. The header generator has no package feed configured: a missing cached dependency fails rather than downloading a tool.

When coordinated with another application build, `--defer-build-server-shutdown` requires its owner to perform final SDK400 cleanup. Otherwise the builder shuts down its generator servers itself. Do not stop another session's active SDK.

## Verify managed/native composition

```sh
python3 tools/FreeWNativeTextContext/verify_v5_composition.py \
  --source-git <reviewed-read-only-bare-repository-containing-25062f63> \
  --review-archive <exact-family3-review.zip> \
  --native-artifacts artifacts/freew-native-textcontext-family3-build-attempt1 \
  --baseline-native <exact-historical-v4-oracle> \
  --packaged-test-artifacts <actual-family3-packaged85-artifacts> \
  --dotnet <external-sdk10.0.400>/dotnet \
  --packages <owned-external-consumer-cache> \
  --fallback-packages <existing-read-only-expanded-cache> \
  --output artifacts/freew-native-textcontext-family3-composition-attempt1
```

The consumer reruns the exact packaged-native33 identity multiset: Grid9, readonly12, selection12. Each dependency family requires a fresh canonical packaged baseline TRX and a normal source-built `Avalonia.UnitTests` fixture, pinned by their actual DLL/PDB hashes before private-leaf verification. The fixture emits no informational version/SourceLink, so neither is claimed. Actual loaded fixture/product/native paths and bytes are observed; source project references cannot substitute for package products. The separate complete85 package result does not substitute for running33 against the private leaf. Historical family2 receipts cannot satisfy the family3 source/archive/managed pins.

`verify_selection_abi.py` keeps all three original ABI/interface/identity/build controls and permits only the exact optional selection IID/method, unchanged Invoke/Expand/Toggle prefix and role-limited enabled/QI fallback. Existing negative controls reject unknown IIDs, changed base interfaces, reordered actions and broadened roles. The historical V4 falsification retains exact helper source from `ca888278` (SHA256 `73d4a7af9b56458692fa45fbc513905b1e065253a773fca122fa202110d80d3c`) and its independent frozen native oracle; the selection-aware current helpers must pass against canonical/private leaves and match its seven-node map. Old receipts are not relabeled. x86_64 evidence is structural/build/signature only; runtime controls are ARM64. No GUI/public AX/VoiceOver or full IME claim is inferred.

## Publish verified bytes

`publish_app.py` requires exact passing build and `v5-composition-verification.json` receipts, exact tracked builder/verifier/harness source, paired text19 RED/GREEN, modifier21 positives and all five stock-fault/private-return absent-owner controls. It reparses the retained raw safety observations, checks their executable/leaf/source hashes and binds the safety-evidence hash into the sealed manifest; old or incomplete receipts cannot substitute. The sealed manifest binds dependency source/tree/cumulative patch/archive, managed bridge, private patch, IDL/generator and marker ABI. It refuses dirty/different source, existing output, mismatched native evidence or older bridge bytes.

```sh
python3 tools/FreeWNativeTextContext/publish_app.py \
  --expected-commit <verified-full-application-commit> \
  --native-artifacts <fresh-verified-family3-native-artifacts> \
  --source-git <reviewed-read-only-bare-repository-containing-25062f63> \
  --output artifacts/freew-local-preview-family3-attempt1 \
  --dotnet <external-exact-sdk10.0.400>/dotnet --sdk-version 10.0.400 \
  --runtime osx-arm64 --scratch-root <owned-external-temporary-root> \
  --packages <regular-external-cache> --http-cache <external-http-cache> \
  --fallback-packages <existing-read-only-expanded-cache>
```

The default preserves stock startup and normal shipping support flags. Heavy publish/staging commands throttle internally; do not wrap the entire script again. Optional `--defer-build-server-shutdown` requires a coordinator cleanup handoff. Output is a local ad-hoc-signed ARM64 app, ZIP/SHA sidecar, source/native evidence and exact command/signature/roundtrip receipts. No upload or notarization is performed. New GUI acceptance remains separately necessary.

1. Pass the NEW actual pre-signed leaf SHA as `-p:FreeWNativeTextContextSha256=<signed hash>`; FreeW emits matching optional assembly metadata.
2. Stage and normally deep-sign the stock app, including its speech helper.
3. Copy the exact already signed private leaf into `Contents/MacOS`; put its manifest and license in `Contents/Resources`.
4. Sign only the outer app, without another deep signing that would alter the pinned leaf.
5. Strictly verify app and ZIP roundtrip; require unchanged private/speech bytes, actual ARM64 executable and manifest/managed identity.

Apple's [Code Signing In Depth](https://developer.apple.com/library/archive/technotes/tn2206/) distinguishes code and sealed resources. Cocoa activation validates the exact manifest/file/managed identities, then uses `RTLD_NOLOAD` for the already loaded app-local marker; it never loads arbitrary candidates or publishes global native exports. Missing/invalid bundle Resources evidence cannot fall back to a sidecar beside the executable. Intentional standalone probes retain their flat layout; headless/other backends remain testable.

The existing opt-in `--disable-startup-diagnostic-transports` changes only the copied app's `LSEnvironment` IPC/debugger transport entries before outer signing, records the profile and checks it after ZIP extraction. It is not the normal preview invocation. Stock defaults preserve exact plist bytes; conflicting opt-in values are rejected. No shell/global environment or release policy changes.

Run pure-Python checks with `python3 -m unittest discover -s tools/FreeWNativeTextContext -p 'test_*.py'` using owned external TMPDIR. No app/native code is loaded by those tests. Capability tests in the standard Avalonia.Tests configuration exercise fail-closed package logic with built-in support references; they are not native shipping runtime proof.
