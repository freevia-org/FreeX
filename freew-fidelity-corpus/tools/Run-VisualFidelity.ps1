<#
.SYNOPSIS
    Visual fidelity comparison: FreeW's rendering vs a ground-truth renderer (MS Word or LibreOffice).

.DESCRIPTION
    For each corpus .docx this script:
      1. Renders the selected FreeW host to PNGs.
      2. Produces a ground-truth PDF using MS Word (COM) or LibreOffice (soffice), then rasterizes
         the PDF pages to PNG (pdftoppm / ImageMagick / soffice, whichever is available).
      3. Diffs each page pair (mean absolute pixel difference + % pixels changed beyond a threshold),
         writes a CSV summary, including missing and differently sized pages.

    Designed to run on a machine WITH MS Word installed (the box that produced this corpus had none).
    Word is preferred for the baseline; LibreOffice is the fallback. PDF rasterization needs one of
    pdftoppm (poppler), magick (ImageMagick), or LibreOffice.

.PARAMETER FilesDir
    Folder of input .docx (default: the corpus files/ folder next to this script).

.PARAMETER OutDir
    Output root for renders + report (default: freew-fidelity-corpus/runs/visual-<timestamp>).

.PARAMETER Docs
    Optional explicit list of file names to compare (default: a representative subset).

.PARAMETER Baseline
    auto | word | libreoffice  (default auto: Word if available, else LibreOffice).

.PARAMETER Renderer
    wpf | avalonia (default wpf). Avalonia captures requested page surfaces, not an actual page count.

.PARAMETER MaxPages
    Maximum requested FreeW page captures per document (default 6).

.EXAMPLE
    pwsh freew-fidelity-corpus/tools/Run-VisualFidelity.ps1
.EXAMPLE
    pwsh freew-fidelity-corpus/tools/Run-VisualFidelity.ps1 -Baseline word -Docs bookmarks.docx,delins.docx
#>
[CmdletBinding()]
param(
    [string]$FilesDir,
    [string]$OutDir,
    [string[]]$Docs,
    [ValidateSet('auto', 'word', 'libreoffice')]
    [string]$Baseline = 'auto',
    [ValidateSet('wpf', 'avalonia')]
    [string]$Renderer = 'wpf',
    [ValidateRange(1, 1000)]
    [int]$MaxPages = 6,
    [int]$DiffThreshold = 32   # per-channel delta above which a pixel counts as "changed"
)

$ErrorActionPreference = 'Stop'
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $scriptDir '..\..')).Path
. (Join-Path $scriptDir 'VisualFidelityComparison.ps1')

if (-not $FilesDir) { $FilesDir = Join-Path $scriptDir '..\files' }
$FilesDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($FilesDir)
if (-not (Test-Path $FilesDir)) { throw "Files dir not found: $FilesDir (run tools/Fetch-FreeWFidelityCorpus.ps1 or supply -FilesDir)" }

if (-not $OutDir) {
    $stamp = (Get-Date -Format 'yyyyMMdd-HHmmss')
    $OutDir = Join-Path $scriptDir "..\runs\visual-$stamp"
}
if ((Test-Path -LiteralPath $OutDir) -and @(Get-ChildItem -LiteralPath $OutDir -Force).Count -gt 0) {
    throw "Output directory must be empty to avoid comparing stale captures: $OutDir"
}
$null = New-Item -ItemType Directory -Force $OutDir
$freewDir = Join-Path $OutDir 'freew'; $null = New-Item -ItemType Directory -Force $freewDir
$baseDir = Join-Path $OutDir 'baseline'; $null = New-Item -ItemType Directory -Force $baseDir

if (-not $Docs -or $Docs.Count -eq 0) {
    $Docs = @('bookmarks.docx', 'delins.docx', 'ComplexNumberedLists.docx', 'checkboxes.docx',
        'table_footnotes.docx', 'footnotes.docx', 'VariousPictures.docx', 'PageSpecificHeadFoot.docx')
}
$inputs = $Docs | ForEach-Object { Join-Path $FilesDir $_ } | Where-Object { Test-Path $_ }
if ($inputs.Count -eq 0) { throw "None of the requested docs exist under $FilesDir" }

function Have($exe) { [bool](Get-Command $exe -ErrorAction SilentlyContinue) }

