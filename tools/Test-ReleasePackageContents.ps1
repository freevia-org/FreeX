#!/usr/bin/env pwsh
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('App','Suite')][string]$Scope,
    [Parameter(Mandatory)][ValidateSet('FreeX','FreeW','FreeP')][string[]]$Apps,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][ValidatePattern('^(win|linux|osx)-(x64|arm64)$')][string]$Runtime,
    [Parameter(Mandatory)][string]$InputRoot,

    # Matches New-SignedMacOsReleasePackages.ps1 -AllowUnsigned: when the release was built without
    # a Developer ID, the macOS suite .pkg carries no signature and pkgutil --check-signature would
    # fail on an artifact that is unsigned by design. Everything else about the package is still
    # verified. Opt-in only, so a normally-signed release still fails when its signature is missing.
    [switch]$AllowUnsigned,

    # A dry-run packaging rehearsal signs nothing (it has no Azure credential by design), so the
    # Windows Authenticode assertion cannot hold there. Opt-in only and passed by nothing but the
    # dry run, so a real release -- including an unsigned-macOS one -- still fails on an unsigned PE.
    [switch]$SkipWindowsSignatureCheck
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "ToolScriptSupport.ps1")
$Apps = @($Apps | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
if ($Scope -eq 'App' -and $Apps.Count -ne 1) { throw 'App scope requires exactly one app.' }
if ($Scope -eq 'Suite' -and @($Apps | Sort-Object -Unique).Count -ne 3) { throw 'Suite scope requires all three apps.' }
$InputRoot = (Resolve-Path -LiteralPath $InputRoot).Path

function Find-One([string]$Name) {
    Find-ToolReleaseArtifact -InputRoot $InputRoot -Name $Name
}

function Assert-Pe([System.IO.FileInfo]$File, [string]$Description) {
    $stream = $File.OpenRead()
    try {
        if ($stream.ReadByte() -ne 0x4d -or $stream.ReadByte() -ne 0x5a) { throw "$Description is not a Windows PE executable: $($File.Name)" }
    } finally { $stream.Dispose() }
    if ($SkipWindowsSignatureCheck) { return }
    $signature = Get-AuthenticodeSignature -LiteralPath $File.FullName
    if ($signature.Status -ne [System.Management.Automation.SignatureStatus]::Valid) {
        throw "$Description does not have a valid Authenticode signature: $($File.Name) ($($signature.Status))"
    }
}

function Assert-CleanZip([System.IO.FileInfo]$File) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [System.IO.Compression.ZipFile]::OpenRead($File.FullName)
    try {
        $debugEntries = @($archive.Entries | Where-Object {
            $_.FullName -match '(?i)(^|/)(bin|obj|debug)(/|$)' -or $_.FullName -match '(?i)\.(pdb|dbg)$'
        })
        if ($debugEntries.Count -gt 0) {
            throw "Debug artifact found in '$($File.Name)': $($debugEntries[0].FullName)"
        }
    } finally { $archive.Dispose() }
}

