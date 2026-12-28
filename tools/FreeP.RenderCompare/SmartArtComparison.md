# SmartArt grouped-list comparison

Compared current off-screen WPF and Avalonia renders at `84a5d83baf3` against
`corpus/pptx-ref/15-smartart-grouped-list/slide-*.png`. The deck and references
were replaced together in `3a0bf45efb2`. These are historical PowerPoint PNGs,
not a new Office export. All 10 pairs were 1280x720.

Mean channel difference (%) from `--diff`:

| Slide | WPF | Avalonia |
| --- | ---: | ---: |
| 01 | 1.3483 | 1.3125 |
| 02 | 2.0906 | 2.0843 |
| 03 | 2.1053 | 2.0977 |
| 04 | 0.7174 | 0.7038 |
| 05 | 1.7041 | 1.7283 |
| 06 | 1.8127 | 1.7746 |
| 07 | 0.6430 | 0.6177 |
| 08 | 1.3615 | 1.3668 |
| 09 | 0.9702 | 1.6880 |
| 10 | 2.0428 | 1.9375 |
| Mean | 1.4796 | 1.5311 |

Maximum channel difference was 255 for every pair. On slide 06 both hosts omit
the Plan and Build group headings visible in the reference; the child labels
and group geometry remain visible. Slide 09 shows text placement differences,
especially in Avalonia. Whole-slide averages include large blank regions and
do not establish semantic fidelity. No fresh PowerPoint, playback or editing
validation was performed.

## Reproduce

Use a Windows worktree with .NET 10 and cached dependencies. To prevent network
access, create `offline-audit.nuget.config` locally (do not commit it):

```xml
<configuration>
  <packageSources>
    <clear />
    <add key="local-cache" value="C:/Users/anton/.nuget/packages" />
    <add key="freex-grid" value=".dependencies/avalonia-grid/12.0.5-freex.grid.8-7b834a33e14e22da" />
  </packageSources>
</configuration>
```

Adjust the cache path for the host. From the repository root:

```powershell
pwsh -NoProfile -File tools/Invoke-Throttled.ps1 -Kind Build -- dotnet build tools/FreeP.RenderCompare/FreeP.RenderCompare.csproj -c Release "-p:RestoreConfigFile=$PWD\offline-audit.nuget.config" -p:NuGetAudit=false
$exe = 'tools/FreeP.RenderCompare/bin/Release/net10.0-windows10.0.19041.0/FreeP.RenderCompare.exe'
$deck = 'tools/FreeP.RenderCompare/corpus/15-smartart-grouped-list.pptx'
$refs = 'tools/FreeP.RenderCompare/corpus/pptx-ref/15-smartart-grouped-list'
$out = "$env:TEMP/FreeP-reference-audit-20260627"
& $exe --freep-render $deck "$out/wpf" --width 1280 --height 720
& $exe --avalonia-render $deck "$out/avalonia" --width 1280 --height 720
foreach ($hostName in 'wpf','avalonia') {
    foreach ($ref in Get-ChildItem "$refs/slide-*.png" | Sort-Object Name) {
        & $exe --diff $ref.FullName "$out/$hostName/$($ref.Name)"
    }
}
```

Inspect slide 06 alongside the reference; `--diff` also accepts `--heatmap`.
