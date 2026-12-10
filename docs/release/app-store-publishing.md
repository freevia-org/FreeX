# App Store Publishing (Microsoft Store and Mac App Store)

FreeX ships through three channels. GitHub Releases (signed Windows installer/EXE, Linux archives,
Developer ID macOS app) is covered by [app-platform-publish-lanes.md](app-platform-publish-lanes.md).
This page covers the two store channels, built by `.github/workflows/store-packages.yml`
(**App Store Packages**, manual dispatch only).

| Store | Host | Package | Built by | Signing |
| --- | --- | --- | --- | --- |
| Microsoft Store | WPF (`src/FreeX.App.Host`) | `.msixupload` (x64 + arm64 bundle) | `tools/New-MsixPackage.ps1` | none needed: the Store signs accepted packages |
| Mac App Store | Avalonia (`src/FreeX.App.Avalonia`) | sandboxed `.pkg` (Apple silicon) | `tools/New-MacAppStorePackage.sh` | Apple Distribution + Mac Installer Distribution certificates, App Store provisioning profile |

## What a store build changes

Store builds set the MSBuild property `FreeDistributionChannel` (`MicrosoftStore` or
`MacAppStore`; the default is `Direct`). `Free.Shared.AppServices.DistributionChannel` reads it at
run time, and a store build then:

- skips Velopack entirely (no install hooks, no self-update, no update download). Both stores
  forbid apps that update themselves;
- makes **Check for Updates** open the store listing (`FreeStoreProductUrl`, taken from the
  `MSSTORE_PRODUCT_URL` / `MAS_PRODUCT_URL` repository variables) instead of GitHub Releases;
- leaves file associations to the package: the MSIX manifest declares them, and the Mac
  `Info.plist` already does.

The Mac package is also sandboxed (`Packaging/macos/AppStore/FreeX.entitlements`): user-selected
file read/write through the Open/Save panels, app-scoped bookmarks, printing, outgoing network
(opt-in crash reports, help links), and JIT for the .NET runtime. Only Mach-O code stays in
`Contents/MacOS`; managed assemblies and data move to `Contents/Resources/dotnet` behind relative
symlinks, which App Store validation requires, and the native libraries are linked back from there
because the .NET host treats `Resources/dotnet` as the app folder. The main executable is a small
launcher (`Packaging/macos/AppStore/launcher.c`) instead of the .NET apphost: a sandboxed app whose
main executable does not link CoreFoundation is denied launchservicesd and aborts in AppKit
startup, which is what the stock apphost does.

## Running it

```powershell
gh workflow run store-packages.yml --ref main -f version=0.9.0
# Mac: add -f upload_to_app_store_connect=true to push the signed .pkg to App Store Connect.
```

Without the Mac signing secrets the Mac job still builds an ad-hoc signed, sandboxed package and
smoke-launches it, which is useful for testing but cannot be submitted. The upload job runs only
when asked, waits for `public-preview` environment approval, and only adds a build to App Store
Connect/TestFlight. Submitting for review stays a manual step in App Store Connect and Partner
Center.

Local builds:

```bash
tools/New-MacAppStorePackage.sh --version 0.9.0 --adhoc --output "<work folder>/mas"
```

```powershell
pwsh -NoProfile -File tools/New-MsixPackage.ps1 -Version 0.9.0
```

The `.msix` files can be sideloaded for testing only when signed with a certificate whose subject
matches `-Publisher` (`-SigningCertificatePath`); the `.msixupload` is what Partner Center takes.

## Owner checklist (account steps)

These need the owner's accounts and cannot be done from the repository. Values marked *variable*
go in **Settings > Secrets and variables > Actions > Variables**; *secret* values go under
**Secrets**.

### Microsoft Store

1. Create a Partner Center developer account (individual or company) at
   https://partner.microsoft.com/dashboard/registration.
2. Reserve the app name (Apps and games > New product > MSIX or PWA app). "FreeX" was taken, so
   the reserved name is **FreeX by Freevia** (Store ID 9N4R6ZP5D6GP); the MSIX display name must
   equal a reserved name. `New-MsixPackage.ps1 -DisplayName` defaults to it, and the optional
   *variable* `MSSTORE_DISPLAY_NAME` overrides it.
