# P0 static reference comparison

Source: `origin/main` at `aa4322c75428a5098be33b6ce56e7d50eb7f1f7c`.
Compared off-screen WPF and Avalonia renders with the existing paired historical
PowerPoint PNGs in `corpus/pptx-ref/<deck>/`. No new Office exports were made.
All 13 pairs per host were 1280x720. The corpus contains no Office Math XML
in slide parts; mixed text and baseline wrapping are not equation coverage.

Mean absolute RGB channel difference as percent of 255 (`--diff`):

| Deck | Slide | WPF | Avalonia |
| --- | ---: | ---: | ---: |
| 18-chart-types | 01 | 0.4592 | 0.4181 |
| 18-chart-types | 02 | 0.7284 | 0.7682 |
| 18-chart-types | 03 | 1.0275 | 0.9960 |
| 18-chart-types | 04 | 0.6755 | 0.6799 |
| 19-chart-labels | 01 | 1.3702 | 1.3330 |
| 19-chart-labels | 02 | 0.6422 | 0.6279 |
| 19-chart-labels | 03 | 1.5479 | 1.4225 |
| 03-mixed-text | 01 | 1.1300 | 1.1281 |
| 24-run-baseline-wrap | 01 | 0.7086 | 0.7932 |
| 16-bg-tabs-vtext | 01 | 0.5872 | 0.5775 |
| 16-bg-tabs-vtext | 02 | 0.5788 | 0.5944 |
| 16-bg-tabs-vtext | 03 | 0.4551 | 0.4187 |
| 20-columns-gradoutline | 01 | 1.0549 | 0.9444 |

Visual findings against the historical PNGs:

- 19 slide 03: both hosts put the small 2/2/3/5 labels near the left edges of
  their green bars instead of centered above them; the 120/145/98/175 labels
  also shift left. Inspect the combo chart's data-label anchor calculation.
- 20 slide 01: WPF inserts a visible blank gap before "content here." in the
  first column; the reference and Avalonia do not. Inspect paragraph/column
  flow. The gradient outline remains visible in both.
- 24 slide 01: baseline shifts are visible in both, but text placement differs
  slightly from the reference; this is not evidence of equation support.

Whole-slide scores include blank space and antialiasing differences. They do
not establish semantic fidelity, editing, animation, or slideshow behavior.

## Reproduce

On Windows with .NET 10 and cached packages, use an offline NuGet config with
only the local global-packages directory and the existing FreeX grid feed
(no package-source mapping). Set `$config` to its absolute path. No network
restore or PowerPoint automation is needed.

```powershell
pwsh -NoProfile -File tools/Invoke-Throttled.ps1 -Kind Build -- dotnet build tools/FreeP.RenderCompare/FreeP.RenderCompare.csproj -c Release "-p:RestoreConfigFile=$config" -p:NuGetAudit=false
$exe = 'tools/FreeP.RenderCompare/bin/Release/net10.0-windows10.0.19041.0/FreeP.RenderCompare.exe'
$out = "$env:TEMP/FreeP-P0-reference-compare"
foreach ($deck in '18-chart-types','19-chart-labels','03-mixed-text','24-run-baseline-wrap','16-bg-tabs-vtext','20-columns-gradoutline') {
    foreach ($hostName in 'wpf','avalonia') {
        $mode = if ($hostName -eq 'wpf') { '--freep-render' } else { '--avalonia-render' }
        & $exe $mode "tools/FreeP.RenderCompare/corpus/$deck.pptx" "$out/$deck/$hostName" --width 1280 --height 720
        foreach ($ref in Get-ChildItem "tools/FreeP.RenderCompare/corpus/pptx-ref/$deck/slide-*.png") {
            & $exe --diff $ref.FullName "$out/$deck/$hostName/$($ref.Name)"
        }
    }
}
```

For the chart-label defect, append `--heatmap <output.png>` to the diff of
`19-chart-labels/slide-03.png` and the corresponding host output.
