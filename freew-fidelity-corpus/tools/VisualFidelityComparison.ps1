function Get-VisualFidelityPageMap {
    param([string]$Directory, [string]$Stem, [switch]$AnyStem)

    $pages = @{}
    if (-not (Test-Path -LiteralPath $Directory -PathType Container)) { return $pages }
    $escaped = [regex]::Escape($Stem)
    $pattern = if ($AnyStem) { '^.+_p(\d+)$' } else { "^$escaped(?:_p|-)(\d+)$" }
    foreach ($file in Get-ChildItem -LiteralPath $Directory -Filter '*.png' -File) {
        if ($file.BaseName -match $pattern) { $page = [int]$Matches[1] }
        elseif (-not $AnyStem -and $file.BaseName -eq $Stem) { $page = 1 }
        else { continue }
        if ($page -lt 1 -or $pages.ContainsKey($page)) { throw "Invalid or duplicate page $page in $Directory" }
        $pages[$page] = $file.FullName
    }
    return $pages
}

function Compare-VisualFidelityPages {
    param([string]$APath, [string]$BPath, [int]$Threshold)

    $a = [System.Drawing.Bitmap]::new($APath)
    try {
        $b = [System.Drawing.Bitmap]::new($BPath)
        try {
            if ($a.Width -ne $b.Width -or $a.Height -ne $b.Height) {
                return [pscustomobject]@{ MeanAbsDelta = '-'; PctChanged = '-'; Note = "dimension mismatch: $($a.Width)x$($a.Height) vs $($b.Width)x$($b.Height)" }
            }
            $step = [Math]::Max(1, [int][Math]::Ceiling([Math]::Max($a.Width, $a.Height) / 400.0))
            [long]$sum = 0; [long]$changed = 0; [long]$n = 0
            for ($y = 0; $y -lt $a.Height; $y += $step) {
                for ($x = 0; $x -lt $a.Width; $x += $step) {
                    $pa = $a.GetPixel($x, $y); $pb = $b.GetPixel($x, $y)
                    $d = [Math]::Abs($pa.R - $pb.R) + [Math]::Abs($pa.G - $pb.G) + [Math]::Abs($pa.B - $pb.B)
                    $sum += $d; $n++
                    if (($d / 3) -gt $Threshold) { $changed++ }
                }
            }
            [pscustomobject]@{
                MeanAbsDelta = [Math]::Round($sum / (3.0 * $n), 2)
                PctChanged = [Math]::Round(100.0 * $changed / $n, 2)
                Note = ''
            }
        } finally { $b.Dispose() }
    } finally { $a.Dispose() }
}