# ---- 1. FreeW renders -------------------------------------------------------
Write-Host "== Rendering FreeW $Renderer side ==" -ForegroundColor Cyan
$renderProj = if ($Renderer -eq 'avalonia') {
    Join-Path $repoRoot 'freew\tools\FreeW.PageLayoutShot\FreeW.PageLayoutShot.csproj'
} else {
    Join-Path $repoRoot 'freew\tools\FreeW.FidelityRender\FreeW.FidelityRender.csproj'
}
dotnet build $renderProj -c Release --nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw "FreeW renderer build failed: $LASTEXITCODE" }
foreach ($f in $inputs) {
    if ($Renderer -eq 'avalonia') {
        $docDir = Join-Path $freewDir ([IO.Path]::GetFileNameWithoutExtension($f))
        dotnet run --project $renderProj -c Release --no-build -- $docDir --input-docx $f --input-page-count $MaxPages | Out-Null
    } else {
        dotnet run --project $renderProj -c Release --no-build -- $f $freewDir $MaxPages | Out-Null
    }
    if ($LASTEXITCODE -ne 0) { throw "FreeW render failed for $f ($LASTEXITCODE)" }
    Write-Host "  freew: $([IO.Path]::GetFileNameWithoutExtension($f))"
}

# ---- 2. Ground-truth baseline ----------------------------------------------
$useWord = $false; $useLo = $false
if ($Baseline -in @('auto', 'word')) {
    try { $w = New-Object -ComObject Word.Application; $w.Quit(); $useWord = $true } catch { $useWord = $false }
}
if (-not $useWord -and $Baseline -in @('auto', 'libreoffice')) { $useLo = Have 'soffice' }
if (-not $useWord -and -not $useLo) {
    throw "No baseline renderer: install MS Word, or LibreOffice (soffice on PATH). Re-run on a Word-equipped machine."
}
Write-Host "== Baseline renderer: $(if($useWord){'MS Word (COM)'}else{'LibreOffice'}) ==" -ForegroundColor Cyan

$pdfDir = Join-Path $OutDir 'baseline-pdf'; $null = New-Item -ItemType Directory -Force $pdfDir
function Export-Pdf($docx, $pdf) {
    if ($useWord) {
        $word = New-Object -ComObject Word.Application
        $word.Visible = $false
        # Automation hardening: without these, opening a doc that Word wants to write-lock
        # (or any prompt-triggering content) pops a MODAL dialog that hangs headless COM.
        try { $word.DisplayAlerts = 0 } catch {}              # wdAlertsNone
        try { $word.AutomationSecurity = 3 } catch {}          # msoAutomationSecurityForceDisable (no macros)
        try {
            # Open(FileName, ConfirmConversions=$false, ReadOnly=$true): ReadOnly avoids the
            # write-lock / "~$" owner file and the "file in use" prompt that caused the hang.
            $doc = $word.Documents.Open($docx, $false, $true)
            # ExportAsFixedFormat: OutputFileName, ExportFormat=17 (wdExportFormatPDF)
            $doc.ExportAsFixedFormat($pdf, 17)
            $doc.Close($false)
        } finally {
            $word.Quit()
            [System.Runtime.InteropServices.Marshal]::ReleaseComObject($word) | Out-Null
            [System.GC]::Collect()
            [System.GC]::WaitForPendingFinalizers()
        }
    }
    else {
        & soffice --headless --convert-to pdf --outdir (Split-Path $pdf) $docx | Out-Null
    }
}

# PDF -> PNG rasterizer (pick what's available)
# FreeW.PdfRasterize is the preferred path on Windows when external tools are absent.
$rasterizeProj = Join-Path $repoRoot 'freew\tools\FreeW.PdfRasterize\FreeW.PdfRasterize.csproj'
$rasterizeDll  = Join-Path $repoRoot 'freew\tools\FreeW.PdfRasterize\bin\Release\net10.0-windows10.0.19041.0\FreeW.PdfRasterize.dll'

function Ensure-PdfRasterizer {
    if (-not (Test-Path $rasterizeDll)) {
        Write-Host "  [build] FreeW.PdfRasterize ..." -ForegroundColor DarkGray
        dotnet build $rasterizeProj -c Release --nologo | Out-Null
    }
}

