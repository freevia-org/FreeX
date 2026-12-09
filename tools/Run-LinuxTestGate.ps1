<#
.SYNOPSIS
Runs the manifest-driven Linux commit test gates (eng/test-gates.json) locally inside a
lean Docker container, so platform-specific failures (e.g. behaviour that only diverges on
Linux/macOS, such as .NET mapping ApplicationData and LocalApplicationData to the same
directory) are caught before pushing, instead of only in CI.

This script is a thin wrapper: it builds/reuses tools/LinuxTestGate/Dockerfile, then invokes
the SAME entry point CI uses (tools/Invoke-TestGate.ps1) inside the container for each
requested gate id, on -Platform linux. It does not reimplement gate selection logic.

.PARAMETER GateId
One or more gate ids to run. Defaults to every commit gate in eng/test-gates.json whose
platforms include "linux" (freex-portable-unix, freex-avalonia, freew-core-portable,
freew-avalonia-rendering, freep-core-portable as of this writing -- read from the manifest, not hardcoded).
Selected gates declaring requiresFullHistory require a nonshallow Git source and receive full
metadata history; other subsets retain the shallow snapshot and non-Git source behavior.

.PARAMETER Rebuild
Force a Docker image rebuild even if an image tagged with the current Dockerfile content
hash already exists.

.PARAMETER ResultsDirectory
Host-relative directory (under the repo root) that receives TRX results. Defaults to
"artifacts/test-gates-linux". Results are copied out of the container-local volume after the
gates run, so the test user does not need write access to host bind mounts.

.PARAMETER IsolationKey
Optional Docker name suffix for a separate repository volume and named gate container.
Use a unique key when other sessions share the engine. The NuGet cache remains shared.

.PARAMETER ContainerCpuCount
Optional CPU limit for this container only. Zero retains the engine default.

.PARAMETER ContainerMemoryGiB
Optional memory limit for this container only. Zero retains the engine default.

.PARAMETER ExpectedCommit
Optional full commit SHA for immutable verification. Requires a clean Git worktree and
rejects source changes before, during, or after the container run. Ordinary runs still
accept modified or non-Git source, without claiming an exact committed snapshot.

.EXAMPLE
pwsh -NoProfile -File tools/Run-LinuxTestGate.ps1

.EXAMPLE
pwsh -NoProfile -File tools/Run-LinuxTestGate.ps1 -GateId freew-core-portable -Rebuild
#>
[CmdletBinding()]
param(
    [string[]]$GateId = @(),

    [switch]$Rebuild,

    [string]$Configuration = "Release",

    [ValidateRange(0, 63)]
    [int]$PartitionIndex = 0,

    [ValidateRange(1, 64)]
    [int]$PartitionCount = 1,

    [switch]$NoBuild,

    [switch]$NoRestore,

    [ValidatePattern("^\d+[smh]$")]
    [string]$HangTimeout = "15m",

    [string]$ResultsDirectory = "artifacts/test-gates-linux",

    [ValidatePattern("^(?:[a-z0-9][a-z0-9_.-]{0,47})?$")]
    [string]$IsolationKey = "",

    [ValidateRange(0, 64)]
    [int]$ContainerCpuCount = 0,

    [ValidateRange(0, 512)]
    [int]$ContainerMemoryGiB = 0,

    [ValidatePattern("^(?:[0-9a-fA-F]{40})?$")]
    [string]$ExpectedCommit = ""
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot "ToolScriptSupport.ps1")

function Invoke-LinuxGateGit {
    param([string]$Directory, [string[]]$GitArguments)
    $output = @(& git --no-optional-locks -C $Directory @GitArguments 2>&1)
    if ($LASTEXITCODE -ne 0) {
        throw "Git metadata operation failed ($($GitArguments[0])): $($output -join ' ')"
    }
    return ($output | ForEach-Object { [string]$_ }) -join "`n"
}

