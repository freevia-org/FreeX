using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public enum PasteCellsMode
{
    All,
    Values,
    Formulas,
    Formats
}

public static class PasteCommandFactory
{
    // shared-large-paste-F1: CreateTiledInternalPasteCommand (and its Formats/Operation/plain
    // branches) build a List<(CellAddress, Cell)> preallocated to the FULL destination rectangle
    // and then synchronously walk every one of those destination cells -- all on the caller's
    // thread (both shells invoke this factory directly from a synchronous Ctrl+V handler, with no
    // async offload, progress, or cancellation anywhere in the chain). Below this cap that is a
    // multi-second UI freeze that scales with destination size; at whole-sheet scale (selection
    // made via Ctrl+A/select-all, ~17.2 billion cells) the preallocation alone throws
    // OutOfMemoryException, which is never caught as Handled by the WPF crash handler and takes
    // the whole process down. Rejecting up-front keeps every tiled paste inside a bound that stays
    // well under a second and a few hundred MB on the reference hardware used to measure this
    // (10.5M cells measured at ~3.1s / ~1.1GB), rather than letting an oversized selection either
    // hang the UI for tens of seconds or crash the app outright.
    //
    // round-164 meta-F4: made public (was internal) so FreeX.App.Presentation's
    // FillSeriesPlanner -- Home > Fill > Series, the fifth destination-sized tiling path found
    // after this one, the internal-clipboard paste, Paste Link, and the fill handle -- can share
    // this exact constant instead of declaring a sixth limit that could drift from it. No other
    // assembly boundary changes: every existing internal-assembly caller is unaffected by widening
    // the access modifier. The same ceiling now also gates per-destination-cell work in
    // FreeX.App.Services (WorkbookSession's Ctrl+Enter fill-selection), not just the paste and
    // fill commands.
    public const long MaxTiledPasteCellCount = 4_000_000;

    public static IWorkbookCommand CreateExternalTextPasteCommand(
        SheetId targetSheetId,
        CellAddress destination,
        IReadOnlyList<IReadOnlyList<string>> rows,
        bool preserveText = false) =>
        CreateExternalTextPasteCommand(
            targetSheetId,
            new GridRange(destination, destination),
            rows,
            preserveText);

    public static IWorkbookCommand CreateExternalTextPasteCommand(
        SheetId targetSheetId,
        GridRange destinationRange,
        IReadOnlyList<IReadOnlyList<string>> rows,
        bool preserveText = false) =>
        CreateExternalTextPasteCommand(targetSheetId, destinationRange, rows, preserveText, default);

    /// <summary>
    /// Same as the <paramref name="preserveText"/>-only overload, but also honors Paste Special's
    /// Transpose / Skip Blanks / Operation for an EXTERNAL (non-FreeX) clipboard paste. Excel applies
    /// these three options to a plain-text paste exactly as it does to an internal-cells paste; before
    /// this overload existed, the WPF host's external-clipboard fallback silently dropped them
    /// (review P46 — pasting a copied external TSV block with Transpose ticked pasted un-transposed
    /// with no warning).
    /// </summary>
    public static IWorkbookCommand CreateExternalTextPasteCommand(
        SheetId targetSheetId,
        GridRange destinationRange,
        IReadOnlyList<IReadOnlyList<string>> rows,
        bool preserveText,
        PasteSpecialOptions options)
    {
        var destination = destinationRange.Start;
        if (destination.Sheet != targetSheetId)
            return new RejectedWorkbookCommand("Paste", "Paste destination must be on the target sheet.");
        if (destinationRange.End.Sheet != targetSheetId)
            return new RejectedWorkbookCommand("Paste", "Paste destination range must be on the target sheet.");

        var sourceRowCount = (ulong)rows.Count;
        var sourceColCount = 0UL;
        foreach (var row in rows)
            sourceColCount = Math.Max(sourceColCount, (ulong)row.Count);

        // Transpose swaps which source axis (rows vs. columns) tiles against the destination range,
        // matching PasteCommandFactory.CreateInternalPasteCommand's treatment of sourceRange.RowCount
        // vs ColCount under Transpose.
        var pasteRowCount = options.Transpose ? sourceColCount : sourceRowCount;
        var pasteColCount = options.Transpose ? sourceRowCount : sourceColCount;
        var targetRowCount = pasteRowCount == 0 ? 0 : Math.Max(pasteRowCount, destinationRange.RowCount);
        var targetColCount = pasteColCount == 0 ? 0 : Math.Max(pasteColCount, destinationRange.ColCount);

        if (targetRowCount > 0 &&
            targetColCount > 0 &&
            !WorksheetBounds.TryGetRectangleEnd(destination, targetRowCount, targetColCount, out _))
        {
            return new RejectedWorkbookCommand("Paste", "Paste destination range is outside the worksheet bounds.");
        }

        // shared-large-document-limits-F1: mirror CreateInternalPasteCommand's tiled-destination
        // guard (MaxTiledPasteCellCount, above) for the EXTERNAL-clipboard tiling path. Without
        // this, tiling a short external-text block across a whole-sheet destination (reachable via
        // Ctrl+A on a blank sheet, then Ctrl+V from a non-FreeX source) builds the `edits` list
        // below with targetRowCount*targetColCount iterations -- up to ~17.18 billion cells -- on
        // the synchronous UI thread, which either OOMs or hangs indefinitely with no warning.
        // WorksheetBounds.TryGetRectangleEnd above only rejects a rectangle that overruns the
        // worksheet edges; it says nothing about the cell COUNT, so a whole-sheet destination
        // passes that check every time.
        var targetCellCount = targetRowCount * targetColCount;
        if (targetCellCount > (ulong)MaxTiledPasteCellCount)
        {
            return new RejectedWorkbookCommand(
                "Paste",
                $"Paste destination is too large to fill with the copied cells ({targetRowCount:N0} x {targetColCount:N0} = {targetCellCount:N0} cells; the limit is {MaxTiledPasteCellCount:N0}). Select a smaller destination range and paste again.");
        }

        var edits = new List<(CellAddress Address, string Text)>();
        for (var rowOffset = 0UL; rowOffset < targetRowCount; rowOffset++)
        {
            for (var colOffset = 0UL; colOffset < targetColCount; colOffset++)
            {
                // Mod by the SOURCE's own axis counts (sourceRowCount/sourceColCount), matching
                // EnumerateTiledAddresses' `colOffset % sourceRange.RowCount` / `rowOffset % sourceRange.ColCount`.
                // pasteRowCount/pasteColCount are the (possibly transposed) PASTE geometry, not the source's —
                // modding by them here inverted the wrap period for non-square blocks (review R12-clipboard-interop-1).
                var (sourceRowIndex, sourceColIndex) = options.Transpose
                    ? (colOffset % sourceRowCount, rowOffset % sourceColCount)
                    : (rowOffset % sourceRowCount, colOffset % sourceColCount);

                var sourceRow = rows[(int)sourceRowIndex];
                if ((int)sourceColIndex >= sourceRow.Count)
                    continue;

                var text = sourceRow[(int)sourceColIndex];
                if (options.SkipBlanks && text.Length == 0)
                    continue;

                var address = new CellAddress(
                    targetSheetId,
                    destination.Row + (uint)rowOffset,
                    destination.Col + (uint)colOffset);
                edits.Add((address, text));
            }
        }

        if (options.Operation != PasteSpecialOperation.None)
            return new ExternalTextPasteSpecialCommand(targetSheetId, edits, options.Operation);

        return new ExternalTextPasteValuesCommand(targetSheetId, edits, preserveText);
    }

    public static IWorkbookCommand CreateInternalPasteCommand(
        Workbook workbook,
        SheetId targetSheetId,
        GridRange sourceRange,
        IReadOnlyList<(CellAddress Source, Cell Cell)> sourceCells,
        CellAddress destination,
        PasteCellsMode mode,
        PasteSpecialOptions options,
        IReadOnlyList<GridRange>? sourceAreas = null) =>
        CreateInternalPasteCommand(
            workbook,
            targetSheetId,
            sourceRange,
            sourceCells,
            new GridRange(destination, destination),
            mode,
            options,
            sourceAreas);

