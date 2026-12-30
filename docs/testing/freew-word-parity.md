# FreeW and Word parity: scope and verification plan

Source inventory: `origin/main` at `9f481fba310c4a83c14b3c72c0e99abe3a92c255`.
This is not a measured parity score or a claim of Word equivalence. Model,
round-trip and host tests establish different things from a native Word comparison.

## Ownership

- `FreeW.Core.Model` owns document state and editing commands;
  `FreeW.Core.IO` owns OOXML persistence. Preserve authored values separately
  from display decisions.
- `FreeW.App.Presentation/DocumentView` owns shared geometry and selection
  policy. WPF uses an editable FlowDocument and its print pagination path;
  Avalonia owns separate shaping, hit testing, drawing and PDF output.
  A shared plan does not establish identical host output.

## Implemented Boundaries

| Area | Source behavior and remaining verification |
| --- | --- |
| Linked text boxes (#1816, #1854, #1856, #1859) | The model and DOCX reader/writer retain story IDs and continuation links. Equal-width linked frames flow complete lines from one editable source; the shared planner also handles unequal widths and mixed horizontal/90/270-degree text directions using each frame's logical dimensions. WPF and Avalonia consume the plan. Invalid or ambiguous chains, geometrically rotated/flipped shapes and other stories are not redirected as editable chains. Link creation and native Word line-break/caret equivalence are not established. |
| Drawing wrap contours (#1820, #1862) | Tight/through polygons, edited flags and authored wrap distances are retained in DOCX. Shared geometry transforms contours and projects the line band; tight uses the outer envelope, through can expose concave openings. Avalonia uses text fragments for through wrapping. WPF now uses disjoint Figure bands for contour reservations, including overlapping objects; native Figure layout and rectangular fallbacks can still differ from Word. Compare rotated and overlapping objects and authored spacing in Word. |
| Accessible selection (#1830, #1916, #1928–#1930, #1934, #1936, #1942) | Avalonia maps body, table-cell (including nested), header/footer and editable body-shape paragraphs and validated run offsets to directed editor selections. Extensions within a story or cell reject discontiguous ranges. Header/footer table cells retain cell boundaries; shape text is separate from object selection. Avalonia exposes Selection/SelectionItem virtual peers and a value/selection snapshot, not a native TextPattern range provider. WPF uses the native FlowDocument text automation surface; do not infer identical semantic peers or screen-reader behavior. Native assistive-technology testing remains necessary. |
| Fields (#1842, #1861, #1863, #1865, #1868, #1871, #1883) | The integer formatter supports English `\\* Ordinal`, `CardText` and `OrdText` with case handling, alongside existing numeric pictures. Complex-field recomputation honors locks. STYLEREF resolves character styles, relative position and relative heading numbers, including current versus full authored numbering. This is not a complete locale-sensitive Word field engine. Generated citations/bibliography text is not a live Word CITATION/BIBLIOGRAPHY field. Page-dependent fields and host pagination still require separate comparison. |
| Numbering (#1874, #1877, #1879) | Import resolves inherited paragraph-style numbering without emitting competing direct numbering on save. Explicit `numId=0` suppression is retained. Independent imported multilevel lists retain their identities and render with separate marker sequences; unsupported outline markers retain a display fallback. Compare complex numbering and restart behavior with Word. |
| Page layout | Shared planners cover mirrored indents, vertical alignment and note/table geometry. WPF can fall back for uncertain list mapping or list items spanning pages; overlapping columns remain a limitation. Note height and complex nested table pagination can be estimates. Compare screen, preview and PDF separately, including mixed sections and repeated headers. |
| Drawings | Charts retain literal data and can preserve shared embedded workbooks on series edits; this does not establish full Excel workbook editing. SmartArt layout and DrawingML effects are simplified. WordArt and linked text boxes are implemented within the boundaries above, not blanket exclusions. Compare rendered geometry and effects in Word. |

FreeW remains local-file oriented. Cloud services, VBA, IRM, digital signatures,
3D models, ink/handwriting and master/subdocuments remain outside the stated
scope. Native X11 drag transport exists; Wayland-native transport is separate.

## Reference Corpus (#1841)

`freew-fidelity-corpus/files/section-note-reference/` contains three generated,
redistributable DOCX inputs: mixed section geometry, nested-table footnotes,
and their combination. The manifest identifies local fixtures separately from
on-demand third-party downloads. The generator fixes package parts and
timestamps; its check compares uncompressed parts. These are reproducible
inputs, not Word-certified visual baselines.

```powershell
pwsh -NoProfile -File freew-fidelity-corpus/tools/New-FreeWSectionNoteReferenceFixtures.ps1 -Check
pwsh -NoProfile -File tools/Invoke-Throttled.ps1 -Kind Test -- dotnet test freew/FreeW.Core.IO.Tests/FreeW.Core.IO.Tests.csproj --configuration Release --filter FullyQualifiedName~FreeWFidelityCorpusManifestTests
```

Use the same DOCX in Word, WPF and Avalonia. The corpus README describes
separate capture commands and the optional Word baseline runner. Record Word
and OS versions, fonts, page settings and capture settings locally; compare
page ownership, breaks, geometry and selectable PDF text. The Word export
readiness timeout does not bound a blocked COM call: supervise an owned Word
instance separately. No native Word comparison is asserted by the fixture,
round-trip or host tests. Keep captures and machine-specific manifests outside
tracked source.

## Verification Plan

- Check DOCX preservation on reopen, then compare linked-frame edits and wrap
  contours against Word on identical inputs. Include invalid chains and
  concave polygons; inspect each host's print path independently.
- Exercise keyboard and screen-reader selection on Windows and macOS/Linux.
  Check unsupported stories and rejected discontiguous selection explicitly.
- Refresh fields in Word and FreeW with the same locale and values, including
  ordinal suffix boundaries. Record unsupported switches and cached results.
- Run the canonical branch gate and affected Linux gates for the final source
  SHA. An absent exact-SHA hosted CI run is not a green run. Record failures
  and unverified comparisons rather than converting test counts into a score.
