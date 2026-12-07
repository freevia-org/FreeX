# FreeW Cocoa text-context and modifier safety bridge

The app-local text-context patch composes onto the complete custom dependency family `12.0.5-freex.grid.8.freew.2`, exact source `106800d95337eb92053f1f31f8ed0a7ee0ca0559`, tree `21a5f3d4da652b3fed700d57688ebf1407dfb2e4`, official base `a8dd6417fd8918570edefdbecd92d16ac7620069`. All 21 package identities belong to that same family. The package version differs from the measured assembly informational version `12.0.4+106800d95337eb92053f1f31f8ed0a7ee0ca0559`.

The immutable local review ZIP is 15,897,118 bytes, SHA256 `d69f3f4203615c64b2886122beb9718394dcf93968eed7e1e081ecf36dba7f59`. Its cumulative vendor `source.patch` SHA256 is `d6f0127d84337bd28878cb176350e7d8f61a0f0a4f71a4f784522a603c87a36d`. The schema-2 lock describes the exact filename-keyed 21-package set; package bytes/sizes/hashes are checked before consumer restore. Source bundles/recipes are provenance material, not extra NuGet packages.

The actual net10.0 `Avalonia.Native.dll` SHA256 is `cf636b79d6d877e26e04a0b36ca69e75df1e3fb064a591d4f717470ae6786e7c`; the unmodified stock native SHA256 is `fe903081f16cc4e7056a157454927ff6b8248017e350922d738dc1ae865ef1ff`. Neither an old grid6/bookmark bridge nor a family1 assembly can substitute, even when native bytes happen to match. The runtime gate requires the exact managed version AND hash.

## Separate native contracts

The private patch SHA256 is `f6d7b955e381f9c792d5345fdf779419f92914c7c7bb3ff88b0930223ffdb135`. This is a different patch from the cumulative vendor patch above. Its THREE hunks only add `FreeW_AvaloniaNative_TextContext_V1`, bound native attributed-substring requests/output ranges, and normalize selection endpoints. No old modifier implementation or old6 native overlay is applied. The new dependency's logical modifier classifier, IME handling, ControlTab and input fixes remain intact. Grid/readonly/selection interfaces, IDL, generated header and original COM vtables are unchanged; Grid V5 and text-context marker V1 describe ABI contracts, not the package tag.

The original 19 text-context cases remain mandatory. Stock must reproduce BOTH range and selection defects (exit 1, no marker); the newly built private leaf must pass all 19 (exit 0, marker 1). The actual loaded AvnView cases exercise null/non-null output pointers, outside/overflowing requests, empty storage, UTF-16 surrogate/combining text, reversed selections and signed endpoint bounds. Stock Objective-C range exceptions are caught to retain a bounded failing baseline.

Modifier V2 is a separate **positive** contract for BOTH stock and private leaves. Its 21 cases retain all 20 original names/events plus one ordinary two-argument-wrapper forwarding canary. The capture overrides `keyboardEvent:withType:scanCode:` with uint16_t selected scan code, records the original NSEvent code separately, and leaves the real two-argument wrapper inherited. The actual class, flagsChanged, both keyboard methods and keyDown must originate in the explicit library; the exact selector ABI is checked. All requests are checked without state-only/printable filtering, including original-context forwarding once in order. Manual vectors cover valid left/right modifiers, invalid original hints, side continuity, caps/function and mixed modifiers. The new logical classifier correctly synthesizes modifier scan codes from invalid hints; the older stock6 six-failure expectation is obsolete and must not be manufactured. Raw reports preserve selected/original codes, flags and per-case assertions. These null-parent controls do not establish actual managed TopLevel reception or foreground shortcuts.

## Build and verify

Use the reviewed read-only cached Git repository containing the exact private family2 commit. An official-only cache cannot provide that unpublished commit; recover the review bundle into a separately prepared cache first. Helpers disable lazy fetching, fail on missing inputs, and never modify a cached source checkout/feed/library. No operating-system installation or downloads are required by the cached generator restore.