function Rasterize-Pdf($pdf, $outPrefix) {
    if (Have 'pdftoppm') { & pdftoppm -png -r 96 $pdf $outPrefix | Out-Null; return }
    if (Have 'magick') { & magick -density 96 $pdf "$outPrefix-%d.png" | Out-Null; return }
    if (Have 'soffice') {
        # soffice renders only the first page to png; acceptable fallback for page 1.
        & soffice --headless --convert-to png --outdir (Split-Path $outPrefix) $pdf | Out-Null; return
    }
    # Windows-native fallback: FreeW.PdfRasterize (Windows.Data.Pdf WinRT API).
    # Outputs to a temp dir then renames files to match the <outPrefix>-N.png convention
    # used by pdftoppm so the rest of the script sees consistent names.
    if (Test-Path $rasterizeProj) {
        Ensure-PdfRasterizer
        $tmpOut = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName())
        $null = New-Item -ItemType Directory -Force $tmpOut
        $stem = [IO.Path]::GetFileNameWithoutExtension($pdf)
        dotnet $rasterizeDll $pdf $tmpOut | Out-Null
        # FreeW.PdfRasterize emits <stem>_pN.png (1-based).
        # Copy them to <outPrefix>-N.png (pdftoppm-style, 1-based) so pairing logic
        # finds them via the $baseDir wildcard filter "*.png".
        # We also keep the _pN.png suffix because the diff loop sorts by Name and that
        # already aligns with FidelityRender's <docname>_pN.png naming.
        Get-ChildItem $tmpOut -Filter "${stem}_p*.png" | Sort-Object Name | ForEach-Object {
            $dest = Join-Path (Split-Path $outPrefix) $_.Name
            Copy-Item $_.FullName $dest -Force
        }
        Remove-Item $tmpOut -Recurse -Force
        return
    }
    throw "No PDF rasterizer found. Install pdftoppm (Poppler), ImageMagick (magick), or LibreOffice (soffice) on PATH; or ensure freew/tools/FreeW.PdfRasterize exists in the repo. Baseline PDFs are in $pdfDir."
}

foreach ($f in $inputs) {
    $name = [IO.Path]::GetFileNameWithoutExtension($f)
    $pdf = Join-Path $pdfDir "$name.pdf"
    Export-Pdf $f $pdf
    if (Test-Path $pdf) {
        Rasterize-Pdf $pdf (Join-Path $baseDir $name)
        Write-Host "  baseline: $name"
    }
    else { Write-Host "  baseline FAILED: $name" -ForegroundColor Yellow }
}

# ---- 3. Diff ----------------------------------------------------------------
Add-Type -AssemblyName System.Drawing

$rows = @()
foreach ($f in $inputs) {
    $name = [IO.Path]::GetFileNameWithoutExtension($f)
    $hostDir = if ($Renderer -eq 'avalonia') { Join-Path $freewDir $name } else { $freewDir }
    $freewPages = Get-VisualFidelityPageMap $hostDir $name -AnyStem:($Renderer -eq 'avalonia')
    $basePages = Get-VisualFidelityPageMap $baseDir $name
    $pages = @(@($freewPages.Keys) + @($basePages.Keys) | Sort-Object -Unique)
    if ($pages.Count -eq 0) {
        $rows += [pscustomobject]@{ doc = $name; page = '-'; meanAbsDelta = '-'; pctChanged = '-'; note = 'missing both renders' }
        continue
    }
    foreach ($page in $pages) {
        if (-not $freewPages.ContainsKey($page) -or -not $basePages.ContainsKey($page)) {
            $note = if (-not $freewPages.ContainsKey($page)) { 'missing FreeW page' } else { 'missing baseline page' }
            $rows += [pscustomobject]@{ doc = $name; page = $page; meanAbsDelta = '-'; pctChanged = '-'; note = $note }
            continue
        }
        $cmp = Compare-VisualFidelityPages $freewPages[$page] $basePages[$page] $DiffThreshold
        $rows += [pscustomobject]@{ doc = $name; page = $page; meanAbsDelta = $cmp.MeanAbsDelta; pctChanged = $cmp.PctChanged; note = $cmp.Note }
    }
}

$csv = Join-Path $OutDir 'visual-fidelity.csv'
$rows | Export-Csv -NoTypeInformation -Encoding utf8 $csv
Write-Host ""
Write-Host "== Visual fidelity (lower = closer to baseline) ==" -ForegroundColor Cyan
$rows | Format-Table -AutoSize
Write-Host "CSV:     $csv"
Write-Host "FreeW:   $freewDir"
Write-Host "Baseline:$baseDir"
Write-Host "Note: meanAbsDelta is 0-255 per-channel; pctChanged = % sampled pixels differing > $DiffThreshold."
if (@($rows | Where-Object { $_.note }).Count -gt 0) {
    throw "Some pages could not be compared. See $csv."
}