function Get-LinuxGateSourceState {
    param([string]$Directory)
    if (-not (Test-Path -LiteralPath (Join-Path $Directory '.git'))) { return $null }
    if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
        throw 'Git is required to preserve metadata for a Git-backed Linux gate source.'
    }
    $head = Invoke-LinuxGateGit $Directory @('rev-parse', 'HEAD')
    $tree = Invoke-LinuxGateGit $Directory @('rev-parse', 'HEAD^{tree}')
    $status = Invoke-LinuxGateGit $Directory @('status', '--porcelain', '--untracked-files=normal')
    $shallow = Invoke-LinuxGateGit $Directory @('rev-parse', '--is-shallow-repository')
    if ($shallow -notin @('true', 'false')) { throw 'Unable to establish Linux gate source history depth.' }
    $origin = @(& git --no-optional-locks -C $Directory remote get-url origin 2>$null)
    if ($LASTEXITCODE -ne 0) { $origin = @() }
    $settings = @{}
    foreach ($key in @('core.autocrlf', 'core.eol', 'core.filemode', 'core.ignorecase', 'core.symlinks')) {
        $value = @(& git --no-optional-locks -C $Directory config --get $key 2>$null)
        if ($LASTEXITCODE -eq 0) { $settings[$key] = $value -join "`n" }
    }
    return [pscustomobject]@{
        Head = [string]$head; Tree = [string]$tree
        IsClean = [string]::IsNullOrWhiteSpace([string]$status)
        IsShallow = $shallow -eq 'true'
        Origin = $origin -join "`n"; Settings = $settings
    }
}

function Assert-LinuxGateExpectedSource {
    param([AllowNull()][object]$State, [string]$Commit)
    if ([string]::IsNullOrWhiteSpace($Commit)) { return }
    if ($null -eq $State) { throw 'ExpectedCommit requires a Git source worktree.' }
    if ($State.Head -ne $Commit) { throw 'ExpectedCommit does not match source HEAD.' }
    if (-not $State.IsClean) { throw 'ExpectedCommit requires a clean source worktree.' }
}

function Assert-LinuxGateHistorySource {
    param([AllowNull()][object]$State, [bool]$RequireFullHistory)
    if (-not $RequireFullHistory) { return }
    if ($null -eq $State) { throw 'Selected Linux gates require full history from a Git source worktree.' }
    if ($State.IsShallow) { throw 'Selected Linux gates require full history; the source repository is shallow.' }
}

function New-LinuxGateGitMetadata {
    param([string]$Directory, [string]$Destination, [object]$State, [bool]$RequireFullHistory = $false)
    Assert-LinuxGateHistorySource $State $RequireFullHistory
    if ($RequireFullHistory -and (Invoke-LinuxGateGit $Directory @('rev-parse', '--is-shallow-repository')) -ne 'false') {
        throw 'Selected Linux gates require full history; source history changed before staging.'
    }
    # file:// forces a real transfer, including for a linked/detached worktree.
    # No alternates, commondir, host metadata mounts, checkout, or source reset are used.
    $sourceUri = [uri]::new([System.IO.Path]::GetFullPath($Directory), [System.UriKind]::Absolute).AbsoluteUri
    $cloneArguments = @('clone', '--quiet', '--no-local')
    if (-not $RequireFullHistory) { $cloneArguments += @('--depth', '1') }
    $cloneArguments += @('--single-branch', '--no-checkout', $sourceUri, $Destination)
    $null = Invoke-LinuxGateGit $Directory $cloneArguments
    if ($RequireFullHistory -and (Invoke-LinuxGateGit $Destination @('rev-parse', '--is-shallow-repository')) -ne 'false') {
        throw 'Selected Linux gates require full history; staged metadata is shallow.'
    }
    $head = Invoke-LinuxGateGit $Destination @('rev-parse', 'HEAD')
    if ($head -ne $State.Head) { throw 'Source HEAD changed while staging Linux gate Git metadata.' }
    if ([string]::IsNullOrWhiteSpace($State.Origin)) {
        $null = Invoke-LinuxGateGit $Destination @('remote', 'remove', 'origin')
    }
    else {
        # Preserve the real upstream for SourceLink, not the file:// transport URL.
        $null = Invoke-LinuxGateGit $Destination @('remote', 'set-url', 'origin', $State.Origin)
    }
    foreach ($key in $State.Settings.Keys) {
        $null = Invoke-LinuxGateGit $Destination @('config', $key, [string]$State.Settings[$key])
    }
    $null = Invoke-LinuxGateGit $Destination @('read-tree', $State.Head)
    $metadata = Join-Path $Destination '.git'
    if ((Test-Path -LiteralPath (Join-Path $metadata 'commondir')) -or
        (Test-Path -LiteralPath (Join-Path $metadata 'objects/info/alternates'))) {
        throw 'Linux gate metadata must be self-contained.'
    }
    return $metadata
}