    // R108-paste-datavalidation-multiarea-1: sourceAreas records every individually Ctrl+clicked
    // area of a multi-area (Ctrl+click) source selection, mirroring InternalClipboard.SourceAreas
    // in MainWindow.ClipboardCommands.cs and the identical parameter already threaded from there
    // to the dedicated Paste-Special-Validation/Format-Painter call sites (WorkbookSession.cs,
    // MainWindow.ClipboardCommands.cs -- "R78-commands-paste-special-5-1/-3/-4: forward
    // clip.SourceAreas"). sourceRange remains only the BOUNDING BOX of those areas, so without
    // this, the r107 plain-Ctrl+V CF/data-validation carry logic below would treat a rule that
    // only overlaps the untouched GAP between disjoint copied areas as "copied" and clone it onto
    // the destination -- exactly the hazard PasteDataValidationCommand's own sourceAreas
    // constructor parameter (R78-commands-paste-special-5-4) exists to prevent, but which this
    // factory had no way to forward before this parameter existed. Callers that don't have a
    // multi-area source (or don't yet forward it) simply pass null/omit it, which preserves the
    // prior single-bounding-box behavior exactly (PasteDataValidationCommand's own constructor
    // treats sourceAreas with 0 or 1 entries as "no areas supplied").
    public static IWorkbookCommand CreateInternalPasteCommand(
        Workbook workbook,
        SheetId targetSheetId,
        GridRange sourceRange,
        IReadOnlyList<(CellAddress Source, Cell Cell)> sourceCells,
        GridRange destinationRange,
        PasteCellsMode mode,
        PasteSpecialOptions options,
        IReadOnlyList<GridRange>? sourceAreas = null,
        // R108-commands-paste-conditional-formats-clear-1: internal-only signal, set true ONLY by
        // this method's own AllMergingConditionalFormats recursive call just below. That branch
        // rewrites options.ContentKind to Default before recursing (so the generic formatting-carry
        // logic further down builds the pasted cell content identically to an ordinary paste), which
        // means by the time execution reaches the CF-carry call sites in the special-options/plain
        // branches, options.ContentKind can no longer distinguish "this was really an ADD-alongside-
        // existing-CF merge action" from "this was an ordinary SUPERSEDE-existing-CF paste" -- both
        // now read Default. This flag survives that rewrite so those two call sites can still pass
        // the correct `merge` value to PasteConditionalFormatsCommand. External callers must never
        // pass true here; the default (false) gives every ordinary paste the correct supersede
        // behavior automatically.
        bool mergeConditionalFormats = false,
        // external-refs-F1: workbook.GetSheet(sourceRange.Start.Sheet) below can only ever resolve
        // sourceRange's SheetId against the DESTINATION workbook. That is correct for an ordinary
        // same-window paste (source and destination share one Workbook), but sourceRange.Start.Sheet
        // is a SheetId minted by the SOURCE window's own (independently GUID'd) Workbook when the
        // copy and paste happen in two different open FreeX windows sharing one process-wide
        // WorkbookClipboardSession (see WorkbookClipboardSession -- made a DI-wide singleton
        // precisely so cross-window paste works) -- that lookup then always returns null, silently
        // dropping every hyperlink/rich-text-run/merged-region/comment/CF/floating-object carry that
        // is gated on sourceSheet being non-null. Callers that captured the live source Sheet
        // reference at COPY time (independent of which workbook eventually receives the paste, the
        // same way sourceCells' Cell clones already are) pass it here so it wins over the
        // destination-workbook lookup; callers that don't have one (or that know source and
        // destination are the same workbook) pass null/omit it, which preserves the prior lookup
        // behavior exactly.
        Sheet? sourceSheetOverride = null,
        // freex-cell-styles-F1: the live source Workbook captured at COPY time, mirroring
        // sourceSheetOverride immediately above for the identical reason but for StyleId instead
        // of SheetId. sourceCells' Cell.StyleId (see the Cells doc on WorkbookClipboardSnapshot)
        // is a raw index into the SOURCE workbook's own private style table -- meaningless as an
        // index into `workbook` (the DESTINATION) whenever they are two different Workbook
        // instances. Used below only to translate the StyleId this method hands to
        // PasteCellsCommand back into real CellStyle content that command can re-register into
        // the destination workbook itself; null (the default, same as sourceSheetOverride) keeps
        // every pre-existing caller's behavior unchanged -- including same-window paste, where
        // source and destination are the same workbook and this is simply never needed.
        Workbook? sourceWorkbookOverride = null,
        IReadOnlyList<DataValidation>? sourceValidationsOverride = null, string? sourceSheetNameOverride = null)
    {
        var destination = destinationRange.Start;
        var validationError = PasteCommandValidator.ValidateInternalPaste(
            targetSheetId,
            sourceRange,
            sourceCells.Select(c => c.Source),
            destination,
            options.Transpose);
        if (validationError is not null)
            return new RejectedWorkbookCommand("Paste", validationError);

        // Validate the original selection before reducing an incompatible size to its anchor.
        if (destinationRange.End.Sheet != targetSheetId || !WorksheetBounds.IsValidAddress(destinationRange.End))
            return new RejectedWorkbookCommand("Paste", "Paste destination range is outside the worksheet bounds.");
        destinationRange = PastePlacementPolicy.NormalizePasteSelection(sourceRange, destinationRange, options.Transpose);

        var pasteRows = options.Transpose ? sourceRange.ColCount : sourceRange.RowCount;
        var pasteCols = options.Transpose ? sourceRange.RowCount : sourceRange.ColCount;
        var targetRows = Math.Max(pasteRows, destinationRange.RowCount);
        var targetCols = Math.Max(pasteCols, destinationRange.ColCount);
        if (destinationRange.End.Sheet != targetSheetId ||
            !WorksheetBounds.IsValidAddress(destinationRange.End) ||
            !WorksheetBounds.TryGetRectangleEnd(destination, targetRows, targetCols, out _))
        {
            return new RejectedWorkbookCommand("Paste", "Paste destination range is outside the worksheet bounds.");
        }

        if (sourceAreas is { Count: > 1 })
        {
            // Each selected area has its own paste footprint. Clearing validation, comments
            // or conditional formats across the bounding rectangle would also erase the gaps.
            if ((long)targetRows * targetCols > MaxTiledPasteCellCount &&
                (targetRows > pasteRows || targetCols > pasteCols))
                return new RejectedWorkbookCommand("Paste", "Paste destination is too large to fill with the copied cells.");

            var areaCommands = new List<IWorkbookCommand>();
            // Read trailing areas first when a same-sheet paste shifts into the source.
            // Comments and validation are read from the sheet when each command applies.
            var orderedAreas = destination.Sheet == sourceRange.Start.Sheet && !options.Transpose
                ? sourceAreas
                    .OrderBy(area => destination.Row > sourceRange.Start.Row ? -(long)area.Start.Row : area.Start.Row)
                    .ThenBy(area => destination.Col > sourceRange.Start.Col ? -(long)area.Start.Col : area.Start.Col)
                    .ToArray()
                : sourceAreas.ToArray();
            foreach (var tile in PastePlacementPolicy.EnumerateTileAnchors(
                         sourceRange, destination, destinationRange, options.Transpose))
            {
                foreach (var area in orderedAreas)
                {
                    var areaDestination = PastePlacementPolicy.MapAddress(area.Start, sourceRange, tile, options.Transpose);
                    var areaCells = sourceCells.Where(cell => area.Contains(cell.Source)).ToArray();
                    areaCommands.Add(CreateInternalPasteCommand(
                        workbook, targetSheetId, area, areaCells,
                        new GridRange(areaDestination, areaDestination), mode, options,
                        mergeConditionalFormats: mergeConditionalFormats,
                        sourceSheetOverride: sourceSheetOverride,
                        sourceWorkbookOverride: sourceWorkbookOverride,
                        sourceValidationsOverride: sourceValidationsOverride, sourceSheetNameOverride: sourceSheetNameOverride));
                }
            }
            return new CompositeWorkbookCommand("Paste", areaCommands);
        }

        var targetSheet = workbook.GetSheet(targetSheetId);
        var activeSheetName = targetSheet?.Name ?? "";
        // Commands for merged regions, conditional formatting and pictures still resolve
        // their source through the destination workbook. Validation uses the captured rules.
        var sourceSheet = sourceWorkbookOverride is not null && !ReferenceEquals(sourceWorkbookOverride, workbook)
            ? null
            : workbook.GetSheet(sourceRange.Start.Sheet);
        var richContentSourceSheet = sourceSheetOverride ?? sourceSheet;
        // Copy-time rules are detached from the destination workbook and may share its SheetId.
        // Clone the rule and its range list before any paste command modifies the destination.
        var conditionalSourceSnapshot = sourceSheetOverride?.ConditionalFormats.Select(rule =>
        {
            var clone = rule.Clone();
            clone.AdditionalRanges = rule.AdditionalRanges?.ToList();
            return clone;
        }).ToArray();
        var hasConditionalSource = conditionalSourceSnapshot is not null || sourceSheet is not null;
        // The clipboard may supply a detached copy-time sheet even for the same workbook.
        // Capture its merge geometry before any destination commands can change it.
        var mergedSourceSnapshot = sourceSheetOverride?.MergedRegions.ToArray();
        var mergedSourceRegions = mergedSourceSnapshot ?? sourceSheet?.MergedRegions;
        // A captured source can belong to another workbook, even when its SheetId collides
        // with a destination sheet. Validation commands must never resolve it there.
        IReadOnlyList<DataValidation>? validationSourceRules = sourceValidationsOverride ?? sourceSheetOverride?.DataValidations;
        var validationSourceName = sourceSheetNameOverride ?? sourceSheetOverride?.Name ?? sourceSheet?.Name;
        var hasValidationSource = validationSourceRules is not null || sourceSheet is not null;
        // freex-cell-styles-F1: mirrors richContentSourceSheet immediately above, but for
        // resolving StyleId -> CellStyle content instead of sheet-scoped rich content. Null for an
        // ordinary same-window paste (workbook IS the source workbook already, so PasteCellsCommand
        // below is left with no sourceStyles override and keeps its prior untranslated behavior,
        // which is already correct in that case).
        var styleSourceWorkbook = sourceWorkbookOverride;
        var includedSourceRanges = options.SkipBlanks ? BuildNonBlankSourceRanges(sourceCells, sourceAreas) : null;

        var shouldTileDestinationRange = targetRows > pasteRows || targetCols > pasteCols;
        if (shouldTileDestinationRange)
        {
            // shared-large-paste-F1: reject before CreateTiledInternalPasteCommand preallocates a
            // list sized to the whole destination rectangle and walks every cell in it on this
            // (synchronous, UI) thread -- see MaxTiledPasteCellCount's doc comment above.
            var tiledCellCount = (long)targetRows * targetCols;
            if (tiledCellCount > MaxTiledPasteCellCount)
            {
                return new RejectedWorkbookCommand(
                    "Paste",
                    $"Paste destination is too large to fill with the copied cells ({targetRows:N0} x {targetCols:N0} = {tiledCellCount:N0} cells; the limit is {MaxTiledPasteCellCount:N0}). Select a smaller destination range and paste again.");
            }

            // "All merging conditional formats" tiles its copied values/formats exactly like every
            // other Paste Special content kind (R25-clipboard-paste-remaining-2); the conditional-format
            // rule itself is still merged once, anchored at the destination's start, matching the
            // non-tiled branch immediately below.
            //
            // R107-paste-conditional-formats-1: CreateTiledInternalPasteCommand's own carriesFormatting
            // gate now carries the CF rule along for every content kind that carries full formatting --
            // including AllMergingConditionalFormats, since ContentKindCarriesRichTextRuns already
            // returns true for it and options.ContentKind is passed through unchanged below. This method
            // must therefore NOT also add its own PasteConditionalFormatsCommand for that content kind
            // (it did prior to R107) -- doing both would paste the rule twice.
            return CreateTiledInternalPasteCommand(
                workbook,
                targetSheetId,
                targetSheet,
                sourceSheet,
                richContentSourceSheet,
                activeSheetName,
                sourceRange,
                sourceCells,
                destination,
                targetRows,
                targetCols,
                mode,
                options,
                sourceAreas,
                styleSourceWorkbook, validationSourceRules, validationSourceName, mergedSourceSnapshot, conditionalSourceSnapshot);
        }

        if (options.ContentKind == PasteSpecialContentKind.AllMergingConditionalFormats)
        {
            // R107-paste-conditional-formats-1: delegating to ContentKind=Default now automatically
            // carries the source's conditional-format rules along (see the carriesFormatting /
            // specialCarriesFormatting gates below, which return true for Default). This recursive call
            // used to be wrapped in an extra explicit PasteConditionalFormatsCommand here; keeping that
            // wrapper after R107 would double-add the pasted rule, since the recursive call itself now
            // also adds one.
            //
            // R108-commands-paste-conditional-formats-clear-1: the recursive target must be called
            // with a GridRange destination (not the bare CellAddress local), or overload resolution
            // silently picks the OTHER public CreateInternalPasteCommand overload (the CellAddress-
            // destination one a few lines up, which just forwards to this one with
            // mergeConditionalFormats defaulted back to false) -- discarding mergeConditionalFormats:
            // true below and re-introducing the exact clear-vs-merge bug this fix exists to prevent,
            // just for the "All merging conditional formats" NON-tiled path instead.
            return CreateInternalPasteCommand(
                workbook,
                targetSheetId,
                sourceRange,
                sourceCells,
                new GridRange(destination, destination),
                mode,
                options with { ContentKind = PasteSpecialContentKind.Default },
                sourceAreas,
                mergeConditionalFormats: true,
                sourceSheetOverride: sourceSheetOverride,
                sourceWorkbookOverride: sourceWorkbookOverride,
                sourceValidationsOverride: sourceValidationsOverride, sourceSheetNameOverride: sourceSheetNameOverride);
        }

        // Special and Formats pastes combine source styles with destination styles directly.
        // Their StyleIds belong to the copied workbook, so resolve them before any merge.
        if (styleSourceWorkbook is not null && !ReferenceEquals(styleSourceWorkbook, workbook) &&
            (options.Transpose || options.SkipBlanks || options.Operation != PasteSpecialOperation.None ||
             options.ContentKind != PasteSpecialContentKind.Default || mode == PasteCellsMode.Formats))
        {
            sourceCells = TranslateSourceStyles(workbook, styleSourceWorkbook, sourceCells);
            styleSourceWorkbook = null;
        }

        if (options.Transpose ||
            options.Operation != PasteSpecialOperation.None ||
            options.SkipBlanks ||
            options.ContentKind != PasteSpecialContentKind.Default)
        {
            // Paste Special "Formats" mode always ignores Operation (like Comments/Validation/
            // ColumnWidths modes below), the same way it ignores it in the tiled branch and the
            // plain-options branch further down -- Formats+Add must copy formatting only, never
            // silently combine values with no format applied (R30-clipboard-paste-special-ops-1).
            if (mode == PasteCellsMode.Formats)
            {
                var specialFormatsCommand = new PasteFormatsCommand(
                    targetSheetId,
                    sourceCells
                        .Where(c => !options.SkipBlanks || !IsBlank(c.Cell))
                        .Select(c => (
                            options.Transpose
                                ? PasteCommandCellFactory.TransposeDestination(sourceRange, c.Source, targetSheetId, destination)
                                : PasteCommandCellFactory.Shift(
                                    c.Source,
                                    targetSheetId,
                                    (int)destination.Row - (int)sourceRange.Start.Row,
                                    (int)destination.Col - (int)sourceRange.Start.Col),
                            c.Cell.StyleId))
                        .ToList());

                var extras = new List<IWorkbookCommand> { specialFormatsCommand };
                var footprint = PastePlacementPolicy.GetDestinationRange(sourceRange, destination, options.Transpose);
                if (hasConditionalSource)
                    extras.Add(new PasteConditionalFormatsCommand(targetSheetId, sourceRange, footprint, options.Transpose, sourceAreas: sourceAreas, includedSourceRanges: includedSourceRanges, sourceRules: conditionalSourceSnapshot));
                if (options.Operation == PasteSpecialOperation.None &&
                    mergedSourceRegions?.Any(region => region.Overlaps(sourceRange)) == true)
                    extras.Add(new PasteMergedRegionsCommand(targetSheetId, sourceRange, destination, options.Transpose, mergedSourceSnapshot));
                return extras.Count == 1 ? specialFormatsCommand : new CompositeWorkbookCommand("Paste Special", extras);
            }

            var specialCells = new List<(CellAddress Source, Cell Cell)>(sourceCells.Count);
            List<(CellAddress Address, StyleId StyleId)>? operationFormatEdits = null;
            var combineOperationFormulas = false;
            foreach (var (source, sourceCell) in sourceCells)
            {
                if (options.SkipBlanks && IsBlank(sourceCell))
                    continue;

                // Excel skips error results in a Values + arithmetic paste. An All paste
                // can instead retain the source formula, including one that evaluates to an error.
                if (options.Operation != PasteSpecialOperation.None && mode == PasteCellsMode.Values && sourceCell.Value is ErrorValue)
                    continue;

                Cell pastedCell;
                if (options.Operation != PasteSpecialOperation.None)
                {
                    pastedCell = Cell.FromValue(sourceCell.Value);
                    // Preserve whether the source cell had a formula. PasteSpecialCellsCommand's own
                    // Skip-Blanks check (BuildDestinationCells) re-applies IsBlank to THIS collapsed
                    // cell; if we dropped FormulaText here, a formula that currently evaluates to
                    // blank/0 (FormulaText non-null, Value=BlankValue) would look truly-empty
                    // downstream and get skipped a second time, silently leaving the destination
                    // unchanged instead of applying the operation with the computed value treated as
                    // 0 (R20-paste-special-operations-2). Excel's Skip Blanks only skips a source cell
                    // with no content at all, not a formula whose result happens to be blank.
                    pastedCell.FormulaText = sourceCell.FormulaText;
                    if (options.ContentKind == PasteSpecialContentKind.ValuesAndNumberFormats)
                        pastedCell.StyleId = sourceCell.StyleId;

                    // Excel keeps the operation live when a source formula is involved
                    // (=dest+(source), source references shifted like an ordinary paste): hand the
                    // command the shifted source formula and let it combine (see
                    // PasteSpecialCellsCommand.BuildCombinedFormula). Values-only pastes keep
                    // collapsing the source to its value.
                    if (mode != PasteCellsMode.Values && sourceCell.FormulaText is not null)
                    {
                        var combineDestination = options.Transpose
                            ? PasteCommandCellFactory.TransposeDestination(sourceRange, source, targetSheetId, destination)
                            : PasteCommandCellFactory.Shift(
                                source,
                                targetSheetId,
                                (int)destination.Row - (int)sourceRange.Start.Row,
                                (int)destination.Col - (int)sourceRange.Start.Col);
                        RewriteOperation combineOp = options.Transpose
                            ? new PasteTransposeOp(sourceRange.Start.Row, sourceRange.Start.Col, destination.Row, destination.Col) { SourceEndRow = sourceRange.End.Row, SourceEndCol = sourceRange.End.Col }
                            : new PasteOffsetOp(
                                (int)combineDestination.Row - (int)source.Row,
                                (int)combineDestination.Col - (int)source.Col);
                        pastedCell.FormulaText = FormulaRewriter.Rewrite(sourceCell.FormulaText, combineOp, activeSheetName) ?? sourceCell.FormulaText;
                        combineOperationFormulas = true;
                    }

                    // "All except borders"/"Values and source formatting"/"Formulas and number
                    // formats" have a dedicated BuildPastedCell branch that inherits source
                    // formatting during a plain paste; PasteSpecialCellsCommand's arithmetic
                    // Operation handling only special-cases ValuesAndNumberFormats, so those other
                    // kinds silently kept no formatting at all once an Operation was picked. Queue a
                    // follow-up format edit here -- mirroring BuildPastedCell's per-kind formatting --
                    // for the destination cells the operation actually touches (R26-paste-special-
                    // operation-deep-3). "All using Source theme" is NOT one of these: it has no
                    // dedicated BuildPastedCell branch and falls through to the same generic path as
                    // Default, so it must be excluded here too, matching Default
                    // (R100-paste-special-all-using-theme-operation-1).
                    var operationDestination = options.Transpose
                        ? PasteCommandCellFactory.TransposeDestination(sourceRange, source, targetSheetId, destination)
                        : PasteCommandCellFactory.Shift(
                            source,
                            targetSheetId,
                            (int)destination.Row - (int)sourceRange.Start.Row,
                            (int)destination.Col - (int)sourceRange.Start.Col);
                    if (TryComputeOperationFormatEdit(
                            workbook,
                            targetSheet,
                            options.ContentKind,
                            options.Operation,
                            sourceCell,
                            operationDestination,
                            out var operationStyleId,
                            mode))
                    {
                        (operationFormatEdits ??= []).Add((operationDestination, operationStyleId));
                    }
                }
                else
                {
                    var destinationAddress = options.Transpose
                        ? PasteCommandCellFactory.TransposeDestination(sourceRange, source, targetSheetId, destination)
                        : PasteCommandCellFactory.Shift(
                            source,
                            targetSheetId,
                            (int)destination.Row - (int)sourceRange.Start.Row,
                            (int)destination.Col - (int)sourceRange.Start.Col);
                    var destinationStyle = PasteCommandCellFactory.GetDestinationStyle(targetSheet, destinationAddress);
                    var pastedRowDelta = (int)destinationAddress.Row - (int)source.Row;
                    var pastedColDelta = (int)destinationAddress.Col - (int)source.Col;
                    // Transpose swaps each relative reference's own (row,col) offset from the copied
                    // block's anchor onto the destination block's anchor -- it is NOT the uniform
                    // per-cell translation PasteOffsetOp applies (which would just shift every
                    // reference by this host cell's own delta, producing garbage references for
                    // anything other than a self-reference) (R56-commands-paste-special-5-1).
                    RewriteOperation pastedPasteOp = options.Transpose
                        ? new PasteTransposeOp(sourceRange.Start.Row, sourceRange.Start.Col, destination.Row, destination.Col) { SourceEndRow = sourceRange.End.Row, SourceEndCol = sourceRange.End.Col }
                        : new PasteOffsetOp(pastedRowDelta, pastedColDelta);
                    pastedCell = PasteCommandCellFactory.BuildPastedCell(
                        workbook,
                        sourceCell,
                        mode,
                        options.ContentKind,
                        pastedPasteOp,
                        activeSheetName,
                        pastedRowDelta,
                        pastedColDelta,
                        destinationStyle);
                }

                specialCells.Add((source, pastedCell));
            }

            // Only a mode==All paste ("Paste Special > All"/"All except borders"/etc.) carries the
            // source's rich-text runs, hyperlinks, and merged regions -- a Values-only or
            // Formulas-only paste (mode==Values/Formulas) must strip them just like it strips the
            // source's cell style, matching the identical mode gate the non-special paste path below
            // already applies (ContentKindCarriesRichTextRuns callsite for the plain/no-options case)
            // (R26-paste-special-operation-deep-1).
            var specialCarriesFormatting = mode == PasteCellsMode.All && options.Operation == PasteSpecialOperation.None && ContentKindCarriesRichTextRuns(options.ContentKind);
            var specialRichTextRuns = specialCarriesFormatting ? richContentSourceSheet?.RichTextRuns : null;
            var specialHyperlinks = specialCarriesFormatting ? richContentSourceSheet?.Hyperlinks : null;
            var specialHyperlinkMetadata = specialCarriesFormatting ? richContentSourceSheet?.HyperlinkMetadata : null;
            var specialPhoneticGuides = specialCarriesFormatting ? richContentSourceSheet?.CellPhoneticGuides : null;
            // Excel (COM-verified): Paste Special > All with an arithmetic operation carries the
            // source's hyperlink and conditional format (superseding the destination's) just like it
            // carries the number format and fill; only the cell VALUE is combined.
            var carriesOperationCompanions = mode == PasteCellsMode.All &&
                options.Operation != PasteSpecialOperation.None &&
                ContentKindCarriesRichTextRuns(options.ContentKind);

            var pasteSpecialCommand = new PasteSpecialCellsCommand(
                targetSheetId,
                sourceRange,
                specialCells,
                destination,
                options.Operation != PasteSpecialOperation.None
                    ? options with { CombineFormulas = true, CombineSourceFormulas = combineOperationFormulas }
                    : options,
                specialRichTextRuns,
                specialHyperlinks,
                specialHyperlinkMetadata,
                specialPhoneticGuides)
            {
                RequiresFormatCellsPermission = mode == PasteCellsMode.All && options.Operation == PasteSpecialOperation.None,
                OperationHyperlinks = carriesOperationCompanions ? richContentSourceSheet?.Hyperlinks : null,
                OperationHyperlinkMetadata = carriesOperationCompanions ? richContentSourceSheet?.HyperlinkMetadata : null,
            };

            var specialExtraCommands = new List<IWorkbookCommand>();
            if (specialCarriesFormatting && mergedSourceRegions?.Any(region => region.Overlaps(sourceRange)) == true)
                specialExtraCommands.Add(new PasteMergedRegionsCommand(targetSheetId, sourceRange, destination, options.Transpose, mergedSourceSnapshot));
            if (operationFormatEdits is { Count: > 0 })
                specialExtraCommands.Add(new PasteFormatsCommand(targetSheetId, operationFormatEdits));

            // R96-paste-special-floating-objects: a Paste Special (mode All + Transpose/SkipBlanks/a
            // non-Default ContentKind) with a single-cell destination must carry comments and any
            // anchored picture/shape/textbox/chart exactly like a plain Ctrl+V and the tiled-destination
            // branch already do -- Skip Blanks/Transpose only change how the cell grid is filled, not
            // whether comments or floating objects travel with the paste (real Excel ground truth).
            // Previously this branch only ever emitted PasteMergedRegionsCommand/PasteFormatsCommand,
            // silently dropping comments and floating objects whenever any Paste Special option was set.
            if (specialCarriesFormatting)
            {
                var specialFootprint = new GridRange(
                    destination,
                    new CellAddress(targetSheetId, destination.Row + pasteRows - 1, destination.Col + pasteCols - 1));

                // R107-paste-conditional-formats-1: a Paste Special content kind that already carries
                // full formatting (Default/AllUsingSourceTheme/AllExceptBorders/ValuesAndSourceFormatting)
                // must carry the source's conditional-format rules along exactly like it already carries
                // merged regions/comments/pictures/shapes/textboxes/charts just below -- matching real
                // Excel, which brings a cell's CF rule along on any ordinary formatting-carrying paste,
                // not only the dedicated "All merging conditional formats" content kind (which reaches
                // this method's ContentKind==AllMergingConditionalFormats branch above and returns before
                // ever reaching here, so this cannot double-add).
                //
                // R108-commands-paste-conditional-formats-clear-1: an ordinary formatting-carrying
                // paste must SUPERSEDE (clear/shrink) any pre-existing destination CF rule the paste
                // footprint overlaps, matching real Excel and the sibling data-validation carry just
                // below -- PasteConditionalFormatsCommand's merge:false default handles this. The one
                // exception is when this call is itself the recursive continuation of the dedicated
                // "All merging conditional formats" action (mergeConditionalFormats:true, set only by
                // the ContentKind==AllMergingConditionalFormats branch above), which must keep adding
                // alongside existing destination rules instead of superseding them.
                if (hasConditionalSource)
                {
                    specialExtraCommands.Add(new PasteConditionalFormatsCommand(
                        targetSheetId, sourceRange, specialFootprint, options.Transpose, merge: mergeConditionalFormats, sourceAreas: sourceAreas, includedSourceRanges: includedSourceRanges, sourceRules: conditionalSourceSnapshot));
                }

                // R107-paste-data-validation-1: a formatting-carrying Paste Special content kind
                // must also carry the source's data-validation rule(s) along, exactly like it
                // already carries conditional-format rules just above -- matching real Excel, which
                // brings a cell's validation rule (e.g. a dropdown list) along on any ordinary
                // formatting-carrying paste, not only the dedicated "Paste Special > Validation"
                // action (PasteSpecialAction.Validation, which never reaches this factory at all --
                // it is wired directly to PasteDataValidationCommand from
                // WorkbookSession.PasteDataValidationFromClipboardAtActiveCell -- so this cannot
                // double-add).
                //
                // R137-paste-data-validation-clear-1: this must run even when the SOURCE has no
                // overlapping rule at all, not only when SourceHasOverlappingDataValidation is true.
                // PasteDataValidationCommand.Apply always clears any pre-existing destination rule
                // that overlaps the paste footprint (ClearOverlappingValidationRanges) before
                // (re)adding the source's rule(s), if any -- so gating construction on "source has a
                // rule" skipped that clear whenever the source cell had none, leaving a stale
                // destination rule in force over a value that real Excel's plain Ctrl+V would have
                // left with NO validation (matching the source). Paste Special > Values intentionally
                // does not reach this branch at all (mode gate above), so it correctly leaves the
                // destination's own validation untouched, as Excel does.
                if (hasValidationSource)
                    specialExtraCommands.Add(new PasteDataValidationCommand(targetSheetId, sourceRange, specialFootprint, options.Transpose, sourceAreas, includedSourceRanges: includedSourceRanges, sourceValidationsOverride: validationSourceRules, sourceSheetNameOverride: validationSourceName));

                if (ShouldCarryComments(richContentSourceSheet, sourceRange, targetSheet, specialFootprint))
                {
                    specialExtraCommands.AddRange(BuildCommentCarryCommands(
                        targetSheetId, sourceRange, destination, specialFootprint, options.Transpose, sourceAreas, richContentSourceSheet));
                }

                var picturesToCarry = FindPicturesAnchoredIn(sourceSheet, sourceRange, sourceAreas);
                if (picturesToCarry.Count > 0)
                    specialExtraCommands.Add(new PastePicturesCommand(targetSheetId, sourceRange, destination, picturesToCarry, options.Transpose));

                var shapesToCarry = FindShapesAnchoredIn(sourceSheet, sourceRange, sourceAreas);
                if (shapesToCarry.Count > 0)
                    specialExtraCommands.Add(new PasteShapesCommand(targetSheetId, sourceRange, destination, shapesToCarry, options.Transpose));

                var textBoxesToCarry = FindTextBoxesAnchoredIn(sourceSheet, sourceRange, sourceAreas);
                if (textBoxesToCarry.Count > 0)
                    specialExtraCommands.Add(new PasteTextBoxesCommand(targetSheetId, sourceRange, destination, textBoxesToCarry, options.Transpose));

                var chartsToCarry = FindChartsAnchoredIn(sourceSheet, sourceRange, sourceAreas);
                if (chartsToCarry.Count > 0)
                {
                    specialExtraCommands.Add(new PasteChartsCommand(
                        sourceRange.Start.Sheet, targetSheetId, sourceRange, destination, chartsToCarry, options.Transpose));
                }
            }

            else if (mode == PasteCellsMode.All &&
                     options.Operation != PasteSpecialOperation.None &&
                     hasValidationSource &&
                     ContentKindCarriesRichTextRuns(options.ContentKind))
            {
                // Excel (COM-verified): Paste Special > All with an arithmetic operation (Add/Subtract/
                // Multiply/Divide) still brings the source's comment and data-validation rule along,
                // exactly like the same paste without an operation -- only the cell VALUE is combined.
                // Same carry (and same clear-then-add semantics for the destination footprint) as the
                // formatting-carrying branch above.
                var operationFootprint = new GridRange(
                    destination,
                    new CellAddress(targetSheetId, destination.Row + pasteRows - 1, destination.Col + pasteCols - 1));
                if (hasConditionalSource)
                    specialExtraCommands.Add(new PasteConditionalFormatsCommand(
                        targetSheetId, sourceRange, operationFootprint, options.Transpose, merge: mergeConditionalFormats, sourceAreas: sourceAreas, includedSourceRanges: includedSourceRanges, sourceRules: conditionalSourceSnapshot));
                specialExtraCommands.Add(new PasteDataValidationCommand(targetSheetId, sourceRange, operationFootprint, options.Transpose, sourceAreas, includedSourceRanges: includedSourceRanges, sourceValidationsOverride: validationSourceRules, sourceSheetNameOverride: validationSourceName));
                if (ShouldCarryComments(richContentSourceSheet, sourceRange, targetSheet, operationFootprint))
                {
                    specialExtraCommands.AddRange(BuildCommentCarryCommands(
                        targetSheetId, sourceRange, destination, operationFootprint, options.Transpose, sourceAreas, richContentSourceSheet));
                }
            }

            return specialExtraCommands.Count == 0
                ? pasteSpecialCommand
                : new CompositeWorkbookCommand("Paste Special", [pasteSpecialCommand, .. specialExtraCommands]);
        }

        var rowDelta = (int)destination.Row - (int)sourceRange.Start.Row;
        var colDelta = (int)destination.Col - (int)sourceRange.Start.Col;
        var pasteOp = new PasteOffsetOp(rowDelta, colDelta);

        if (mode == PasteCellsMode.Formats)
        {
            var plainFormatsCommand = new PasteFormatsCommand(
                targetSheetId,
                sourceCells
                    .Where(c => !options.SkipBlanks || !IsBlank(c.Cell))
                    .Select(c => (PasteCommandCellFactory.Shift(c.Source, targetSheetId, rowDelta, colDelta), c.Cell.StyleId))
                    .ToList());

            var extras = new List<IWorkbookCommand> { plainFormatsCommand };
            if (hasConditionalSource)
                extras.Add(new PasteConditionalFormatsCommand(targetSheetId, sourceRange,
                    PastePlacementPolicy.GetDestinationRange(sourceRange, destination, false), false, sourceAreas: sourceAreas, sourceRules: conditionalSourceSnapshot));
            if (options.Operation == PasteSpecialOperation.None &&
                mergedSourceRegions?.Any(region => region.Overlaps(sourceRange)) == true)
                extras.Add(new PasteMergedRegionsCommand(targetSheetId, sourceRange, destination, options.Transpose, mergedSourceSnapshot));
            return extras.Count == 1 ? plainFormatsCommand : new CompositeWorkbookCommand("Paste", extras);
        }

        var edits = new List<(CellAddress Address, Cell Cell)>(sourceCells.Count);
        var carriesFormatting = mode == PasteCellsMode.All && ContentKindCarriesRichTextRuns(options.ContentKind);
        Dictionary<CellAddress, IReadOnlyList<CellTextRun>>? richTextRuns = carriesFormatting ? [] : null;
        Dictionary<CellAddress, string>? hyperlinks = carriesFormatting ? [] : null;
        Dictionary<CellAddress, HyperlinkMetadata>? hyperlinkMetadata = carriesFormatting ? [] : null;
        // freex-cell-styles-F1: same carriesFormatting/mode==All gate as richTextRuns above -- this
        // branch's pastedCell.StyleId (set by BuildAllCell inside BuildPastedCell just below, since
        // options.ContentKind is always Default here) is the source cell's RAW StyleId, an index
        // into styleSourceWorkbook's (not `workbook`'s) style table whenever they differ. Populated
        // only when styleSourceWorkbook is known (a cross-window paste); PasteCellsCommand uses it
        // to re-register the real style content into the destination workbook instead of trusting
        // the raw index. Null for the ordinary same-window case, where workbook IS already the
        // source workbook and the untranslated StyleId is already correct.
        Dictionary<CellAddress, CellStyle>? sourceStyles = carriesFormatting && styleSourceWorkbook is not null ? [] : null;
        foreach (var (source, sourceCell) in sourceCells)
        {
            if (options.SkipBlanks && IsBlank(sourceCell))
                continue;

            var destinationAddress = PasteCommandCellFactory.Shift(source, targetSheetId, rowDelta, colDelta);
            var destinationStyle = PasteCommandCellFactory.GetDestinationStyle(targetSheet, destinationAddress);
            var pastedCell = PasteCommandCellFactory.BuildPastedCell(
                workbook,
                sourceCell,
                mode,
                options.ContentKind,
                pasteOp,
                activeSheetName,
                rowDelta,
                colDelta,
                destinationStyle);
            edits.Add((destinationAddress, pastedCell));

            if (sourceStyles is not null)
                sourceStyles[destinationAddress] = styleSourceWorkbook!.GetStyle(sourceCell.StyleId);

            if (richTextRuns is not null &&
                richContentSourceSheet is not null &&
                richContentSourceSheet.RichTextRuns.TryGetValue(source, out var sourceRuns))
            {
                richTextRuns[destinationAddress] = sourceRuns;
            }

            if (hyperlinks is not null &&
                richContentSourceSheet is not null &&
                richContentSourceSheet.Hyperlinks.TryGetValue(source, out var sourceHyperlink))
            {
                hyperlinks[destinationAddress] = sourceHyperlink;
            }

            if (hyperlinkMetadata is not null &&
                richContentSourceSheet is not null &&
                richContentSourceSheet.HyperlinkMetadata.TryGetValue(source, out var sourceHyperlinkMetadata))
            {
                hyperlinkMetadata[destinationAddress] = sourceHyperlinkMetadata;
            }
        }

        if (mode != PasteCellsMode.All)
            return new EditCellsCommand(targetSheetId, edits);

        var pasteAllCommand = new PasteCellsCommand(targetSheetId, edits, richTextRuns, hyperlinks, hyperlinkMetadata, sourceStyles: sourceStyles);
        var pasteFootprint = new GridRange(
            destination,
            new CellAddress(targetSheetId, destination.Row + pasteRows - 1, destination.Col + pasteCols - 1));
        var extraCommands = new List<IWorkbookCommand>(2);
        if (mergedSourceRegions?.Any(region => region.Overlaps(sourceRange)) == true)
            extraCommands.Add(new PasteMergedRegionsCommand(targetSheetId, sourceRange, destination, transpose: false, sourceRegions: mergedSourceSnapshot));
        if (carriesFormatting && ShouldCarryComments(richContentSourceSheet, sourceRange, targetSheet, pasteFootprint))
            extraCommands.AddRange(BuildCommentCarryCommands(targetSheetId, sourceRange, destination, pasteFootprint, transpose: false, sourceAreas, richContentSourceSheet));
        // R91-io-clipboard-image-formats-5-2: a plain Ctrl+V (mode All, no Paste Special options)
        // must bring along any picture anchored inside the copied range, exactly as it brings along
        // the cell values/formats themselves -- matching real Excel.
        // R92-cmd-paste-floating-objects: generalized to every anchored-object kind Excel carries
        // this way, not just pictures -- a Chart, DrawingShape (incl. WordArt), or TextBox anchored
        // inside the copied range must travel with the paste exactly like a Picture does.
        if (carriesFormatting)
        {
            // R107-paste-conditional-formats-1: a plain Ctrl+V (mode All, no Paste Special options)
            // must bring along the source's conditional-format rules exactly as it brings along the
            // merged regions/comments/pictures/shapes/textboxes/charts around it -- see the identical
            // comment on the specialCarriesFormatting branch above for why this can never double-add
            // with the dedicated AllMergingConditionalFormats branch.
            //
            // R108-commands-paste-conditional-formats-clear-1: supersede (merge:false, the default)
            // any pre-existing overlapping destination CF rule for an ordinary plain paste, except
            // when this call is the recursive continuation of the dedicated "All merging conditional
            // formats" action (mergeConditionalFormats:true) -- see the identical reasoning on the
            // specialCarriesFormatting branch above.
            if (hasConditionalSource)
            {
                extraCommands.Add(new PasteConditionalFormatsCommand(
                    targetSheetId, sourceRange, destination, transpose: false, merge: mergeConditionalFormats, sourceAreas: sourceAreas, sourceRules: conditionalSourceSnapshot));
            }

            // R107-paste-data-validation-1: a plain Ctrl+V (mode All, no Paste Special options)
            // must bring along the source's data-validation rule(s) exactly as it brings along the
            // conditional-format rules/merged regions/comments/pictures/shapes/textboxes/charts
            // around it -- see the identical comment on the specialCarriesFormatting branch above
            // for why this can never double-add with the dedicated Paste Special > Validation
            // action.
            //
            // R137-paste-data-validation-clear-1: see the identical comment on the
            // specialCarriesFormatting branch above -- this must construct the command even when
            // the source has NO overlapping validation, so a plain Ctrl+V correctly clears a
            // pre-existing destination rule instead of leaving it silently in force over the pasted
            // value (matching real Excel, which carries the source's validation state -- including
            // "none" -- on an ordinary paste).
            if (hasValidationSource)
                extraCommands.Add(new PasteDataValidationCommand(targetSheetId, sourceRange, destination, transpose: false, sourceAreas, validationSourceRules, validationSourceName));

            var picturesToCarry = FindPicturesAnchoredIn(sourceSheet, sourceRange, sourceAreas);
            if (picturesToCarry.Count > 0)
                extraCommands.Add(new PastePicturesCommand(targetSheetId, sourceRange, destination, picturesToCarry, transpose: false));

            var shapesToCarry = FindShapesAnchoredIn(sourceSheet, sourceRange, sourceAreas);
            if (shapesToCarry.Count > 0)
                extraCommands.Add(new PasteShapesCommand(targetSheetId, sourceRange, destination, shapesToCarry, transpose: false));

            var textBoxesToCarry = FindTextBoxesAnchoredIn(sourceSheet, sourceRange, sourceAreas);
            if (textBoxesToCarry.Count > 0)
                extraCommands.Add(new PasteTextBoxesCommand(targetSheetId, sourceRange, destination, textBoxesToCarry, transpose: false));

            var chartsToCarry = FindChartsAnchoredIn(sourceSheet, sourceRange, sourceAreas);
            if (chartsToCarry.Count > 0)
            {
                extraCommands.Add(new PasteChartsCommand(
                    sourceRange.Start.Sheet, targetSheetId, sourceRange, destination, chartsToCarry, transpose: false));
            }
        }

        return extraCommands.Count == 0
            ? pasteAllCommand
            : new CompositeWorkbookCommand("Paste", [pasteAllCommand, .. extraCommands]);
    }

