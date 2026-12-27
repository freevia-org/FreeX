# FreeW and Word parity: scope and verification plan

Baseline: `origin/main` at `146914066296df15913f5f0a35bd5288702fd2e4` (2026-12-20).
This is a source inventory, not a measured parity score or a claim of Word equivalence.
The pending commits below are not ancestors of this baseline.

## Ownership

- `FreeW.Core.Model` owns document state and editing commands; `FreeW.Core.IO`
  (`DocxReader`/`DocxWriter`) owns OOXML persistence. Preserve authored values separately
  from display decisions.
- `FreeW.App.Presentation/DocumentView` contains shared formatting, tab, border, note
  and page-geometry planners. Put deterministic policy and tests here before adding
  host-specific drawing or input handling.
- WPF `FreeW.App.Host/Editing/DocumentView` owns editable FlowDocument rendering;
  `PaginationEngine` and `SectionAwareDocumentPaginator` own physical print pages.
  Avalonia `FreeW.App.Avalonia/Editing/DocumentView` owns its independent shaping,
  hit-testing, drawing and PDF path. A shared plan alone does not establish host parity.

## Remaining work on main

Avalonia 12 does not provide an X11 native drag source. FreeW supplies Xdnd
source and proxy target support for body content, with copy/move negotiation
and selection transfer. The Linux gate exercises outgoing copy/move and incoming
rich text against an independent GTK process. Wayland-native drag transport
remains a separate gap; X11 support does not establish Wayland parity.

| Area | Gap / boundary | Next verification |
| --- | --- | --- |
| Mirrored indents | Model/OOXML, physical-page planner, both hosts and compatibility-value swapping are implemented. WPF falls back with a warning for uncertain list mapping or a list item spanning pages; overlapping columns remain a limitation. | Compare odd/even sheets and [compatibility setting](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-docx/cffc483c-9a5f-4e50-9729-d7d4b8a103b7) against Word. Focused WPF tests passed 28/28 and [Linux gate](https://github.com/freevia-org/FreeX/actions/runs/50619833453) passed both architectures; Word visual equivalence remains unverified. |
| Page layout | Shared `PageVerticalAlignmentPlanner` distinguishes translation from justified paragraph gaps; complex columns, notes and page boundaries require host-level evidence. `DocumentNoteRegionPlanner` estimates note height. | Compare page ownership and note continuations against Word on repeated headers, nested tables and mixed sections; test screen, preview and PDF separately. |
| Drawings and fields | README documents literal chart caches without editable workbook, simplified SmartArt layout, approximate DrawingML effects and generated citation/bibliography text rather than live Word fields. | Prioritize preservation on reopen, then compare rendered objects and field refresh with Word; do not treat a round trip as visual fidelity. |
| Scope exclusions | README excludes linked overflowing text boxes, ink, master/subdocuments, VBA, IRM, digital signatures, 3D and cloud services. | Keep excluded unless product scope changes; preserve source data where supported. |
| Platform interaction | WPF and Avalonia have separate editing and rendering surfaces; dialog/source tests do not establish native accessibility, IME or print fidelity. | Exercise keyboard, selection, screen reader and clipboard on each OS; compare rendered pages with the same fonts and page settings. |

## Validation History

- [Linux workflow 52070871683](https://github.com/freevia-org/FreeX/actions/runs/52070871683)
  passed x64 and arm64 for the incoming Xdnd candidate `9aea5bba01` (PR #1354).
  ARM64 passed on retry after an IBus input smoke failure; the first attempt
  did not demonstrate a packaging defect. This is X11 evidence only.

- Historical failed candidate `f88ac99fd3` (`codex/freew-nested-note-anchor-20261220`): five-slice integration
  candidate spanning nested note ownership/activation, exact table-row clipping,
  diagonal borders, decimal tabs and Unicode case handling. Its source includes
  focused regression tests. The focused normal Release Avalonia run on exact
  `f88ac99fd3ba45193daef1516e35866c74e183a0` passed 1/4, failed 3/4 (exit 1):
  both zero-length variants expected page 0 but got 2; the split-paragraph case
  found no rendered note. The subsequent repair through `311579c00f` was integrated
  with mirror work in `060c9e625e` and promoted in `ba64c87f6a`. The focused
  Windows gate passed 47/47 and [Linux workflow 50618048250](https://github.com/freevia-org/FreeX/actions/runs/50618048250)
  passed x64 and arm64, including Avalonia tests and packaging. This is not a
  Word visual comparison.
  Local receipt `freew-nested-note-test-20261220/receipt.txt` SHA256:
  `740B4AE9B54F25DB3503E8BC85B7B740A2963DF8782FF7F55C1A668425BA27C8`;
  TRX SHA256 `413C3C2B1ADCC1EC85D89BAF209B8C1A8758D79469198012007D4324B638373F`.
- The mirror candidate through `9fabcb69dc` passed 29 focused Windows host tests
  and Linux x64/arm64 [workflow 50614994396](https://github.com/freevia-org/FreeX/actions/runs/50614994396).
  These checks do not establish visual equivalence to Word or exact output for
  unsupported print cases. The original source candidate was `2c0a1eb871`.

## Evidence and gate plan

- `FreeW.Core.IO.Tests/FreeWFidelityCorpusRoundTripTests` checks coarse modeled
  content, not pixel equivalence. Corpus downloads are optional; record the actual
  fixture set and fonts for any comparison. `freew/README.md` documents format and
  rendering limits.
- The mirror branch's focused `WpfVisualTextOverlayClipTests` passed 2/2 on
  `e712e544c8` (run-level clip bounds, not glyph-cluster precision). The integrated
  print fallback subsequently passed the focused Windows gate noted above.
- `gh run list --commit 146914066296df15913f5f0a35bd5288702fd2e4` returned no
  runs at inspection; absence is not a green CI result. Run the canonical branch
  gate and affected Linux gates on the final integrated SHA before promotion.
- For visual claims, capture the same sanitized DOCX in Word and both FreeW hosts,
  record Word/OS/font versions and compare page breaks, geometry and selectable PDF
  text. Keep machine-specific captures and results outside tracked source. Record
  failures and unsupported cases rather than converting test counts into a score.

Reference behavior: Microsoft [section breaks](https://support.microsoft.com/en-us/word/insert-a-section-break),
[Track Changes](https://support.microsoft.com/en-gb/word/training/track-changes-in-word?ad=gb&en-gb=1&ns=en-gb&ui=en-us)
and [legal blackline](https://support.microsoft.com/en-gb/word/compare-document-differences-using-the-legal-blackline-option).
