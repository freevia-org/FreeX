# FreeW visual harness

Capture the shell with `--output <directory>` and optional `--widths` / `--height`.

`--verify-table-cell-line-spacing --table-spacing-source01 <docx>
--table-spacing-source06 <docx>` records imported body-table spacing through the
actual Skia painter and public PDF exporter. It compares omitted spacing with
same-source explicit auto-278 controls, retains authored-rule and unsupported
structure controls, and checks that rendering/save does not invent source spacing.
Pass `--table-spacing-baseline <table-cell-line-spacing.json>` to compare those
retained controls against an earlier immutable run. The output contains PNGs, PDF
bytes, source and binary hashes, actual selected font families, cell/row/caret
geometry and PDF operations. Independently decode the saved PDFs before treating
the operation records as serialized geometry proof. This lane does not establish
general table width or Word fidelity, and Word's COM line-spacing scalar is not a
physical glyph pitch.

The durable Unicode body-text regression lane uses real Avalonia.Skia drawing in
its own process (`UseHeadlessDrawing=false`):

```sh
pwsh -NoProfile -File tools/Invoke-Throttled.ps1 -Kind Test -- dotnet run --project freew/tools/FreeW.ShellVisualHarness.Avalonia --configuration Release -- --verify-text-spans --output artifacts/freew-body-text-spans
```

It checks actual body glyph runs against independently constructed whole-string
styled text layouts, raw UTF-16 validity and source identity, legal pointer offsets,
narrow wraps, caret advance, selected text, repeated formatting/buffer lifetime,
and complete logical PDF text primitives. Font fallback is compared using the
same installed fonts; no particular OS emoji font or glyph count is required.
It exits nonzero on behavioral failures and saves actual/reference PNGs and JSON.
Explicit LF/CRLF reference cases preserve source-length line controls through an
`ITextSource`. The shared PDF backend's complex shaping is a separate concern.

The lane covers ordinary LTR body paragraphs containing a multi-unit text element,
including hyperlink/comment marks whose semantic boundaries are legal grapheme
stops. Fields, objects, revisions, RTL, tabs, float wrapping, automatic hyphenation,
and authored style or semantic changes inside one grapheme retain separate paths.

Uniform tracking is also checked with positive and condensed advances, including zero-advance noncomposed marks and clamping. Its independent untracked reference checks glyph choices and ink positions within each source text element separately from added advance. Mixed tracking and authored or actual multi-element ligature clusters retain the separate legacy policy.

Soft-metadata cases exercise public hyperlink/comment edits and imported split
source runs, default and explicit link colours, actual underline fragments,
active/resolved/hidden comment tint, adjacent distinct link targets and ScreenTips,
and linked tracking. The new metadata fixtures author exact 40-point line spacing;
the original 40 controls keep their existing metrics. PDF annotation expectations
come from authored semantic intervals, independent whole-layout bounds checked
against legal reference character hits, and model margins/indent/line spacing.
Only each line's intersecting source interval is queried. These adapter checks do
not establish complex PDF font shaping or fidelity against Microsoft Word.

The measured header/body area lane uses the same real Skia renderer and saves
product PDFs plus internal reservation status and geometry:

```sh
pwsh -NoProfile -File tools/Invoke-Throttled.ps1 -Kind Test -- dotnet run --project freew/tools/FreeW.ShellVisualHarness.Avalonia --configuration Release -- --verify-header-body-area --output artifacts/freew-header-body-area
```

It covers authored trailing header paragraphs, mark fonts/spacing, first/even and
section slots, PAGE/NUMPAGES capacity reflow, forward/inverse maps, body tables,
columns, footnote bands, floating anchors, and expanded/collapsed whitespace.
Virtual empty header editing chrome reserves no space. Unsupported floating
headers, insufficient capacity, note continuation geometry and nonconvergence
retain bounded existing layout with an explicit internal diagnostic status.
The eight-pass limit is a resource guard, not a model of Word's algorithm.

An optional `--canonical-reference-docx <path>` reads an external sanitized DOCX
using the harness-only internal ordered-story option and saves an actual-source
PDF/report. The public/default reader is unchanged. Compare every saved reference
page independently; header occupancy alone does not establish paragraph cadence,
floating-footer placement, native adapter activation, or full Word fidelity.
The original one/two-blank controls leave `LineSpacingIsSet` false; separate explicit
line-spacing controls preserve that source distinction. No captured results or
machine-specific reference files belong in the repository.

For the bounded line-spacing reference comparison, pass
`--body-line-spacing-profile WordReferenceApplicationDefault` with
`--verify-header-body-area --canonical-reference-docx <path>`. This explicitly
selects the Word reference application fallback for ordinary body flow only.
Without this argument, the harness uses the product's automatic policy: eligible
ordinary imported paragraphs use the typed reader source snapshot; native documents
and unsupported paragraph shapes retain their existing behavior. Pass `ExistingBehavior`
for an explicit legacy comparison. This input does not configure header, footer, or
table-cell line spacing and is not a product UI option.