    private static IReadOnlyList<GridRange> BuildNonBlankSourceRanges(
        IReadOnlyList<(CellAddress Source, Cell Cell)> cells, IReadOnlyList<GridRange>? areas)
    {
        // Combine adjacent cells into rectangles so large solid selections retain compact rules.
        var runs = new List<GridRange>();
        foreach (var address in cells.Where(c => !IsBlank(c.Cell) &&
                     (areas is not { Count: > 1 } || areas.Any(area => area.Contains(c.Source))))
                 .Select(c => c.Source).Distinct().OrderBy(a => a.Row).ThenBy(a => a.Col))
        {
            if (runs.Count > 0 && runs[^1].End.Sheet == address.Sheet &&
                runs[^1].End.Row == address.Row && runs[^1].End.Col + 1 == address.Col)
                runs[^1] = new GridRange(runs[^1].Start, address);
            else
                runs.Add(new GridRange(address, address));
        }

        var rectangles = new List<GridRange>();
        var lastByColumns = new Dictionary<(SheetId Sheet, uint First, uint Last), int>();
        foreach (var run in runs)
        {
            var key = (run.Start.Sheet, run.Start.Col, run.End.Col);
            if (lastByColumns.TryGetValue(key, out var index) && rectangles[index].End.Row + 1 == run.Start.Row)
                rectangles[index] = new GridRange(rectangles[index].Start, run.End);
            else
            {
                lastByColumns[key] = rectangles.Count;
                rectangles.Add(run);
            }
        }
        return rectangles;
    }

