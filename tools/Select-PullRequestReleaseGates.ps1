[CmdletBinding()]
param(
    [string]$BaseRef = 'origin/main',

    [string]$HeadRef = 'HEAD',

    # Offline testing: classify these paths instead of asking git.
    [string[]]$ChangedPaths = @(),

    [string]$GitHubOutputPath = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# Picks the release-only gates that a branch must also pass in ci.yml, so drift in what they guard
# (WPF host captions, source-signature tests, the ribbon command manifest) shows up on the branch
# instead of first in Release Readiness. A release gate opts in with "pullRequestImpactPaths"; it is
# selected when the branch changes a path matching one of them, or a global build/test contract file.
# Only the paths the branch itself changed count (no ProjectReference walk): a Core change that only
# reaches these gates transitively is left to the full run on main with the release gates.
# Every failure to decide selects EVERY opted-in gate.

$repoRoot = Split-Path -Parent $PSScriptRoot
$manifest = Get-Content -LiteralPath (Join-Path $repoRoot 'eng/test-gates.json') -Raw | ConvertFrom-Json
if ($manifest.schemaVersion -ne 1) {
    throw "Unsupported test-gates schema version '$($manifest.schemaVersion)'."
}

$candidates = @($manifest.gates | Where-Object {
    $_.gate -eq 'release' -and $_.PSObject.Properties.Name -contains 'pullRequestImpactPaths'
})

$globalImpactPaths = @(
    'Directory.Build.props',
    'Directory.Build.targets',
    'Directory.Packages.props',
    'global.json',
    'NuGet.config',
    'eng/test-gates.json',
    '.github/workflows/ci.yml',
    'tools/Get-TestGateMatrix.ps1',
    'tools/Invoke-TestGate.ps1',
    'tools/Select-PullRequestReleaseGates.ps1'
)

$reason = ''
$selected = [System.Collections.Generic.List[string]]::new()
try {
    if ($ChangedPaths.Count -eq 0) {
        & git -C $repoRoot rev-parse --verify "$BaseRef^{commit}" 2>$null | Out-Null
        if ($LASTEXITCODE -ne 0) {
            throw "Base ref '$BaseRef' does not resolve to a commit."
        }
        # Deletes count, and renames are reported as delete + add.
        $ChangedPaths = @(& git -C $repoRoot -c core.quotepath=off diff --name-only --no-renames "$BaseRef...$HeadRef")
        if ($LASTEXITCODE -ne 0) {
            throw "Unable to compare '$BaseRef' with '$HeadRef'."
        }
    }

    $paths = @($ChangedPaths | ForEach-Object { ([string]$_).Replace('\', '/') } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Sort-Object -Unique)
    $global = @($paths | Where-Object { $globalImpactPaths -contains $_ } | Select-Object -First 1)
    foreach ($gate in $candidates) {
        $match = if ($global.Count -gt 0) {
            $global[0]
        }
        else {
            @($paths | Where-Object {
                $path = $_
                @($gate.pullRequestImpactPaths | Where-Object { $path -like [string]$_ }).Count -gt 0
            } | Select-Object -First 1)
        }
        if (@($match).Count -gt 0) {
            $selected.Add([string]$gate.id)
            if ($reason -eq '') { $reason = "'$(@($match)[0])' changed" }
        }
    }
    if ($reason -eq '') { $reason = "none of the $($paths.Count) changed paths is guarded by a release-only gate" }
}
catch {
    $selected.Clear()
    foreach ($gate in $candidates) { $selected.Add([string]$gate.id) }
    $reason = "selection failed, so every opted-in gate runs: $($_.Exception.Message)"
}

$gateList = ($selected -join ',')
Write-Host "Release-only gates for this branch: $(if ($gateList) { $gateList } else { 'none' }) ($reason)."
if (-not [string]::IsNullOrWhiteSpace($GitHubOutputPath)) {
    "gates=$gateList" | Add-Content -LiteralPath $GitHubOutputPath -Encoding utf8
}

[pscustomobject]@{ gateIds = @($selected); reason = $reason } | ConvertTo-Json -Depth 3
