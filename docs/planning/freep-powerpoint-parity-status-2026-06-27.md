# FreeP PowerPoint Parity Status and Implementation Plan

## Baseline and evidence

Baseline: `origin/main` at `27b12848c9c3bc163fb73927c04f423d0f75b181`. This is a scoped implementation handoff, not a claim of PowerPoint equivalence.

Current source inspection confirms shared presentation planners, WPF and Avalonia host routes, PPTX reader/writer code, and focused host/core tests. Recent changes include slide-relative distribution, table-cell text direction retention, and slideshow position preservation across Zoom returns. Test presence is not a test execution result: no tests or PowerPoint comparisons were run for this documentation update.

Historical notes describe PowerPoint COM exports for an earlier corpus and earlier WPF image-difference measurements. Those results are not current-baseline evidence; neither old percentages nor a passing host parity test establish visual equivalence. A previous interactive PowerPoint session ended after a UI click failure; no fresh capture resulted. Treat current PowerPoint visual equivalence as unverified for both hosts.

## P0: Establish Current PowerPoint Visual Evidence

1. On a COM-capable Windows machine, record the exact FreeP SHA, PowerPoint version, fonts, resolution, scaling and export dimensions. Use `tools/FreeP.RenderCompare` and its PowerPoint corpus exporter/validator; do not terminate a pre-existing user PowerPoint instance.
2. Validate every selected PPTX opens without repair and exported slide counts match. Start with text/WordArt, tables, SmartArt, charts (including 3-D), fills/effects and motion-path fixtures; expand to the full available corpus. Render the same inputs through WPF and Avalonia at matched dimensions.
3. Keep captures, manifests and diff reports local under ignored evidence directories. Record reproducible commands, input identities, missing references and per-slide metrics in the local report. Review side-by-side images and heatmaps; separate font/environment differences from geometry defects.
4. Fix the highest-impact reproducible mismatch in shared planning first, with focused regression tests and thin host consumption tests. Re-run both hosts against the same reference before claiming an improvement.

Acceptance: complete references and matching slide counts for the declared scope, no repair dialogs, nonblank renders, explicit per-slide review and agreed thresholds or documented exceptions. Report untested features and both host results separately. Missing PowerPoint access blocks visual sign-off, not shared implementation work.

## P1: Slideshow Fidelity

Extend shared playback plans for effect geometry, timing, ordering, navigation and interruption; keep WPF/Avalonia responsible for native animation surfaces only. Cover Zoom return, custom shows, blank screens, media lifecycle and presenter state. Compare timed PowerPoint recordings or frame sequences where available; static screenshots cannot validate motion.

Acceptance: deterministic timeline tests for transitions and triggers, host tests for pause/resume and navigation, and matched reference frame/timing review for each claimed effect. Label approximations explicitly.

## P1: Native Video, Printing and Hardware

Keep output options, page selection, export manifests and readiness decisions in shared planners. Exercise Windows native adapters and Linux capture/printing adapters separately; do not equate a handoff descriptor or mock with a successful OS operation. Define capability, cancellation, timeout, disposal and unavailable-device outcomes before wiring UI commands.

Acceptance: real MP4 decodes with expected duration, frame order and audio sync; printed page count, orientation and scaling match the selected options on a real printer; microphone/camera tests verify actual captured media, permission denial, unplug and stop cleanup. Record OS, device and driver evidence. Mark unavailable hardware as not verified.

## P1: Complex Rendering and Package Fidelity

Use shared render plans for chart geometry/labels, SmartArt caches versus live layout, text wrapping and autofit, effects and OMML. Add minimal fixtures for each observed discrepancy. Preserve authored OOXML and relationships in `FreeP.Core.IO`; avoid replacing unsupported content with lossy defaults. Check edit/save/reopen as well as read-only rendering.

Acceptance: focused model and package round-trip tests preserve values, relationships and untouched parts; PowerPoint opens saved output without repair; both hosts consume the same geometry and pass the P0 reference review for the affected fixtures. Document unsupported constructs rather than asserting blanket parity.

## Delivery Order

1. Establish P0 reference coverage and a ranked defect list.
2. Land small shared planner or IO fixes with targeted tests, then wire both hosts and compare output.
3. Implement native adapters behind explicit capability checks; validate on actual supported environments.
4. Run affected repository gates per `AGENTS.md` before integration. Keep docs and local evidence distinct; do not commit generated captures or machine-specific reports.