    private static bool IsBlank(Cell cell) =>
        cell.FormulaText is null && cell.Value is BlankValue;

    /// <summary>
    /// Whether a Paste Special content kind copies full cell formatting (and therefore should
    /// also carry per-run rich-text formatting), as opposed to a "values only" / number-format-only
    /// variant that intentionally drops the source's rich-text runs.
    /// </summary>
    private static bool ContentKindCarriesRichTextRuns(PasteSpecialContentKind contentKind) => contentKind switch
    {
        PasteSpecialContentKind.Default => true,
        PasteSpecialContentKind.AllUsingSourceTheme => true,
        PasteSpecialContentKind.AllExceptBorders => true,
        PasteSpecialContentKind.ValuesAndSourceFormatting => true,
        PasteSpecialContentKind.ValuesAndNumberFormats => false,
        PasteSpecialContentKind.FormulasAndNumberFormats => false,
        PasteSpecialContentKind.AllMergingConditionalFormats => true,
        _ => false
    };

    /// <summary>
    /// Computes the destination style edit an arithmetic Paste Special "Operation" (Add/Subtract/
    /// Multiply/Divide) should carry alongside the combined value, for the content kinds whose
    /// non-Operation behavior (see <see cref="PasteCommandCellFactory.BuildPastedCell"/>) inherits
    /// source formatting. PasteSpecialCellsCommand's own Operation handling
    /// (<c>TryBuildCell</c>) only special-cases <see cref="PasteSpecialContentKind.ValuesAndNumberFormats"/>;
    /// the other content kinds here would otherwise silently collapse to plain-value-only formatting
    /// once an Operation was picked (R26-paste-special-operation-deep-3). Returns false (leaving
    /// <paramref name="styleId"/> unset) when the content kind doesn't need a format edit, or when the
    /// arithmetic itself would be a no-op (non-numeric destination, or blank combined with blank) --
    /// matching TryBuildCell's own no-op skip, which leaves the destination's value AND format
    /// entirely untouched in that case.
    ///
    /// <see cref="PasteSpecialContentKind.AllUsingSourceTheme"/> is deliberately NOT in the eligible
    /// list, even though it looks like a sibling of ValuesAndSourceFormatting: with Operation==None,
    /// BuildPastedCell has no dedicated branch for it at all -- it falls through to the exact same
    /// generic "mode==All" path (BuildAllCell) that <see cref="PasteSpecialContentKind.Default"/>
    /// uses (the theme distinction only matters cross-workbook), and Default is intentionally excluded
    /// here (see DefaultContentKind_WithOperation_StaysPlainValueOnly_NoRegression). Same-workbook
    /// "All using Source theme" + an Operation must therefore also leave the destination's own
    /// formatting untouched, matching Default, not get the wholesale source-style overwrite
    /// (R100-paste-special-all-using-theme-operation-1).
    /// </summary>
    private static bool TryComputeOperationFormatEdit(
        Workbook workbook,
        Sheet? targetSheet,
        PasteSpecialContentKind contentKind,
        PasteSpecialOperation operation,
        Cell sourceCell,
        CellAddress destinationAddress,
        out StyleId styleId,
        PasteCellsMode mode = PasteCellsMode.All)
    {
        // Excel's Paste Special "All" + an arithmetic operation still pastes the source formatting
        // (fill, font, number format, borders); verified against real Excel. "All using Source
        // theme" keeps its separate handling (R100-paste-special-all-using-theme-operation-1).
        if (contentKind is PasteSpecialContentKind.Default && mode != PasteCellsMode.All)
        {
            // Values-only / Formulas-only pastes never carry the source formatting.
            styleId = default;
            return false;
        }

        if (contentKind is not (PasteSpecialContentKind.Default
            or PasteSpecialContentKind.AllExceptBorders
            or PasteSpecialContentKind.ValuesAndSourceFormatting
            or PasteSpecialContentKind.FormulasAndNumberFormats))
        {
            styleId = default;
            return false;
        }

        // Excel (COM-verified): the arithmetic being a no-op for a cell (text destination, text source,
        // blank with blank) leaves only its VALUE alone -- the pasted formatting, hyperlink and
        // conditional format still replace the destination's, so the style edit is queued regardless.
        var destinationStyle = PasteCommandCellFactory.GetDestinationStyle(targetSheet, destinationAddress);
        styleId = contentKind switch
        {
            PasteSpecialContentKind.AllExceptBorders => MergeAllExceptBorders(workbook, sourceCell.StyleId, destinationStyle),
            PasteSpecialContentKind.FormulasAndNumberFormats => MergeNumberFormat(workbook, destinationStyle, sourceCell.StyleId),
            // ValuesAndSourceFormatting: BuildPastedCell applies the source's style wholesale (no
            // merge with the destination) when Operation is None; same here.
            _ => sourceCell.StyleId
        };
        return true;
    }

    private static StyleId MergeNumberFormat(Workbook workbook, StyleId destinationStyleId, StyleId sourceStyleId)
    {
        var style = workbook.GetStyle(destinationStyleId).Clone();
        style.NumberFormat = workbook.GetStyle(sourceStyleId).NumberFormat;
        return workbook.RegisterStyle(style);
    }

    private static IReadOnlyList<(CellAddress Source, Cell Cell)> TranslateSourceStyles(
        Workbook destination, Workbook source, IReadOnlyList<(CellAddress Source, Cell Cell)> cells)
    {
        var styles = new Dictionary<StyleId, StyleId>();
        return cells.Select(entry =>
        {
            if (!styles.TryGetValue(entry.Cell.StyleId, out var style))
            {
                style = destination.RegisterStyle(source.GetStyle(entry.Cell.StyleId));
                styles.Add(entry.Cell.StyleId, style);
            }
            var cell = entry.Cell.Clone();
            cell.StyleId = style;
            return (entry.Source, cell);
        }).ToArray();
    }

