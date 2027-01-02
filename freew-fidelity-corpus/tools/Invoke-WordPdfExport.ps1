param(
    [Parameter(Mandatory = $true)][string]$InputPath,
    [Parameter(Mandatory = $true)][string]$OutputPath,
    [ValidateRange(1, 3600)][int]$TimeoutSeconds = 120,
    [switch]$ReuseRunningWord,
    [switch]$HiddenWord,
    [string]$TracePath,
    [string]$WorkerScript = (Join-Path $PSScriptRoot 'Export-WordPdf.ps1')
)

$ErrorActionPreference = 'Stop'

function Quote-CommandLiteral([string]$Value) {
    return "'" + $Value.Replace("'", "''") + "'"
}

$command = '$ErrorActionPreference = ''Stop''; & ' + (Quote-CommandLiteral $WorkerScript) +
    ' -InputPath ' + (Quote-CommandLiteral $InputPath) +
    ' -OutputPath ' + (Quote-CommandLiteral $OutputPath)
if ($ReuseRunningWord) { $command += ' -ReuseRunningWord' }
if ($HiddenWord) { $command += ' -HiddenWord' }
if ($TracePath) { $command += ' -TracePath ' + (Quote-CommandLiteral $TracePath) }
$command += '; if (-not $?) { if ($LASTEXITCODE) { exit $LASTEXITCODE }; exit 1 }; exit 0'

$shell = if ($PSVersionTable.PSEdition -eq 'Desktop') { 'powershell' } else { 'pwsh' }
$exe = (Get-Command $shell -CommandType Application | Select-Object -First 1).Source
$start = New-Object System.Diagnostics.ProcessStartInfo
$start.FileName = $exe
$start.UseShellExecute = $false
$start.Arguments = '-NoProfile -ExecutionPolicy Bypass -EncodedCommand ' +
    [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
$process = [Diagnostics.Process]::Start($start)
try {
    if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
        # Kill only the worker. COM may be connected to an existing Word instance.
        $process.Kill()
        $process.WaitForExit()
        throw [TimeoutException]::new("Word PDF export exceeded $TimeoutSeconds seconds. The worker was stopped; inspect Word manually for a pending dialog or orphaned instance.")
    }
    if ($process.ExitCode -ne 0) {
        throw "Word PDF export worker exited with code $($process.ExitCode)."
    }
}
finally {
    $process.Dispose()
}
