[CmdletBinding()]
param(
    [string]$BaseRef = 'origin/main',

    [switch]$AllowRedMainFix,

    [switch]$SkipMainHealthCheck,

    [switch]$SkipPreflight,

    [switch]$SkipBuild,

    [switch]$SkipAffectedTests,

    # Run every preflight check regardless of what the branch changed. By default the preflight is
    # scoped to the checks whose inputs the diff against the (green, contained) base can affect
    # (eng/preflight-scopes.json). Hosted CI always runs every check, so scoping only trims the
    # local pre-merge wait; use -Full when you want the whole preflight before merging.
    [switch]$Full
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$repoRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'ThrottleSupport.ps1')
$branch = (& git -C $repoRoot branch --show-current).Trim()
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($branch)) {
    throw 'The integration gate must run from a named Git branch.'
}
if ($branch -eq 'main') {
    throw 'Run the integration gate in the task branch before merging it into main.'
}

$dirty = @(& git -C $repoRoot status --porcelain)
if ($LASTEXITCODE -ne 0) {
    throw 'Unable to inspect the task worktree.'
}
if ($dirty.Count -ne 0) {
    throw 'Commit or remove task-worktree changes before running the integration gate.'
}

$baseSha = (& git -C $repoRoot rev-parse --verify "$BaseRef^{commit}").Trim()
if ($LASTEXITCODE -ne 0) {
    throw "Base ref '$BaseRef' does not resolve to a commit. Fetch origin/main first."
}

if (-not $SkipMainHealthCheck) {
    $ghCommand = Get-Command gh -ErrorAction SilentlyContinue
    if ($null -eq $ghCommand) {
        throw "GitHub CLI is required to verify the exact '$BaseRef' CI result. Use -SkipMainHealthCheck only for offline diagnosis, never for integration."
    }

    $runJson = & gh run list --workflow ci.yml --commit $baseSha --limit 20 --json databaseId,status,conclusion,headSha,createdAt 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "Unable to query GitHub CI for $baseSha. $($runJson -join [Environment]::NewLine)"
    }
    $runs = @($runJson -join [Environment]::NewLine | ConvertFrom-Json) |
        Where-Object headSha -EQ $baseSha |
        Sort-Object { [DateTimeOffset]$_.createdAt } -Descending
    $latestRun = @($runs | Select-Object -First 1)
    $mainIsGreen = $latestRun.Count -eq 1 -and $latestRun[0].status -eq 'completed' -and $latestRun[0].conclusion -eq 'success'
    # GitHub Actions are manual-only (workflow_dispatch), so a commit may legitimately have no CI run at
    # all. Absence of a run is not a failure: refuse only when a run exists and is not green (failed,
    # cancelled, queued or in progress). Without a run there is no green attestation to scope the
    # preflight against, so the preflight then runs in full.
    $noExactCiRun = $latestRun.Count -eq 0
    if ($noExactCiRun) {
        Write-Host "No exact-SHA CI run exists for $baseSha (CI is manual-only); allowing integration and running the full repository preflight."
        $Full = [System.Management.Automation.SwitchParameter]::new($true)
    }
    elseif (-not $mainIsGreen) {
        $state = "$($latestRun[0].status)/$($latestRun[0].conclusion) in run $($latestRun[0].databaseId)"
        if (-not $AllowRedMainFix) {
            throw "Refusing ordinary integration because $BaseRef ($baseSha) has $state. Only a branch that fixes that failure may use -AllowRedMainFix."
        }
        Write-Warning "Proceeding as an explicit red-main fix; $BaseRef ($baseSha) has $state."
    }
    else {
        Write-Host "Exact base CI is green: run $($latestRun[0].databaseId) at $baseSha."
    }
}

$selectionJson = & (Join-Path $PSScriptRoot 'Get-ImpactedTestGates.ps1') -BaseRef $BaseRef -HeadRef HEAD -OutputFormat Json
$selection = $selectionJson | ConvertFrom-Json
Write-Host "Changed paths: $(@($selection.changedPaths).Count); affected local commit gates: $(@($selection.gateIds).Count)."

if (-not $SkipPreflight) {
    $preflightArguments = @()
    if ($Full) {
        Write-Host 'Running the full repository preflight (-Full).'
    }
    else {
        # Scoping is only trusted when the branch CONTAINS the exact green base commit checked above;
        # Test-RepositoryPreflight.ps1 falls back to every check when it does not.
        $preflightArguments = @('-ScopeBaseRef', $baseSha)
    }
    & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'Test-RepositoryPreflight.ps1') @preflightArguments
    if ($LASTEXITCODE -ne 0) {
        throw "Repository preflight failed with exit code $LASTEXITCODE."
    }
}

if (-not $SkipBuild) {
    # The Release build waits for a machine-wide heavy slot (tools/ThrottleSupport.ps1); the repository
    # preflight above takes its own slot, so the two never overlap in this process.
    $buildSlot = Enter-FreeXThrottle -Kind Build -Description 'dotnet build FreeX.slnx --configuration Release'
    try {
        & dotnet build (Join-Path $repoRoot 'FreeX.slnx') --configuration Release -m:2 -nodeReuse:false -p:UseSharedCompilation=false
        $buildExitCode = $LASTEXITCODE
    }
    finally {
        Exit-FreeXThrottle -Slot $buildSlot
    }
    if ($buildExitCode -ne 0) {
        throw "Release build failed with exit code $buildExitCode."
    }
}

if (-not $SkipAffectedTests) {
    $gateManifest = Get-Content (Join-Path $repoRoot 'eng/test-gates.json') -Raw | ConvertFrom-Json
    foreach ($gateId in @($selection.gateIds)) {
        # Each gate waits for a machine-wide test slot (tools/ThrottleSupport.ps1); the wait happens
        # before the gate's own hang timeout starts.
        $testSlot = Enter-FreeXThrottle -Kind Test -Description "Invoke-TestGate $gateId"
        try {
            $gateDefinition = @($gateManifest.gates | Where-Object id -EQ $gateId)
            if ($gateDefinition.Count -ne 1) {
                throw "Expected one manifest definition for gate '$gateId'."
            }
            $partitionCount = if ($gateDefinition[0].PSObject.Properties.Name -contains 'partitions') {
                [int]$gateDefinition[0].partitions
            } else { 1 }
            if ($gateDefinition[0].PSObject.Properties.Name -contains 'platformPartitions' -and
                $gateDefinition[0].platformPartitions.PSObject.Properties.Name -contains 'windows') {
                $partitionCount = [int]$gateDefinition[0].platformPartitions.windows
            }
            for ($partitionIndex = 0; $partitionIndex -lt $partitionCount; $partitionIndex++) {
                & (Join-Path $PSScriptRoot 'Invoke-TestGate.ps1') `
                    -Gate commit `
                    -Platform windows `
                    -GateId ([string]$gateId) `
                    -PartitionIndex $partitionIndex `
                    -PartitionCount $partitionCount `
                    -Configuration Release `
                    -HangTimeout 15m `
                    -ResultsDirectory 'artifacts/pre-merge-test-gates'
                if ($LASTEXITCODE -ne 0) {
                    throw "Affected commit gate '$gateId' partition $($partitionIndex + 1)/$partitionCount failed with exit code $LASTEXITCODE."
                }
            }
        }
        finally {
            Exit-FreeXThrottle -Slot $testSlot
        }
    }
}

Write-Host 'Branch integration gate passed (the preflight is diff-scoped unless -Full is given; hosted CI always runs it in full). Full cross-platform integration remains owned by GitHub CI; UI/render/release-only, signing, notarization, and publication gates remain owned by Full Signed Release.'