    private static StyleId MergeAllExceptBorders(Workbook workbook, StyleId sourceStyleId, StyleId destinationStyleId)
    {
        var style = workbook.GetStyle(sourceStyleId).Clone();
        var destinationStyle = workbook.GetStyle(destinationStyleId);
        style.BorderTop = destinationStyle.BorderTop;
        style.BorderRight = destinationStyle.BorderRight;
        style.BorderBottom = destinationStyle.BorderBottom;
        style.BorderLeft = destinationStyle.BorderLeft;
        style.BorderDiagonalDown = destinationStyle.BorderDiagonalDown;
        style.BorderDiagonalUp = destinationStyle.BorderDiagonalUp;
        return workbook.RegisterStyle(style);
    }

    private static IWorkbookCommand CreateTiledInternalPasteCommand(
        Workbook workbook,
        SheetId targetSheetId,
        Sheet? targetSheet,
        Sheet? sourceSheet,
        // Rich cell content and comments can use the captured source sheet. Other drawing and
        // worksheet metadata commands still resolve their source in the destination workbook.
        Sheet? richContentSourceSheet,
        string activeSheetName,
        GridRange sourceRange,
        IReadOnlyList<(CellAddress Source, Cell Cell)> sourceCells,
        CellAddress destination,
        uint targetRows,
        uint targetCols,
        PasteCellsMode mode,
        PasteSpecialOptions options,
        IReadOnlyList<GridRange>? sourceAreas,
        // freex-cell-styles-F1: mirrors richContentSourceSheet's cross-window override just above,
        // but for resolving a source cell's StyleId back to real CellStyle content instead of
        // sheet-scoped rich content. See the identical parameter on the non-tiled
        // CreateInternalPasteCommand for the full rationale.
        Workbook? styleSourceWorkbook = null,
        IReadOnlyList<DataValidation>? validationSourceRules = null, string? validationSourceName = null,
        IReadOnlyList<GridRange>? mergedSourceSnapshot = null,
        IReadOnlyList<ConditionalFormat>? conditionalSourceSnapshot = null)
    {
        // The tiled special/format paths also merge or copy styles directly, bypassing
        // PasteCellsCommand's cross-workbook style translation.
        if (styleSourceWorkbook is not null && !ReferenceEquals(styleSourceWorkbook, workbook) &&
            (options.Transpose || options.SkipBlanks || options.Operation != PasteSpecialOperation.None ||
             options.ContentKind != PasteSpecialContentKind.Default || mode == PasteCellsMode.Formats))
        {
            sourceCells = TranslateSourceStyles(workbook, styleSourceWorkbook, sourceCells);
            styleSourceWorkbook = null;
        }

        var hasConditionalSource = conditionalSourceSnapshot is not null || sourceSheet is not null;
        var sourceLookup = sourceCells.ToDictionary(c => c.Source, c => c.Cell);
        var includedSourceRanges = options.SkipBlanks ? BuildNonBlankSourceRanges(sourceCells, sourceAreas) : null;
        // An arithmetic Operation paste only combines the destination cell's numeric value (see
        // PasteSpecialCellsCommand.TryBuildCell) and must leave destination merge structure alone,
        // matching the non-tiled path's identical Operation==None gate on merged-region carry-over
        // a few lines above (R26-paste-special-operation-deep-2).
        var mergedRegionCommands = options.Operation == PasteSpecialOperation.None &&
            (mergedSourceSnapshot ?? sourceSheet?.MergedRegions)?.Any(region => region.Overlaps(sourceRange)) == true
            ? BuildTiledMergedRegionCommands(targetSheetId, sourceRange, destination, targetRows, targetCols, options.Transpose, mergedSourceSnapshot)
            : null;

        // Same Formats-always-ignores-Operation rule as the non-tiled branch above
        // (R30-clipboard-paste-special-ops-1).
        if (mode == PasteCellsMode.Formats)
        {
            var formats = new List<(CellAddress Address, StyleId StyleId)>((int)Math.Min(int.MaxValue, (long)targetRows * targetCols));
            foreach (var (sourceAddress, destinationAddress) in EnumerateTiledAddresses(
                sourceRange,
                targetSheetId,
                destination,
                targetRows,
                targetCols,
                options.Transpose))
            {
                if (!sourceLookup.TryGetValue(sourceAddress, out var sourceCell) ||
                    options.SkipBlanks && IsBlank(sourceCell))
                {
                    continue;
                }

                formats.Add((destinationAddress, sourceCell.StyleId));
            }

            var formatsCommand = new PasteFormatsCommand(targetSheetId, formats);
            var extras = new List<IWorkbookCommand> { formatsCommand };
            if (mergedRegionCommands is not null)
                extras.AddRange(mergedRegionCommands);
            if (hasConditionalSource)
                extras.Add(new PasteConditionalFormatsCommand(targetSheetId, sourceRange,
                    new GridRange(destination, new CellAddress(targetSheetId, destination.Row + targetRows - 1,
                        destination.Col + targetCols - 1)), options.Transpose, sourceAreas: sourceAreas, includedSourceRanges: includedSourceRanges, sourceRules: conditionalSourceSnapshot));
            return extras.Count == 1 ? formatsCommand : new CompositeWorkbookCommand("Paste", extras);
        }

        if (options.Operation != PasteSpecialOperation.None)
        {
            var tiledPairs = new List<(CellAddress Source, CellAddress Destination)>(
                (int)Math.Min(int.MaxValue, (long)targetRows * targetCols));
            List<(CellAddress Address, StyleId StyleId)>? operationFormatEdits = null;
            foreach (var (sourceAddress, destinationAddress) in EnumerateTiledAddresses(
                sourceRange,
                targetSheetId,
                destination,
                targetRows,
                targetCols,
                options.Transpose))
            {
                if (!sourceLookup.TryGetValue(sourceAddress, out var sourceCell))
                    continue;

                if (mode == PasteCellsMode.Values && sourceCell.Value is ErrorValue)
                    continue;

                tiledPairs.Add((sourceAddress, destinationAddress));

                // See the non-tiled path's identical R26-paste-special-operation-deep-3 handling:
                // these content kinds inherit source formatting even under a tiled arithmetic
                // Operation paste.
                if ((!options.SkipBlanks || !IsBlank(sourceCell)) &&
                    TryComputeOperationFormatEdit(
                        workbook,
                        targetSheet,
                        options.ContentKind,
                        options.Operation,
                        sourceCell,
                        destinationAddress,
                        out var operationStyleId,
                        mode))
                {
                    (operationFormatEdits ??= []).Add((destinationAddress, operationStyleId));
                }
            }

            var tiledCarriesOperationCompanions = mode == PasteCellsMode.All && ContentKindCarriesRichTextRuns(options.ContentKind);
            var specialCommand = new PasteSpecialCellsCommand(targetSheetId, sourceCells, tiledPairs,
                options with { CombineFormulas = true, CombineSourceFormulas = mode != PasteCellsMode.Values })
            {
                TiledFormulaSourceRange = sourceRange,
                TiledFormulaSheetName = activeSheetName,
                OperationHyperlinks = tiledCarriesOperationCompanions ? richContentSourceSheet?.Hyperlinks : null,
                OperationHyperlinkMetadata = tiledCarriesOperationCompanions ? richContentSourceSheet?.HyperlinkMetadata : null,
            };
            var operationExtraCommands = new List<IWorkbookCommand>();
            if (mergedRegionCommands is not null)
                operationExtraCommands.AddRange(mergedRegionCommands);
            if (operationFormatEdits is { Count: > 0 })
                operationExtraCommands.Add(new PasteFormatsCommand(targetSheetId, operationFormatEdits));
            if (tiledCarriesOperationCompanions && (hasConditionalSource || validationSourceRules is not null))
            {
                // Tiled counterpart of the non-tiled operation carry: conditional format, data
                // validation and comment of the copied block, anchored once like the plain tiled paste.
                var operationTiledFootprint = new GridRange(
                    destination,
                    new CellAddress(targetSheetId, destination.Row + targetRows - 1, destination.Col + targetCols - 1));
                if (hasConditionalSource)
                    operationExtraCommands.Add(new PasteConditionalFormatsCommand(
                        targetSheetId, sourceRange, operationTiledFootprint, options.Transpose,
                        merge: options.ContentKind == PasteSpecialContentKind.AllMergingConditionalFormats, sourceAreas: sourceAreas, includedSourceRanges: includedSourceRanges, sourceRules: conditionalSourceSnapshot));
                operationExtraCommands.Add(new PasteDataValidationCommand(targetSheetId, sourceRange, operationTiledFootprint, options.Transpose, sourceAreas, includedSourceRanges: includedSourceRanges, sourceValidationsOverride: validationSourceRules, sourceSheetNameOverride: validationSourceName));
                if (ShouldCarryComments(richContentSourceSheet, sourceRange, targetSheet, operationTiledFootprint))
                {
                    operationExtraCommands.AddRange(BuildTiledCommentCarryCommands(
                        targetSheetId, sourceRange, destination, targetRows, targetCols, operationTiledFootprint, options.Transpose, sourceAreas, richContentSourceSheet));
                }
            }

            return operationExtraCommands.Count == 0
                ? specialCommand
                : new CompositeWorkbookCommand("Paste Special", [specialCommand, .. operationExtraCommands]);
        }

        var edits = new List<(CellAddress Address, Cell Cell)>((int)Math.Min(int.MaxValue, (long)targetRows * targetCols));
        var carriesFormatting = mode == PasteCellsMode.All && ContentKindCarriesRichTextRuns(options.ContentKind);
        Dictionary<CellAddress, IReadOnlyList<CellTextRun>>? richTextRuns = carriesFormatting ? [] : null;
        Dictionary<CellAddress, string>? hyperlinks = carriesFormatting ? [] : null;
        Dictionary<CellAddress, HyperlinkMetadata>? hyperlinkMetadata = carriesFormatting ? [] : null;
        // freex-cell-styles-F1: same rationale as the identical block in the non-tiled path above.
        Dictionary<CellAddress, CellStyle>? sourceStyles = carriesFormatting && styleSourceWorkbook is not null ? [] : null;
        // A tiled transpose paste (destination an exact multiple of the transposed block's size)
        // replicates the source block once per tile; each replica tile must transpose its formulas
        // against its OWN destination-block origin, not the overall (tile-1) destination start,
        // else every replica beyond the first copies tile-1's rewritten formula verbatim (R57-meta-1).
        // Transposing swaps which source axis maps to which destination tile period.
        var transposeTileRowPeriod = options.Transpose ? sourceRange.ColCount : 0U;
        var transposeTileColPeriod = options.Transpose ? sourceRange.RowCount : 0U;
        foreach (var (sourceAddress, destinationAddress) in EnumerateTiledAddresses(
            sourceRange,
            targetSheetId,
            destination,
            targetRows,
            targetCols,
            options.Transpose))
        {
            if (!sourceLookup.TryGetValue(sourceAddress, out var sourceCell) ||
                options.SkipBlanks && IsBlank(sourceCell))
            {
                continue;
            }

            var destinationStyle = PasteCommandCellFactory.GetDestinationStyle(targetSheet, destinationAddress);
            var pastedRowDelta = (int)destinationAddress.Row - (int)sourceAddress.Row;
            var pastedColDelta = (int)destinationAddress.Col - (int)sourceAddress.Col;
            RewriteOperation pastedPasteOp = options.Transpose
                ? new PasteTransposeOp(
                    sourceRange.Start.Row,
                    sourceRange.Start.Col,
                    destination.Row + (destinationAddress.Row - destination.Row) / transposeTileRowPeriod * transposeTileRowPeriod,
                    destination.Col + (destinationAddress.Col - destination.Col) / transposeTileColPeriod * transposeTileColPeriod)
                { SourceEndRow = sourceRange.End.Row, SourceEndCol = sourceRange.End.Col }
                : new PasteOffsetOp(pastedRowDelta, pastedColDelta);
            var pastedCell = PasteCommandCellFactory.BuildPastedCell(
                workbook,
                sourceCell,
                mode,
                options.ContentKind,
                pastedPasteOp,
                activeSheetName,
                pastedRowDelta,
                pastedColDelta,
                destinationStyle);
            edits.Add((destinationAddress, pastedCell));

            if (sourceStyles is not null)
                sourceStyles[destinationAddress] = styleSourceWorkbook!.GetStyle(sourceCell.StyleId);

            if (richTextRuns is not null &&
                richContentSourceSheet is not null &&
                richContentSourceSheet.RichTextRuns.TryGetValue(sourceAddress, out var sourceRuns))
            {
                richTextRuns[destinationAddress] = sourceRuns;
            }

            if (hyperlinks is not null &&
                richContentSourceSheet is not null &&
                richContentSourceSheet.Hyperlinks.TryGetValue(sourceAddress, out var sourceHyperlink))
            {
                hyperlinks[destinationAddress] = sourceHyperlink;
            }

            if (hyperlinkMetadata is not null &&
                richContentSourceSheet is not null &&
                richContentSourceSheet.HyperlinkMetadata.TryGetValue(sourceAddress, out var sourceHyperlinkMetadata))
            {
                hyperlinkMetadata[destinationAddress] = sourceHyperlinkMetadata;
            }
        }

        IWorkbookCommand tiledCommand = mode == PasteCellsMode.All
            ? new PasteCellsCommand(targetSheetId, edits, richTextRuns, hyperlinks, hyperlinkMetadata, sourceStyles: sourceStyles)
            : new EditCellsCommand(targetSheetId, edits);

        var tiledExtraCommands = new List<IWorkbookCommand>();
        if (mergedRegionCommands is not null)
            tiledExtraCommands.AddRange(mergedRegionCommands);

        if (carriesFormatting)
        {
            var tiledFootprint = new GridRange(
                destination,
                new CellAddress(targetSheetId, destination.Row + targetRows - 1, destination.Col + targetCols - 1));

            // Carry rules across the entire tiled footprint, including clipped edge tiles.
            if (hasConditionalSource)
            {
                tiledExtraCommands.Add(new PasteConditionalFormatsCommand(
                    targetSheetId,
                    sourceRange,
                    tiledFootprint,
                    options.Transpose,
                    merge: options.ContentKind == PasteSpecialContentKind.AllMergingConditionalFormats,
                    sourceAreas: sourceAreas,
                    includedSourceRanges: includedSourceRanges, sourceRules: conditionalSourceSnapshot));
            }

            // Validation is replaced across the same footprint, including cells with no source rule.
            if (sourceSheet is not null || validationSourceRules is not null)
                tiledExtraCommands.Add(new PasteDataValidationCommand(targetSheetId, sourceRange, tiledFootprint, options.Transpose, sourceAreas, includedSourceRanges: includedSourceRanges, sourceValidationsOverride: validationSourceRules, sourceSheetNameOverride: validationSourceName));

            if (ShouldCarryComments(richContentSourceSheet, sourceRange, targetSheet, tiledFootprint))
            {
                tiledExtraCommands.AddRange(BuildTiledCommentCarryCommands(
                    targetSheetId,
                    sourceRange,
                    destination,
                    targetRows,
                    targetCols,
                    tiledFootprint,
                    options.Transpose,
                    sourceAreas, richContentSourceSheet));
            }

            // R91-io-clipboard-image-formats-5-2: tiled counterpart of the non-tiled picture carry
            // above -- a picture anchored inside the copied source range is re-created at every
            // whole repeated tile of the destination selection, mirroring how merged regions and
            // comments are already tiled just above.
            // R92-cmd-paste-floating-objects: tiled counterparts for the other anchored-object kinds,
            // mirroring the non-tiled generalization above.
            var tiledPicturesToCarry = FindPicturesAnchoredIn(sourceSheet, sourceRange, sourceAreas);
            if (tiledPicturesToCarry.Count > 0)
            {
                tiledExtraCommands.Add(new PastePicturesCommand(
                    targetSheetId,
                    sourceRange,
                    tiledFootprint,
                    tiledPicturesToCarry,
                    options.Transpose));
            }

            var tiledShapesToCarry = FindShapesAnchoredIn(sourceSheet, sourceRange, sourceAreas);
            if (tiledShapesToCarry.Count > 0)
            {
                tiledExtraCommands.Add(new PasteShapesCommand(
                    targetSheetId,
                    sourceRange,
                    tiledFootprint,
                    tiledShapesToCarry,
                    options.Transpose));
            }

            var tiledTextBoxesToCarry = FindTextBoxesAnchoredIn(sourceSheet, sourceRange, sourceAreas);
            if (tiledTextBoxesToCarry.Count > 0)
            {
                tiledExtraCommands.Add(new PasteTextBoxesCommand(
                    targetSheetId,
                    sourceRange,
                    tiledFootprint,
                    tiledTextBoxesToCarry,
                    options.Transpose));
            }

            var tiledChartsToCarry = FindChartsAnchoredIn(sourceSheet, sourceRange, sourceAreas);
            if (tiledChartsToCarry.Count > 0)
            {
                tiledExtraCommands.Add(new PasteChartsCommand(
                    sourceRange.Start.Sheet,
                    targetSheetId,
                    sourceRange,
                    tiledFootprint,
                    tiledChartsToCarry,
                    options.Transpose));
            }
        }

        return tiledExtraCommands.Count == 0
            ? tiledCommand
            : new CompositeWorkbookCommand(mode == PasteCellsMode.All ? "Paste" : "Paste Special", [tiledCommand, .. tiledExtraCommands]);
    }

