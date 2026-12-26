# Surface3D and Radar reference acceptance

Generate the controlled decks from the tracked corpus templates (no Office required):

```powershell
dotnet run --project tools/FreeP.RenderCompare -- --generate-chart-reference-fixtures tools/FreeP.RenderCompare/corpus $env:TEMP/FreeP-chart-fixtures
```

Use an empty output directory. The decks contain literal chart caches, not embedded
workbooks. `generated-fixtures.json` records chart-frame pixel rectangles for
1280x720 exports. The two surfaces share the same 3x3 central peak and zero
perimeter; only the frame aspect ratio changes. Radar has three labeled series.
These generated decks are inputs, not PowerPoint reference images.

On an interactive Windows desktop with PowerPoint installed, compare each deck:

```powershell
dotnet run --project tools/FreeP.RenderCompare -- --avalonia-compare $env:TEMP/FreeP-chart-fixtures/surface-wide.pptx $env:TEMP/FreeP-chart-wide --width 1280 --height 720
```

Repeat for `surface-narrow.pptx` and `radar-labeled.pptx` with separate output
directories. The comparison exports PowerPoint reference PNGs and renders FreeP;
inspect the images and chart-frame differences, not just whole-slide scores.
For example, compare the two slide PNGs from the wide run with:

```powershell
dotnet run --project tools/FreeP.RenderCompare -- --diff <powerpoint.png> <freep.png> --region 80,72,1120,600 --heatmap <region-diff.png>
```

Use the manifest rectangle for the other decks. Region coordinates are pixels
in the original equally sized images; the command rejects mismatched sizes or
out-of-bounds regions. Repeat with `--freep-render` for WPF if required. Record
Office version, export size, host, and visual observations with acceptance
evidence. Static PNGs do not establish slideshow playback or editing fidelity.
