<#
.SYNOPSIS
Builds the Microsoft Store MSIX package (and .msixupload bundle) for FreeX.

.DESCRIPTION
Publishes the WPF host self-contained with FreeDistributionChannel=MicrosoftStore (no Velopack
self-update or install hooks), stages it with the MSIX manifest and tile assets from
src/FreeX.App.Host/Packaging/msix, builds resources.pri with makepri, and packs with makeappx.

The Store re-signs packages it accepts, so the .msixupload needs no certificate. Pass
-SigningCertificatePath only to produce a sideload-testable .msix signed with a certificate whose
subject equals -Publisher (for example a local self-signed test certificate).

Identity values come from Partner Center > the app > Product identity. The defaults are
placeholders that only work for local sideload tests. See docs/release/app-store-publishing.md.

.EXAMPLE
pwsh -NoProfile -File tools/New-MsixPackage.ps1 -Version 0.9.0 -IdentityName Freevia.FreeX `
  -Publisher "CN=00000000-0000-0000-0000-000000000000" -PublisherDisplayName Freevia
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Version,

    [ValidateSet("win-x64", "win-arm64")]
    [string[]]$RuntimeIdentifier = @("win-x64", "win-arm64"),

    [string]$IdentityName = "FreeviaLocalTest.FreeX",

    [string]$Publisher = "CN=FreeX Local Test",

    [string]$PublisherDisplayName = "Freevia",

    # Must equal a name reserved for the app in Partner Center ("FreeX" was already taken).
    [string]$DisplayName = "FreeX by Freevia",

    [string]$StoreProductUrl = "",

    [string]$OutputDir = "artifacts/msix",

    [string]$Configuration = "Release",

    [string]$SigningCertificatePath = "",

    [string]$SigningCertificatePassword = ""
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "ToolScriptSupport.ps1")

if (-not (Test-ToolIsWindows)) {
    throw "MSIX packages must be built on Windows (makeappx/makepri come from the Windows SDK)."
}

# The Store requires a four-part numeric version whose last part is 0.
if ($Version -notmatch '^(?<major>\d+)\.(?<minor>\d+)\.(?<patch>\d+)$') {
    throw "Version must be major.minor.patch (for example 0.9.0); the MSIX version appends .0."
}
foreach ($part in @($Matches.major, $Matches.minor, $Matches.patch)) {
    if ([int]$part -gt 65535) { throw "MSIX version parts must be 65535 or less: $Version" }
}
$packageVersion = "$Version.0"

function Find-WindowsSdkTool([string]$Name) {
    $onPath = Get-Command $Name -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }
    $programFilesX86 = [Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFilesX86)
    $kitsRoot = Join-Path $programFilesX86 "Windows Kits/10/bin"
    $candidate = Get-ChildItem -LiteralPath $kitsRoot -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^10\.' } |
        Sort-Object { [version]$_.Name } -Descending |
        ForEach-Object { Join-Path $_.FullName "x64/$Name" } |
        Where-Object { Test-Path -LiteralPath $_ } |
        Select-Object -First 1
    if (-not $candidate) { throw "Could not find $Name in the Windows SDK." }
    return $candidate
}

$makeAppx = Find-WindowsSdkTool "makeappx.exe"
$makePri = Find-WindowsSdkTool "makepri.exe"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$projectPath = Join-Path $repoRoot "src/FreeX.App.Host/FreeX.App.Host.csproj"
$packagingDir = Join-Path $repoRoot "src/FreeX.App.Host/Packaging/msix"
$manifestTemplate = Get-Content -LiteralPath (Join-Path $packagingDir "AppxManifest.xml") -Raw

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$outputRoot = (Resolve-Path -LiteralPath $OutputDir).Path
$commitSha = (& git -C $repoRoot rev-parse HEAD).Trim().ToLowerInvariant()

# Tile/logo PNGs are rendered at package time from the canonical brand icon (the 1024 px PNG
# inside FreeX.icns), so no generated images are committed.
function New-MsixTileAssets([string]$Destination) {
    Add-Type -AssemblyName System.Drawing
    $icnsBytes = [System.IO.File]::ReadAllBytes((Join-Path $repoRoot "shared/Free.Shared.Shell/Resources/FreeX.icns"))
    $master = $null
    for ($offset = 8; $offset -lt $icnsBytes.Length; ) {
        $type = [System.Text.Encoding]::ASCII.GetString($icnsBytes, $offset, 4)
        $length = ([int]$icnsBytes[$offset + 4] -shl 24) -bor ([int]$icnsBytes[$offset + 5] -shl 16) -bor
            ([int]$icnsBytes[$offset + 6] -shl 8) -bor [int]$icnsBytes[$offset + 7]
        if ($type -eq "ic10") {
            $stream = [System.IO.MemoryStream]::new($icnsBytes, $offset + 8, $length - 8)
            $master = [System.Drawing.Image]::FromStream($stream)
            break
        }
        $offset += $length
    }
    if (-not $master) { throw "FreeX.icns has no 1024 px (ic10) image." }

    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    function Save-Tile([string]$Name, [int]$Width, [int]$Height, [int]$IconSize) {
        $bitmap = [System.Drawing.Bitmap]::new($Width, $Height)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.Clear($(if ($Width -ne $Height) { [System.Drawing.Color]::FromArgb(0x17, 0x32, 0x4D) } else { [System.Drawing.Color]::Transparent }))
        $graphics.DrawImage($master, [int](($Width - $IconSize) / 2), [int](($Height - $IconSize) / 2), $IconSize, $IconSize)
        $graphics.Dispose()
        $bitmap.Save((Join-Path $Destination $Name), [System.Drawing.Imaging.ImageFormat]::Png)
        $bitmap.Dispose()
    }
    foreach ($scale in @(100, 200)) {
        $factor = $scale / 100
        Save-Tile "Square44x44Logo.scale-$scale.png" (44 * $factor) (44 * $factor) (44 * $factor)
        Save-Tile "Square150x150Logo.scale-$scale.png" (150 * $factor) (150 * $factor) (150 * $factor)
        Save-Tile "StoreLogo.scale-$scale.png" (50 * $factor) (50 * $factor) (50 * $factor)
        Save-Tile "Wide310x150Logo.scale-$scale.png" (310 * $factor) (150 * $factor) (120 * $factor)
    }
    foreach ($size in @(16, 24, 32, 48, 256)) {
        Save-Tile "Square44x44Logo.targetsize-$size.png" $size $size $size
        Save-Tile "Square44x44Logo.targetsize-$($size)_altform-unplated.png" $size $size $size
    }
    $master.Dispose()
}

function ConvertTo-XmlText([string]$Value) { [System.Security.SecurityElement]::Escape($Value) }

$packages = @()
foreach ($rid in $RuntimeIdentifier) {
    $arch = if ($rid -eq "win-arm64") { "arm64" } else { "x64" }
    $stageDir = Join-Path $outputRoot "stage-$arch"
    if (Test-Path -LiteralPath $stageDir) { Remove-Item -LiteralPath $stageDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $stageDir | Out-Null

    $publishArguments = @(
        "publish", $projectPath,
        "--configuration", $Configuration,
        "--runtime", $rid,
        "--self-contained", "true",
        "-p:UseAppHost=true",
        "-p:PublishSingleFile=false",
        "-p:DebugType=None",
        "-p:DebugSymbols=false",
        "-p:FreeDistributionChannel=MicrosoftStore",
        "-p:Version=$Version",
        "-p:InformationalVersion=$Version+$($commitSha.Substring(0, 8))",
        "--output", $stageDir
    )
    if ($StoreProductUrl) { $publishArguments += "-p:FreeStoreProductUrl=$StoreProductUrl" }
    & dotnet @publishArguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $rid (exit $LASTEXITCODE)." }
    if (-not (Test-Path -LiteralPath (Join-Path $stageDir "FreeX.App.Host.exe"))) {
        throw "Published output for $rid is missing FreeX.App.Host.exe."
    }

    # Velopack's updater has no role inside an MSIX; drop it if the package brought it along.
    Get-ChildItem -LiteralPath $stageDir -Filter "Update.exe" -File -ErrorAction SilentlyContinue |
        Remove-Item -Force

    New-MsixTileAssets -Destination (Join-Path $stageDir "Assets")
    $legalDir = Join-Path $stageDir "Legal"
    New-Item -ItemType Directory -Force -Path $legalDir | Out-Null
    foreach ($legal in @("LICENSE", "NOTICE", "THIRD_PARTY_NOTICES.md", "THIRD_PARTY_LICENSES.md", "docs/legal/legal-notices.md", "docs/legal/privacy.md")) {
        Copy-Item -LiteralPath (Join-Path $repoRoot $legal) -Destination $legalDir -Force
    }

    $manifest = $manifestTemplate.
        Replace("{{IDENTITY_NAME}}", (ConvertTo-XmlText $IdentityName)).
        Replace("{{PUBLISHER}}", (ConvertTo-XmlText $Publisher)).
        Replace("{{PUBLISHER_DISPLAY_NAME}}", (ConvertTo-XmlText $PublisherDisplayName)).
        Replace("{{DISPLAY_NAME}}", (ConvertTo-XmlText $DisplayName)).
        Replace("{{VERSION}}", $packageVersion).
        Replace("{{ARCH}}", $arch)
    if ($manifest -match '\{\{[A-Z_]+\}\}') { throw "Unreplaced token in AppxManifest.xml: $($Matches[0])" }
    [System.IO.File]::WriteAllText((Join-Path $stageDir "AppxManifest.xml"), $manifest, [System.Text.UTF8Encoding]::new($false))

    # resources.pri lets Windows pick the scale-/targetsize- qualified tile assets.
    $priConfig = Join-Path $outputRoot "priconfig-$arch.xml"
    & $makePri createconfig /cf $priConfig /dq en-US /o | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "makepri createconfig failed (exit $LASTEXITCODE)." }
    & $makePri new /pr $stageDir /cf $priConfig /mn (Join-Path $stageDir "AppxManifest.xml") /of (Join-Path $stageDir "resources.pri") /o | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "makepri new failed (exit $LASTEXITCODE)." }

    $msixPath = Join-Path $outputRoot "FreeX-$Version-$arch.msix"
    & $makeAppx pack /d $stageDir /p $msixPath /o | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "makeappx pack failed for $arch (exit $LASTEXITCODE)." }

    if ($SigningCertificatePath) {
        $signTool = Find-WindowsSdkTool "signtool.exe"
        $signArguments = @("sign", "/fd", "SHA256", "/f", $SigningCertificatePath)
        if ($SigningCertificatePassword) { $signArguments += @("/p", $SigningCertificatePassword) }
        & $signTool @signArguments $msixPath | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "signtool failed for $msixPath (exit $LASTEXITCODE)." }
    }

    $packages += $msixPath
}

# Partner Center takes one .msixupload: a bundle of the per-architecture packages, zipped.
$bundleDir = Join-Path $outputRoot "bundle"
if (Test-Path -LiteralPath $bundleDir) { Remove-Item -LiteralPath $bundleDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $bundleDir | Out-Null
foreach ($package in $packages) { Copy-Item -LiteralPath $package -Destination $bundleDir }
$bundlePath = Join-Path $outputRoot "FreeX-$Version.msixbundle"
& $makeAppx bundle /d $bundleDir /p $bundlePath /bv $packageVersion /o | Out-Host
if ($LASTEXITCODE -ne 0) { throw "makeappx bundle failed (exit $LASTEXITCODE)." }

$uploadPath = Join-Path $outputRoot "FreeX-$Version.msixupload"
$zipPath = "$uploadPath.zip"
if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
Compress-Archive -LiteralPath $bundlePath -DestinationPath $zipPath -Force
Move-Item -LiteralPath $zipPath -Destination $uploadPath -Force

foreach ($artifact in @($packages + $bundlePath + $uploadPath)) {
    $hash = (Get-FileHash -LiteralPath $artifact -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $(Split-Path -Leaf $artifact)" | Set-Content -LiteralPath "$artifact.sha256" -Encoding ascii
    Write-Host "Wrote $artifact"
}