```sh
TMPDIR='/Volumes/MacMini Work/Tmp' python3 tools/FreeWNativeTextContext/build_native.py \
  --source-git <reviewed-read-only-bare-repository-containing-106800d9> \
  --dotnet '/Volumes/MacMini Work/Internal Offload/dotnet-sdk-10.0.400/dotnet' \
  --packages <regular-external-generator-package-cache> \
  --fallback-packages <existing-read-only-expanded-cache> \
  --review-archive <exact-family2-review.zip> \
  --stock-library <exact-fe903081-stock-native-leaf> \
  --output artifacts/freew-native-textcontext-family2-build-attempt1
```

The script validates review/source/native pins, archives only native source/IDL into owned external scratch, applies the THREE-hunk private patch, regenerates the exact header using MicroCom.CodeGenerator 0.11.4 and SDK10.0.400, then builds universal arm64+x86_64 with minimum macOS12.0. Signed and pre-signing hashes remain separate. Both text-context contrasts and both modifier positives run in separate fresh ARM64 processes. Heavy commands use the repository throttle; owned children are reaped before scratch cleanup. The header generator has no package feed configured: a missing cached dependency fails rather than downloading a tool.

When coordinated with another application build, `--defer-build-server-shutdown` requires its owner to perform final SDK400 cleanup. Otherwise the builder shuts down its generator servers itself. Do not stop another session's active SDK.

## Verify managed/native composition

```sh
python3 tools/FreeWNativeTextContext/verify_v5_composition.py \
  --source-git <reviewed-read-only-bare-repository-containing-106800d9> \
  --review-archive <exact-family2-review.zip> \
  --native-artifacts artifacts/freew-native-textcontext-family2-build-attempt1 \
  --baseline-native <exact-historical-v4-oracle> \
  --packaged-test-artifacts <actual-family2-packaged85-artifacts> \
  --dotnet <external-sdk10.0.400>/dotnet \
  --packages <owned-external-consumer-cache> \
  --fallback-packages <existing-read-only-expanded-cache> \
  --output artifacts/freew-native-textcontext-family2-composition-attempt1
```

The consumer reruns the exact NEW packaged-native33 identity multiset: Grid9, readonly12, selection12. Its actual family2 baseline TRX SHA256 is `bfe0cbb93b52b30d354a6768a13e3bedcc3371be89ec71f5008b019f3b42ffee`; the normal `Avalonia.UnitTests` fixture DLL/PDB hashes are `91e7d7d10635a4f7ca1867aa8f1d6885c3b89f3090d32c483283e5e7378e4bc4` / `0af680b6bd1ef43ba456a0131734dc1167d1087abbb5161efb9fe8cbd4e72657`. That test-only fixture emits no informational version/SourceLink, so neither is claimed. Actual loaded fixture/product/native paths and bytes are observed; source projects cannot substitute for package products. The separate complete85 package result does not substitute for running33 against the private leaf.

`verify_selection_abi.py` keeps all three original ABI/interface/identity/build controls and permits only the exact optional selection IID/method, unchanged Invoke/Expand/Toggle prefix and role-limited enabled/QI fallback. Existing negative controls reject unknown IIDs, changed base interfaces, reordered actions and broadened roles. The historical V4 falsification retains exact helper source from `ca888278` (SHA256 `73d4a7af9b56458692fa45fbc513905b1e065253a773fca122fa202110d80d3c`) and its independent frozen native oracle; the selection-aware current helpers must pass against canonical/private leaves and match its seven-node map. Old receipts are not relabeled. x86_64 evidence is structural/build/signature only; runtime controls are ARM64. No GUI/public AX/VoiceOver or full IME claim is inferred.

## Publish verified bytes

`publish_app.py` requires exact passing build and `v5-composition-verification.json` receipts, exact tracked builder/verifier/harness source, paired text19 RED/GREEN and modifier21 positives. The sealed manifest binds dependency source/tree/cumulative patch/archive, managed bridge, private patch, IDL/generator and marker ABI. It refuses dirty/different source, existing output, mismatched native evidence or older bridge bytes.

```sh
python3 tools/FreeWNativeTextContext/publish_app.py \
  --expected-commit <verified-full-application-commit> \
  --native-artifacts <fresh-verified-family2-native-artifacts> \
  --source-git <reviewed-read-only-bare-repository-containing-106800d9> \
  --output artifacts/freew-local-preview-family2-attempt1 \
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
