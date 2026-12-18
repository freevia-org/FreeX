#!/usr/bin/env bash
# Lays out a self-contained .NET .app bundle so Apple's notary service accepts it, then signs it
# with a Developer ID identity and the hardened runtime.
#
# Notarization rejects bundles whose Contents/MacOS holds anything but Mach-O code (the managed
# .dll files, *.json runtime config and satellite-assembly folders make `codesign --deep` report
# "the signature of the binary is invalid" for the main executable). So non-code entries move to
# Contents/Resources/dotnet with relative symlinks left behind, which keeps the .NET apphost's
# probing of its own directory working. Each Mach-O file is then signed on its own, inside out,
# and the bundle last with the Developer ID entitlements (allow-jit, needed by the .NET JIT).
#
# Usage: Invoke-MacOsDeveloperIdSigning.sh <App.app> <signing identity> <entitlements> [keychain]
set -euo pipefail

app="${1:?app bundle path required}"
identity="${2:?signing identity required}"
entitlements="${3:?entitlements file required}"
keychain="${4:-}"

[[ -d "$app/Contents/MacOS" ]] || { echo "Not an app bundle: $app" >&2; exit 1; }
[[ -f "$entitlements" ]] || { echo "Entitlements file not found: $entitlements" >&2; exit 1; }

main_exe="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleExecutable' "$app/Contents/Info.plist")"
[[ -f "$app/Contents/MacOS/$main_exe" ]] || { echo "Main executable '$main_exe' is missing" >&2; exit 1; }

is_macho() { file -b "$1" | grep -q 'Mach-O'; }

macos_dir="$app/Contents/MacOS"
dotnet_dir="$app/Contents/Resources/dotnet"
mkdir -p "$dotnet_dir"

shopt -s nullglob
for entry in "$macos_dir"/* "$macos_dir"/.[!.]*; do
  [[ -e "$entry" || -L "$entry" ]] || continue
  name="$(basename "$entry")"
  [[ -L "$entry" ]] && continue
  if [[ -f "$entry" ]] && is_macho "$entry"; then
    continue
  fi
  if [[ -d "$entry" ]] && [[ -n "$(find "$entry" -type f -exec file -b {} + | grep 'Mach-O' || true)" ]]; then
    echo "Directory $name in Contents/MacOS contains Mach-O code; cannot relocate it." >&2
    exit 1
  fi
  mv "$entry" "$dotnet_dir/$name"
  ln -s "../Resources/dotnet/$name" "$macos_dir/$name"
done

# Native libraries stay in Contents/MacOS; link them into Resources/dotnet too so the runtime finds
# them next to the managed assemblies whichever directory it resolves as the app base.
for entry in "$macos_dir"/*; do
  name="$(basename "$entry")"
  if [[ -f "$entry" && ! -L "$entry" && "$name" != "$main_exe" ]] && is_macho "$entry"; then
    ln -sf "../../MacOS/$name" "$dotnet_dir/$name"
  fi
done

sign_args=(--force --options runtime --timestamp --sign "$identity")
[[ -n "$keychain" ]] && sign_args+=(--keychain "$keychain")

# Sign every Mach-O file except the main executable first (nested code before its container).
while IFS= read -r -d '' file; do
  [[ "$file" == "$macos_dir/$main_exe" ]] && continue
  if is_macho "$file"; then
    codesign "${sign_args[@]}" "$file"
  fi
done < <(find "$app/Contents" -type f -print0)

codesign "${sign_args[@]}" --entitlements "$entitlements" "$app"
codesign --verify --deep --strict --verbose=2 "$app"