    /// <summary>
    /// Builds one <see cref="PasteMergedRegionsCommand"/> per repeated tile of the source range
    /// within the tiled destination, so a merged region in the copied source is recreated at every
    /// tile offset (mirroring the non-tiled paste path's single-offset merge recreation). Each
    /// command uses the same source-range-relative mapping and destination-collision skip as the
    /// non-tiled path; only the per-tile destination anchor differs.
    ///
    /// Only whole tiles that fit entirely within the tiled destination footprint are recreated: when
    /// the destination selection is not an exact multiple of the source range's size, a trailing
    /// partial tile is skipped rather than anchoring a merge that would span past the last selected
    /// row/column (R27-merged-cells-deep-1). Excel never creates a merge that overhangs the pasted
    /// destination; the per-cell value/format tiling in <see cref="EnumerateTiledAddresses"/> is
    /// already bounded to <paramref name="targetRows"/>/<paramref name="targetCols"/> the same way.
    /// </summary>
    private static List<IWorkbookCommand> BuildTiledMergedRegionCommands(
        SheetId targetSheetId,
        GridRange sourceRange,
        CellAddress destination,
        uint targetRows,
        uint targetCols,
        bool transpose,
        IReadOnlyList<GridRange>? sourceRegions)
    {
        var rowPeriod = transpose ? sourceRange.ColCount : sourceRange.RowCount;
        var colPeriod = transpose ? sourceRange.RowCount : sourceRange.ColCount;

        var commands = new List<IWorkbookCommand>();
        for (var rowOffset = 0U; rowOffset + rowPeriod <= targetRows; rowOffset += rowPeriod)
        {
            for (var colOffset = 0U; colOffset + colPeriod <= targetCols; colOffset += colPeriod)
            {
                var tileDestination = new CellAddress(
                    targetSheetId,
                    destination.Row + rowOffset,
                    destination.Col + colOffset);
                commands.Add(new PasteMergedRegionsCommand(targetSheetId, sourceRange, tileDestination, transpose, sourceRegions));
            }
        }

        return commands;
    }

    /// <summary>
    /// Whether a plain (mode All, default-options) paste should carry legacy notes/threaded comments
    /// along with the pasted cells, matching Excel: an ordinary Ctrl+V paste brings a copied cell's
    /// comment along and overwrites/clears whatever comment previously sat at the destination, and
    /// comments are only excluded when the user explicitly invokes Paste Special without picking the
    /// dedicated "Comments" option (that path never reaches this code — see the tiled/non-tiled
    /// Paste Special branches earlier in this file).
    /// </summary>
    private static bool ShouldCarryComments(
        Sheet? sourceSheet,
        GridRange sourceRange,
        Sheet? targetSheet,
        GridRange destinationFootprint)
    {
        // Fast path: skip the per-cell range scan entirely when neither sheet has any comments at
        // all, which is the overwhelmingly common case and avoids walking a huge (e.g. full-column)
        // paste footprint just to learn there is nothing to carry or clear.
        if (HasAnyComments(sourceSheet) &&
            (sourceSheet!.Comments.Keys.Any(sourceRange.Contains) ||
             sourceSheet.ThreadedComments.Keys.Any(sourceRange.Contains)))
        {
            return true;
        }

        // Even when the source has no comments, a stale comment left over at the destination must
        // still be cleared so the destination ends up matching the source exactly, like Excel.
        return HasAnyComments(targetSheet) &&
            (targetSheet!.Comments.Keys.Any(destinationFootprint.Contains) ||
             targetSheet.ThreadedComments.Keys.Any(destinationFootprint.Contains));
    }

    private static bool HasAnyComments(Sheet? sheet) =>
        sheet is not null && (sheet.Comments.Count > 0 || sheet.ThreadedComments.Count > 0);

    /// <summary>
    /// R91-io-clipboard-image-formats-5-2: the pictures whose <see cref="PictureModel.Anchor"/>
    /// falls inside <paramref name="sourceRange"/> -- i.e. the pictures a plain Ctrl+V paste must
    /// carry along with the copied cells/formats, matching real Excel's "copy the object anchored
    /// in the selection" behavior.
    /// </summary>
    private static List<PictureModel> FindPicturesAnchoredIn(Sheet? sheet, GridRange sourceRange, IReadOnlyList<GridRange>? sourceAreas) =>
        sheet is null
            ? []
            : sheet.Pictures.Where(picture => IsCopiedAnchor(sourceRange, sourceAreas, picture.Anchor)).ToList();

    /// <summary>
    /// R92-cmd-paste-floating-objects: DrawingShape (rectangle/arrow/connector/WordArt/etc) analogue
    /// of <see cref="FindPicturesAnchoredIn"/> -- DrawingShapeModel carries the same cell-anchored
    /// <c>Anchor</c> shape as PictureModel, so the same containment check applies unchanged.
    /// </summary>
    private static List<DrawingShapeModel> FindShapesAnchoredIn(Sheet? sheet, GridRange sourceRange, IReadOnlyList<GridRange>? sourceAreas) =>
        sheet is null
            ? []
            : sheet.DrawingShapes.Where(shape => IsCopiedAnchor(sourceRange, sourceAreas, shape.Anchor)).ToList();

    /// <summary>
    /// R92-cmd-paste-floating-objects: TextBox analogue of <see cref="FindPicturesAnchoredIn"/>.
    /// </summary>
    private static List<TextBoxModel> FindTextBoxesAnchoredIn(Sheet? sheet, GridRange sourceRange, IReadOnlyList<GridRange>? sourceAreas) =>
        sheet is null
            ? []
            : sheet.TextBoxes.Where(textBox => IsCopiedAnchor(sourceRange, sourceAreas, textBox.Anchor)).ToList();

    /// <summary>
    /// R92-cmd-paste-floating-objects: Chart analogue of <see cref="FindPicturesAnchoredIn"/>. Unlike
    /// Picture/DrawingShape/TextBox, ChartModel has no cell-anchored <c>Anchor</c> -- its position is
    /// an absolute pixel Left/Top on the sheet's drawing canvas -- so containment is decided via
    /// <see cref="PasteChartsCommand.IsAnchoredIn"/>'s pixel bounding-box check instead of
    /// <c>GridRange.Contains</c>.
    /// </summary>
    private static List<ChartModel> FindChartsAnchoredIn(Sheet? sheet, GridRange sourceRange, IReadOnlyList<GridRange>? sourceAreas) =>
        sheet is null
            ? []
            : sheet.Charts.Where(chart => PasteChartsCommand.IsAnchoredIn(sheet, chart, sourceRange) &&
                (sourceAreas is null || sourceAreas.Any(area => PasteChartsCommand.IsAnchoredIn(sheet, chart, area)))).ToList();

    private static bool IsCopiedAnchor(GridRange sourceRange, IReadOnlyList<GridRange>? sourceAreas, CellAddress anchor) =>
        sourceRange.Contains(anchor) && (sourceAreas is null || sourceAreas.Any(area => area.Contains(anchor)));

    /// <summary>
    /// Builds the command pair that makes a plain paste's destination comment/note state exactly
    /// mirror the source: first clear every legacy note/threaded comment in the pasted footprint,
    /// then re-apply the source's comments at their mapped destinations. Clearing first (rather than
    /// only overwriting cells that have a source comment) is what makes a destination cell's stale
    /// comment disappear when the corresponding source cell has none, matching Excel's default paste.
    /// </summary>
    private static IEnumerable<IWorkbookCommand> BuildCommentCarryCommands(
        SheetId targetSheetId,
        GridRange sourceRange,
        CellAddress destination,
        GridRange destinationFootprint,
        bool transpose,
        IReadOnlyList<GridRange>? sourceAreas = null,
        Sheet? sourceSheetOverride = null)
    {
        yield return new ClearCommentsCommand(targetSheetId, destinationFootprint);
        yield return new PasteCommentsCommand(targetSheetId, sourceRange, destination, transpose, sourceAreas, sourceSheetOverride);
    }

    /// <summary>
    /// Tiled-paste counterpart of <see cref="BuildCommentCarryCommands"/>: clears the whole tiled
    /// destination footprint once, then recreates the source's comments at every repeated tile
    /// offset (mirroring <see cref="BuildTiledMergedRegionCommands"/>'s per-tile recreation).
    /// </summary>
    private static IEnumerable<IWorkbookCommand> BuildTiledCommentCarryCommands(
        SheetId targetSheetId,
        GridRange sourceRange,
        CellAddress destination,
        uint targetRows,
        uint targetCols,
        GridRange destinationFootprint,
        bool transpose,
        IReadOnlyList<GridRange>? sourceAreas = null,
        Sheet? sourceSheetOverride = null)
    {
        yield return new ClearCommentsCommand(targetSheetId, destinationFootprint);

        var snapshot = sourceSheetOverride is { } source
            ? new PasteCommentSourceSnapshot(source, sourceRange, sourceAreas)
            : null;
        var rowPeriod = transpose ? sourceRange.ColCount : sourceRange.RowCount;
        var colPeriod = transpose ? sourceRange.RowCount : sourceRange.ColCount;
        for (var rowOffset = 0U; rowOffset < targetRows; rowOffset += rowPeriod)
        {
            for (var colOffset = 0U; colOffset < targetCols; colOffset += colPeriod)
            {
                var tileDestination = new CellAddress(
                    targetSheetId,
                    destination.Row + rowOffset,
                    destination.Col + colOffset);
                yield return new PasteCommentsCommand(targetSheetId, sourceRange, tileDestination, transpose, sourceAreas, sourceSheetOverride, snapshot);
            }
        }
    }

    private static IEnumerable<(CellAddress Source, CellAddress Destination)> EnumerateTiledAddresses(
        GridRange sourceRange,
        SheetId targetSheetId,
        CellAddress destination,
        uint targetRows,
        uint targetCols,
        bool transpose)
    {
        for (var rowOffset = 0U; rowOffset < targetRows; rowOffset++)
        {
            for (var colOffset = 0U; colOffset < targetCols; colOffset++)
            {
                var sourceRowOffset = transpose
                    ? colOffset % sourceRange.RowCount
                    : rowOffset % sourceRange.RowCount;
                var sourceColOffset = transpose
                    ? rowOffset % sourceRange.ColCount
                    : colOffset % sourceRange.ColCount;
                var sourceAddress = new CellAddress(
                    sourceRange.Start.Sheet,
                    sourceRange.Start.Row + sourceRowOffset,
                    sourceRange.Start.Col + sourceColOffset);
                var destinationAddress = new CellAddress(
                    targetSheetId,
                    destination.Row + rowOffset,
                    destination.Col + colOffset);

                yield return (sourceAddress, destinationAddress);
            }
        }
    }

    // Matches a number whose comma grouping is correct: each group to the left of the decimal (or
    // end) is exactly 3 digits, except the first group which may be 1-3 digits. Optional leading
    // sign, optional leading/trailing currency symbol, optional decimal fraction, and optional
    // wrapping parentheses (Excel/accounting negative, e.g. "(1,234.56)"). Based on
    // ExcelTextNumberParser.ValidGroupingRegex (the formula engine's established Excel-parity
    // text-to-number grouping check), extended with parenthesis support so a thousands-grouped
    // accounting negative round-trips correctly instead of being rejected as malformed grouping.
    // Examples that pass: 1,234  $1,234.50  -1,234,567  1,234,567.5  (1,234.56)
    // Examples that fail: 1,2  12,34  1,2345  1,234,5
    private static readonly System.Text.RegularExpressions.Regex ValidGroupingRegex = new(
        @"^\(?[+-]?\$?\d{1,3}(,\d{3})*(\.\d*)?\$?[+-]?\)?$",
        System.Text.RegularExpressions.RegexOptions.None);

