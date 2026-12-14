#!/usr/bin/env bash
# Builds the sandboxed Mac App Store package (.pkg) for FreeX (Avalonia host).
#
#   tools/New-MacAppStorePackage.sh --version 0.9.0 --build-number 12 \
#     --bundle-id org.freevia.freex --team-id ABCDE12345 \
#     --app-identity "Apple Distribution: Freevia (ABCDE12345)" \
#     --installer-identity "3rd Party Mac Developer Installer: Freevia (ABCDE12345)" \
#     --provisioning-profile FreeX_Mac_App_Store.provisionprofile
#
#   tools/New-MacAppStorePackage.sh --version 0.9.0 --adhoc     # local sandbox test, no Apple account
#
# Publishes FreeX with FreeDistributionChannel=MacAppStore (no Velopack self-update), lays the
# bundle out the way App Store validation expects (only Mach-O code in Contents/MacOS; managed
# assemblies and data in Contents/Resources/dotnet, reached through relative symlinks so the .NET
# host still finds them next to the executable), signs every Mach-O file, signs the bundle with
# the sandbox entitlements, and wraps it in a signed installer package with productbuild.
#
# The Mac App Store accepts one binary per version, and the .NET runtime is per-architecture, so
# the default package is Apple silicon (osx-arm64) only. See docs/release/app-store-publishing.md.
set -euo pipefail

version=""
build_number=""
bundle_id="org.freevia.freex"
team_id=""
app_identity=""
installer_identity=""
provisioning_profile=""
runtime="osx-arm64"
output_dir="artifacts/mac-app-store"
adhoc="false"
upload="false"
store_product_url=""

usage() { sed -n '2,20p' "$0"; exit 2; }

while [[ $# -gt 0 ]]; do
  case "$1" in
    --version) version="$2"; shift 2 ;;
    --build-number) build_number="$2"; shift 2 ;;
    --bundle-id) bundle_id="$2"; shift 2 ;;
    --team-id) team_id="$2"; shift 2 ;;
    --app-identity) app_identity="$2"; shift 2 ;;
    --installer-identity) installer_identity="$2"; shift 2 ;;
    --provisioning-profile) provisioning_profile="$2"; shift 2 ;;
    --runtime) runtime="$2"; shift 2 ;;
    --output) output_dir="$2"; shift 2 ;;
    --store-product-url) store_product_url="$2"; shift 2 ;;
    --adhoc) adhoc="true"; shift ;;
    --upload) upload="true"; shift ;;
    -h|--help) usage ;;
    *) echo "Unknown argument: $1" >&2; usage ;;
  esac
done

[[ "$(uname -s)" == "Darwin" ]] || { echo "Mac App Store packages must be built on macOS." >&2; exit 1; }
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "--version must be major.minor.patch." >&2; exit 1; }
[[ -n "$build_number" ]] || build_number="$version"
[[ "$runtime" == "osx-arm64" || "$runtime" == "osx-x64" ]] || { echo "--runtime must be osx-arm64 or osx-x64." >&2; exit 1; }
if [[ "$adhoc" != "true" ]]; then
  for required in team_id app_identity installer_identity provisioning_profile; do
    [[ -n "${!required}" ]] || { echo "--${required//_/-} is required unless --adhoc is given." >&2; exit 1; }
  done
  [[ -f "$provisioning_profile" ]] || { echo "Provisioning profile not found: $provisioning_profile" >&2; exit 1; }
fi
if [[ "$upload" == "true" && ( -z "${APP_STORE_CONNECT_API_KEY_ID:-}" || -z "${APP_STORE_CONNECT_API_ISSUER_ID:-}" ) ]]; then
  echo "--upload needs APP_STORE_CONNECT_API_KEY_ID and APP_STORE_CONNECT_API_ISSUER_ID (and the .p8 in ~/.appstoreconnect/private_keys)." >&2
  exit 1
fi

repo_root="$(cd "$(dirname "$0")/.." && pwd)"
packaging_dir="$repo_root/src/FreeX.App.Avalonia/Packaging/macos"
mkdir -p "$output_dir"
output_root="$(cd "$output_dir" && pwd)"
stage_root="$output_root/stage-$runtime"
app="$stage_root/FreeX.app"
rm -rf "$stage_root"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
commit="$(git -C "$repo_root" rev-parse --short=8 HEAD)"

