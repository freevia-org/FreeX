$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'VisualFidelityComparison.ps1')
Add-Type -AssemblyName System.Drawing

$root = Join-Path ([IO.Path]::GetTempPath()) ('freew-visual-test-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $root
try {
    function Save-TestPage([string]$Name, [int]$Width, [System.Drawing.Color]$Color) {
        $bitmap = [System.Drawing.Bitmap]::new($Width, 4)
        try {
            $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
            try { $graphics.Clear($Color) } finally { $graphics.Dispose() }
            $bitmap.Save((Join-Path $root $Name), [System.Drawing.Imaging.ImageFormat]::Png)
        } finally { $bitmap.Dispose() }
    }
    Save-TestPage 'doc_p2.png' 4 ([System.Drawing.Color]::White)
    Save-TestPage 'doc-10.png' 4 ([System.Drawing.Color]::Black)
    Save-TestPage 'doc-other_p1.png' 5 ([System.Drawing.Color]::White)
    $pages = Get-VisualFidelityPageMap $root 'doc'
    if ($pages.Count -ne 2 -or -not $pages.ContainsKey(2) -or -not $pages.ContainsKey(10)) {
        throw 'Page map must match exact stems and numeric page numbers.'
    }
    $all = Get-VisualFidelityPageMap $root '' -AnyStem
    if ($all.Count -ne 2 -or -not $all.ContainsKey(1)) { throw 'Avalonia capture names were not mapped.' }
    $same = Compare-VisualFidelityPages $pages[2] $pages[2] 32
    if ($same.MeanAbsDelta -ne 0 -or $same.PctChanged -ne 0) { throw 'Identical pages must match.' }
    $different = Compare-VisualFidelityPages $pages[2] $pages[10] 32
    if ($different.MeanAbsDelta -ne 255 -or $different.PctChanged -ne 100) { throw 'Different pages must be measured.' }
    $mismatch = Compare-VisualFidelityPages $pages[2] $all[1] 32
    if ($mismatch.Note -notlike 'dimension mismatch:*') { throw 'Different dimensions must not be cropped.' }
    Save-TestPage 'doc-2.png' 4 ([System.Drawing.Color]::White)
    $duplicateRejected = $false
    try { $null = Get-VisualFidelityPageMap $root 'doc' } catch { $duplicateRejected = $true }
    if (-not $duplicateRejected) { throw 'Duplicate page numbers must be rejected.' }
    Write-Host 'Visual fidelity comparison tests passed.'
} finally {
    foreach ($file in Get-ChildItem -LiteralPath $root -File) { Remove-Item -LiteralPath $file.FullName }
    Remove-Item -LiteralPath $root
}