$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($ResultsDirectory) -or (Test-ToolPathRooted -Path $ResultsDirectory)) {
    throw "ResultsDirectory must name a directory relative to the repository root."
}
$resultsFullPath = Resolve-ToolFullPath -Path $ResultsDirectory -BasePath $repoRoot
$resultsRelativePath = ConvertTo-ToolRepoRelativePath -Path $resultsFullPath -RepoRoot $repoRoot
if ([string]::IsNullOrWhiteSpace($resultsRelativePath)) {
    throw "ResultsDirectory must remain inside the repository and cannot be the repository root."
}
# A bash single-quoted literal also handles spaces and literal quote characters in the path.
$resultsPathLiteral = "'" + $resultsRelativePath.Replace("'", "'\''") + "'"
$dockerfilePath = Join-Path $PSScriptRoot "LinuxTestGate/Dockerfile"
if (-not (Test-Path -LiteralPath $dockerfilePath -PathType Leaf)) {
    throw "Missing $dockerfilePath."
}

if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
    throw "Docker is required to run the Linux test gate locally, but 'docker' was not found on PATH."
}

# --- Resolve which gates to run from the SAME manifest Invoke-TestGate.ps1 reads. -----------------
$manifestPath = Join-Path $repoRoot "eng/test-gates.json"
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
if ($manifest.schemaVersion -ne 1) {
    throw "Unsupported test-gates schema version '$($manifest.schemaVersion)'."
}

$linuxCommitGates = @($manifest.gates | Where-Object {
    $_.gate -eq "commit" -and $_.platforms -contains "linux"
} | ForEach-Object { [string]$_.id })

if ($GateId.Count -eq 0) {
    $resolvedGateIds = $linuxCommitGates
}
else {
    $resolvedGateIds = @($GateId)
    foreach ($requestedId in $resolvedGateIds) {
        if ($linuxCommitGates -notcontains $requestedId) {
            throw "Gate '$requestedId' is not a linux commit gate in eng/test-gates.json. Linux commit gates: $($linuxCommitGates -join ', ')."
        }
    }
}
if ($resolvedGateIds.Count -eq 0) {
    throw "No linux commit gates found in eng/test-gates.json."
}

Write-Host "Linux commit gates to run: $($resolvedGateIds -join ', ')"
$requiresFullHistory = @($manifest.gates | Where-Object {
    $resolvedGateIds -contains [string]$_.id -and
    $_.PSObject.Properties.Name -contains 'requiresFullHistory' -and [bool]$_.requiresFullHistory
}).Count -gt 0