publish_args=(
  publish "$repo_root/src/FreeX.App.Avalonia/FreeX.App.Avalonia.csproj"
  --configuration Release
  --framework net10.0
  --runtime "$runtime"
  --self-contained true
  -p:UseAppHost=true
  -p:PublishSingleFile=false
  -p:PublishReadyToRun=false
  -p:DebugType=None
  -p:DebugSymbols=false
  -p:FreeDistributionChannel=MacAppStore
  "-p:Version=$version"
  "-p:InformationalVersion=$version+$commit"
  --output "$app/Contents/MacOS"
)
[[ -z "$store_product_url" ]] || publish_args+=("-p:FreeStoreProductUrl=$store_product_url")
dotnet "${publish_args[@]}"
test -x "$app/Contents/MacOS/FreeX"

# Replace the .NET apphost with a launcher that links CoreFoundation. A sandboxed app whose main
# executable does not link CoreFoundation is denied launchservicesd during AppKit startup and
# aborts; the launcher also finds the managed app in Contents/Resources/dotnet (see launcher.c).
case "$runtime" in
  osx-arm64) launcher_arch="arm64" ;;
  osx-x64) launcher_arch="x86_64" ;;
esac
xcrun clang -O2 -Wall -Werror -arch "$launcher_arch" -mmacosx-version-min=12.0 \
  -DAPP_DLL='"FreeX.dll"' "$packaging_dir/AppStore/launcher.c" \
  -framework CoreFoundation -o "$app/Contents/MacOS/FreeX"
otool -L "$app/Contents/MacOS/FreeX" | grep -q CoreFoundation

# createdump is a helper executable the sandbox would have to re-authorize; store builds do not
# collect native dumps, so leave it out.
rm -f "$app/Contents/MacOS/createdump"
find "$app/Contents/MacOS" -name '*.pdb' -delete

# Info.plist: the shared bundle definition plus store identity, version, and App Store keys.
plist="$app/Contents/Info.plist"
cp "$packaging_dir/Info.plist" "$plist"
pb() { /usr/libexec/PlistBuddy -c "$1" "$plist"; }
pb "Set :CFBundleIdentifier $bundle_id"
pb "Set :CFBundleShortVersionString $version"
pb "Set :CFBundleVersion $build_number"
pb "Add :LSApplicationCategoryType string public.app-category.productivity"
# FreeX only uses standard OS/.NET cryptography (workbook password protection), which is exempt
# from export documentation. Confirm this answer in App Store Connect before the first submission.
pb "Add :ITSAppUsesNonExemptEncryption bool false"
if [[ "$runtime" == "osx-arm64" ]]; then
  pb "Add :LSArchitecturePriority array"
  pb "Add :LSArchitecturePriority:0 string arm64"
fi
plutil -lint "$plist"
cp "$repo_root/shared/Free.Shared.Shell/Resources/FreeX.icns" "$app/Contents/Resources/FreeX.icns"

legal_dir="$app/Contents/Resources/Legal"
mkdir -p "$legal_dir"
for legal in LICENSE NOTICE THIRD_PARTY_NOTICES.md THIRD_PARTY_LICENSES.md docs/legal/legal-notices.md docs/legal/privacy.md; do
  cp "$repo_root/$legal" "$legal_dir/"
done

