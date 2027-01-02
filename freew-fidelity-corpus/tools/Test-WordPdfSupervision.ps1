param([string]$InputPath, [string]$OutputPath)

$ErrorActionPreference = 'Stop'
if ($PSBoundParameters.ContainsKey('InputPath')) {
    if ($InputPath -eq 'hang') { Start-Sleep -Seconds 30 }
    if ($InputPath -eq 'fail') { exit 17 }
    if ($InputPath -ne "a'b" -or $OutputPath -ne 'output path') { exit 18 }
    exit 0
}

$supervisor = Join-Path $PSScriptRoot 'Invoke-WordPdfExport.ps1'
& $supervisor -InputPath "a'b" -OutputPath 'output path' -WorkerScript $PSCommandPath -TimeoutSeconds 20

$failed = $false
try {
    & $supervisor -InputPath 'fail' -OutputPath 'unused' -WorkerScript $PSCommandPath -TimeoutSeconds 20
} catch {
    if ($_.Exception.Message -notmatch '17') { throw }
    $failed = $true
}
if (-not $failed) { throw 'Worker failure was not propagated.' }

$timedOut = $false
try {
    & $supervisor -InputPath 'hang' -OutputPath 'unused' -WorkerScript $PSCommandPath -TimeoutSeconds 1
} catch [TimeoutException] {
    $timedOut = $true
}
if (-not $timedOut) { throw 'Worker timeout was not propagated.' }
Write-Host 'Word PDF supervision checks passed.'
