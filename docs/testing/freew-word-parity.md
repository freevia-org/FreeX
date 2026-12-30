# FreeW and Word parity: inventory and validation plan

Source baseline: `origin/main` at `9237fc4373828d9abed228034467cc5ce6e91fc1`
(2026-12-30). This is an implementation inventory, not a measured parity score.
Test names below identify coverage to inspect or run; they are not results from
a fresh full-suite run or a comparison with Microsoft Word.

## Ownership

- `FreeW.Core.Model`: document state, field evaluation and undoable commands.
- `FreeW.Core.IO`: OOXML read/write, package preservation and format adapters.
- `FreeW.App.Presentation/DocumentView`: shared layout, geometry and display policy.
- `FreeW.App.Host/Editing`: WPF editing, page composition and print rendering.
- `FreeW.App.Avalonia/Editing`: independent shaping, hit testing, drawing and
  PDF output. Shared policy does not prove identical host layout.

## Current inventory

| Area | Implemented evidence | Boundary to validate |
| --- | --- | --- |
| Charts | The writer emits an embedded workbook and chart relationships. `ChartRoundTripTests` covers workbook contents, edits, growth and shrink; `ChartSeriesValuePreservation` updates supported imported workbooks without replacing unrelated parts. | Not a general spreadsheet engine. Shared workbooks, complex references, unsupported chart types and unmodeled content require preservation/fallback checks. Verify Word's Edit Data and subsequent refresh, not just cached labels. |
| Fields | `ComplexFieldEngine` resolves supported fields including REF, PAGEREF, SEQ, CITATION, BIBLIOGRAPHY, STYLEREF and formulas; `TableFieldFormulaContext` supplies the owning table grid. Page fields use physical/section context and numeric pictures. Native citation controls and instructions are handled in `DocxWriter`. | Unsupported instructions retain cached results; locks, nesting, switches, locale and story/page context matter. `ComplexFieldUpdateRoundTripTests`, `TableFieldFormulaContextTests` and `PageNumberFormatRenderTests` are starting points, not proof of all Word field semantics. |
| Pagination | `PageVerticalAlignmentPlanner`, `DocumentNoteRegionPlanner` and reference-page planners provide shared policy. WPF has paginated editing/printing; Avalonia has manual-break, page navigation and preview tests. Mirrored indents have model/IO and host coverage. | Actual line metrics, mixed sections, columns, repeated table headers and note continuations can change physical ownership. Test screen, preview and PDF separately; retain conservative fallbacks when page mapping is uncertain. |
| Drawings | Shared drawing planners and both hosts handle shapes, picture effects and imported SmartArt geometry. Recent changes preserve SmartArt gradient/outline opacity, no-fill and dashed outlines; `ImportedSmartArtVisualTests` and `ChartSmartArtVisualPlannerTests` cover modeled cases. | Not a full DrawingML renderer. Compare transforms, gradients, clipping and text placement against Word; preserve unknown geometry rather than silently regenerating it. |
| Text and review | Model commands, DOCX round trips and host tests cover styles, tables, comments, revisions, notes and content controls. `DocumentViewHeadlessTests` and WPF editing tests exercise host interaction. | Native selection, IME, accessibility, clipboard interoperability and complex story editing need real-host checks. A headless test does not establish native behavior. |
| Linux interaction | Avalonia includes an X11 Xdnd source/target path in `DocumentView.NativeDrag` and `X11TextDragSource`. | X11 evidence does not establish native Wayland drag support. Verify external copy/move and cancellation on each supported display backend. |

The old descriptions of charts as literal-cache-only, citations as exclusively
plain text, and wrap polygons as absent are not accurate for the current
source. `DocxReader` and `DocxWriter` handle wrap polygons; rendering fidelity
is a separate question. Likewise, persisted page settings are not proof that
every host reflows them identically.

## Prioritized implementation work

1. **Page ownership and layout:** establish Word reference cases for mixed
   section geometry, mirrored indents, column transitions, nested tables and
   footnote/endnote continuations. Fix shared ownership/fit policy first where
   both hosts disagree with the reference; then address host measurement and
   clipping independently. Start with `DocumentNoteRegionPlanner`,
   `DocumentParagraphPaginationPlanner` and the page-reference resolvers.
2. **Field semantics:** extend focused cases for nested/locked fields, section
   numbering, numeric pictures and table formula dependencies. Keep unsupported
   instructions and cached values intact. Compare explicit Update Field with
   open/save/reopen, rather than assuming every field updates automatically.
3. **Editable chart interoperability:** use Word-authored and FreeW-authored
   workbooks with unrelated formulas, shared parts, multi-level categories and
   resize operations. Extend `ChartSeriesValuePreservation` only for safe
   mutations; verify the embedded workbook and chart caches together.
4. **Drawing and native interaction:** prioritize reference mismatches in
   SmartArt geometry, floating wrap, text effects and print output. Validate
   clipboard, keyboard, accessibility and platform drag on real hosts before
   claiming interaction parity.

Deliberate scope exclusions include cloud services, VBA, IRM, digital
signatures, ink, linked overflowing text boxes and master/subdocuments.
Preserve imported data where supported; do not treat these as completed features.

## Cross-host Word reference plan

1. Build a small sanitized DOCX corpus with authored expected behavior: simple
   controls plus the edge cases above. Record fixture hashes, Word version,
   OS, installed fonts, locale, printer, paper size, margins, scaling and
   compatibility mode. Remove personal metadata. Keep machine-specific
   captures and reports local, outside tracked source.
2. On Windows with desktop Word available, open copies in Word, update fields
   explicitly where specified, save copies, and export PDF. Record page count,
   text and object bounds, field results and workbook relationships. The
   repository's `tools/Run-FreeWWordBaselineEvidence.ps1` provides a baseline
   evidence workflow; a missing-Word fallback is not a Word reference.
3. Run the same immutable inputs through WPF on Windows and Avalonia on
   Windows, Linux and macOS where available. Record exact FreeW SHA, fonts,
   backend and OS. Compare original and round-tripped packages, then compare
   screen/preview and exported PDF separately. Normalize units before comparing
   page breaks, baselines, note ownership and object geometry. Mark missing
   fonts or unavailable hosts as unverified, not passed.
4. Exercise editing and undo/redo on each host. Reopen outputs in Word and
   check for repair prompts, live field updates and Edit Data. Record each
   mismatch with a minimal fixture and route shared policy versus host-specific
   fixes accordingly. Re-run the same reference case after repair.
5. Run the repository's affected integration gates and applicable Linux/macOS
   checks on the final immutable SHA. Keep source tests, package validation,
   native interaction and Word visual comparisons as separate evidence classes;
   do not convert passing test counts into a Word parity percentage.

Reference behavior: Microsoft [section breaks](https://support.microsoft.com/en-us/word/insert-a-section-break),
[Track Changes](https://support.microsoft.com/en-gb/word/training/track-changes-in-word)
and [legal blackline](https://support.microsoft.com/en-gb/word/compare-document-differences-using-the-legal-blackline-option).
