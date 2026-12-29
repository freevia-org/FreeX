#!/usr/bin/env pwsh
# Exercise the real macOS installer generator with small, non-executable payloads.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$sandbox = Join-Path ([System.IO.Path]::GetTempPath()) ("freew-macos-associations-" + [Guid]::NewGuid().ToString('N'))
$version = '2.3.4'
try {
    $inputRoot = Join-Path $sandbox 'input'
    $outputRoot = Join-Path $sandbox 'output'
    New-Item -ItemType Directory -Force -Path $inputRoot, $outputRoot | Out-Null
    foreach ($app in @('FreeX', 'FreeW', 'FreeP')) {
        $payload = Join-Path $sandbox "$app-payload"
        New-Item -ItemType Directory -Path $payload | Out-Null
        Set-Content -LiteralPath (Join-Path $payload $app) -Value 'test payload' -Encoding utf8NoBOM
        Compress-Archive -Path (Join-Path $payload $app) -DestinationPath (Join-Path $inputRoot "$app-v$version-osx-arm64.zip")
        Copy-Item -LiteralPath (Join-Path $inputRoot "$app-v$version-osx-arm64.zip") -Destination $outputRoot
        & (Join-Path $PSScriptRoot 'packaging/New-AppInstallers.ps1') -Apps $app -Platform macos -Version $version -Runtime osx-arm64 -InputRoot $inputRoot -OutputDir $outputRoot
        & (Join-Path $PSScriptRoot 'Test-ReleasePackageContents.ps1') -Scope App -Apps $app -Version $version -Runtime osx-arm64 -InputRoot $outputRoot
        if ($app -eq 'FreeW') { continue }

        # The other products retain the existing generic installer metadata.
        $zip = [System.IO.Compression.ZipFile]::OpenRead((Join-Path $outputRoot "$app-v$version-osx-arm64-apps.zip"))
        try {
            $entries = @($zip.Entries | Where-Object { $_.FullName -match "(^|/)$app\.app/Contents/Info\.plist$" })
            if ($entries.Count -ne 1) { throw "Missing $app plist." }
            $reader = [System.IO.StreamReader]::new($entries[0].Open())
            try { [xml]$plist = $reader.ReadToEnd() } finally { $reader.Dispose() }
            foreach ($key in @('CFBundleShortVersionString', 'CFBundleVersion')) {
                $value = $plist.SelectSingleNode("/plist/dict/key[.='$key']/following-sibling::*[1]")
                if ($null -eq $value -or $value.InnerText -ne $version) { throw "Invalid $app $key." }
            }
            if ($null -ne $plist.SelectSingleNode("/plist/dict/key[.='CFBundleDocumentTypes']")) {
                throw "Unexpected change to generic $app metadata."
            }
        } finally { $zip.Dispose() }
    }
    # Verify the release gate rejects a bundle that loses the association metadata.
    $package = Join-Path $outputRoot "FreeW-v$version-osx-arm64-apps.zip"
    $archive = [System.IO.Compression.ZipFile]::Open($package, [System.IO.Compression.ZipArchiveMode]::Update)
    try {
        $entry = @($archive.Entries | Where-Object { $_.FullName -match '(^|/)FreeW\.app/Contents/Info\.plist$' })[0]
        $reader = [System.IO.StreamReader]::new($entry.Open())
        try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $entry.Delete()
        $replacement = $archive.CreateEntry('FreeW.app/Contents/Info.plist')
        $writer = [System.IO.StreamWriter]::new($replacement.Open())
        try { $writer.Write($text.Replace('CFBundleDocumentTypes', 'MissingDocumentTypes')) }
        finally { $writer.Dispose() }
    } finally { $archive.Dispose() }
    $rejected = $false
    try {
        & (Join-Path $PSScriptRoot 'Test-ReleasePackageContents.ps1') -Scope App -Apps FreeW -Version $version -Runtime osx-arm64 -InputRoot $outputRoot
    } catch {
        if ($_.Exception.Message -notlike '*must declare its document type*') { throw }
        $rejected = $true
    }
    if (-not $rejected) { throw 'Release gate accepted a FreeW bundle without document associations.' }
    Write-Host 'FreeW macOS document associations and release versions verified; FreeX/FreeP metadata unchanged.'
} finally {
    if (Test-Path -LiteralPath $sandbox) { Remove-Item -LiteralPath $sandbox -Recurse -Force }
}