function Assert-FreeWMacOsBundle([System.IO.FileInfo]$File) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [System.IO.Compression.ZipFile]::OpenRead($File.FullName)
    try {
        $entries = @($archive.Entries | Where-Object { $_.FullName -match '(^|/)FreeW\.app/Contents/Info\.plist$' })
        if ($entries.Count -ne 1) { throw "Expected one FreeW bundle Info.plist in '$($File.Name)'." }
        $stream = $entries[0].Open()
        try {
            $settings = [System.Xml.XmlReaderSettings]::new()
            $settings.DtdProcessing = [System.Xml.DtdProcessing]::Ignore
            $settings.XmlResolver = $null
            $reader = [System.Xml.XmlReader]::Create($stream, $settings)
            try {
                $plist = [System.Xml.XmlDocument]::new()
                $plist.XmlResolver = $null
                $plist.Load($reader)
            } finally { $reader.Dispose() }
        } finally { $stream.Dispose() }
        foreach ($pair in @(
            @('CFBundleExecutable', 'FreeW'),
            @('CFBundleIdentifier', 'io.github.tony-xmelon.freew'),
            @('CFBundleShortVersionString', $Version),
            @('CFBundleVersion', $Version)
        )) {
            $value = $plist.SelectSingleNode("/plist/dict/key[.='$($pair[0])']/following-sibling::*[1]")
            if ($null -eq $value -or $value.Name -ne 'string' -or $value.InnerText -ne $pair[1]) {
                throw "FreeW bundle plist has an invalid '$($pair[0])'."
            }
        }
        $types = $plist.SelectSingleNode("/plist/dict/key[.='CFBundleDocumentTypes']/following-sibling::*[1]")
        if ($null -eq $types -or $types.Name -ne 'array' -or $types.SelectNodes('dict').Count -lt 1) {
            throw 'FreeW bundle plist must declare its document type.'
        }
        # One entry lists the Word and text extensions; another may list OpenDocument Text by
        # its content types. Each opens as an editor without claiming to be the default app.
        $extensionTypes = 0
        foreach ($type in @($types.SelectNodes('dict'))) {
            $role = $type.SelectSingleNode("key[.='CFBundleTypeRole']/following-sibling::*[1]")
            $rank = $type.SelectSingleNode("key[.='LSHandlerRank']/following-sibling::*[1]")
            if ($null -eq $role -or $role.InnerText -ne 'Editor' -or $null -eq $rank -or $rank.InnerText -ne 'Alternate') {
                throw 'FreeW bundle document type must declare its editor role, rank and extensions.'
            }
            $extensions = $type.SelectSingleNode("key[.='CFBundleTypeExtensions']/following-sibling::*[1]")
            $contentTypes = $type.SelectSingleNode("key[.='LSItemContentTypes']/following-sibling::*[1]")
            if ($null -ne $extensions) {
                if ($extensions.Name -ne 'array') {
                    throw 'FreeW bundle document type must declare its editor role, rank and extensions.'
                }
                $actual = @($extensions.SelectNodes('string') | ForEach-Object { $_.InnerText } | Sort-Object)
                $expected = @('docx', 'docm', 'dotx', 'dotm', 'doc', 'dot', 'rtf', 'txt' | Sort-Object)
                if (($actual -join ',') -ne ($expected -join ',') -or $extensions.ChildNodes.Count -ne $expected.Count) {
                    throw 'FreeW bundle document type extensions do not match the supported set.'
                }
                $extensionTypes++
            } elseif ($null -ne $contentTypes -and $contentTypes.Name -eq 'array') {
                $actual = @($contentTypes.SelectNodes('string') | ForEach-Object { $_.InnerText } | Sort-Object)
                $expected = @('org.oasis-open.opendocument.text', 'org.oasis-open.opendocument.text-template' | Sort-Object)
                if (($actual -join ',') -ne ($expected -join ',') -or $contentTypes.ChildNodes.Count -ne $expected.Count) {
                    throw 'FreeW bundle document content types do not match the supported set.'
                }
            } else {
                throw 'FreeW bundle document type must declare its editor role, rank and extensions.'
            }
        }
        if ($extensionTypes -ne 1) {
            throw 'FreeW bundle plist must declare its document type.'
        }
    } finally { $archive.Dispose() }
}

$prefix = if ($Scope -eq 'Suite') { "FreeSuite-v$Version-$Runtime" } else { "$($Apps[0])-v$Version-$Runtime" }
if ($Runtime -like 'win-*') {
    if ($Scope -eq 'App') {
        $portable = Find-One "$prefix.exe"
        if ($portable.Length -eq 0) { throw "Standalone executable missing or empty: $($portable.Name)" }
        Assert-Pe $portable 'Standalone executable'
    }
    $installer = Find-One "$prefix-setup.exe"
    if ($installer.Length -eq 0) { throw "Windows installer missing or empty: $($installer.Name)" }
    Assert-Pe $installer 'Windows installer'
} elseif ($Runtime -like 'linux-*' -or $Scope -eq 'App') {
    if ($Scope -eq 'App') {
        $portable = Find-One "$prefix.zip"
        Assert-CleanZip $portable
    }
    $suffix = if ($Runtime -like 'linux-*') { 'installer' } else { 'apps' }
    $installer = Find-One "$prefix-$suffix.zip"
    Assert-CleanZip $installer
    if ($Runtime -like 'osx-*' -and $Scope -eq 'App' -and $Apps[0] -eq 'FreeW') {
        Assert-FreeWMacOsBundle $installer
    }
} else {
    $installer = Find-One "$prefix.pkg"
    if ($installer.Length -eq 0) { throw "macOS suite package missing or empty: $($installer.Name)" }
    if ($AllowUnsigned) {
        Write-Warning ("Skipping the macOS suite package signature check for $($installer.Name): this " +
            "release was built without a Developer ID, so the .pkg is unsigned by design.")
    }
    else {
        & pkgutil --check-signature $installer.FullName
        if ($LASTEXITCODE -ne 0) { throw "macOS suite package signature validation failed: $($installer.Name)" }
    }
}

Write-Host "Release package content gate passed for $Scope $Runtime."