    private static readonly System.Globalization.CultureInfo UsCulture =
        System.Globalization.CultureInfo.GetCultureInfo("en-US");

    // Mirrors CellEntryParser.CreateCell's formula recognition (a leading '=' makes a typed value a
    // live formula) for the external-clipboard paste path. Core.Commands cannot reference
    // FreeX.App.Services (App.Services depends on Core.Commands, not the reverse), so this
    // replicates the same rule directly rather than sharing the implementation. Excel's
    // leading-apostrophe text escape takes priority, exactly as it does in ParseClipboardValue
    // above -- pasting "'=1+1" keeps the literal text "=1+1", never a formula.
    internal static bool TryGetPasteFormula(string text, out string formula)
    {
        formula = "";
        if (text.StartsWith('\'') || !text.StartsWith("=", StringComparison.Ordinal))
            return false;

        formula = text[1..];
        return true;
    }

    // Locale-aware counterpart to the en-US-only ValidGroupingRegex/TryParseExcelPasteNumber pair
    // below: validates that <paramref name="text"/> uses <paramref name="culture"/>'s own thousands
    // grouping shape -- per culture.NumberFormat.NumberGroupSizes, not a hardcoded 3 -- before
    // allowing AllowThousands parsing, so a malformed grouping is still rejected as text rather than
    // silently misparsed -- the same Excel-parity precaution TryParseExcelPasteNumber applies for
    // en-US. Most cultures group uniformly by 3 (NumberGroupSizes = {3}), but some (e.g. en-IN/hi-IN
    // Indian numbering) group the innermost 3 digits then repeat groups of 2 further left ({3,2}),
    // e.g. "1,23,456"; validating against a fixed \d{3} per group would wrongly reject that as text.
    //
    // r152: also recognizes the culture's own leading/trailing currency symbol (e.g. "1.234,56 €"
    // for de-DE), read from culture.NumberFormat.CurrencySymbol -- the same source of truth
    // ExcelTextNumberParser.GetValidGroupingRegex already uses for the formula-text-coercion path
    // (see R151_TextNumberParserSpaceGroupingAndCurrencyTests.DeDeCulture_EuroCurrencySymbolWithSpace
    // _PlusZero_CoercesToNumber). Before this, a Euro- (or any non-'$') suffixed amount pasted with
    // Ctrl+V fell through this pass untouched (no currency-symbol allowance in either the shape
    // regex or the NumberStyles below), then failed the separate en-US-only ValidGroupingRegex pass
    // too (that pass only ever recognizes literal "$", by design -- see its own comment), and landed
    // as literal text instead of a number, even though the same text already coerces correctly via
    // "=text+0". Indian-grouping support means this can't simply delegate to
    // ExcelTextNumberParser.GetValidGroupingRegex (which assumes a fixed group size of 3
    // everywhere), so the symbol is threaded into this pass's own TryBuildCultureGroupingPattern
    // instead of growing a third from-scratch currency regex.
    private static bool TryParseCultureGroupedNumber(string text, System.Globalization.CultureInfo culture, out double number)
    {
        number = 0;
        var groupSeparator = culture.NumberFormat.NumberGroupSeparator;
        if (string.IsNullOrEmpty(groupSeparator))
            return false;

        // r151-remediation: text copied from another application groups with whatever whitespace
        // that application emitted -- an ordinary U+0020 or a plain U+00A0 -- not necessarily the
        // exact code point CultureInfo reports for the culture (U+202F for fr-FR). Without this,
        // an everyday Ctrl+V of "1 234,56" on a French machine landed as literal text instead of
        // the number. Shares ExcelTextNumberParser's normalizer rather than restating the rule.
        text = FreeX.Core.Formula.ExcelTextNumberParser.NormalizeGroupSeparatorSpaceVariants(text, groupSeparator);

        if (!text.Contains(groupSeparator, StringComparison.Ordinal))
            return false;

        var decimalSeparator = culture.NumberFormat.NumberDecimalSeparator;
        var groupPattern = System.Text.RegularExpressions.Regex.Escape(groupSeparator);
        var decimalPattern = System.Text.RegularExpressions.Regex.Escape(decimalSeparator);
        var currencyPattern = culture.NumberFormat.CurrencySymbol.Length > 0
            ? System.Text.RegularExpressions.Regex.Escape(culture.NumberFormat.CurrencySymbol)
            : "";
        if (!TryBuildCultureGroupingPattern(culture.NumberFormat.NumberGroupSizes, groupPattern, decimalPattern, currencyPattern, out var pattern))
            return false;

        var groupingRegex = new System.Text.RegularExpressions.Regex(pattern);
        if (!groupingRegex.IsMatch(text))
            return false;

        // AllowLeadingWhite/AllowTrailingWhite are needed alongside AllowCurrencySymbol even
        // though the grouping-shape regex above already anchors the whole string end to end (so
        // neither flag can admit stray whitespace this pass would otherwise reject): .NET's own
        // currency-symbol parsing only tolerates the single space between the digits and the
        // symbol (e.g. "1.234,56 €") when one of the whitespace-allow flags is present -- verified
        // directly, double.TryParse rejects that exact text with AllowCurrencySymbol alone but
        // accepts it once either whitespace flag is added.
        const System.Globalization.NumberStyles groupedStyles =
            System.Globalization.NumberStyles.AllowLeadingWhite |
            System.Globalization.NumberStyles.AllowTrailingWhite |
            System.Globalization.NumberStyles.AllowLeadingSign |
            System.Globalization.NumberStyles.AllowTrailingSign |
            System.Globalization.NumberStyles.AllowParentheses |
            System.Globalization.NumberStyles.AllowDecimalPoint |
            System.Globalization.NumberStyles.AllowThousands |
            System.Globalization.NumberStyles.AllowCurrencySymbol;

        return double.TryParse(text, groupedStyles, culture, out number) && double.IsFinite(number);
    }

    // Builds the grouping-shape regex from the culture's actual NumberGroupSizes rather than a
    // hardcoded 3. Per NumberFormatInfo.NumberGroupSizes semantics, groupSizes[0] is the size of the
    // group nearest the decimal point, each successive element is the next group leftward, and the
    // LAST element repeats indefinitely for every remaining (more significant) group -- including the
    // partial leftmost group, which may have 1..lastSize digits. E.g. en-US {3} -> every group
    // (including the one next to the decimal) repeats at size 3: "1,234,567". Indian numbering {3,2}
    // -> the group next to the decimal is fixed at size 3, then every group further left repeats at
    // size 2: "1,23,456". A group size of 0 signals "stop grouping" (rare); such cultures are not
    // supported by this shape check and fall through to the other parse paths instead.
    //
    // <paramref name="currencyPattern"/> is an already-Regex.Escape'd currency symbol (or "" for a
    // culture with none), optionally present immediately before the leading digit or immediately
    // after the trailing digit/decimal, with at most one whitespace character between the symbol
    // and the digits -- mirroring ExcelTextNumberParser.GetValidGroupingRegex's identical allowance,
    // since real-world text commonly writes e.g. "1.234,56 €" with a space before the symbol.
    private static bool TryBuildCultureGroupingPattern(
        int[] groupSizes, string groupPattern, string decimalPattern, string currencyPattern, out string pattern)
    {
        pattern = "";
        if (groupSizes.Length == 0 || Array.Exists(groupSizes, static s => s <= 0))
            return false;

        var currencyToken = currencyPattern.Length > 0 ? "(?:" + currencyPattern + @"\s?)?" : "";
        var trailingCurrencyToken = currencyPattern.Length > 0 ? "(?:" + @"\s?" + currencyPattern + ")?" : "";

        var lastSize = groupSizes[^1];
        var sb = new System.Text.StringBuilder();
        sb.Append(@"^\(?[+-]?").Append(currencyToken).Append(@"\d{1,").Append(lastSize).Append('}'); // partial leftmost group
        sb.Append('(').Append(groupPattern).Append(@"\d{").Append(lastSize).Append("})*"); // repeating groups
        // Remaining distinct sizes (nearest-decimal first) each occur exactly once, closest to the
        // decimal point last, e.g. for {3,2} this appends the fixed size-3 group next to the decimal.
        for (var i = groupSizes.Length - 2; i >= 0; i--)
        {
            sb.Append(groupPattern).Append(@"\d{").Append(groupSizes[i]).Append('}');
        }

        sb.Append('(').Append(decimalPattern).Append(@"\d*)?").Append(trailingCurrencyToken).Append(@"[+-]?\)?$");
        pattern = sb.ToString();
        return true;
    }

    // NumberStyles without AllowThousands — used for the first Excel-parity parse attempt so that
    // comma-separated inputs with bad grouping do not silently succeed.
    private const System.Globalization.NumberStyles StylesWithoutThousands =
        System.Globalization.NumberStyles.AllowLeadingSign |
        System.Globalization.NumberStyles.AllowTrailingSign |
        System.Globalization.NumberStyles.AllowParentheses |
        System.Globalization.NumberStyles.AllowDecimalPoint |
        System.Globalization.NumberStyles.AllowExponent |
        System.Globalization.NumberStyles.AllowCurrencySymbol;

    // Real Excel's hard cap on how much literal text a single cell can hold. A formula RESULT that
    // would exceed this already errors out (see BuiltInFunctions.ExceedsExcelTextLimit's #VALUE!
    // for CONCAT/TEXTJOIN/REPT/&), but pasted or typed LITERAL text had no equivalent enforcement at
    // all: an arbitrarily long external-clipboard field (or a Text("@")-formatted destination's raw
    // paste below) was accepted uncapped into a cell, producing a workbook that saves as XLSX but
    // that real Excel then truncates (or refuses to open cleanly) -- silent data loss the user
    // believes was saved intact. Real Excel's own paste behavior for an oversized field is to
    // truncate the pasted text to this limit rather than reject the whole paste, so mirror that here
    // rather than erroring the cell out.
    internal const int ExcelCellTextLimit = Free.Shared.IO.SurrogateSafeTruncation.SpreadsheetCellTextLimit;

    // r200: one implementation, in the shared tier -- this cap had three, all cutting mid-surrogate.
    internal static string TruncateToExcelCellTextLimit(string text) =>
        Free.Shared.IO.SurrogateSafeTruncation.LimitToCellText(text);

