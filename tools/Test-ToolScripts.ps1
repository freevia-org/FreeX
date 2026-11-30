param(
    [string]$ScriptDirectory = "tools"
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot

. (Join-Path $PSScriptRoot "ToolScriptSupport.ps1")

function Assert-ToolSourceCentralization {
    param([Parameter(Mandatory = $true)][string]$ToolRoot)

    $supportPath = Join-Path $ToolRoot "ToolScriptSupport.ps1"
    $support = Get-Content -LiteralPath $supportPath -Raw
    foreach ($requiredHelper in @(
            "function Resolve-ToolRepoPath",
            "function Test-ToolPathRooted",
            "function Test-ToolIsWindows",
            "function Test-ToolIsLinux",
            "function Test-ToolIsMacOS",
            "function Get-ToolPathComparison",
            "function Get-ToolPathComparer",
            "function Test-ToolPathEquals",
            "function Test-ToolPathWithinRoot",
            "function Get-ToolPowerShellPath",
            "function Get-ToolNormalizedTextSha256",
            "function ConvertTo-ToolPlatformPath",
            "function Resolve-ToolFullPath",
            "function Resolve-ToolProviderPath",
            "function Resolve-ToolExistingPath",
            "function New-ToolTemporaryDirectory",
            "function Remove-ToolTemporaryDirectory",
            "function Add-ToolValidationError",
            "function Resolve-InputPath",
            "function Get-ToolRelativePath",
            "function ConvertTo-ToolNormalizedRelativePath",
            "function Test-ToolExcludedPath",
            "function Get-ToolTrackedRepositoryFiles",
            "function Test-ToolIgnoredDirectoryName",
            "function Get-ToolProjectFiles",
            "function ConvertTo-ToolRepoRelativePath",
            "function Read-ToolJson",
            "function ConvertTo-ToolMarkdownCell",
            "function Get-ToolCommandInventoryMenuTraversalSource",
            "function Test-ToolGeneratedContentMatches",
            "function Invoke-ToolGeneratedProject",
            "function Invoke-FidelityCorpusDownload",
            "function Invoke-ToolProcess",
            "function Invoke-DotNetStep",
            "function Invoke-PowerShellStep",
            "function Invoke-DotNetRun",
            "function Invoke-DotNetBuild",
            "function Invoke-DotNetRunNoBuild",
            "function Get-RepoRoot",
            "function Get-GitValue",
            "function Resolve-FreeXExe")) {
        if (-not $support.Contains($requiredHelper)) {
            throw "ToolScriptSupport.ps1 is missing required helper '$requiredHelper'."
        }
    }

    $portabilityGate = Get-Content -LiteralPath (Join-Path $ToolRoot 'Test-CrossPlatformPortability.ps1') -Raw
    foreach ($requiredPortabilityContract in @(
            'NormalizationForm]::FormD',
            'Test-StaticRepositoryPathCase',
            "@('python3','python')",
            "Resolve-WorkingInterpreter -Names @('bash') -ProbeArgs @('-c','exit 0')",
            'bashCommand.Source -n',
            'nodeCommand.Source --check',
            'linuxOnlyShellPrefixes',
            'GNU readlink -f',
            'PowerShell 6+ automatic platform variable',
            'case-folds a physical path',
            'Windows-separated MSBuild',
            'repository-escaping project/import reference')) {
        if (-not $portabilityGate.Contains($requiredPortabilityContract)) {
            throw "Test-CrossPlatformPortability.ps1 is missing required contract '$requiredPortabilityContract'."
        }
    }

    foreach ($requiredGeneratedProjectToken in @(
            '$tempRoot = Resolve-ToolExistingPath -Path $cleanupTempRoot',
            'Remove-ToolTemporaryDirectory -Path $cleanupTempRoot')) {
        if (-not $support.Contains($requiredGeneratedProjectToken)) {
            throw "Invoke-ToolGeneratedProject must canonicalize its working path while retaining the lexical path for safe cleanup."
        }
    }

    $centralizedScriptHelpers = [ordered]@{
        "Test-JsonFiles.ps1" = @("Resolve-RepoPath", "Test-IsExcludedPath", "Get-RepositoryRelativePath", "Get-TrackedRepositoryFiles")
        "Test-XmlFiles.ps1" = @("Resolve-RepoPath", "Test-IsBuildOutputPath", "Get-RepositoryRelativePath", "Get-TrackedRepositoryFiles")
        "Test-RepositoryPreflight.ps1" = @("Resolve-RepoPath")
        "Test-SolutionProjects.ps1" = @("Resolve-RepoPath", "Normalize-RelativePath", "Get-RelativePath", "Test-IsIgnoredDirectoryName", "Test-IsIgnoredProjectPath", "Get-ProjectFiles")
        "Test-DotNetProjectReferences.ps1" = @("Resolve-RepoPath", "Get-RelativeRepoPath", "Test-IsIgnoredDirectoryName", "Test-IsIgnoredProjectPath", "Get-ProjectFiles")
        "Test-DotNetSdkReadiness.ps1" = @("Resolve-RepoPath", "Get-RelativeRepoPath", "Test-IsIgnoredDirectoryName", "Test-IsIgnoredProjectPath", "Get-ProjectFiles")
        "Test-ConflictMarkers.ps1" = @("Resolve-RepoPath", "Get-RelativeRepoPath", "Test-IsIgnoredPath")
        "Test-TesterReleaseReadiness.ps1" = @("Resolve-RepoPath")
        "Test-LinuxAppReadiness.ps1" = @()
        "Invoke-ForegroundCapture.ps1" = @("Resolve-RepoPath")
        "Test-LinuxPublicPreviewReadiness.ps1" = @("Resolve-InputPath")
        "Test-LinuxPublicPreviewPromotion.ps1" = @("Resolve-InputPath")
        "Test-LinuxHumanValidationChecklist.ps1" = @("Resolve-InputPath")
        "Test-MacOsPublicPreviewReadiness.ps1" = @("Resolve-InputPath")
        "Test-MacOsPublicPreviewPromotion.ps1" = @("Resolve-InputPath")
        "Test-MacOsHumanValidationChecklist.ps1" = @("Resolve-InputPath")
        "Publish-UserTestBuild.ps1" = @()
    }
    foreach ($entry in $centralizedScriptHelpers.GetEnumerator()) {
        $scriptPath = Join-Path $ToolRoot $entry.Key
        $script = Get-Content -LiteralPath $scriptPath -Raw
        if (-not $script.Contains("ToolScriptSupport.ps1")) {
            throw "$($entry.Key) must dot-source ToolScriptSupport.ps1 for shared helpers."
        }

        foreach ($helperName in $entry.Value) {
            if ($script -match "function\s+$([regex]::Escape($helperName))\b") {
                throw "$($entry.Key) redeclares shared helper '$helperName'."
            }
        }
    }

    $sharedProcessScripts = @(
        "Run-FreeWFieldShortcutValidation.ps1"
    )
    foreach ($scriptName in $sharedProcessScripts) {
        $script = Get-Content -LiteralPath (Join-Path $ToolRoot $scriptName) -Raw
        if (-not $script.Contains("ToolScriptSupport.ps1") -or -not $script.Contains("Invoke-ToolProcess")) {
            throw "$scriptName must use Invoke-ToolProcess from ToolScriptSupport.ps1."
        }
    }

    foreach ($scriptFile in Get-ChildItem -LiteralPath $ToolRoot -Filter "*.ps1" -File -Recurse) {
        $tokens = $null
        $parseErrors = $null
        $ast = [System.Management.Automation.Language.Parser]::ParseFile($scriptFile.FullName, [ref]$tokens, [ref]$parseErrors)
        $externalDeclarations = $ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -eq "Invoke-External"
            }, $true)
        if ($externalDeclarations.Count -eq 0) {
            continue
        }

        throw "$($scriptFile.Name) redeclares process invocation owned by ToolScriptSupport.ps1."
    }

    $repoRoot = Split-Path -Parent $ToolRoot
    $orderedToolScripts = [ordered]@{
        "freew-fidelity-corpus\tools\Run-FreeWVisualEvidence.ps1" = [ordered]@{
            ForbiddenDeclarations = @("Resolve-RepositoryPath")
            RequiredPathCalls = @('Resolve-ToolFullPath (Join-Path $scriptDir "..\..")', 'Resolve-ToolRepoPath -Path $OutDir -RepoRoot $repoRoot')
            RequiredProcessCalls = @("Invoke-DotNetStep", "Invoke-PowerShellStep")
        }
        "tools\Run-FreeWWordBaselineEvidence.ps1" = [ordered]@{
            ForbiddenDeclarations = @("Resolve-FullPath")
            RequiredPathCalls = @('Resolve-ToolProviderPath (Join-Path $PSScriptRoot "..")', 'Resolve-ToolProviderPath $RunRoot')
            RequiredProcessCalls = @("Invoke-DotNetRun", "Invoke-DotNetBuild", "Invoke-DotNetRunNoBuild")
        }
        "tools\FreeW.RenderCompare\Export-WordPdfsVisible.ps1" = [ordered]@{
            ForbiddenDeclarations = @("Resolve-FullPath")
            RequiredPathCalls = @('Resolve-ToolProviderPath $CorpusDir', 'Resolve-ToolProviderPath $OutDir')
            RequiredProcessCalls = @()
        }
    }
    foreach ($entry in $orderedToolScripts.GetEnumerator()) {
        $scriptPath = Join-Path $repoRoot $entry.Key
        $script = Get-Content -LiteralPath $scriptPath -Raw
        if (-not $script.Contains("ToolScriptSupport.ps1")) {
            throw "$($entry.Key) must dot-source ToolScriptSupport.ps1."
        }

        foreach ($helperName in $entry.Value.ForbiddenDeclarations) {
            if ($script -match "function\s+$([regex]::Escape($helperName))\b") {
                throw "$($entry.Key) redeclares shared helper '$helperName'."
            }
        }

        foreach ($pathCall in $entry.Value.RequiredPathCalls) {
            if (-not $script.Contains($pathCall)) {
                throw "$($entry.Key) must call shared path helper with '$pathCall'."
            }
        }

        foreach ($processCall in $entry.Value.RequiredProcessCalls) {
            if ($script -notmatch "(?m)^\s*$([regex]::Escape($processCall))(?:\s|`$)") {
                throw "$($entry.Key) must call shared process helper '$processCall'."
            }
        }
    }

    $publishScript = Get-Content -LiteralPath (Join-Path $ToolRoot "Publish-UserTestBuild.ps1") -Raw
    if (-not $publishScript.Contains("ConvertTo-ToolXmlAttribute")) {
        throw "Publish-UserTestBuild.ps1 must use ConvertTo-ToolXmlAttribute."
    }

    if ($publishScript -match 'function\s+ConvertTo-XmlAttributeValue\b') {
        throw "Publish-UserTestBuild.ps1 redeclares obsolete helper ConvertTo-XmlAttributeValue."
    }

    $screenshotSupportPath = Join-Path $ToolRoot "ScreenshotCaptureSupport.ps1"
    $screenshotSupport = Get-Content -LiteralPath $screenshotSupportPath -Raw
    foreach ($requiredCaptureHelper in @(
            "public class ScreenshotWin32",
            "function Get-WindowTitle",
            "function Get-ForegroundWindowInfo",
            "function Assert-ForegroundWindowOwnership",
            "function Assert-ForegroundProcessOwnership",
            "function Clear-ScreenshotTourEvidenceArtifacts",
            "function Set-ScreenshotCaptureWindowWidth",
            "function Write-RibbonScreenshotEvidenceManifest",
            "function Capture-ScreenRectangle")) {
        if (-not $screenshotSupport.Contains($requiredCaptureHelper)) {
            throw "ScreenshotCaptureSupport.ps1 is missing required helper '$requiredCaptureHelper'."
        }
    }

    foreach ($scenarioName in @("screenshot_ribbon.ps1", "screenshot_excel.ps1")) {
        $scenario = Get-Content -LiteralPath (Join-Path $ToolRoot $scenarioName) -Raw
        if ($scenario -match 'public class Win32[ce]\b|public class WindowInfo[CE]\b|\$g\s*\.\s*CopyFromScreen|Add-Type\s+-TypeDefinition.*DllImport') {
            throw "$scenarioName contains duplicated Win32 or screen-capture interop."
        }

        if ($scenario -notmatch '\.\s*\(Join-Path \$PSScriptRoot "ScreenshotCaptureSupport\.ps1"\)') {
            throw "$scenarioName must dot-source ScreenshotCaptureSupport.ps1."
        }

        if ($scenario -match 'function\s+(Get-WindowTitle|Get-ForegroundWindowInfo|Assert-ForegroundWindowOwnership|Assert-ForegroundProcessOwnership|Set-CaptureWindowWidth|Write-ScreenshotEvidenceManifest|Clear-(?:AutoFilterFlyout|NumberFormatDropdown|HomeBordersDropdown|WorksheetContextMenu|OpenWorkbookDialog|SaveAsWorkbookDialog)EvidenceArtifacts)\b') {
            throw "$scenarioName redeclares a helper owned by ScreenshotCaptureSupport.ps1."
        }

        foreach ($requiredCall in @("Clear-ScreenshotTourEvidenceArtifacts", "Set-ScreenshotCaptureWindowWidth", "Write-RibbonScreenshotEvidenceManifest")) {
            if (-not $scenario.Contains($requiredCall)) {
                throw "$scenarioName must use shared screenshot-tour helper '$requiredCall'."
            }
        }
    }

    $visualEvidenceSupportPath = Join-Path $ToolRoot "VisualEvidenceScriptSupport.ps1"
    $visualEvidenceSupport = Get-Content -LiteralPath $visualEvidenceSupportPath -Raw
    foreach ($requiredHelper in @(
            "function Resolve-VisualEvidenceOutputDirectory",
            "function Invoke-VisualEvidenceProcess",
            "function Copy-VisualEvidenceProbe",
            "function Wait-VisualEvidenceFile",
            "function Read-VisualEvidenceJson",
            "function Add-VisualEvidenceResultReferences",
            "function Get-VisualEvidenceFileSha256",
            "function Get-VisualEvidenceNormalizedTextSha256",
            "function Get-VisualEvidenceRepoRelativePath",
            "function Get-VisualEvidenceArtifactInventory")) {
        if (-not $visualEvidenceSupport.Contains($requiredHelper)) {
            throw "VisualEvidenceScriptSupport.ps1 is missing required helper '$requiredHelper'."
        }
    }
    # The portable SHA-256 implementation lives once in ToolScriptSupport.ps1; the visual-evidence
    # helpers are thin aliases over it.
    $toolScriptSupport = Get-Content -LiteralPath (Join-Path $ToolRoot "ToolScriptSupport.ps1") -Raw
    foreach ($requiredPortableHashCall in @(
            "[IO.File]::OpenRead(",
            "[Security.Cryptography.SHA256]::Create()",
            "ComputeHash(`$stream)")) {
        if (-not $toolScriptSupport.Contains($requiredPortableHashCall)) {
            throw "ToolScriptSupport.ps1 must use portable SHA-256 file hashing via '$requiredPortableHashCall'."
        }
    }
    foreach ($requiredAlias in @("Get-ToolFileSha256 -Path `$Path", "Get-ToolNormalizedTextSha256 -Path `$Path -Lenient")) {
        if (-not $visualEvidenceSupport.Contains($requiredAlias)) {
            throw "VisualEvidenceScriptSupport.ps1 must delegate hashing to the shared helper via '$requiredAlias'."
        }
    }
    if ($visualEvidenceSupport.Contains("Get-FileHash")) {
        throw "VisualEvidenceScriptSupport.ps1 must not depend on the optional Get-FileHash cmdlet."
    }

    # Text and workspace-key hashing also live once in ToolScriptSupport.ps1 (5.1-compatible, no HashData).
    if ((Get-ToolTextSha256 -Text "abc") -ne "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad") {
        throw "Get-ToolTextSha256 must return the lowercase SHA-256 of the UTF-8 text."
    }
    if ((Get-ToolWorkspaceKey -RepoRoot $ToolRoot) -notmatch "^[0-9a-f]{12}$") {
        throw "Get-ToolWorkspaceKey must return 12 lowercase hex characters."
    }
    foreach ($sharedHashScript in @(
            "Run-LinuxInteractiveDocker.ps1",
            "Run-FreeXLinuxInteractionValidation.ps1",
            "Run-FreePRichTextShortcutValidation.ps1",
            "Test-MacOsPublicPreviewReadiness.ps1")) {
        if ((Get-Content -LiteralPath (Join-Path $ToolRoot $sharedHashScript) -Raw).Contains("SHA256]::Create()")) {
            throw "$sharedHashScript hand-rolls SHA-256 hashing; use Get-ToolTextSha256/Get-ToolFileSha256/Get-ToolWorkspaceKey from ToolScriptSupport.ps1."
        }
    }
    foreach ($workspaceKeyScript in @("Run-LinuxInteractiveDocker.ps1", "Run-FreeXLinuxInteractionValidation.ps1")) {
        if (-not (Get-Content -LiteralPath (Join-Path $ToolRoot $workspaceKeyScript) -Raw).Contains("Get-ToolWorkspaceKey -RepoRoot")) {
            throw "$workspaceKeyScript must compute its workspace key through Get-ToolWorkspaceKey."
        }
    }

    . $visualEvidenceSupportPath
    $relativePathProbeTempRoot = New-ToolTemporaryDirectory -Prefix "freex-visual-evidence-relative-path-"
    try {
        $relativePathProbeRoot = Join-Path $relativePathProbeTempRoot "repo"
        $relativePathProbeFile = Join-Path $relativePathProbeRoot "nested/evidence.png"
        New-Item -ItemType Directory -Path (Split-Path -Parent $relativePathProbeFile) -Force | Out-Null
        [IO.File]::WriteAllBytes($relativePathProbeFile, [byte[]]@(1))
        $relativePathProbe = Get-VisualEvidenceRepoRelativePath -RepoRoot $relativePathProbeRoot -Path $relativePathProbeFile
        if ($relativePathProbe -ne "nested/evidence.png") {
            throw "Visual-evidence repository-relative paths must be separator-neutral; received '$relativePathProbe'."
        }

        $outsideRelativePathRejected = $false
        try {
            Get-VisualEvidenceRepoRelativePath `
                -RepoRoot $relativePathProbeRoot `
                -Path (Join-Path $relativePathProbeTempRoot "repo-sibling/evidence.png") | Out-Null
        }
        catch {
            $outsideRelativePathRejected = $true
        }
        if (-not $outsideRelativePathRejected) {
            throw "Visual-evidence repository-relative path conversion must reject sibling-prefix paths."
        }
    }
    finally {
        Remove-ToolTemporaryDirectory -Path $relativePathProbeTempRoot
    }

    foreach ($readinessScriptName in @(
            "Test-LinuxAppReadiness.ps1",
            "Test-LinuxHumanValidationChecklist.ps1",
            "Test-LinuxPublicPreviewPromotion.ps1",
            "Test-LinuxPublicPreviewReadiness.ps1",
            "Test-MacOsHumanValidationChecklist.ps1")) {
        $readinessScript = Get-Content -LiteralPath (Join-Path $ToolRoot $readinessScriptName) -Raw
        if (-not $readinessScript.Contains("Add-ToolValidationError") -or
            $readinessScript.Contains('.Replace("%", "%25")')) {
            throw "$readinessScriptName must use shared validation error reporting."
        }
    }
    if (-not $visualEvidenceSupport.Contains("ToolScriptSupport.ps1") -or
        -not $visualEvidenceSupport.Contains("Resolve-ToolRepoPath") -or
        -not $visualEvidenceSupport.Contains("Invoke-ToolProcess")) {
        throw "VisualEvidenceScriptSupport.ps1 must delegate path and process ownership to ToolScriptSupport.ps1."
    }

    $visualEvidenceRunnerNames = @(
        "Run-FreePRotatedShapeTextEditValidation.ps1",
        "Run-FreePTransformedTableCellEditValidation.ps1"
    )
    foreach ($runnerName in $visualEvidenceRunnerNames) {
        $runner = Get-Content -LiteralPath (Join-Path $ToolRoot $runnerName) -Raw
        if (-not $runner.Contains("VisualEvidenceScriptSupport.ps1") -or
            -not $runner.Contains("Invoke-VisualEvidenceProcess") -or
            $runner -match 'function\s+Invoke-External\b') {
            throw "$runnerName must use shared visual-evidence process orchestration."
        }
    }

    # The physical-validation container lifecycle (start the harness-owned container, warn-only stop
    # in the finally block) lives once in PhysicalValidationScriptSupport.ps1.
    $physicalValidationSupportPath = Join-Path $ToolRoot "PhysicalValidationScriptSupport.ps1"
    $physicalValidationSupport = Get-Content -LiteralPath $physicalValidationSupportPath -Raw
    foreach ($requiredHelper in @(
            "function Invoke-PhysicalValidationFixture",
            "function Start-PhysicalValidationHarness",
            "function Stop-PhysicalValidationHarness")) {
        if (-not $physicalValidationSupport.Contains($requiredHelper)) {
            throw "PhysicalValidationScriptSupport.ps1 is missing required helper '$requiredHelper'."
        }
    }
    foreach ($runnerName in @(
            "Run-FreeWWave61GroupedChildValidation.ps1",
            "Run-FreeWWave62NestedGroupChildValidation.ps1",
            "Run-FreeWWave63NestedEditPointsValidation.ps1",
            "Run-FreeWWave64NestedTextValidation.ps1")) {
        $runner = Get-Content -LiteralPath (Join-Path $ToolRoot $runnerName) -Raw
        if (-not $runner.Contains("Start-PhysicalValidationHarness") -or
            -not $runner.Contains("Stop-PhysicalValidationHarness") -or
            $runner.Contains("-Action Start") -or
            $runner.Contains("-Action Stop")) {
            throw "$runnerName must use the shared physical-validation container lifecycle helpers."
        }
    }

    . $physicalValidationSupportPath
    $harnessProbeRoot = New-ToolTemporaryDirectory -Prefix "freex-physical-harness-"
    try {
        $harnessProbeTools = Join-Path $harnessProbeRoot "tools"
        New-Item -ItemType Directory -Path $harnessProbeTools -Force | Out-Null
        $harnessProbeLog = Join-Path $harnessProbeRoot "calls.txt"
        $harnessStub = Join-Path $harnessProbeTools "Run-LinuxInteractiveDocker.ps1"
        Set-Content -LiteralPath $harnessStub -Encoding ascii -Value @(
            'param([string]$Action, [string]$App, [int]$Port, [string]$OutputDir, [string]$DocumentPath, [switch]$Replace)',
            'Add-Content -LiteralPath $env:FREEX_PHYSICAL_HARNESS_LOG -Value "$Action|$App|$Port|$([bool]$Replace)"',
            'if ($env:FREEX_PHYSICAL_HARNESS_FAIL -eq "1") { exit 3 }')
        $harnessPowerShell = Get-ToolPowerShellPath
        $env:FREEX_PHYSICAL_HARNESS_LOG = $harnessProbeLog
        $env:FREEX_PHYSICAL_HARNESS_FAIL = "0"
        try {
            Start-PhysicalValidationHarness -PowerShellPath $harnessPowerShell -RepoRoot $harnessProbeRoot -App FreeW -Port 6001 -OutputDir $harnessProbeRoot -DocumentPath $harnessProbeLog | Out-Null
            Stop-PhysicalValidationHarness -PowerShellPath $harnessPowerShell -RepoRoot $harnessProbeRoot -App FreeW -Port 6001 -WarnOnFailure | Out-Null
            $harnessCalls = @(Get-Content -LiteralPath $harnessProbeLog)
            if ($harnessCalls.Count -ne 2 -or $harnessCalls[0] -ne "Start|FreeW|6001|True" -or $harnessCalls[1] -ne "Stop|FreeW|6001|False") {
                throw "Physical-validation harness helpers must start with -Replace and stop the same app/port; received '$($harnessCalls -join ';')'."
            }

            $env:FREEX_PHYSICAL_HARNESS_FAIL = "1"
            $harnessWarnings = @()
            Stop-PhysicalValidationHarness -PowerShellPath $harnessPowerShell -RepoRoot $harnessProbeRoot -App FreeW -Port 6001 -WarnOnFailure -WarningVariable harnessWarnings -WarningAction SilentlyContinue | Out-Null
            if ($harnessWarnings.Count -ne 1 -or -not "$($harnessWarnings[0])".Contains("Could not stop harness-owned FreeW container on port 6001")) {
                throw "Stop-PhysicalValidationHarness -WarnOnFailure must report a failed stop as one warning instead of throwing."
            }
        }
        finally {
            Remove-Item Env:\FREEX_PHYSICAL_HARNESS_LOG, Env:\FREEX_PHYSICAL_HARNESS_FAIL -ErrorAction SilentlyContinue
        }
    }
    finally {
        Remove-ToolTemporaryDirectory -Path $harnessProbeRoot
    }

    # The runner-session lifecycle used by the dedicated FreeP/FreeW physical validation runners (build the
    # Start arguments, start, stop with warn-only cleanup, read the session metadata, run the docker probe)
    # also lives once in PhysicalValidationScriptSupport.ps1. Prove its behavior with a stub generic runner.
    $sessionStartExpected = "-NoProfile|-ExecutionPolicy|Bypass|-File|R|-Action|Start|-App|FreeP|-Port|6001|-Width|1280|-Height|820|-Dpi|96|-MemoryLimit|4g|-OutputDir|O|-DocumentPath|D|-Host|Validation|-AppArgument|--x|-PublishDir|P|-SkipPublish|-SkipImageBuild|-Replace"
    $sessionStartActual = (Get-PhysicalValidationRunnerStartArguments -RunnerPath "R" -App FreeP -Port 6001 -Width 1280 -Height 820 -Dpi 96 -MemoryLimit 4g -OutputDir "O" -DocumentPath "D" -ExtraArguments @("-Host", "Validation", "-AppArgument", "--x") -PublishDir "P" -SkipPublish -SkipImageBuild -Replace) -join "|"
    if ($sessionStartActual -ne $sessionStartExpected) {
        throw "Get-PhysicalValidationRunnerStartArguments must build the full Start argument list; received '$sessionStartActual'."
    }
    $sessionMinimalExpected = "-NoProfile|-ExecutionPolicy|Bypass|-File|R|-Action|Start|-App|FreeW|-Port|6002|-Width|1|-Height|2|-Dpi|3|-MemoryLimit|2g|-OutputDir|O"
    $sessionMinimalActual = (Get-PhysicalValidationRunnerStartArguments -RunnerPath "R" -App FreeW -Port 6002 -Width 1 -Height 2 -Dpi 3 -MemoryLimit 2g -OutputDir "O" -PublishDir "  ") -join "|"
    if ($sessionMinimalActual -ne $sessionMinimalExpected) {
        throw "Get-PhysicalValidationRunnerStartArguments must omit absent DocumentPath/extra/blank PublishDir/unset switches; received '$sessionMinimalActual'."
    }

    $sessionProbeRoot = New-ToolTemporaryDirectory -Prefix "freex-physical-session-"
    try {
        $sessionProbeLog = Join-Path $sessionProbeRoot "calls.txt"
        $sessionStub = Join-Path $sessionProbeRoot "Run-LinuxInteractiveDocker.ps1"
        Set-Content -LiteralPath $sessionStub -Encoding ascii -Value @(
            'param([string]$Action, [string]$App, [int]$Port, [int]$Width, [int]$Height, [int]$Dpi, [string]$MemoryLimit, [string]$OutputDir, [string]$DocumentPath, [Alias(''Host'')][string]$HostMode, [string]$AppArgument, [string]$PublishDir, [switch]$SkipPublish, [switch]$SkipImageBuild, [switch]$Replace)',
            'Add-Content -LiteralPath $env:FREEX_PHYSICAL_SESSION_LOG -Value "$Action|$App|$Port|$Width|$Height|$Dpi|$MemoryLimit|$OutputDir|$DocumentPath|$HostMode|$AppArgument|$PublishDir|$([bool]$SkipPublish)|$([bool]$SkipImageBuild)|$([bool]$Replace)"',
            'if ($env:FREEX_PHYSICAL_SESSION_FAIL -eq "1") { exit 3 }')
        $env:FREEX_PHYSICAL_SESSION_LOG = $sessionProbeLog
        $env:FREEX_PHYSICAL_SESSION_FAIL = "0"
        try {
            Start-PhysicalValidationRunnerSession -RunnerPath $sessionStub -RepoRoot $sessionProbeRoot -App FreeP -Port 6003 -Width 1280 -Height 820 -Dpi 96 -MemoryLimit 4g -OutputDir "out" -DocumentPath "doc.pptx" -ExtraArguments @("-Host", "Validation", "-AppArgument", "--probe") -PublishDir "pub" -SkipPublish:$true -SkipImageBuild:$false -Replace:$true | Out-Null
            Stop-PhysicalValidationRunnerSession -RunnerPath $sessionStub -RepoRoot $sessionProbeRoot -App FreeP -Port 6003 -OutputDir "out" | Out-Null
            Stop-PhysicalValidationRunnerSessionSafely -RunnerPath $sessionStub -RepoRoot $sessionProbeRoot -App FreeP -Port 6003 -OutputDir "out" -Started $false -WarningPrefix "unused" | Out-Null
            Stop-PhysicalValidationRunnerSessionSafely -RunnerPath $sessionStub -RepoRoot $sessionProbeRoot -App FreeP -Port 6003 -OutputDir "out" -Started $true -KeepContainer -WarningPrefix "unused" | Out-Null
            $sessionCalls = @(Get-Content -LiteralPath $sessionProbeLog)
            if ($sessionCalls.Count -ne 2 -or
                $sessionCalls[0] -ne "Start|FreeP|6003|1280|820|96|4g|out|doc.pptx|Validation|--probe|pub|True|False|True" -or
                $sessionCalls[1] -ne "Stop|FreeP|6003|0|0|0||out|||||False|False|False") {
                throw "Runner-session helpers must forward every Start parameter and stop only a started, non-retained container; received '$($sessionCalls -join ';')'."
            }

            $retainedMessages = @(Stop-PhysicalValidationRunnerSessionSafely -RunnerPath $sessionStub -RepoRoot $sessionProbeRoot -App FreeP -Port 6003 -OutputDir "out" -Started $true -KeepContainer -AnnounceRetained -WarningPrefix "unused" 6>&1 | ForEach-Object { "$_" })
            if ($retainedMessages.Count -ne 1 -or $retainedMessages[0] -ne "Container retained by request on port 6003.") {
                throw "Stop-PhysicalValidationRunnerSessionSafely -AnnounceRetained must report a retained container; received '$($retainedMessages -join ';')'."
            }

            $env:FREEX_PHYSICAL_SESSION_FAIL = "1"
            $sessionWarnings = @()
            Stop-PhysicalValidationRunnerSessionSafely -RunnerPath $sessionStub -RepoRoot $sessionProbeRoot -App FreeP -Port 6003 -OutputDir "out" -Started $true -WarningPrefix "Could not stop prefix" -WarningVariable sessionWarnings -WarningAction SilentlyContinue | Out-Null
            if ($sessionWarnings.Count -ne 1 -or -not "$($sessionWarnings[0])".StartsWith("Could not stop prefix: ") -or -not "$($sessionWarnings[0])".Contains("exited with code 3")) {
                throw "Stop-PhysicalValidationRunnerSessionSafely must turn a failed stop into one '<prefix>: <error>' warning; received '$($sessionWarnings -join ';')'."
            }
            $sessionWarnings = @()
            Stop-PhysicalValidationRunnerSessionSafely -RunnerPath $sessionStub -RepoRoot $sessionProbeRoot -App FreeP -Port 6003 -OutputDir "out" -Started $true -WarningPrefix "Could not stop prefix" -OmitExceptionDetail -WarningVariable sessionWarnings -WarningAction SilentlyContinue | Out-Null
            if ($sessionWarnings.Count -ne 1 -or "$($sessionWarnings[0])" -ne "Could not stop prefix.") {
                throw "Stop-PhysicalValidationRunnerSessionSafely -OmitExceptionDetail must emit '<prefix>.' only; received '$($sessionWarnings -join ';')'."
            }
            $sessionStopThrew = $false
            try { Stop-PhysicalValidationRunnerSession -RunnerPath $sessionStub -RepoRoot $sessionProbeRoot -App FreeP -Port 6003 -OutputDir "out" | Out-Null } catch { $sessionStopThrew = $true }
            if (-not $sessionStopThrew) {
                throw "Stop-PhysicalValidationRunnerSession (the mid-run form) must throw when the stop fails."
            }
        }
        finally {
            Remove-Item Env:\FREEX_PHYSICAL_SESSION_LOG, Env:\FREEX_PHYSICAL_SESSION_FAIL -ErrorAction SilentlyContinue
        }

        # Session metadata: missing file, missing directory, default and recorded window identity.
        $contextOutput = Join-Path $sessionProbeRoot "context"
        $contextMissingMessage = ""
        try { Get-PhysicalValidationSessionContext -OutputRoot $contextOutput -AppFolder "freep" -DefaultWindowTitle "FreeP x" | Out-Null } catch { $contextMissingMessage = $_.Exception.Message }
        if ($contextMissingMessage -ne "Generic runner did not write current session metadata: $(Join-Path $contextOutput 'freep/current-session.json')") {
            throw "Get-PhysicalValidationSessionContext must name the missing session metadata file; received '$contextMissingMessage'."
        }
        New-Item -ItemType Directory -Path (Join-Path $contextOutput "freep") -Force | Out-Null
        $contextSessionDirectory = Join-Path $sessionProbeRoot "context-session"
        [IO.File]::WriteAllText((Join-Path $contextOutput "freep/current-session.json"), ('{"sessionDirectory":"' + $contextSessionDirectory.Replace("\", "\\") + '","containerName":"c1"}'))
        $contextMissingDirectoryMessage = ""
        try { Get-PhysicalValidationSessionContext -OutputRoot $contextOutput -AppFolder "freep" -DefaultWindowTitle "FreeP x" | Out-Null } catch { $contextMissingDirectoryMessage = $_.Exception.Message }
        if ($contextMissingDirectoryMessage -ne "Session directory does not exist: $contextSessionDirectory") {
            throw "Get-PhysicalValidationSessionContext must name the missing session directory; received '$contextMissingDirectoryMessage'."
        }
        New-Item -ItemType Directory -Path $contextSessionDirectory -Force | Out-Null
        $context = Get-PhysicalValidationSessionContext -OutputRoot $contextOutput -AppFolder "freep" -DefaultWindowTitle "FreeP x"
        if ($context.Session.containerName -ne "c1" -or $context.SessionDirectory -ne $contextSessionDirectory -or $context.Ready.windowTitle -ne "FreeP x" -or $context.Ready.windowId -ne "") {
            throw "Get-PhysicalValidationSessionContext must default the window identity when ready.json is absent."
        }
        [IO.File]::WriteAllText((Join-Path $contextSessionDirectory "ready.json"), '{"windowId":"w9","windowTitle":"FreeP real"}')
        $context = Get-PhysicalValidationSessionContext -OutputRoot $contextOutput -AppFolder "freep" -DefaultWindowTitle "FreeP x"
        if ($context.Ready.windowId -ne "w9" -or $context.Ready.windowTitle -ne "FreeP real") {
            throw "Get-PhysicalValidationSessionContext must return the recorded ready.json window identity."
        }

        # Docker probe capture: exit code, log content and the empty-output message, from the given directory.
        function docker {
            if ($env:FREEX_PHYSICAL_DOCKER_EMPTY -ne "1") { "probe-line-1" }
            "cwd=$((Get-Location).Path)" | Set-Content -LiteralPath $env:FREEX_PHYSICAL_DOCKER_CWD -Encoding ascii
            $global:LASTEXITCODE = 7
        }
        $env:FREEX_PHYSICAL_DOCKER_CWD = Join-Path $sessionProbeRoot "docker-cwd.txt"
        try {
            $dockerLog = Join-Path $sessionProbeRoot "probe.log"
            $env:FREEX_PHYSICAL_DOCKER_EMPTY = "0"
            $dockerProbe = Invoke-PhysicalValidationDockerProbe -DockerArguments @("exec", "c1") -WorkingDirectory $sessionProbeRoot -LogPath $dockerLog -EmptyOutputMessage "nothing"
            if ($dockerProbe.ExitCode -ne 7 -or @($dockerProbe.Output).Count -ne 1 -or "$(@($dockerProbe.Output)[0])" -ne "probe-line-1" -or ((Get-Content -LiteralPath $dockerLog -Raw).Trim()) -ne "probe-line-1") {
                throw "Invoke-PhysicalValidationDockerProbe must capture output, exit code and the log."
            }
            if ((Get-Content -LiteralPath $env:FREEX_PHYSICAL_DOCKER_CWD -Raw).Trim() -ne "cwd=$((Resolve-Path -LiteralPath $sessionProbeRoot).Path)") {
                throw "Invoke-PhysicalValidationDockerProbe must run docker from the requested working directory."
            }
            $env:FREEX_PHYSICAL_DOCKER_EMPTY = "1"
            $dockerProbe = Invoke-PhysicalValidationDockerProbe -DockerArguments @("exec", "c1") -WorkingDirectory $sessionProbeRoot -LogPath $dockerLog -EmptyOutputMessage "nothing"
            if (@($dockerProbe.Output).Count -ne 0 -or ((Get-Content -LiteralPath $dockerLog -Raw).Trim()) -ne "nothing") {
                throw "Invoke-PhysicalValidationDockerProbe must write the empty-output message when docker printed nothing."
            }
        }
        finally {
            Remove-Item Function:\docker -ErrorAction SilentlyContinue
            Remove-Item Env:\FREEX_PHYSICAL_DOCKER_EMPTY, Env:\FREEX_PHYSICAL_DOCKER_CWD -ErrorAction SilentlyContinue
        }
    }
    finally {
        Remove-ToolTemporaryDirectory -Path $sessionProbeRoot
    }

    # Source-centralization guard: these runners own no inline Start/Stop skeleton; they must go through the
    # shared runner-session helpers.
    $runnerLifecycleScripts = [ordered]@{
        "Run-FamilyLinuxInteractionValidation.ps1" = "VisualEvidenceScriptSupport.ps1"
        "Run-FreePAccessibilityValidation.ps1" = "VisualEvidenceScriptSupport.ps1"
        "Run-FreePClipboardShortcutValidation.ps1" = "VisualEvidenceScriptSupport.ps1"
        "Run-FreePFileSlideshowShortcutValidation.ps1" = "VisualEvidenceScriptSupport.ps1"
        "Run-FreePMultiSelectionX11Validation.ps1" = "ToolScriptSupport.ps1"
        "Run-FreePNativePickerX11Validation.ps1" = "VisualEvidenceScriptSupport.ps1"
        "Run-FreePPhysicalLinuxValidation.ps1" = "VisualEvidenceScriptSupport.ps1"
        "Run-FreePPortablePrinterValidation.ps1" = "ToolScriptSupport.ps1"
        "Run-FreePRichTextShortcutValidation.ps1" = "VisualEvidenceScriptSupport.ps1"
        "Run-FreePRotatedShapeTextEditValidation.ps1" = "VisualEvidenceScriptSupport.ps1"
        "Run-FreePSmartArtAuthoringValidation.ps1" = "VisualEvidenceScriptSupport.ps1"
        "Run-FreePTransformedTableCellEditValidation.ps1" = "VisualEvidenceScriptSupport.ps1"
        "Run-FreeWFieldShortcutValidation.ps1" = "ToolScriptSupport.ps1"
        "Run-FreeWForegroundPrintValidation.ps1" = "VisualEvidenceScriptSupport.ps1"
        "Run-FreeWTablePaginationValidation.ps1" = "ToolScriptSupport.ps1"
        "Run-FreeWTablePropertiesX11Validation.ps1" = "ToolScriptSupport.ps1"
        "Run-FreeWReadAloudPauseValidation.ps1" = "ToolScriptSupport.ps1"
        "Run-FreeXTextBoxInlineEditPhysicalLinuxValidation.ps1" = "ToolScriptSupport.ps1"
    }
    foreach ($lifecycleEntry in $runnerLifecycleScripts.GetEnumerator()) {
        $runner = Get-Content -LiteralPath (Join-Path $ToolRoot $lifecycleEntry.Key) -Raw
        foreach ($required in @($lifecycleEntry.Value, "PhysicalValidationScriptSupport.ps1", "Start-PhysicalValidationRunnerSession", "Stop-PhysicalValidationRunnerSession")) {
            if (-not $runner.Contains($required)) {
                throw "$($lifecycleEntry.Key) must use the shared runner-session lifecycle ('$required' is missing)."
            }
        }
        foreach ($forbidden in @('"-Action", "Start"', '"-Action", "Stop"', '"-ExecutionPolicy", "Bypass"', '$startArguments +=', '$startArgs +=')) {
            if ($runner.Contains($forbidden)) {
                throw "$($lifecycleEntry.Key) re-inlines the runner-session lifecycle ('$forbidden'); use PhysicalValidationScriptSupport.ps1."
            }
        }
    }
    foreach ($validationRunner in Get-ChildItem -LiteralPath $ToolRoot -Filter "Run-*Validation.ps1" -File) {
        if ($runnerLifecycleScripts.Contains($validationRunner.Name)) {
            continue
        }
        if ((Get-Content -LiteralPath $validationRunner.FullName -Raw) -match '"-Action",\s*"(Start|Stop)"') {
            throw "$($validationRunner.Name) builds its own Run-LinuxInteractiveDocker.ps1 Start/Stop arguments; use the shared runner-session helpers in PhysicalValidationScriptSupport.ps1."
        }
    }

    foreach ($runnerName in @(
            "Run-FreePClipboardShortcutValidation.ps1",
            "Run-FreePFileSlideshowShortcutValidation.ps1",
            "Run-FreePNativePickerX11Validation.ps1",
            "Run-FreePRichTextShortcutValidation.ps1")) {
        $runner = Get-Content -LiteralPath (Join-Path $ToolRoot $runnerName) -Raw
        if (-not $runner.Contains("Add-VisualEvidenceResultReferences") -or
            $runner -match 'function\s+Add-ResultEvidence\b') {
            throw "$runnerName must use shared evidence-reference merging."
        }
    }

    $manifestSupportPath = Join-Path $ToolRoot "LinuxInteractiveDocker/ManifestEvidence.ps1"
    $manifestSupport = Get-Content -LiteralPath $manifestSupportPath -Raw
    foreach ($requiredHelper in @(
            "function Read-ManifestContract",
            "function Assert-ManifestIdentity",
            "function Assert-ManifestResultIds",
            "function Assert-ManifestResultSummary",
            "function Assert-ManifestResultEvidence",
            "function Assert-ManifestScreenshotEvidence",
            "function Assert-ManifestContractPending",
            "function Complete-ManifestContract",
            "function Wait-ForManifestEvidence")) {
        if (-not $manifestSupport.Contains($requiredHelper)) {
            throw "ManifestEvidence.ps1 is missing required helper '$requiredHelper'."
        }
    }

    foreach ($runnerName in @(
            "Run-FamilyLinuxInteractionValidation.ps1",
            "Run-FreePClipboardShortcutValidation.ps1",
            "Run-FreePFileSlideshowShortcutValidation.ps1",
            "Run-FreePMultiSelectionX11Validation.ps1",
            "Run-FreePNativePickerX11Validation.ps1",
            "Run-FreePPortablePrinterValidation.ps1",
            "Run-FreePRichTextShortcutValidation.ps1",
            "Run-FreePRotatedShapeTextEditValidation.ps1",
            "Run-FreePTransformedTableCellEditValidation.ps1",
            "Run-FreeWFieldShortcutValidation.ps1",
            "Run-FreeWTablePaginationValidation.ps1")) {
        $runner = Get-Content -LiteralPath (Join-Path $ToolRoot $runnerName) -Raw
        if (-not $runner.Contains("ManifestEvidence.ps1") -or
            -not $runner.Contains("Assert-ManifestIdentity") -or
            -not $runner.Contains("Assert-ManifestResultSummary")) {
            throw "$runnerName must use shared manifest contract infrastructure."
        }
    }

    $probeSupport = Get-Content -LiteralPath (Join-Path $ToolRoot "LinuxInteractiveDocker/ProbeScriptSupport.sh") -Raw
    foreach ($helperName in @("probe_capture", "probe_focus_owner", "probe_send_owner_key", "probe_capture_window_state")) {
        if ($probeSupport -notmatch "(?m)^$([regex]::Escape($helperName))\(\)") {
            throw "ProbeScriptSupport.sh is missing '$helperName'."
        }
    }
    foreach ($probeName in @(
            "run-freep-rotated-shape-text-edit.sh",
            "run-freep-transformed-table-cell-edit.sh")) {
        $probe = Get-Content -LiteralPath (Join-Path $ToolRoot "LinuxInteractiveDocker/$probeName") -Raw
        if (-not $probe.Contains("ProbeScriptSupport.sh") -or
            $probe -match '(?m)^(capture|focus_owner|send_owner_key|capture_window_state)\(\)') {
            throw "$probeName must use shared X11 probe primitives."
        }
    }

    $textHashTempRoot = New-ToolTemporaryDirectory -Prefix "freex-normalized-text-hash-"
    try {
        $lfPath = Join-Path $textHashTempRoot "lf.txt"
        $crlfPath = Join-Path $textHashTempRoot "crlf.txt"
        $utf8 = [System.Text.UTF8Encoding]::new($false)
        [System.IO.File]::WriteAllText($lfPath, "alpha`nbeta`n", $utf8)
        [System.IO.File]::WriteAllText($crlfPath, "alpha`r`nbeta`r`n", $utf8)
        if ((Get-ToolNormalizedTextSha256 -Path $lfPath) -cne (Get-ToolNormalizedTextSha256 -Path $crlfPath)) {
            throw "Get-ToolNormalizedTextSha256 must produce identical hashes for LF and CRLF source text."
        }
        if ((Get-VisualEvidenceNormalizedTextSha256 -Path $crlfPath) -cne (Get-ToolNormalizedTextSha256 -Path $lfPath)) {
            throw "Get-VisualEvidenceNormalizedTextSha256 must stay an alias of Get-ToolNormalizedTextSha256 for valid UTF-8."
        }
        $rawFileHash = Get-ToolFileSha256 -Path $lfPath
        # SHA256.HashData is .NET 5+; this self-test also runs under Windows PowerShell 5.1.
        $sha256 = [System.Security.Cryptography.SHA256]::Create()
        try {
            $expectedRawHash = [BitConverter]::ToString($sha256.ComputeHash([System.IO.File]::ReadAllBytes($lfPath))).Replace("-", "").ToLowerInvariant()
        }
        finally {
            $sha256.Dispose()
        }
        if ($rawFileHash -cne $expectedRawHash -or (Get-VisualEvidenceFileSha256 -Path $lfPath) -cne $expectedRawHash) {
            throw "Get-ToolFileSha256 and Get-VisualEvidenceFileSha256 must return lowercase hex SHA-256 of the raw file bytes."
        }
        # Invalid UTF-8: strict throws, -Lenient (the visual-evidence alias) hashes the replacement-character text.
        $badUtf8Path = Join-Path $textHashTempRoot "invalid-utf8.txt"
        [System.IO.File]::WriteAllBytes($badUtf8Path, [byte[]](0x61, 0xFF, 0x62))
        $strictRejected = $false
        try { [void](Get-ToolNormalizedTextSha256 -Path $badUtf8Path) } catch { $strictRejected = $true }
        if (-not $strictRejected -or [string]::IsNullOrEmpty((Get-VisualEvidenceNormalizedTextSha256 -Path $badUtf8Path))) {
            throw "Get-ToolNormalizedTextSha256 must reject invalid UTF-8 while the visual-evidence alias stays lenient."
        }
    }
    finally {
        Remove-ToolTemporaryDirectory -Path $textHashTempRoot
    }

    $scopedPropsPath = Join-Path $ToolRoot "ToolProjects.props"
    $scopedProps = Get-Content -LiteralPath $scopedPropsPath -Raw
    if (-not $scopedProps.Contains('<Nullable>enable</Nullable>') -or
        -not $scopedProps.Contains('<ImplicitUsings>enable</ImplicitUsings>')) {
        throw "tools/ToolProjects.props must define the exact common tool metadata."
    }

    $retainedProjectMetadata = @("FreeP.RenderCompare.Tests.csproj")
    foreach ($project in @(Get-ChildItem -LiteralPath $ToolRoot -Filter "*.csproj" -File -Recurse)) {
        $projectText = Get-Content -LiteralPath $project.FullName -Raw
        if ($retainedProjectMetadata -contains $project.Name) {
            if (-not $projectText.Contains('<Nullable>enable</Nullable>') -or
                -not $projectText.Contains('<ImplicitUsings>enable</ImplicitUsings>')) {
                throw "$($project.FullName) is an intentional scoped-props exception and must retain its evaluated metadata explicitly."
            }
            continue
        }

        if (-not $projectText.Contains('Import Project="../ToolProjects.props"')) {
            throw "$($project.FullName) does not import tools/ToolProjects.props."
        }

        if ($projectText -match '<Nullable>\s*enable\s*</Nullable>|<ImplicitUsings>\s*enable\s*</ImplicitUsings>') {
            throw "$($project.FullName) redeclares metadata centralized in tools/ToolProjects.props."
        }
    }

    $externalToolSupportProjects = @(
        "../freep/TestSupport/VisualEvidence/FreeP.VisualEvidence.csproj",
        "../freep/TestSupport/VisualEvidence.Avalonia/FreeP.VisualEvidence.Avalonia.csproj",
        "../freep/TestSupport/VisualEvidence.Wpf/FreeP.VisualEvidence.Wpf.csproj",
        "../freew/tests/FreeW.VisualEvidence.TestSupport/FreeW.VisualEvidence.TestSupport.csproj",
        "../freew/tools/FreeW.VisualEvidenceSummary/FreeW.VisualEvidenceSummary.csproj"
    )
    foreach ($relativeProjectPath in $externalToolSupportProjects) {
        $projectPath = Join-Path $ToolRoot $relativeProjectPath
        $projectText = Get-Content -LiteralPath $projectPath -Raw
        if (-not $projectText.Contains('Import Project="../../../tools/ToolProjects.props"')) {
            throw "$projectPath does not import tools/ToolProjects.props."
        }

        if ($projectText -match '<Nullable>\s*enable\s*</Nullable>|<ImplicitUsings>\s*enable\s*</ImplicitUsings>') {
            throw "$projectPath redeclares metadata centralized in tools/ToolProjects.props."
        }
    }

    Write-Host "Validated shared tooling source guards."
}

function Assert-WindowsArtifactSigningContract {
    param([Parameter(Mandatory = $true)][string]$ToolRoot)

    $signingScript = Get-Content -LiteralPath (Join-Path $ToolRoot "Invoke-WindowsArtifactSigning.ps1") -Raw
    foreach ($requiredToken in @(
            '/fd SHA256',
            'http://timestamp.acs.microsoft.com',
            '/td SHA256',
            'Azure.CodeSigning.Dlib.dll',
            '/dmdf',
            'verify /v /pa /all',
            'REPLACE-WITH')) {
        if (-not $signingScript.Contains($requiredToken)) {
            throw "Windows Artifact Signing script is missing required contract '$requiredToken'."
        }
    }

    $publisher = Get-Content -LiteralPath (Join-Path $ToolRoot "Publish-UserTestBuild.ps1") -Raw
    foreach ($requiredToken in @('--signTemplate', 'Invoke-WindowsArtifactSigning.ps1', 'Store-submitted MSIX packages are signed by Microsoft')) {
        if (-not $publisher.Contains($requiredToken)) {
            throw "FreeX Artifact Signing integration is missing '$requiredToken'."
        }
    }
    if ($publisher.IndexOf('Invoke-WindowsArtifactSigning.ps1', [System.StringComparison]::Ordinal) -gt
        $publisher.IndexOf('Get-FileHash -LiteralPath $artifactExePath', [System.StringComparison]::Ordinal)) {
        throw "FreeX single-file artifacts must be signed before their checksums are generated."
    }

    $familyPublisher = Get-Content -LiteralPath (Join-Path $ToolRoot "Publish-WindowsVelopackPackage.ps1") -Raw
    foreach ($requiredToken in @(
            '--signTemplate',
            'Invoke-WindowsArtifactSigning.ps1',
            '-VerifyOnly',
            'Get-FileHash -LiteralPath $artifactPath')) {
        if (-not $familyPublisher.Contains($requiredToken)) {
            throw "All-app Windows signing integration is missing '$requiredToken'."
        }
    }
    if ($familyPublisher.IndexOf('-VerifyOnly', [System.StringComparison]::Ordinal) -gt
        $familyPublisher.IndexOf('Get-FileHash -LiteralPath $artifactPath', [System.StringComparison]::Ordinal)) {
        throw "All-app Windows artifacts must be verified before their checksums are generated."
    }

    $suitePackager = Get-Content -LiteralPath (Join-Path $ToolRoot "packaging/New-FreeSuiteWindowsBootstrapper.ps1") -Raw
    foreach ($requiredToken in @(
            'FreeSuite.Bootstrapper',
            'FreeSuite-v$Version-win-x64-setup.exe',
            'must be Artifact Signed after this script returns',
            'generated only after that signature is applied')) {
        if (-not $suitePackager.Contains($requiredToken)) {
            throw "Free Suite bootstrapper packaging contract is missing '$requiredToken'."
        }
    }
    if ($suitePackager.Contains('Inno Setup') -or $suitePackager.Contains('ISCC')) {
        throw "The canonical Free Suite Windows bootstrapper must not depend on Inno Setup."
    }

    $macPackager = Get-Content -LiteralPath (Join-Path $ToolRoot "packaging/New-SignedMacOsReleasePackages.ps1") -Raw
    foreach ($requiredToken in @(
            'Developer ID Application:',
            'xcrun notarytool submit',
            '"stapler", "staple"',
            '"stapler", "validate"',
            'Apple notarization was not accepted')) {
        if (-not $macPackager.Contains($requiredToken)) {
            throw "Canonical macOS signing/notarization integration is missing '$requiredToken'."
        }
    }

    Write-Host "Validated Windows Artifact Signing source contract."
}

function Assert-CommandInventoryMenuTraversalCentralization {
    param([Parameter(Mandatory = $true)][string]$ToolRoot)

    $support = Get-Content -LiteralPath (Join-Path $ToolRoot "ToolScriptSupport.ps1") -Raw
    $helper = Get-ToolCommandInventoryMenuTraversalSource
    foreach ($requiredSource in @(
            "private static IEnumerable<(string CommandId, CommandLocation Location)> MenuLocations",
            "foreach (var item in MenuItems(menu.Items))",
            "private static IEnumerable<RibbonMenuItem> MenuItems",
            "foreach (var child in MenuItems(item.Children))",
            "yield return child")) {
        if (-not $helper.Contains($requiredSource)) {
            throw "Shared command inventory menu helper is missing '$requiredSource'."
        }
    }

    if ($helper.IndexOf("yield return item", [System.StringComparison]::Ordinal) -ge
        $helper.IndexOf("foreach (var child in MenuItems(item.Children))", [System.StringComparison]::Ordinal)) {
        throw "Shared command inventory menu helper must yield a parent before recursively yielding nested children."
    }

    Write-Host "Validated command inventory menu traversal centralization and nested-item behavior."
}

function Assert-CommandInventoryGeneratedProjectCentralization {
    param([Parameter(Mandatory = $true)][string]$ToolRoot)

    $support = Get-Content -LiteralPath (Join-Path $ToolRoot "ToolScriptSupport.ps1") -Raw
    foreach ($requiredSource in @(
            "function Invoke-ToolGeneratedProject",
            '<Project Sdk="Microsoft.NET.Sdk">',
            '<ProjectReference Include="$($Options.Reference)" />',
            '<NuGetAudit>false</NuGetAudit>',
            '$buildArguments = @(',
            'retrying once with isolated build servers and serialized compilation',
            '"--no-incremental"',
            "Test-ToolGeneratedFileContentMatches",
            '-NormalizeNewlines',
            '[System.IO.File]::WriteAllText($generatedFile.DestinationPath')) {
        if (-not $support.Contains($requiredSource)) {
            throw "Shared generated-project helper is missing '$requiredSource'."
        }
    }


    Write-Host "Validated command inventory generated-project orchestration centralization."
}

function Assert-GitHubApiQueryPortability {
    param([Parameter(Mandatory = $true)][string]$ToolRoot)

    # A "gh api" call that spells its query inline -- repos/x/y?a=1&b=2 -- works on the Linux
    # runners and breaks on Windows, where gh resolves through a .cmd shim: cmd.exe reads the
    # unquoted ampersand as a command separator and tries to run the tail as a second command.
    # Both release-candidate scripts carried exactly this bug, and because CI only ever runs them
    # on ubuntu it stayed invisible until someone ran one locally to diagnose a failed release.
    #
    # Query fields belong in -f/--raw-field instead; gh appends them to the URL itself.
    $offenders = @()
    $urlQueryWithAmpersand = 'gh\s+api[^#]*\?[^\s"'']*&'
    foreach ($script in @(Get-ChildItem -LiteralPath $ToolRoot -Filter '*.ps1' -File -Recurse)) {
        $lines = [System.IO.File]::ReadAllLines($script.FullName)
        for ($i = 0; $i -lt $lines.Length; $i++) {
            $line = $lines[$i]
            # A commented-out call never runs, and this very check has to describe the pattern.
            if ($line -match '^\s*#') { continue }
            if ($line -notmatch $urlQueryWithAmpersand) { continue }
            $offenders += ('{0}:{1}: {2}' -f $script.Name, ($i + 1), $line.Trim())
        }
    }

    if ($offenders.Count -gt 0) {
        throw ("gh api query fields must be passed with -f, not spelled inline after a '?', or the " +
            "call breaks on Windows where gh runs through a cmd.exe shim. Offending lines: " +
            ($offenders -join '; '))
    }

    Write-Host "Validated that every gh api call passes its query fields portably."
}

function Assert-GeneratedFileComparisonEncoding {
    $tempRoot = New-ToolTemporaryDirectory -Prefix "freex-generated-file-encoding-"
    try {
        $expectedPath = Join-Path $tempRoot "expected.txt"
        $actualPath = Join-Path $tempRoot "actual.txt"
        $utf8 = [System.Text.UTF8Encoding]::new($false, $true)
        $value = "synthetic " + [char]0x00D7
        [System.IO.File]::WriteAllText($expectedPath, $value, $utf8)
        [System.IO.File]::WriteAllText($actualPath, $value, $utf8)

        Test-ToolGeneratedFileContentMatches `
            -ExpectedPath $expectedPath `
            -ActualPath $actualPath `
            -Label "Synthetic UTF-8 generated file" `
            -GeneratorScriptName "synthetic-generator.ps1"
    }
    finally {
        Remove-ToolTemporaryDirectory -Path $tempRoot
    }

    Write-Host "Validated UTF-8 round-trip through generated-file freshness checks."
}

function Assert-GeneratedProjectOrchestrationBehavior {
    param([Parameter(Mandatory = $true)][string]$ToolRoot)

    . (Join-Path $ToolRoot "ToolScriptSupport.ps1")
    $tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("freex-generated-project-helper-" + [guid]::NewGuid().ToString("N"))
    $shimRoot = Join-Path $tempRoot "shim"
    $destinationRoot = Join-Path $tempRoot "destination"
    New-Item -ItemType Directory -Force -Path $shimRoot, $destinationRoot | Out-Null

    $shimScript = Join-Path $shimRoot "synthetic-dotnet.ps1"
    $isWindowsHost = [System.IO.Path]::DirectorySeparatorChar -eq '\'
    $shimPath = Join-Path $shimRoot $(if ($isWindowsHost) { "synthetic-dotnet.cmd" } else { "synthetic-dotnet" })
    $capturePath = Join-Path $tempRoot "captured.json"
    $projectCapturePath = Join-Path $tempRoot "project-path.txt"
    $previousExitCode = $env:FREEX_TOOL_GENERATOR_EXIT_CODE
    $previousCapturePath = $env:FREEX_TOOL_GENERATOR_CAPTURE
    $previousProjectCapturePath = $env:FREEX_TOOL_GENERATOR_PROJECT

    try {
        @'
$arguments = @($args)
$isBuild = $arguments.Count -gt 1 -and $arguments[0] -ceq "build"
$projectPath = if ($isBuild) {
    $arguments[1]
}
else {
    $projectIndex = [Array]::IndexOf([object[]]$arguments, "--project")
    $arguments[$projectIndex + 1]
}
[IO.File]::WriteAllText($env:FREEX_TOOL_GENERATOR_PROJECT, $projectPath)
if ($isBuild) {
    exit 0
}
[ordered]@{ Arguments = $arguments } | ConvertTo-Json -Compress | Set-Content -LiteralPath $env:FREEX_TOOL_GENERATOR_CAPTURE
$separatorIndex = [Array]::IndexOf([object[]]$arguments, "--")
if ($env:FREEX_TOOL_GENERATOR_EXIT_CODE -ne "0") {
    exit [int]$env:FREEX_TOOL_GENERATOR_EXIT_CODE
}
$outputPaths = @($arguments[($separatorIndex + 1)..($arguments.Count - 1)])
[IO.File]::WriteAllText($outputPaths[0], "synthetic-json")
[IO.File]::WriteAllText($outputPaths[1], "synthetic-markdown")
exit 0
'@ | Set-Content -LiteralPath $shimScript -Encoding UTF8
        if ($isWindowsHost) {
            @"
@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$shimScript" %*
exit /b %ERRORLEVEL%
"@ | Set-Content -LiteralPath $shimPath -Encoding ASCII
        }
        else {
            @'
#!/bin/sh
exec pwsh -NoProfile -File "$(dirname "$0")/synthetic-dotnet.ps1" "$@"
'@ | Set-Content -LiteralPath $shimPath -Encoding ASCII
            chmod +x $shimPath
            if ($LASTEXITCODE -ne 0) {
                throw "Could not make the synthetic dotnet shim executable."
            }
        }

        $env:FREEX_TOOL_GENERATOR_EXIT_CODE = "0"
        $env:FREEX_TOOL_GENERATOR_CAPTURE = $capturePath
        $env:FREEX_TOOL_GENERATOR_PROJECT = $projectCapturePath
        $jsonDestination = Join-Path $destinationRoot "nested/inventory.json"
        $markdownDestination = Join-Path $destinationRoot "nested/inventory.md"
        $invokeArguments = @{
            Prefix = "freex-generated-project-probe"
            Name = "Synthetic.Generator"
            Reference = "C:\repo\Definitions.csproj"
            Source = "class Program { static void Main() {} }"
            Outputs = [ordered]@{ $jsonDestination = "Synthetic JSON"; $markdownDestination = "Synthetic Markdown" }
            Arguments = {
            param($outputPaths)
            @($outputPaths[0].TempPath, $outputPaths[1].TempPath)
            }
            Script = "synthetic-generator.ps1"
            Failure = "Synthetic generator failed."
            Check = $false
            CheckMessage = "Synthetic generated files are up to date."
            WriteMessage = "Wrote synthetic generated files."
            DotNetPath = $shimPath
        }

        Invoke-ToolGeneratedProject $invokeArguments
        if ((Get-Content -LiteralPath $jsonDestination -Raw) -cne "synthetic-json" -or
            (Get-Content -LiteralPath $markdownDestination -Raw) -cne "synthetic-markdown") {
            throw "Invoke-ToolGeneratedProject did not write normalized generated text to nested destinations."
        }

        $capture = Get-Content -LiteralPath $capturePath -Raw | ConvertFrom-Json
        if ($capture.Arguments[0] -cne "run" -or $capture.Arguments[1] -cne "--no-build" -or
            $capture.Arguments[2] -cne "--project" -or $capture.Arguments[4] -cne "--configuration" -or
            $capture.Arguments[5] -cne "Release" -or $capture.Arguments[6] -cne "--" -or
            $capture.Arguments.Count -ne 9) {
            throw "Invoke-ToolGeneratedProject did not preserve dotnet run argument ordering."
        }

        $projectPath = Get-Content -LiteralPath $projectCapturePath -Raw
        if (Test-Path -LiteralPath $projectPath) {
            throw "Invoke-ToolGeneratedProject did not clean up its temporary project."
        }

        $invokeArguments.Check = $true
        Invoke-ToolGeneratedProject $invokeArguments

        [IO.File]::WriteAllText($jsonDestination, "mismatch")
        $mismatchMessage = $null
        try {
            Invoke-ToolGeneratedProject $invokeArguments
        }
        catch {
            $mismatchMessage = $_.Exception.Message
        }
        if ($mismatchMessage -ne "Synthetic JSON is out of date. Run synthetic-generator.ps1 to refresh it.") {
            throw "Invoke-ToolGeneratedProject did not preserve check mismatch behavior: '$mismatchMessage'."
        }

        $invokeArguments.Check = $false
        $env:FREEX_TOOL_GENERATOR_EXIT_CODE = "23"
        $failureMessage = $null
        try {
            Invoke-ToolGeneratedProject $invokeArguments
        }
        catch {
            $failureMessage = $_.Exception.Message
        }
        if ($failureMessage -ne "Synthetic generator failed.") {
            throw "Invoke-ToolGeneratedProject did not preserve generator failure behavior: '$failureMessage'."
        }

        $failedProjectPath = Get-Content -LiteralPath $projectCapturePath -Raw
        if (Test-Path -LiteralPath $failedProjectPath) {
            throw "Invoke-ToolGeneratedProject did not clean up after a failed generator."
        }
    }
    finally {
        if ($null -eq $previousExitCode) { Remove-Item Env:FREEX_TOOL_GENERATOR_EXIT_CODE -ErrorAction SilentlyContinue } else { $env:FREEX_TOOL_GENERATOR_EXIT_CODE = $previousExitCode }
        if ($null -eq $previousCapturePath) { Remove-Item Env:FREEX_TOOL_GENERATOR_CAPTURE -ErrorAction SilentlyContinue } else { $env:FREEX_TOOL_GENERATOR_CAPTURE = $previousCapturePath }
        if ($null -eq $previousProjectCapturePath) { Remove-Item Env:FREEX_TOOL_GENERATOR_PROJECT -ErrorAction SilentlyContinue } else { $env:FREEX_TOOL_GENERATOR_PROJECT = $previousProjectCapturePath }
        Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
    }

    Write-Host "Validated generated-project copy, check, failure, argument, and cleanup behavior."
}

function Assert-CommandInventoryMenuTraversalBehavior {
    param([Parameter(Mandatory = $true)][string]$ToolRoot)

    . (Join-Path $ToolRoot "ToolScriptSupport.ps1")
    $helper = Get-ToolCommandInventoryMenuTraversalSource
    $probeSource = @"
using System;
using System.Collections.Generic;
using System.Linq;

public static class CommandInventoryTraversalProbe {
    public static void Main() { Run(); }

    public static void Run() {
        var tab = new RibbonTab("tab.home", "Home");
        var group = new RibbonGroup("group.editing", "Editing");

        Assert(MenuLocations(new RibbonSplitButton(null), tab, group, "Synthetic").ToArray().Length == 0,
            "null split-button menus should emit no locations");
        Assert(MenuLocations(new RibbonDropdown(null), tab, group, "Synthetic").ToArray().Length == 0,
            "null dropdown menus should emit no locations");

        var menu = new RibbonMenu(
            new RibbonMenuItem("Parent", "command.parent",
                new RibbonMenuItem("First child", "command.child.first"),
                new RibbonMenuItem("Separator", null,
                    new RibbonMenuItem("After separator", "command.after.separator")),
                new RibbonMenuItem("Second child", "command.child.second",
                    new RibbonMenuItem("Grandchild", "command.grandchild"))),
            new RibbonMenuItem("Sibling", "command.sibling"));
        var actual = MenuLocations(new RibbonDropdown(menu), tab, group, "Synthetic").ToArray();
        var expected = new[] {
            ("command.parent", "Parent"),
            ("command.child.first", "First child"),
            ("command.after.separator", "After separator"),
            ("command.child.second", "Second child"),
            ("command.grandchild", "Grandchild"),
            ("command.sibling", "Sibling"),
        };

        Assert(actual.Length == expected.Length, "nested menu traversal emitted an unexpected item count");
        for (var index = 0; index < expected.Length; index++) {
            Assert(actual[index].CommandId == expected[index].Item1,
                "nested menu traversal emitted an unexpected command order");
            Assert(actual[index].Location.Label == expected[index].Item2,
                "nested menu traversal emitted an unexpected label");
            AssertLocation(actual[index].Location, "Synthetic", "tab.home", "Home", "group.editing", "Editing");
        }
    }

    private static void AssertLocation(
        CommandLocation location,
        string profile,
        string tabId,
        string tab,
        string groupId,
        string group) {
        Assert(location.Profile == profile, "location profile was not preserved");
        Assert(location.TabId == tabId, "location tab path was not preserved");
        Assert(location.Tab == tab, "location tab header was not preserved");
        Assert(location.GroupId == groupId, "location group path was not preserved");
        Assert(location.Group == group, "location group header was not preserved");
        Assert(location.ControlType == "RibbonMenuItem", "location control type was not preserved");
        Assert(location.Layout == "Menu", "location layout was not preserved");
    }

    private static void Assert(bool condition, string message) {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    public class RibbonControl { }

    public sealed class RibbonSplitButton : RibbonControl {
        public RibbonSplitButton(RibbonMenu? menu) { Menu = menu; }
        public RibbonMenu? Menu { get; }
    }

    public sealed class RibbonDropdown : RibbonControl {
        public RibbonDropdown(RibbonMenu? menu) { Menu = menu; }
        public RibbonMenu? Menu { get; }
    }

    public sealed class RibbonMenu {
        public RibbonMenu(params RibbonMenuItem[] items) { Items = items; }
        public IReadOnlyList<RibbonMenuItem> Items { get; }
    }

    public sealed class RibbonMenuItem {
        public RibbonMenuItem(string header, string? commandId, params RibbonMenuItem[] children) {
            Header = header;
            CommandId = commandId is null ? null : new CommandId(commandId);
            Children = children ?? Array.Empty<RibbonMenuItem>();
        }

        public string Header { get; }
        public CommandId? CommandId { get; }
        public IReadOnlyList<RibbonMenuItem> Children { get; }
    }

    public readonly struct CommandId {
        public CommandId(string value) { Value = value; }
        public string Value { get; }
    }

    public sealed class RibbonTab {
        public RibbonTab(string id, string header) { Id = id; Header = header; }
        public string Id { get; }
        public string Header { get; }
    }

    public sealed class RibbonGroup {
        public RibbonGroup(string id, string header) { Id = id; Header = header; }
        public string Id { get; }
        public string Header { get; }
    }

    public sealed class CommandLocation {
        public CommandLocation(
            string Profile,
            string TabId,
            string Tab,
            string GroupId,
            string Group,
            string Label,
            string ControlType,
            string Layout) {
            this.Profile = Profile;
            this.TabId = TabId;
            this.Tab = Tab;
            this.GroupId = GroupId;
            this.Group = Group;
            this.Label = Label;
            this.ControlType = ControlType;
            this.Layout = Layout;
        }

        public string Profile { get; }
        public string TabId { get; }
        public string Tab { get; }
        public string GroupId { get; }
        public string Group { get; }
        public string Label { get; }
        public string ControlType { get; }
        public string Layout { get; }
    }

$helper
}
"@

    $tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("freex-command-inventory-traversal-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Force -Path $tempRoot | Out-Null
    $projectPath = Join-Path $tempRoot "CommandInventoryTraversalProbe.csproj"
    $programPath = Join-Path $tempRoot "Program.cs"
    [IO.File]::WriteAllText($projectPath, @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
</Project>
"@)
    [IO.File]::WriteAllText($programPath, $probeSource)
    try {
        Invoke-DotNetRun -ProjectPath $projectPath -Configuration "Release" -WorkingDirectory $tempRoot
    }
    finally {
        Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
    }

    Write-Host "Validated executable command inventory menu traversal behavior."
}

function Assert-ScreenshotCaptureSupportBehavior {
    param([Parameter(Mandatory = $true)][string]$ToolRoot)

    if ([System.Management.Automation.PSTypeName]'ScreenshotWin32'.Type) {
        throw "ScreenshotCaptureSupport behavior guard requires an isolated ScreenshotWin32 test type."
    }

    Add-Type @"
using System;
using System.Text;

public class ScreenshotWin32 {
    public static IntPtr GetForegroundWindow() {
        return new IntPtr(42);
    }

    public static uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId) {
        processId = 1234;
        return 0;
    }

    public static int GetWindowText(IntPtr hWnd, StringBuilder text, int capacity) {
        text.Append("Stub Window");
        return 11;
    }
}
"@

    . (Join-Path $ToolRoot "ScreenshotCaptureSupport.ps1")
    if ((Get-WindowTitle ([IntPtr]42)) -ne "Stub Window") {
        throw "Get-WindowTitle did not preserve Win32 window text behavior."
    }

    $foreground = Get-ForegroundWindowInfo
    if ($foreground.Handle -ne "42" -or $foreground.ProcessId -ne 1234 -or $foreground.Title -ne "Stub Window") {
        throw "Get-ForegroundWindowInfo did not preserve foreground handle, PID, or title behavior."
    }

    $script:unexpectedFailureAction = $false
    Assert-ForegroundWindowOwnership 1234 "Stub Window" "matching foreground" {
        $script:unexpectedFailureAction = $true
    }
    if ($script:unexpectedFailureAction) {
        throw "Assert-ForegroundWindowOwnership invoked its failure action for matching foreground ownership."
    }

    $script:failureOperation = $null
    $script:failureReason = $null
    $script:errorMessage = $null
    try {
        Assert-ForegroundWindowOwnership 4321 "Other Window" "stub mismatch" {
            param($operation, $expectedPid, $expectedTitle, $reason)
            $script:failureOperation = $operation
            $script:failureReason = $reason
        }
    }
    catch {
        $script:errorMessage = $_.Exception.Message
    }

    if ($script:failureOperation -ne "stub mismatch" -or
        $script:failureReason -ne "Foreground window 'Stub Window' (PID 1234) did not match expected 'Other Window' (PID 4321)." -or
        $script:errorMessage -ne "Blocked: foreground window 'Stub Window' (PID 1234) does not match expected 'Other Window' (PID 4321) before stub mismatch.") {
        throw "Assert-ForegroundWindowOwnership did not preserve mismatch callback and blocked error behavior."
    }

    Write-Host "Validated ScreenshotCaptureSupport source and behavior guards."
}

function Assert-SharedToolHelperBehavior {
    param([Parameter(Mandatory = $true)][string]$RepoRoot)

    $tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("freex-tool-helper-behavior-" + [guid]::NewGuid().ToString("N"))
    $syntheticRepoRoot = Join-Path (Join-Path $tempRoot ".worktrees") "linked-repo"
    New-Item -ItemType Directory -Force -Path $syntheticRepoRoot | Out-Null
    $originalLocation = Get-Location
    try {
        Set-Location ([System.IO.Path]::GetTempPath())

        $expectedRelativePath = "src/bin/sample.json"
        $relativeForwardSlashPath = "src/bin/sample.json"
        $relativeBackslashPath = "src\bin\sample.json"
        $absolutePath = Join-Path (Join-Path (Join-Path $syntheticRepoRoot "src") "bin") "sample.json"
        $absoluteForwardSlashPath = $absolutePath.Replace([string][char]92, "/")

        foreach ($path in @($relativeForwardSlashPath, $relativeBackslashPath, $absolutePath, $absoluteForwardSlashPath)) {
            $relativePath = ConvertTo-ToolRepoRelativePath -Path $path -RepoRoot $syntheticRepoRoot
            if ($relativePath -cne $expectedRelativePath) {
                throw "ConvertTo-ToolRepoRelativePath was not slash-agnostic or repo-root anchored for '$path': '$relativePath'."
            }

            if (-not (Test-ToolExcludedPath -Path $path -RepoRoot $syntheticRepoRoot)) {
                throw "Test-ToolExcludedPath did not exclude '$path'."
            }
        }

        $nonExcludedPath = Join-Path (Join-Path $syntheticRepoRoot "src") "sample.json"
        if (Test-ToolExcludedPath -Path $nonExcludedPath.Replace([string][char]92, "/") -RepoRoot $syntheticRepoRoot) {
            throw "Test-ToolExcludedPath treated a non-excluded absolute path as excluded."
        }

        $relativeFromRoot = Get-ToolRelativePath -RootPath $syntheticRepoRoot -Path $absoluteForwardSlashPath
        if ($relativeFromRoot -cne "src/bin/sample.json") {
            throw "Get-ToolRelativePath returned '$relativeFromRoot' for a linked-worktree path."
        }

        $outsidePathRejected = $false
        try {
            ConvertTo-ToolRepoRelativePath -Path (Join-Path $tempRoot "repo-sibling/sample.json") -RepoRoot $syntheticRepoRoot | Out-Null
        }
        catch {
            $outsidePathRejected = $true
        }
        if (-not $outsidePathRejected) {
            throw "ConvertTo-ToolRepoRelativePath must reject paths outside the repository root."
        }

        $powerShellPath = Get-ToolPowerShellPath
        if ([string]::IsNullOrWhiteSpace($powerShellPath) -or -not (Test-Path -LiteralPath $powerShellPath -PathType Leaf)) {
            throw "Get-ToolPowerShellPath did not resolve an installed host."
        }
        $expectedComparison = if (Test-ToolIsWindows) {
            [System.StringComparison]::OrdinalIgnoreCase
        }
        else {
            [System.StringComparison]::Ordinal
        }
        if ((Get-ToolPathComparison) -ne $expectedComparison) {
            throw "Get-ToolPathComparison returned the wrong case-sensitivity contract for this platform."
        }

        $resolvedTools = Resolve-ToolRepoPath -Path "tools\ToolScriptSupport.ps1" -RepoRoot $RepoRoot
        $expectedTools = Join-Path (Join-Path $RepoRoot "tools") "ToolScriptSupport.ps1"
        if (-not [System.IO.Path]::GetFullPath($resolvedTools).Equals([System.IO.Path]::GetFullPath($expectedTools), [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "Resolve-ToolRepoPath was not stable from outside the repository working directory."
        }
    }
    finally {
        Set-Location $originalLocation
        Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
    }

    if (@(Get-ToolTrackedRepositoryFiles -RepoRoot $RepoRoot).Count -eq 0) {
        throw "Get-ToolTrackedRepositoryFiles returned no tracked files."
    }

    if (@(Get-ToolProjectFiles -Directory (Get-Item -LiteralPath $RepoRoot)).Count -eq 0) {
        throw "Get-ToolProjectFiles returned no project files."
    }

    $escapedXml = ConvertTo-ToolXmlAttribute -Value 'CN=A&B <C> "D"'
    if ($escapedXml -cne 'CN=A&amp;B &lt;C&gt; &quot;D&quot;') {
        throw "ConvertTo-ToolXmlAttribute returned an unexpected escaped value."
    }

    Write-Host "Validated shared repository helper behavior."
}

function Assert-ToolProviderPathBehavior {
    param([Parameter(Mandatory = $true)][string]$ToolRoot)

    . (Join-Path $ToolRoot "ToolScriptSupport.ps1")
    $probeRelativePath = "freex-provider-path-probe\child"
    $expectedTildePath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath("~\$probeRelativePath")
    $resolvedTildePath = Resolve-ToolProviderPath "~\$probeRelativePath"
    if (-not $resolvedTildePath.Equals($expectedTildePath, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Resolve-ToolProviderPath did not preserve tilde expansion: '$resolvedTildePath' versus '$expectedTildePath'."
    }

    $expectedProviderPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath("FileSystem::~\$probeRelativePath")
    $resolvedProviderPath = Resolve-ToolProviderPath "FileSystem::~\$probeRelativePath"
    if (-not $resolvedProviderPath.Equals($expectedProviderPath, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Resolve-ToolProviderPath did not preserve provider-qualified path resolution: '$resolvedProviderPath' versus '$expectedProviderPath'."
    }

    Write-Host "Validated provider-path and tilde resolution behavior."
}

function Assert-ToolProcessBehavior {
    param([Parameter(Mandatory = $true)][string]$ToolRoot)

    . (Join-Path $ToolRoot "ToolScriptSupport.ps1")
    $tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("freex-tool-process-behavior-" + [guid]::NewGuid().ToString("N"))
    $cwdRoot = Join-Path $tempRoot "cwd-root"
    $syntheticRepoRoot = Join-Path $tempRoot "repo-root"
    $workingRoot = Join-Path $tempRoot "working-root"
    $shimRoot = Join-Path $tempRoot "shims"
    New-Item -ItemType Directory -Force -Path $cwdRoot, $syntheticRepoRoot, $workingRoot, $shimRoot | Out-Null
    $originalLocation = Get-Location
    $previousPath = $env:Path
    $previousProcessOutput = $env:FREEX_TOOL_PROCESS_OUTPUT
    $previousProcessExitCode = $env:FREEX_TOOL_PROCESS_EXIT_CODE
    try {
        Set-Location -LiteralPath $cwdRoot
        $cwdResolved = Resolve-ToolFullPath -Path "child\cwd.txt"
        $expectedCwdPath = Join-Path $cwdRoot "child/cwd.txt"
        if (-not [System.IO.Path]::GetFullPath($cwdResolved).Equals([System.IO.Path]::GetFullPath($expectedCwdPath), [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "Resolve-ToolFullPath did not preserve cwd-relative resolution: '$cwdResolved'."
        }

        $repoPath = Resolve-ToolRepoPath -Path "src/tools\child.txt" -RepoRoot $syntheticRepoRoot.Replace([string][char]92, "/")
        $expectedRepoPath = Join-Path $syntheticRepoRoot "src/tools/child.txt"
        if (-not [System.IO.Path]::GetFullPath($repoPath).Equals([System.IO.Path]::GetFullPath($expectedRepoPath), [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "Resolve-ToolRepoPath did not preserve repo-relative resolution or slash handling: '$repoPath'."
        }

        $probePath = Join-Path $tempRoot "tool-process-probe.ps1"
        $probeOutputPath = Join-Path $tempRoot "probe-output.json"
        @'
param(
    [Parameter(Mandatory = $true)][string]$OutputPath,
    [Parameter(Mandatory = $true)][string]$First,
    [Parameter(Mandatory = $true)][string]$Second
)

Write-Output "synthetic stdout"
[Console]::Error.WriteLine("synthetic stderr")
[ordered]@{
    WorkingDirectory = (Get-Location).Path
    First = $First
    Second = $Second
} | ConvertTo-Json | Set-Content -LiteralPath $OutputPath
'@ | Set-Content -LiteralPath $probePath -Encoding UTF8

        $isWindowsHost = [System.IO.Path]::DirectorySeparatorChar -eq '\'
        $powerShellCommand = if ($isWindowsHost) { "powershell.exe" } else { "pwsh" }
        $powerShell = (Get-Command $powerShellCommand -ErrorAction Stop).Path
        $powerShellFilePrefix = @("-NoProfile")
        if ($isWindowsHost) {
            $powerShellFilePrefix += @("-ExecutionPolicy", "Bypass")
        }
        $workingDirectoryArgument = $workingRoot
        if (-not $isWindowsHost) {
            $workingDirectoryArgument = Join-Path $tempRoot "working-root-link"
            New-Item -ItemType SymbolicLink -Path $workingDirectoryArgument -Target $workingRoot | Out-Null
        }

        Invoke-ToolProcess `
            -FilePath $powerShell `
            -Arguments ($powerShellFilePrefix + @(
                "-File", $probePath,
                "-OutputPath", $probeOutputPath,
                "first value",
                "second value with spaces"
            )) `
            -WorkingDirectory ($workingDirectoryArgument.Replace([string][char]92, "/")) `
            -FailureMessage "synthetic process probe"

        $probe = Get-Content -LiteralPath $probeOutputPath -Raw | ConvertFrom-Json
        $pathComparison = if ($isWindowsHost) { [System.StringComparison]::OrdinalIgnoreCase } else { [System.StringComparison]::Ordinal }
        $observedWorkingDirectory = Resolve-ToolExistingPath -Path $probe.WorkingDirectory
        $expectedWorkingDirectory = Resolve-ToolExistingPath -Path $workingDirectoryArgument
        $expectedParentWorkingDirectory = Resolve-ToolExistingPath -Path $cwdRoot
        if (-not $observedWorkingDirectory.Equals($expectedWorkingDirectory, $pathComparison) -or
            $probe.First -cne "first value" -or $probe.Second -cne "second value with spaces") {
            throw "Invoke-ToolProcess did not preserve working directory or argument-array forwarding. Observed working directory: '$observedWorkingDirectory'. Expected working directory: '$expectedWorkingDirectory'. Probe: $($probe | ConvertTo-Json -Compress)."
        }

        if (-not (Resolve-ToolExistingPath -Path (Get-Location).Path).Equals($expectedParentWorkingDirectory, $pathComparison)) {
            throw "Invoke-ToolProcess did not restore the parent working directory."
        }

        $teeProbeOutputPath = Join-Path $tempRoot "tee-probe-output.json"
        $teeStreamPath = Join-Path $tempRoot "tee-stream.txt"
        $previousErrorActionPreference = $ErrorActionPreference
        try {
            $ErrorActionPreference = "Continue"
            $teeOutput = @(Invoke-ToolProcess `
                -FilePath $powerShell `
                -Arguments ($powerShellFilePrefix + @(
                    "-File", $probePath,
                    "-OutputPath", $teeProbeOutputPath,
                    "first tee value",
                    "second tee value"
                )) `
                -WorkingDirectory $workingRoot `
                -OutputPath $teeStreamPath)
        }
        finally {
            $ErrorActionPreference = $previousErrorActionPreference
        }
        $teeStream = Get-Content -LiteralPath $teeStreamPath -Raw
        if ($teeOutput.Count -lt 2 -or $teeStream -notmatch 'synthetic stdout' -or $teeStream -notmatch 'synthetic stderr') {
            throw "Invoke-ToolProcess did not preserve tee-to-file stdout/stderr behavior."
        }

        $hostOnlyOutput = @(Invoke-ToolProcess `
            -FilePath $powerShell `
            -Arguments @("-NoProfile", "-Command", "Write-Output 'synthetic host-only stdout'") `
            -WorkingDirectory $workingRoot `
            -OutputToHost)
        if ($hostOnlyOutput.Count -ne 0) {
            throw "Invoke-ToolProcess did not preserve host-only output behavior."
        }

        $capturePath = Join-Path $shimRoot "capture-process.ps1"
        $wrapperOutputPath = Join-Path $tempRoot "wrapper-output.json"
        @'
$outputPath = $env:FREEX_TOOL_PROCESS_OUTPUT
[ordered]@{
    WorkingDirectory = (Get-Location).Path
    Arguments = @($args)
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $outputPath
exit ([int]$env:FREEX_TOOL_PROCESS_EXIT_CODE)
'@ | Set-Content -LiteralPath $capturePath -Encoding UTF8

        $syntheticShimPath = Join-Path $shimRoot $(if ($isWindowsHost) { "synthetic-tool.cmd" } else { "synthetic-tool" })
        if ($isWindowsHost) {
            @"
@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$capturePath" %*
exit /b %ERRORLEVEL%
"@ | Set-Content -LiteralPath $syntheticShimPath -Encoding ASCII
        }
        else {
            @'
#!/bin/sh
exec pwsh -NoProfile -File "$(dirname "$0")/capture-process.ps1" "$@"
'@ | Set-Content -LiteralPath $syntheticShimPath -Encoding ASCII
            chmod +x $syntheticShimPath
            if ($LASTEXITCODE -ne 0) {
                throw "Could not make the synthetic tool shim executable."
            }
        }
        $targetScriptPath = Join-Path $tempRoot "synthetic-target.ps1"
        New-Item -ItemType File -Path $targetScriptPath | Out-Null
        $env:Path = "$shimRoot$([System.IO.Path]::PathSeparator)$previousPath"
        $env:FREEX_TOOL_PROCESS_OUTPUT = $wrapperOutputPath
        $env:FREEX_TOOL_PROCESS_EXIT_CODE = "0"

        $assertWrapperCapture = {
            param([string]$Label, [string[]]$ExpectedArguments)
            $capture = Get-Content -LiteralPath $wrapperOutputPath -Raw | ConvertFrom-Json
            $actualArguments = @($capture.Arguments | ForEach-Object { [string]$_ })
            $expectedSerialized = $ExpectedArguments -join "`0"
            $actualSerialized = $actualArguments -join "`0"
            $observedWrapperWorkingDirectory = Resolve-ToolExistingPath -Path $capture.WorkingDirectory
            $expectedWrapperWorkingDirectory = Resolve-ToolExistingPath -Path $workingDirectoryArgument
            if (-not $observedWrapperWorkingDirectory.Equals($expectedWrapperWorkingDirectory, $pathComparison) -or
                $actualSerialized -cne $expectedSerialized) {
                throw "$Label did not preserve wrapper argument ordering or working directory. Observed working directory: '$observedWrapperWorkingDirectory'. Expected working directory: '$expectedWrapperWorkingDirectory'. Capture: $($capture | ConvertTo-Json -Compress)."
            }
        }

        Invoke-DotNetRun "project.csproj" @("--sample", "value with spaces") "Debug" $workingDirectoryArgument $syntheticShimPath
        & $assertWrapperCapture "Invoke-DotNetRun" @("run", "--project", "project.csproj", "--configuration", "Debug", "--", "--sample", "value with spaces")

        Invoke-DotNetBuild "project.csproj" "Debug" $workingDirectoryArgument $syntheticShimPath
        & $assertWrapperCapture "Invoke-DotNetBuild" @("build", "project.csproj", "--configuration", "Debug")

        Invoke-DotNetRunNoBuild "project.csproj" @("--sample", "value with spaces") "Debug" $workingDirectoryArgument $syntheticShimPath
        & $assertWrapperCapture "Invoke-DotNetRunNoBuild" @("run", "--no-restore", "--no-build", "--project", "project.csproj", "--configuration", "Debug", "--", "--sample", "value with spaces")

        Invoke-DotNetStep "Synthetic dotnet step" @("run", "--sample", "value with spaces") $workingDirectoryArgument $syntheticShimPath
        & $assertWrapperCapture "Invoke-DotNetStep" @("run", "--sample", "value with spaces")

        Invoke-PowerShellStep "Synthetic PowerShell step" $targetScriptPath @("--sample", "value with spaces") $workingDirectoryArgument $syntheticShimPath
        & $assertWrapperCapture "Invoke-PowerShellStep" @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", $targetScriptPath, "--sample", "value with spaces")

        $env:FREEX_TOOL_PROCESS_EXIT_CODE = "23"
        $dotNetFailure = $null
        try {
            Invoke-DotNetRun "project.csproj" @() "Debug" $workingDirectoryArgument $syntheticShimPath
        }
        catch {
            $dotNetFailure = $_.Exception.Message
        }
        if ($dotNetFailure -ne "dotnet run failed for project.csproj with exit code 23") {
            throw "Invoke-DotNetRun did not preserve synthetic nonzero failure behavior: '$dotNetFailure'."
        }

        $env:FREEX_TOOL_PROCESS_EXIT_CODE = "27"
        $dotNetStepFailure = $null
        try {
            Invoke-DotNetStep "Synthetic dotnet step failure" @("test", "project.csproj") $workingDirectoryArgument $syntheticShimPath
        }
        catch {
            $dotNetStepFailure = $_.Exception.Message
        }
        if ($dotNetStepFailure -ne "Synthetic dotnet step failure with exit code 27") {
            throw "Invoke-DotNetStep did not preserve synthetic nonzero failure behavior: '$dotNetStepFailure'."
        }

        $env:FREEX_TOOL_PROCESS_EXIT_CODE = "29"
        $powerShellFailure = $null
        try {
            Invoke-PowerShellStep "Synthetic PowerShell failure" $targetScriptPath @() $workingDirectoryArgument $syntheticShimPath
        }
        catch {
            $powerShellFailure = $_.Exception.Message
        }
        if ($powerShellFailure -ne "Synthetic PowerShell failure with exit code 29") {
            throw "Invoke-PowerShellStep did not preserve synthetic nonzero failure behavior: '$powerShellFailure'."
        }

        $nonzeroMessage = $null
        try {
            Invoke-ToolProcess `
                -FilePath $powerShell `
                -Arguments @("-NoProfile", "-Command", "exit 17") `
                -FailureMessage "synthetic nonzero process"
        }
        catch {
            $nonzeroMessage = $_.Exception.Message
        }

        if ($nonzeroMessage -ne "synthetic nonzero process with exit code 17" -or $LASTEXITCODE -ne 17) {
            throw "Invoke-ToolProcess did not preserve nonzero exit propagation: message='$nonzeroMessage', exit=$LASTEXITCODE."
        }

        $defaultNonzeroMessage = $null
        try {
            Invoke-ToolProcess `
                -FilePath $powerShell `
                -Arguments @("-NoProfile", "-Command", "exit 19")
        }
        catch {
            $defaultNonzeroMessage = $_.Exception.Message
        }

        if ($defaultNonzeroMessage -ne "$powerShell exited with code 19." -or $LASTEXITCODE -ne 19) {
            throw "Invoke-ToolProcess did not preserve default nonzero exit propagation: message='$defaultNonzeroMessage', exit=$LASTEXITCODE."
        }
    }
    finally {
        if ($null -eq $previousPath) {
            Remove-Item Env:Path -ErrorAction SilentlyContinue
        }
        else {
            $env:Path = $previousPath
        }
        if ($null -eq $previousProcessOutput) {
            Remove-Item Env:FREEX_TOOL_PROCESS_OUTPUT -ErrorAction SilentlyContinue
        }
        else {
            $env:FREEX_TOOL_PROCESS_OUTPUT = $previousProcessOutput
        }
        if ($null -eq $previousProcessExitCode) {
            Remove-Item Env:FREEX_TOOL_PROCESS_EXIT_CODE -ErrorAction SilentlyContinue
        }
        else {
            $env:FREEX_TOOL_PROCESS_EXIT_CODE = $previousProcessExitCode
        }
        Set-Location $originalLocation
        Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
    }

    Write-Host "Validated synthetic tool process forwarding and failure behavior."
}

function Assert-InvokeThrottledContract {
    param([Parameter(Mandatory = $true)][string]$ToolRoot)

    # Real child processes against a private slot namespace: exit-code pass-through, slot release on
    # failure and on a killed holder, the slot limit, and the FREEX_THROTTLE_DISABLE / GITHUB_ACTIONS bypasses.
    $selfTest = Join-Path $ToolRoot "Test-InvokeThrottled.ps1"
    # The throttle scripts require PowerShell 7 (#requires), while this validator is also run under
    # Windows PowerShell 5.1 (the repository tests launch it through powershell.exe), where
    # [Environment]::ProcessPath does not exist and the host could not run them anyway. Always run
    # the self-test under pwsh; hosted runners and the documented local setup both provide it.
    $pwshCommand = Get-Command pwsh -ErrorAction SilentlyContinue
    if ($null -eq $pwshCommand) {
        Write-Host "Skipping the Invoke-Throttled contract self-test: pwsh (PowerShell 7) is not installed on this machine."
        return
    }
    & $pwshCommand.Source -NoProfile -File $selfTest
    if ($LASTEXITCODE -ne 0) {
        throw "Test-InvokeThrottled.ps1 failed with exit code $LASTEXITCODE."
    }
}
function Assert-FidelityCorpusDownloaderBehavior {
    param([Parameter(Mandatory = $true)][string]$ToolRoot)

    . (Join-Path $ToolRoot "ToolScriptSupport.ps1")
    $tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("freex-fidelity-downloader-" + [guid]::NewGuid().ToString("N"))
    $filesDirectory = Join-Path $tempRoot "files"
    New-Item -ItemType Directory -Force -Path $filesDirectory | Out-Null

    try {
        $manifestPath = Join-Path $tempRoot "manifest.csv"
        @(
            "id,file,source,license,url",
            "local-present,local/present.docx,local,Private,local://local/present.docx",
            "local-manifest-relative,files/review/present.docx,local,Private,local://files/review/present.docx",
            "local-missing,local/missing.docx,local,Private,local://local/missing.docx",
            "existing,existing.xlsx,synthetic,MIT,https://example.invalid/existing.xlsx",
            "download,nested/downloaded.xlsx,synthetic,MIT,https://example.invalid/downloaded.xlsx",
            "failure,nested/partial.xlsx,synthetic,MIT,https://example.invalid/partial.xlsx",
            "other-source,other.xlsx,other,MIT,https://example.invalid/other.xlsx"
        ) | Set-Content -LiteralPath $manifestPath

        $localPresent = Join-Path $filesDirectory "local/present.docx"
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $localPresent) | Out-Null
        [System.IO.File]::WriteAllText($localPresent, "private")
        $manifestLocalPresent = Join-Path $tempRoot 'files/review/present.docx'
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $manifestLocalPresent) | Out-Null
        [System.IO.File]::WriteAllText($manifestLocalPresent, 'manifest-local')
        [System.IO.File]::WriteAllText((Join-Path $filesDirectory "existing.xlsx"), "existing")

        $downloadAction = {
            param([string]$Uri, [string]$TargetPath, $Row)
            if ($Row.id -eq "failure") {
                [System.IO.File]::WriteAllText($TargetPath, "partial")
                throw "synthetic download failure"
            }

            [System.IO.File]::WriteAllText($TargetPath, "downloaded:$Uri")
        }

        $result = Invoke-FidelityCorpusDownload `
            -ManifestPath $manifestPath `
            -FilesDirectory $filesDirectory `
            -CorpusLabel "Synthetic fidelity corpus" `
            -LocalDirectoryLabel "synthetic/files/" `
            -WarningVariable downloaderWarnings `
            -DownloadAction $downloadAction

        if ($result.Downloaded -ne 2 -or $result.Skipped -ne 1 -or
            $result.LocalSkipped -ne 3 -or $result.Failed -ne 1 -or
            $result.RowCount -ne 7 -or $result.ExitCode -ne 1) {
            throw "Synthetic fidelity downloader counters were not preserved: $($result | ConvertTo-Json -Compress)"
        }

        if (@($downloaderWarnings).Count -ne 2 -or
            @($downloaderWarnings | Where-Object { $_ -like '*local-manifest-relative*' -or $_ -like '*files/review/present.docx*' }).Count -ne 0 -or
            (Get-Content -LiteralPath $manifestLocalPresent -Raw) -cne 'manifest-local') {
            throw 'Synthetic fidelity downloader did not recognize and preserve the manifest-relative local fixture.'
        }

        Push-Location -LiteralPath $tempRoot
        try {
            $relativeResult = Invoke-FidelityCorpusDownload `
                -ManifestPath 'manifest.csv' `
                -FilesDirectory $filesDirectory `
                -CorpusLabel 'Relative local fixture manifest' `
                -LocalDirectoryLabel 'synthetic/files/' `
                -Source 'local' `
                -WarningVariable relativeWarnings `
                -DownloadAction $downloadAction
            if ($relativeResult.LocalSkipped -ne 3 -or @($relativeWarnings).Count -ne 1) {
                throw 'Synthetic fidelity downloader did not resolve local fixtures from a relative manifest path.'
            }
        }
        finally {
            Pop-Location
        }

        $downloadedPath = Join-Path $filesDirectory "nested/downloaded.xlsx"
        if (-not (Test-Path -LiteralPath $downloadedPath -PathType Leaf) -or
            (Get-Content -LiteralPath $downloadedPath -Raw) -cne "downloaded:https://example.invalid/downloaded.xlsx") {
            throw "Synthetic fidelity downloader did not create the nested downloaded target."
        }

        if (Test-Path -LiteralPath (Join-Path $filesDirectory "nested/partial.xlsx")) {
            throw "Synthetic fidelity downloader did not remove a partial failed target."
        }

        $sourceManifestPath = Join-Path $tempRoot "source-manifest.csv"
        @(
            "id,file,source,license,url",
            "selected,selected.xlsx,selected,MIT,https://example.invalid/selected.xlsx",
            "excluded,excluded.xlsx,excluded,MIT,https://example.invalid/excluded.xlsx"
        ) | Set-Content -LiteralPath $sourceManifestPath
        $sourceResult = Invoke-FidelityCorpusDownload `
            -ManifestPath $sourceManifestPath `
            -FilesDirectory $filesDirectory `
            -CorpusLabel "Synthetic source-filter corpus" `
            -LocalDirectoryLabel "synthetic/files/" `
            -Source "selected" `
            -DownloadAction $downloadAction
        if ($sourceResult.RowCount -ne 1 -or $sourceResult.Downloaded -ne 1 -or
            (Test-Path -LiteralPath (Join-Path $filesDirectory "excluded.xlsx"))) {
            throw "Synthetic fidelity downloader did not preserve source filtering."
        }

        $invalidManifestPath = Join-Path $tempRoot "invalid-manifest.csv"
        @(
            "id,file,source,license,url",
            "missing-license,invalid.xlsx,synthetic,,https://example.invalid/invalid.xlsx"
        ) | Set-Content -LiteralPath $invalidManifestPath
        $missingLicenseRejected = $false
        try {
            Invoke-FidelityCorpusDownload `
                -ManifestPath $invalidManifestPath `
                -FilesDirectory $filesDirectory `
                -CorpusLabel "Synthetic invalid corpus" `
                -LocalDirectoryLabel "synthetic/files/" `
                -DownloadAction $downloadAction | Out-Null
        }
        catch {
            $missingLicenseRejected = $_.Exception.Message -like "Manifest row 'missing-license' is missing a license.*"
        }
        if (-not $missingLicenseRejected) {
            throw "Synthetic fidelity downloader did not reject a missing manifest license."
        }
    }
    finally {
        Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
    }

    Write-Host "Validated synthetic fidelity corpus downloader behavior."
}

$resolvedScriptDirectory = Resolve-ToolRepoPath -Path $ScriptDirectory -RepoRoot $repoRoot
if (-not (Test-Path -LiteralPath $resolvedScriptDirectory -PathType Container)) {
    throw "Tool script directory was not found: $resolvedScriptDirectory"
}

$scripts = @(Get-ChildItem -LiteralPath $resolvedScriptDirectory -Filter "*.ps1" -File -Recurse |
    Where-Object { -not (Test-ToolExcludedPath -Path $_.FullName -RepoRoot $repoRoot) } |
    Sort-Object FullName)
if ($scripts.Count -eq 0) {
    throw "No PowerShell tool scripts were found in $resolvedScriptDirectory"
}

$toolsRoot = [System.IO.Path]::GetFullPath((Resolve-ToolRepoPath -Path "tools" -RepoRoot $repoRoot)).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
$resolvedDirectory = [System.IO.Path]::GetFullPath($resolvedScriptDirectory).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
if ($resolvedDirectory.Equals($toolsRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
    Assert-ToolSourceCentralization -ToolRoot $resolvedDirectory
    Assert-CommandInventoryMenuTraversalCentralization -ToolRoot $resolvedDirectory
    Assert-CommandInventoryGeneratedProjectCentralization -ToolRoot $resolvedDirectory
    Assert-GitHubApiQueryPortability -ToolRoot $resolvedDirectory
    Assert-GeneratedFileComparisonEncoding
    Assert-CommandInventoryMenuTraversalBehavior -ToolRoot $resolvedDirectory
    Assert-GeneratedProjectOrchestrationBehavior -ToolRoot $resolvedDirectory
    Assert-ScreenshotCaptureSupportBehavior -ToolRoot $resolvedDirectory
    Assert-SharedToolHelperBehavior -RepoRoot $repoRoot
    Assert-ToolProviderPathBehavior -ToolRoot $resolvedDirectory
    Assert-ToolProcessBehavior -ToolRoot $resolvedDirectory
    Assert-FidelityCorpusDownloaderBehavior -ToolRoot $resolvedDirectory
    Assert-InvokeThrottledContract -ToolRoot $resolvedDirectory
    Assert-WindowsArtifactSigningContract -ToolRoot $resolvedDirectory
}

$failedScripts = New-Object System.Collections.Generic.List[string]
$missingFailFastScripts = New-Object System.Collections.Generic.List[string]

foreach ($script in $scripts) {
    $tokens = $null
    $parseErrors = $null
    [System.Management.Automation.Language.Parser]::ParseFile($script.FullName, [ref]$tokens, [ref]$parseErrors) | Out-Null

    if ($parseErrors.Count -gt 0) {
        $failedScripts.Add($script.FullName)
        foreach ($parseError in $parseErrors) {
            Write-Error "$($script.FullName): $($parseError.Message)" -ErrorAction Continue
        }
    }

    if ($script.Name.StartsWith("Test-", [System.StringComparison]::OrdinalIgnoreCase)) {
        $content = Get-Content -LiteralPath $script.FullName -Raw
        if (-not $content.Contains('$ErrorActionPreference = "Stop"')) {
            $missingFailFastScripts.Add($script.FullName)
            Write-Error "$($script.FullName): preflight scripts must set `$ErrorActionPreference = `"Stop`"." -ErrorAction Continue
        }
    }
}

if ($failedScripts.Count -gt 0) {
    throw "PowerShell syntax validation failed for $($failedScripts.Count) tool script(s)."
}

if ($missingFailFastScripts.Count -gt 0) {
    throw "PowerShell fail-fast validation failed for $($missingFailFastScripts.Count) preflight script(s)."
}

Write-Host "Validated $($scripts.Count) PowerShell tool script(s)."