$sourceState = Get-LinuxGateSourceState $repoRoot
Assert-LinuxGateExpectedSource $sourceState $ExpectedCommit
Assert-LinuxGateHistorySource $sourceState $requiresFullHistory
$scratchDir = Join-Path ([System.IO.Path]::GetTempPath()) ("freex-linux-testgate-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratchDir -Force | Out-Null
try {
    $metadataPath = $null
    if ($null -ne $sourceState) {
        $metadataPath = New-LinuxGateGitMetadata $repoRoot (Join-Path $scratchDir 'git-source') $sourceState $requiresFullHistory
    }
    if ([string]::IsNullOrWhiteSpace($ExpectedCommit)) {
        Write-Warning 'Source is not an exact committed snapshot verification; use -ExpectedCommit to require one.'
    }

# --- Build (or reuse) the lean test image. Tag = content hash of the Dockerfile, so an -------------
# --- unchanged Dockerfile never triggers a rebuild, and a changed one always gets a fresh tag. -----
$dockerfileHash = Get-ToolNormalizedTextSha256 -Path $dockerfilePath
$imageTag = "freex-linux-testgate:$($dockerfileHash.Substring(0, 12))"
$floatingTag = "freex-linux-testgate:latest"

$imageExists = $false
if (-not $Rebuild) {
    & docker image inspect $imageTag *> $null
    $imageExists = ($LASTEXITCODE -eq 0)
}

$buildStopwatch = [System.Diagnostics.Stopwatch]::StartNew()
if ($Rebuild -or -not $imageExists) {
    Write-Host "Building Linux test-gate image '$imageTag' (Dockerfile changed or -Rebuild requested)..."
    & docker build -t $imageTag -t $floatingTag -f $dockerfilePath (Join-Path $PSScriptRoot "LinuxTestGate")
    if ($LASTEXITCODE -ne 0) {
        throw "docker build failed with exit code $LASTEXITCODE."
    }
    $buildStopwatch.Stop()
    Write-Host ("Image build took {0:N1}s." -f $buildStopwatch.Elapsed.TotalSeconds)
}
else {
    Write-Host "Reusing existing image '$imageTag' (Dockerfile unchanged; pass -Rebuild to force a rebuild)."
    # Keep the floating tag pointed at the image actually used this run.
    & docker tag $imageTag $floatingTag
}

# --- Prepare host-side mounts. ----------------------------------------------------------------------
if (-not (Test-Path -LiteralPath $resultsFullPath)) {
    New-Item -ItemType Directory -Path $resultsFullPath -Force | Out-Null
}

$nugetVolume = "freex-linux-testgate-nuget"
$repoVolume = "freex-linux-testgate-repo"
if (-not [string]::IsNullOrWhiteSpace($IsolationKey)) {
    $repoVolume += "-$IsolationKey"
}
foreach ($volumeName in @($nugetVolume, $repoVolume)) {
    & docker volume inspect $volumeName *> $null
    if ($LASTEXITCODE -ne 0) {
        & docker volume create $volumeName *> $null
    }
}

# --- Build the in-container script. -----------------------------------------------------------------
# Performance: the repo is bind-mounted read-only at /repo-src. Every actual restore/build/test run
# happens against /repo, a Docker-managed volume (freex-linux-testgate-repo) synced from /repo-src via
# rsync on every invocation. bin/ and obj/ are excluded from the sync (and, since --delete-excluded is
# NOT passed, never deleted from the destination either), so they persist inside the volume across
# runs and give real incremental-build speedups -- a bind-mounted Windows filesystem is slow for the
# large number of small files MSBuild/NuGet write under bin/obj, but the volume lives entirely inside
# the Linux VM/container storage. Mount the shared NuGet volume at the repository bootstrap's
# RestorePackagesPath, so its explicit project-local policy and NUGET_PACKAGES use the same cache.
# Host-local NuGet/HTTP/dotnet-home caches
# are excluded too: the raw pinned grid feed still transfers, while target-side caches remain
# protected by ordinary exclude semantics (never --delete-excluded).
$gateIdList = $resolvedGateIds -join " "
$extraArgLines = ""
if ($NoBuild) { $extraArgLines += "    args+=(-NoBuild)`n" }
if ($NoRestore) { $extraArgLines += "    args+=(-NoRestore)`n" }

# NOTE: this is a single-quoted here-string, so none of the bash `$...` references below are
# expanded by PowerShell. Only the __TOKEN__ placeholders are substituted, via literal .Replace()
# calls, to avoid any ambiguity between PowerShell and bash variable syntax.
$innerScriptTemplate = @'
set -euo pipefail
echo 'Syncing repository into container-local volume (bin/obj excluded and preserved across runs)...'
# Remove stale metadata from a prior volume user, including when this source has no Git.
rm -rf /repo/.git
rsync -a --delete \
    --exclude='.git' \
    --exclude='bin/' \
    --exclude='obj/' \
    --exclude='.worktrees/' \
    --exclude='artifacts/' \
    --exclude='/.dependencies/nuget-packages' \
    --exclude='/.dependencies/nuget-http-cache' \
    --exclude='/.dependencies/dotnet-home' \
    /repo-src/ /repo/
__COPY_GIT_METADATA__
resultsRelativePath=__RESULTS_PATH_LITERAL__
resultsSource="/repo/$resultsRelativePath"
rm -rf "$resultsSource"
mkdir -p "$resultsSource"

# The SDK image supplies the unprivileged app user. Running tests as root bypasses Unix
# directory permissions and makes real read-only save failures silently succeed. Bootstrap
# the persistent volumes as root, then use the same ordinary-user semantics as hosted CI.
# Do not chown /results: it is a host bind mount, and changing its owner would affect the host.
id app
chown -R app:app /repo /repo/.dependencies/nuget-packages

cd /repo
__VALIDATE_GIT_SOURCE__
export NUGET_PACKAGES=/repo/.dependencies/nuget-packages
status=0
for gate in __GATE_IDS__; do
    echo ''
    echo "=== Linux commit gate: $gate ==="
    args=(-Gate commit -App all -Platform linux -GateId "$gate" -PartitionIndex __PARTITION_INDEX__ -PartitionCount __PARTITION_COUNT__ -Configuration "__CONFIGURATION__" -HangTimeout "__HANG_TIMEOUT__" -ResultsDirectory "$resultsRelativePath")
__EXTRA_ARG_LINES__    runuser -u app -- pwsh -NoProfile -File tools/Invoke-TestGate.ps1 "${args[@]}" || status=$?
done
__VALIDATE_GIT_SOURCE_AFTER__
# Match the bind mount's owner rather than copying the container-only app UID to the host.
# This also respects the UID mapping used by Docker Desktop and Colima.
resultsOwner=$(stat -c '%u:%g' /results)
rsync -a --chown="$resultsOwner" "$resultsSource/" /results/
exit $status
'@

$innerScript = $innerScriptTemplate.
    Replace("__RESULTS_PATH_LITERAL__", $resultsPathLiteral).
    Replace("__GATE_IDS__", $gateIdList).
    Replace("__PARTITION_INDEX__", [string]$PartitionIndex).
    Replace("__PARTITION_COUNT__", [string]$PartitionCount).
    Replace("__CONFIGURATION__", $Configuration).
    Replace("__HANG_TIMEOUT__", $HangTimeout).
    Replace("__EXTRA_ARG_LINES__", $extraArgLines)

$copyMetadata = ''
$validateSource = ''
$validateAfter = ''
if ($null -ne $sourceState) {
    $copyMetadata = "mkdir -p /repo/.git`nrsync -a --delete /repo-git-src/ /repo/.git/"
    $validateSource = @'
validate_git_source() {
    local actualHead actualTree
    # Metadata was copied into the private volume and chowned to app. Keep any Git
    # ownership exception process-local and restricted to that same owned repository.
    actualHead=$(runuser -u app -- git -c safe.directory=/repo -C /repo rev-parse HEAD) || return 1
    actualTree=$(runuser -u app -- git -c safe.directory=/repo -C /repo rev-parse 'HEAD^{tree}') || return 1
    test "$actualHead" = '__HEAD__' || return 1
    test "$actualTree" = '__TREE__' || return 1
    if [ '__REQUIRE_FULL_HISTORY__' = 'true' ]; then
        local shallow
        shallow=$(runuser -u app -- git -c safe.directory=/repo -C /repo rev-parse --is-shallow-repository) || return 1
        test "$shallow" = 'false' || return 1
    fi
'@.Replace('__HEAD__', $sourceState.Head).Replace('__TREE__', $sourceState.Tree).
    Replace('__REQUIRE_FULL_HISTORY__', ([string]$requiresFullHistory).ToLowerInvariant())
    if (-not [string]::IsNullOrWhiteSpace($ExpectedCommit)) {
        $validateSource += @'

    local untracked
    # read-tree has no working-file stat cache. Refresh verifies the existing blob
    # identities without staging changed bytes; real modifications still return nonzero.
    runuser -u app -- git -c safe.directory=/repo -C /repo update-index -q --refresh || return 1
    runuser -u app -- git -c safe.directory=/repo -C /repo diff-index --quiet HEAD -- || return 1
    untracked=$(runuser -u app -- git -c safe.directory=/repo -C /repo ls-files --others --exclude-standard) || return 1
    test -z "$untracked" || return 1
'@
    }
    $validateSource += @'

    return 0
}
if ! validate_git_source; then
    printf '%s\n' 'Linux gate Git/source validation failed before build.' >&2
    exit 1
fi
'@
    $validateAfter = @'
if ! validate_git_source; then
    printf '%s\n' 'Linux gate Git/source validation failed after tests.' >&2
    status=1
fi
'@
}
$innerScript = $innerScript.Replace('__COPY_GIT_METADATA__', $copyMetadata).
    Replace('__VALIDATE_GIT_SOURCE__', $validateSource).
    Replace('__VALIDATE_GIT_SOURCE_AFTER__', $validateAfter)

    $beforeRun = Get-LinuxGateSourceState $repoRoot
    Assert-LinuxGateExpectedSource $beforeRun $ExpectedCommit
    Assert-LinuxGateHistorySource $beforeRun $requiresFullHistory
    if ($null -ne $sourceState -and ($null -eq $beforeRun -or $beforeRun.Head -ne $sourceState.Head)) {
        throw 'Source HEAD changed during Linux gate preparation.'
    }
    $sourceReceipt = [pscustomobject]@{
        Head = $(if ($null -ne $sourceState) { $sourceState.Head } else { $null })
        Tree = $(if ($null -ne $sourceState) { $sourceState.Tree } else { $null })
        ExpectedCommit = $ExpectedCommit
        StrictCommittedSourceRequested = -not [string]::IsNullOrWhiteSpace($ExpectedCommit)
        RequiresFullHistory = $requiresFullHistory
        SourceHistoryIsShallow = $(if ($null -ne $beforeRun) { $beforeRun.IsShallow } else { $null })
        CleanBeforeContainer = $null -ne $beforeRun -and $beforeRun.IsClean
        SourceValidation = $(if ([string]::IsNullOrWhiteSpace($ExpectedCommit)) { 'not_requested' } else { 'pending' })
        GitInputScope = 'Tracked files and nonignored source; ignored dependencies and generated/native assets need independent verification.'
    }
    $sourceReceipt | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $resultsFullPath 'git-source-provenance.json')
    $innerScriptPath = Join-Path $scratchDir "run-gates.sh"
    [System.IO.File]::WriteAllText($innerScriptPath, $innerScript.Replace("`r`n", "`n"), [System.Text.UTF8Encoding]::new($false))

    $runStopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    $runArguments = @("run", "--rm", "--ulimit", "core=0")
    if (-not [string]::IsNullOrWhiteSpace($IsolationKey)) {
        $runArguments += @("--name", "freex-linux-testgate-$IsolationKey")
    }
    if ($ContainerCpuCount -gt 0) {
        $runArguments += @("--cpus", [string]$ContainerCpuCount)
    }
    if ($ContainerMemoryGiB -gt 0) {
        $runArguments += @("--memory", "${ContainerMemoryGiB}g")
    }
    if ($null -ne $metadataPath) {
        $runArguments += @('-v', "${metadataPath}:/repo-git-src:ro")
    }
    $runArguments += @(
        "-v", "${repoRoot}:/repo-src:ro",
        "-v", "${repoVolume}:/repo",
        "-v", "${nugetVolume}:/repo/.dependencies/nuget-packages",
        "-v", "${resultsFullPath}:/results",
        "-v", "${innerScriptPath}:/run-gates.sh:ro",
        $imageTag, "bash", "/run-gates.sh"
    )
    & docker @runArguments
    $exitCode = $LASTEXITCODE
    $runStopwatch.Stop()
    $afterRun = Get-LinuxGateSourceState $repoRoot
    Assert-LinuxGateExpectedSource $afterRun $ExpectedCommit
    Assert-LinuxGateHistorySource $afterRun $requiresFullHistory
    if (-not [string]::IsNullOrWhiteSpace($ExpectedCommit)) {
        $sourceReceipt.SourceValidation = $(if ($exitCode -eq 0) { 'passed' } else { 'container_failed' })
    }
    $sourceReceipt | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $resultsFullPath 'git-source-provenance.json')
}
finally {
    Remove-Item -LiteralPath $scratchDir -Recurse -Force
}
Write-Host ("Linux test-gate run took {0:N1}s (wall clock)." -f $runStopwatch.Elapsed.TotalSeconds)

if ($exitCode -ne 0) {
    Write-Error "One or more Linux commit gates failed. See TRX results under $ResultsDirectory."
}
else {
    Write-Host "All requested Linux commit gates passed."
}
exit $exitCode