# Only Mach-O code may live in Contents/MacOS. Move everything else (managed assemblies, JSON,
# satellite culture folders, content) to Contents/Resources/dotnet and link it back.
is_macho() { file -b "$1" | grep -q 'Mach-O'; }
dotnet_dir="$app/Contents/Resources/dotnet"
mkdir -p "$dotnet_dir"
for entry in "$app/Contents/MacOS"/* "$app/Contents/MacOS"/.[!.]*; do
  [[ -e "$entry" ]] || continue
  name="$(basename "$entry")"
  if [[ -f "$entry" ]] && is_macho "$entry"; then
    continue
  fi
  if [[ -d "$entry" ]] && find "$entry" -type f -print0 | xargs -0 file -b | grep -q 'Mach-O'; then
    echo "Directory $name contains Mach-O code; it cannot move to Resources." >&2
    exit 1
  fi
  mv "$entry" "$dotnet_dir/$name"
  ln -s "../Resources/dotnet/$name" "$app/Contents/MacOS/$name"
done

# The .NET host resolves the app folder through the FreeX.dll symlink to Resources/dotnet, so the
# native libraries (libhostfxr, libhostpolicy, libcoreclr, Skia, ...) that stay in MacOS must be
# reachable from there too.
for entry in "$app/Contents/MacOS"/*; do
  name="$(basename "$entry")"
  if [[ -f "$entry" && ! -L "$entry" && "$name" != "FreeX" ]] && is_macho "$entry"; then
    ln -s "../../MacOS/$name" "$dotnet_dir/$name"
  fi
done
test -L "$dotnet_dir/libhostfxr.dylib"

# A sandboxed app cannot load code from outside its bundle. A .NET SDK from Homebrew ships runtime
# libraries linked against /opt/homebrew (for example libSystem.IO.Compression.Native against
# brotli), which makes every .xlsx open fail in the sandbox. Refuse any such link; a library's own
# install name (otool -D) is not a load and is ignored.
foreign_links=""
while IFS= read -r -d '' code; do
  if is_macho "$code"; then
    own_id="$(otool -D "$code" 2>/dev/null | sed -n '2p')"
    while IFS= read -r dep; do
      if [[ -n "$dep" && "$dep" != "$own_id" && ( "$dep" == /opt/homebrew/* || "$dep" == /usr/local/* ) ]]; then
        foreign_links+="  ${code#"$app/"} -> $dep"$'\n'
      fi
    done < <(otool -L "$code" | tail -n +2 | awk '{print $1}')
  fi
done < <(find "$app/Contents" -type f -print0)
if [[ -n "$foreign_links" ]]; then
  echo "Native code links outside the bundle, which the App Sandbox blocks. Build with the official Microsoft .NET SDK, not Homebrew's:" >&2
  printf '%s' "$foreign_links" >&2
  exit 1
fi

entitlements="$stage_root/FreeX.entitlements"
if [[ "$adhoc" == "true" ]]; then
  # Without a provisioning profile the identifier keys cannot be granted; drop them.
  cp "$packaging_dir/AppStore/FreeX.entitlements" "$entitlements"
  /usr/libexec/PlistBuddy -c "Delete :com.apple.application-identifier" "$entitlements"
  /usr/libexec/PlistBuddy -c "Delete :com.apple.developer.team-identifier" "$entitlements"
  sign_identity="-"
else
  sed -e "s/{{TEAM_ID}}/$team_id/g" -e "s/{{BUNDLE_ID}}/$bundle_id/g" \
    "$packaging_dir/AppStore/FreeX.entitlements" > "$entitlements"
  sign_identity="$app_identity"
  cp "$provisioning_profile" "$app/Contents/embedded.provisionprofile"
fi
plutil -lint "$entitlements"
if grep -q '{{' "$entitlements"; then echo "Unreplaced token in entitlements." >&2; exit 1; fi

# Build machines may tag files with extended attributes that productbuild would carry into the
# payload as AppleDouble ._ files; clear what can be cleared before signing.
xattr -cr "$app" 2>/dev/null || true

# Sign nested code first (inside-out), then the bundle with the entitlements.
while IFS= read -r -d '' code; do
  if [[ "$code" != "$app/Contents/MacOS/FreeX" ]] && is_macho "$code"; then
    codesign --force --sign "$sign_identity" "$code"
  fi
done < <(find "$app/Contents" -type f -print0)
codesign --force --sign "$sign_identity" --entitlements "$entitlements" "$app"
codesign --verify --deep --strict --verbose=2 "$app"
codesign -d --entitlements - "$app" | tee "$stage_root/applied-entitlements.txt"

pkg="$output_root/FreeX-$version-$build_number-mac-app-store.pkg"
# Keep extended attributes (for example com.apple.provenance, which xattr cannot clear) from
# turning into AppleDouble ._ files in the installer payload.
export COPYFILE_DISABLE=1
if [[ "$adhoc" == "true" ]]; then
  productbuild --component "$app" /Applications "$pkg"
else
  productbuild --component "$app" /Applications --sign "$installer_identity" "$pkg"
  pkgutil --check-signature "$pkg"
fi
appledouble_count="$(pkgutil --payload-files "$pkg" | grep -c '/\._' || true)"
if [[ "$appledouble_count" != "0" ]]; then
  echo "WARNING: the package payload has $appledouble_count AppleDouble ._ entries (extended attributes on the build machine). Do not upload it; build on a clean runner." >&2
  [[ "$adhoc" == "true" ]] || exit 1
fi
(cd "$output_root" && shasum -a 256 "$(basename "$pkg")" > "$(basename "$pkg").sha256")

if [[ "$upload" == "true" ]]; then
  # Uploading adds a build to App Store Connect / TestFlight; it does not submit for review.
  xcrun altool --validate-app -f "$pkg" -t macos \
    --apiKey "$APP_STORE_CONNECT_API_KEY_ID" --apiIssuer "$APP_STORE_CONNECT_API_ISSUER_ID"
  xcrun altool --upload-app -f "$pkg" -t macos \
    --apiKey "$APP_STORE_CONNECT_API_KEY_ID" --apiIssuer "$APP_STORE_CONNECT_API_ISSUER_ID"
fi

echo "app=$app"
echo "pkg=$pkg"