3. From the app's **Product identity** page copy three values into repository *variables*:
   `MSSTORE_IDENTITY_NAME` (Package/Identity/Name), `MSSTORE_PUBLISHER`
   (Package/Identity/Publisher, starts with `CN=`), `MSSTORE_PUBLISHER_DISPLAY_NAME`.
4. Run **App Store Packages**, download `freex-<version>-microsoft-store`, and upload the
   `.msixupload` under the submission's Packages page.
5. Fill in the listing (description, at least one screenshot, privacy policy URL: link
   `docs/legal/privacy.md` on GitHub), age rating questionnaire, pricing (Free), and submit.
6. After the listing is live, set the *variable* `MSSTORE_PRODUCT_URL` to the
   `https://apps.microsoft.com/detail/<product id>` link so later builds point Check for Updates
   at it.

The `runFullTrust` capability is restricted; Partner Center asks why it is needed. Answer: "FreeX is
a desktop (WPF) application packaged with the Desktop Bridge; full trust is required to run the
Win32 desktop process."

### Mac App Store

1. Enroll in the Apple Developer Program (paid, yearly).
2. In Certificates, Identifiers & Profiles register the App ID `org.freevia.freex` (or another
   bundle ID; then set the *variable* `MAS_BUNDLE_ID` to it). Set the *variable* `MAS_TEAM_ID` to
   the 10-character Team ID.
3. Create an **Apple Distribution** certificate and a **Mac Installer Distribution** certificate,
   export both (with private keys) from Keychain Access into one `.p12`, and store it as the
   *secret* `MAS_CERTIFICATES_P12` (base64: `base64 -i certs.p12 | pbcopy`) with its password in
   `MAS_CERTIFICATES_PASSWORD`. Store the exact identity names (as shown by
   `security find-identity -v`) in the *secrets* `MAS_APP_IDENTITY` (for example
   `Apple Distribution: Freevia (TEAMID)`) and `MAS_INSTALLER_IDENTITY` (for example
   `3rd Party Mac Developer Installer: Freevia (TEAMID)`).
4. Create a **Mac App Store** provisioning profile for the App ID and store it base64-encoded as
   the *secret* `MAS_PROVISIONING_PROFILE`.
5. In App Store Connect create the app record (platform macOS, the same bundle ID). Done
   2026-12-10: "FreeX by Freevia" (FreeX was taken), Apple ID 6845264436, SKU freex-macos, team
   8C782Q826S, provisioning profile "FreeX Mac App Store 2026-12-10".
6. Create an App Store Connect API key (Users and Access > Integrations, role App Manager) and
   store `APP_STORE_CONNECT_API_KEY_ID`, `APP_STORE_CONNECT_API_ISSUER_ID` and the `.p8` file
   contents as `APP_STORE_CONNECT_API_KEY_P8` *secrets*.
7. Run **App Store Packages** with `upload_to_app_store_connect=true`, approve the
   `public-preview` deployment, then in App Store Connect pick the build, fill in the listing
   (screenshots, description, privacy policy URL, privacy nutrition label: no data collected
   unless crash reporting is opted into), answer export compliance (standard encryption only,
   exempt), and submit for review.
8. After approval set the *variable* `MAS_PRODUCT_URL` to the `https://apps.apple.com/app/id<id>`
   link.

### GitHub

- Confirm the repository settings in
  [repository-public-preview-settings.md](repository-public-preview-settings.md) (branch
  protection, private vulnerability reporting, the `public-preview` environment with a required
  reviewer).
- Code signing for GitHub Releases (Azure Artifact Signing for Windows, Developer ID for macOS)
  is described in [windows-artifact-signing.md](windows-artifact-signing.md) and
  [macos-signing-notarization.md](macos-signing-notarization.md).

## Known limits

- The Mac App Store build is Apple silicon only. The App Store takes one binary per version and
  the self-contained .NET runtime is per-architecture, so a universal build would need a merged
  runtime. Intel Macs keep the Developer ID download from GitHub Releases.
- Sandboxed printing uses the CUPS `lp` command (`CupsPrintService`); the `print` entitlement
  allows it, but verify a real print from the sandboxed build before each submission.
- Opening links and files in other apps uses `/usr/bin/open`, which works in the sandbox for
  URLs and for files the user already granted.
- Recent files persist paths, not security-scoped bookmarks, so in the sandboxed build a recent
  file reopened after a relaunch may need to be picked through the Open panel again.