    internal static ScalarValue ParseClipboardValue(string text)
    {
        // r609: every numeric branch below caps to Excel's 15 significant digits, the same rule
        // CellEntryParser applies to typed entry. Without it the SAME characters produced a
        // different stored double depending on whether they were typed or pasted -- and the pasted
        // one was a value Excel cannot hold, so "=A1=B1" over a typed and a pasted copy of one
        // number answered FALSE. The comments on each branch already claimed to mirror typed entry.
        // Excel's text-escape convention: a leading apostrophe forces the pasted field to be kept
        // as text (apostrophe stripped), exactly like typing '123 into a cell. This must be checked
        // before any numeric/boolean coercion below.
        if (text.StartsWith('\''))
            return new TextValue(TruncateToExcelCellTextLimit(text[1..]));

        // Culture-safe plain decimal, matching the same first pass CellEntryParser uses for typed
        // entry (NumberStyles.Float against the current culture) so a user whose locale writes
        // decimals with a comma (e.g. "1,5") still gets a number both when typed and when pasted,
        // and thousands-grouped/parenthesized input isn't misread before the dedicated checks below.
        if (double.TryParse(
                text,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.CurrentCulture,
                out var cultureNumber) &&
            double.IsFinite(cultureNumber))
        {
            return new NumberValue(ExcelNumericPrecision.CapSignificantDigits(cultureNumber));
        }

        // Locale-aware thousands-grouping parse, matching CellEntryParser's NumberEntryStyles
        // (NumberStyles.Float | AllowThousands against CurrentCulture) so a pasted grouped number
        // in the user's own locale (e.g. de-DE "1.234,56" -> 1234.56, using '.' as the group
        // separator and ',' as the decimal separator) is recognized exactly like typed entry,
        // instead of falling through to the date-candidate check below (which would otherwise
        // misread de-DE's '.' grouping as its own date separator) or ending up as literal text.
        // Grouping shape is validated first (mirroring TryParseExcelPasteNumber's en-US-specific
        // ValidGroupingRegex gate below) so a malformed grouping like "1.23,4" is still rejected.
        if (TryParseCultureGroupedNumber(text, System.Globalization.CultureInfo.CurrentCulture, out var groupedCultureNumber))
        {
            return new NumberValue(ExcelNumericPrecision.CapSignificantDigits(groupedCultureNumber));
        }

        // Excel-parity coercion for the accounting/thousands/parenthesized forms Excel recognizes on
        // paste (e.g. "(1,234.56)" -> -1234.56, "1,234" -> 1234, "5-" -> -5), gated by the same
        // grouping-validation shape used elsewhere for Excel text-to-number parity so malformed
        // groupings like "1,2345" are correctly rejected as text rather than silently misparsed.
        if (TryParseExcelPasteNumber(text, out var excelNumber) && double.IsFinite(excelNumber))
        {
            return new NumberValue(ExcelNumericPrecision.CapSignificantDigits(excelNumber));
        }

        if (text.Equals("TRUE", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
        {
            return new BoolValue(text.Equals("TRUE", StringComparison.OrdinalIgnoreCase));
        }

        // Excel auto-converts a percent literal and a recognizable date literal on paste exactly as
        // it would for typed entry (see FreeX.App.Services.CellEntryParser.TryParsePercent /
        // TryParseCurrentCultureDate, which this mirrors); external clipboard paste previously had no
        // equivalent for either, so e.g. "45%" or "6/15/2026" copied from Notepad landed as literal
        // text instead of the number/date Excel would store.
        if (TryParsePastePercent(text, out var percentValue))
        {
            return new NumberValue(ExcelNumericPrecision.CapSignificantDigits(percentValue));
        }

        if (TryParsePasteDate(text, out var pasteDate))
        {
            return DateTimeValue.FromDateTime(pasteDate);
        }

        return new TextValue(TruncateToExcelCellTextLimit(text));
    }

    /// <summary>Returns true when <paramref name="text"/> would be coerced into something other than
    /// a literal <see cref="TextValue"/> by <see cref="ParseClipboardValue"/> -- i.e. every coercion
    /// branch ParseClipboardValue tries after its leading-apostrophe check (culture float, culture
    /// thousands-grouping, en-US accounting/thousands-grouping, TRUE/FALSE, percent, date). This is
    /// the single source of truth both ParseClipboardValue's own dispatch above and
    /// ClipboardSerializer.RequiresLeadingApostropheEscape build on, so the write-side "does this
    /// Text cell need a protective leading apostrophe before it hits the OS clipboard" decision can
    /// never drift from the read-side coercions that will actually run on the way back in. Before this
    /// was factored out, RequiresLeadingApostropheEscape only mirrored the first three (numeric/
    /// boolean) branches and had no knowledge of the percent/date branches added here, so a
    /// Text-formatted cell whose display text looked like "45%" or "3/4" round-tripped through the
    /// external clipboard silently coerced into a number or date.</summary>
    internal static bool WouldClipboardTextCoerceToNonTextValue(string text)
    {
        if (double.TryParse(
                text,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.CurrentCulture,
                out var cultureNumber) &&
            double.IsFinite(cultureNumber))
        {
            return true;
        }

        if (TryParseCultureGroupedNumber(text, System.Globalization.CultureInfo.CurrentCulture, out _))
            return true;

        if (TryParseExcelPasteNumber(text, out var excelNumber) && double.IsFinite(excelNumber))
            return true;

        if (text.Equals("TRUE", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (TryParsePastePercent(text, out _))
            return true;

        if (TryParsePasteDate(text, out _))
            return true;

        return false;
    }

    // Trailing '%' (e.g. "45%") -> Excel stores the underlying fraction (0.45), not the literal 45.
    private static bool TryParsePastePercent(string text, out double value)
    {
        value = default;
        if (text.Length < 2 || text[^1] != '%')
            return false;

        if (!double.TryParse(
                text[..^1],
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.CurrentCulture,
                out var number) ||
            !double.IsFinite(number))
        {
            return false;
        }

        value = number / 100d;
        return true;
    }

    // Only attempt a date parse when the text already "looks like" a date (at least two digit
    // groups, plus either a recognized date separator with 3+ groups or a letter, e.g. a month
    // name) - otherwise DateTime.TryParse is lenient enough to misread plain numbers/text (matching
    // CellEntryParser.LooksLikeDateCandidate's same reasoning for typed entry).
    private static bool TryParsePasteDate(string text, out DateTime dateTime)
    {
        dateTime = default;
        if (string.IsNullOrEmpty(System.Globalization.CultureInfo.CurrentCulture.Name) ||
            !LooksLikePasteDateCandidate(text))
        {
            return false;
        }

        return DateTime.TryParse(
                text,
                System.Globalization.CultureInfo.CurrentCulture,
                System.Globalization.DateTimeStyles.NoCurrentDateDefault,
                out dateTime) &&
            dateTime.Date != DateTime.MinValue.Date;
    }

    private static bool LooksLikePasteDateCandidate(string text)
    {
        // '/' and '-' are universally treated by Excel as date separators regardless of locale;
        // '.' only counts when it is the current culture's own actual date separator, otherwise a
        // plain decimal-looking string would be misread as a date instead of staying text.
        var cultureDateSeparator = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.DateSeparator;

        var digitGroups = 0;
        var inDigitGroup = false;
        var hasDateSeparator = false;
        var hasLetter = false;

        foreach (var c in text)
        {
            if (char.IsDigit(c))
            {
                if (!inDigitGroup)
                {
                    digitGroups++;
                    inDigitGroup = true;
                }

                continue;
            }

            inDigitGroup = false;
            hasDateSeparator |= c is '/' or '-' ||
                (cultureDateSeparator.Length == 1 && c == cultureDateSeparator[0]);
            hasLetter |= char.IsLetter(c);
        }

        if (digitGroups < 2)
        {
            return false;
        }

        // A '/'/'-'-separated candidate with just 2 digit groups (no explicit year, e.g. "3/4" or
        // "12/25") is exactly Excel's well-known M/D-with-no-year paste/typed-entry behavior --
        // Excel defaults the missing year to the current year rather than requiring one. Only a
        // bare digit-groups-only string with NO separator and no letter (e.g. a lone "3") stays text;
        // digitGroups is already guaranteed >= 2 here, so this simplifies to "has a date separator".
        return hasDateSeparator || hasLetter;
    }

    /// <summary>
    /// Parses accounting/thousands/parenthesized numeric text the way Excel does, mirroring
    /// ExcelTextNumberParser.TryParseNumericStrict's two-phase structure (try without thousands
    /// grouping first, then validate comma-grouping shape before allowing it) without that parser's
    /// date-fallback behavior, which is out of scope for typed/pasted scalar coercion here.
    /// </summary>
    private static bool TryParseExcelPasteNumber(string text, out double number)
    {
        // Fast path: no comma -> no grouping issue, parse without AllowThousands.
        if (!text.Contains(','))
            return double.TryParse(text, StylesWithoutThousands, UsCulture, out number);

        // Has commas: first try without AllowThousands (rejects commas in en-US).
        if (double.TryParse(text, StylesWithoutThousands, UsCulture, out number))
            return true;

        // Commas present and didn't parse without AllowThousands. Validate grouping shape before
        // allowing thousands parsing, so malformed groupings like "1,2345" are rejected as text.
        if (!ValidGroupingRegex.IsMatch(text))
        {
            number = 0;
            return false;
        }

        return double.TryParse(text, System.Globalization.NumberStyles.Any, UsCulture, out number);
    }
}

/// <summary>
/// Pastes external (non-FreeX) clipboard text as plain values, honoring the destination cell's
/// existing Text (@) number format the way Excel does — a cell pre-formatted as Text (the standard
/// technique for protecting zip codes/IDs from losing leading zeros, e.g. pasting "00501") keeps a
/// pasted numeric-looking field as literal text instead of being coerced to a number. The
/// destination's format is only knowable once the sheet is reachable via <see cref="ICommandContext"/>,
/// so (unlike a precomputed <see cref="EditCellsCommand"/>) the actual cell values are resolved inside
/// <see cref="Apply"/> and then handed to a real <see cref="EditCellsCommand"/>, which does the rest
/// of the edit (undo snapshot, table auto-expand, rich text/hyperlink clearing, etc.) unchanged.
/// </summary>
internal sealed class ExternalTextPasteValuesCommand : IWorkbookCommand, IAffectedCellsCommand
{
    private readonly SheetId _sheetId;
    private readonly IReadOnlyList<(CellAddress Address, string Text)> _edits;
    private readonly bool _preserveText;
    private readonly IReadOnlyList<CellAddress> _affectedCells;
    private EditCellsCommand? _inner;

    public string Label => _edits.Count == 1 ? "Edit Cell" : $"Edit {_edits.Count} Cells";

    public IReadOnlyList<CellAddress> AffectedCells => _affectedCells;

    public ExternalTextPasteValuesCommand(
        SheetId sheetId,
        IReadOnlyList<(CellAddress Address, string Text)> edits,
        bool preserveText)
    {
        _sheetId = sheetId;
        _edits = edits;
        _preserveText = preserveText;
        _affectedCells = edits.Select(e => e.Address).ToList();
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        var plainEdits = new List<(CellAddress Address, Cell NewCell)>(_edits.Count);
        foreach (var (address, text) in _edits)
        {
            Cell newCell;
            if (text.Length == 0)
            {
                // A blank field in a copied rectangular range is a genuinely blank cell, not an
                // empty text value. Excel clears the destination for ordinary paste, and counting
                // an empty string here also makes status-bar Count and XLSX serialization diverge.
                newCell = Cell.FromValue(BlankValue.Instance);
            }
            else if (_preserveText || IsDestinationTextFormatted(ctx, sheet, address))
            {
                // A destination pre-formatted as Text (or an explicit paste-as-text request) keeps
                // the pasted field as a literal string exactly as Excel does, even when it looks
                // like a formula -- so the leading-'=' formula check below is skipped entirely.
                newCell = Cell.FromValue(new TextValue(PasteCommandFactory.TruncateToExcelCellTextLimit(text)));
            }
            else if (PasteCommandFactory.TryGetPasteFormula(text, out var formula))
            {
                // Real Excel (and FreeX's own typed cell entry) treats a leading '=' in a pasted
                // plain-text/CSV/HTML field exactly like keyboard entry: the field becomes a live
                // formula, not a literal string (R39-io-external-clipboard-2-1).
                newCell = Cell.FromFormula(formula);
            }
            else
            {
                newCell = Cell.FromValue(PasteCommandFactory.ParseClipboardValue(text));
            }

            plainEdits.Add((address, newCell));
        }

        _inner = new EditCellsCommand(_sheetId, plainEdits);
        return _inner.Apply(ctx);
    }

    public void Revert(ICommandContext ctx) => _inner?.Revert(ctx);

    private static bool IsDestinationTextFormatted(ICommandContext ctx, Sheet sheet, CellAddress address)
    {
        var styleId = sheet.GetEffectiveStyleId(address.Row, address.Col);
        return ctx.Workbook.GetStyle(styleId).NumberFormat == "@";
    }
}

/// <summary>
/// Pastes external (non-FreeX) clipboard text combined with the existing destination cell via
/// Paste Special's Add/Subtract/Multiply/Divide "Operation" — the external-clipboard counterpart of
/// <see cref="PasteSpecialCellsCommand"/>'s Operation handling. Unlike a plain
/// <see cref="EditCellsCommand"/>, the pasted value cannot be precomputed when the command is built:
/// it depends on the CURRENT destination cell value, which is only available inside <see cref="Apply"/>
/// (review P46 — the WPF host's external-clipboard Paste Special fallback silently ignored Operation).
/// </summary>
internal sealed class ExternalTextPasteSpecialCommand : IWorkbookCommand, IAffectedCellsCommand
{
    private readonly SheetId _sheetId;
    private readonly IReadOnlyList<(CellAddress Address, string Text)> _edits;
    private readonly PasteSpecialOperation _operation;
    private readonly IReadOnlyList<CellAddress> _affectedCells;
    private List<(CellAddress Address, Cell? OldCell, StyleId? OldStyleOnly)>? _snapshot;

    public string Label => "Paste Special";

    public IReadOnlyList<CellAddress> AffectedCells => _affectedCells;

    public ExternalTextPasteSpecialCommand(
        SheetId sheetId,
        IReadOnlyList<(CellAddress Address, string Text)> edits,
        PasteSpecialOperation operation)
    {
        _sheetId = sheetId;
        _edits = edits;
        _operation = operation;
        _affectedCells = edits.Select(e => e.Address).ToList();
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        if (!Enum.IsDefined(_operation))
            return new CommandOutcome(false, "Paste Special operation is not supported.");

        var sheet = ctx.GetSheet(_sheetId);
        if (sheet.IsProtected)
        {
            foreach (var (address, _) in _edits)
                if (!CommandGuards.CanEditCell(ctx.Workbook, sheet, address))
                    return CommandGuards.RejectSheetProtected();
        }

        if (CommandGuards.RejectIfSplitsArray(sheet, _edits.Select(e => e.Address), allowDynamicSpillMemberWrite: true) is { } splitsArrayRejection)
            return splitsArrayRejection;
        if (CommandGuards.RejectIfWritesIntoPivot(sheet, _edits.Select(e => e.Address)) is { } pivotRejection)
            return pivotRejection;

        _snapshot = [];
        foreach (var (address, text) in _edits)
        {
            _snapshot.Add((address, sheet.GetCell(address)?.Clone(), sheet.GetStyleOnly(address.Row, address.Col)));

            // An arithmetic Operation always needs the pasted text parsed numerically -- forcing it
            // to TextValue here (as the no-Operation values-only paste does for a Text/UnicodeText
            // clipboard source) makes PasteArithmetic.ApplyOperation's TryNumber check fail for every
            // cell, silently skipping the whole paste (e.g. 10 + "5" produced no change instead of 15)
            // (R30-clipboard-paste-special-ops-3).
            var sourceValue = PasteCommandFactory.ParseClipboardValue(text);
            var existing = sheet.GetCell(address)?.Clone() ?? Cell.FromValue(BlankValue.Instance);
            existing.StyleId = sheet.GetCell(address)?.StyleId ?? sheet.GetStyleOnly(address.Row, address.Col) ?? existing.StyleId;
            // Arithmetic paste keeps a destination formula live even when the clipboard is plain text.
            if (!PasteArithmetic.TryCombine(
                    existing.FormulaText, existing.Value, sourceFormula: null, sourceValue,
                    sourceValueIsFormulaResult: false, _operation, ctx.Workbook.Uses1904DateSystem,
                    out var result, out var combinedFormula))
                continue;

            existing.Value = result;
            existing.FormulaText = combinedFormula;
            sheet.SetCell(address, existing);
        }

        return new CommandOutcome(true, AffectedCells: _affectedCells, IsNoOp: NothingChanged(sheet));
    }

    /// <summary>
    /// r257: pasting external text over a range that already holds exactly that text writes what is
    /// already there -- re-pasting the same clipboard contents, or pasting a block back over the
    /// place it was copied from. Without this the command still pushed an undo entry, and
    /// UndoRedoStack.Push clears the redo stack, destroying a real edit the user could have redone.
    ///
    /// <para>The decision is POST-HOC over the command's whole undo record. It mirrors Revert's own
    /// two cases rather than just the cell one: where Revert restores a style-only entry for an
    /// address that held no cell, the comparison checks that style-only entry too, so a paste that
    /// changed nothing but the style-only slot is not reported as a no-op.</para>
    /// </summary>
    private bool NothingChanged(Sheet sheet)
    {
        if (_snapshot is null)
            return true;

        foreach (var (address, oldCell, oldStyleOnly) in _snapshot)
        {
            if (!CellEditCompanionSnapshot.SameCellOrAbsent(sheet, address, oldCell))
                return false;

            if (oldCell is null && sheet.GetStyleOnly(address.Row, address.Col) != oldStyleOnly)
                return false;
        }

        return true;
    }

    public void Revert(ICommandContext ctx)
    {
        if (_snapshot is null)
            return;

        var sheet = ctx.GetSheet(_sheetId);
        foreach (var (address, oldCell, oldStyleOnly) in _snapshot)
        {
            if (oldCell is null)
            {
                sheet.ClearCell(address);
                if (oldStyleOnly.HasValue)
                    sheet.SetStyleOnly(address.Row, address.Col, oldStyleOnly.Value);
                else
                    sheet.ClearStyleOnly(address.Row, address.Col);
            }
            else
            {
                sheet.SetCell(address, oldCell.Clone());
            }
        }
    }
}
