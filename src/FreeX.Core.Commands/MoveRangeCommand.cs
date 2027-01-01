using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public sealed class MoveRangeCommand : IWorkbookCommand, IAffectedCellsCommand, IEstimatesMemory, IChangesFormulaTraceCoordinates
{
    // R120-commands-undo-byte-budget-2: _snapshot below is only the base per-cell record (Cell
    // clone + style), but Apply also captures a companion Dictionary snapshot (comment, author,
    // shown-flag, threaded comment, hyperlink, hyperlink metadata, rich text, phonetic guide,
    // sparkline) keyed by the SAME affected-cell set -- so the command's true retained footprint
    // per cell is comparable to CopyRangeCommand/PasteCellsCommand's single richer record, just
    // spread across more collections. Estimated from _snapshot.Count (the affected-cell count,
    // known only once Apply has captured it) so a large cut+paste-drag or Fill-via-cut actually
    // counts against CommandBus's 50 MB undo byte-budget instead of the flat 200-byte
    // IEstimatesMemory default. _snapshot is null before Apply runs, in which case CommandBus never
    // actually queries this (EstimateBytes is only called after Apply pushes the command).
    private const int BytesPerCell = 400;

    private readonly SheetId _sheetId;
    private readonly GridRange _sourceRange;
    private readonly CellAddress _destination;
    private IReadOnlyList<CellAddress> _affectedCells = [];
    private IReadOnlyList<CellAddress> _payloadAffectedCells = [];
    private List<CellSnapshot>? _snapshot;
    private TableHeaderRenameTransaction? _headerRename;
    private Dictionary<CellAddress, string>? _formulaSnapshot;
    // Defined names whose refers-to is a formula expression (Workbook.NamedFormulas /
    // ScopedNamedFormulas) reference cells textually, so a Cut-move must rewrite them exactly like
    // it rewrites ordinary cell formulas (Excel follows the moved cells there too).
    private Dictionary<string, string>? _namedFormulaSnapshot;
    private Dictionary<(string Name, SheetId Sheet), string>? _scopedNamedFormulaSnapshot;
    private Dictionary<CellAddress, string>? _commentSnapshot;
    // J17: CommentAuthors/ShownComments are address-keyed companions of Comments (legacy note
    // author + pinned/"Show Comment" state) and must move with a cell's comment, or a note's
    // author/pinned box is left behind at the source address.
    private Dictionary<CellAddress, string>? _commentAuthorsSnapshot;
    private HashSet<CellAddress>? _shownCommentsSnapshot;
    private Dictionary<CellAddress, ThreadedComment>? _threadedCommentSnapshot;
    private Dictionary<CellAddress, string>? _hyperlinkSnapshot;
    private Dictionary<CellAddress, HyperlinkMetadata>? _hyperlinkMetadataSnapshot;
    private Dictionary<CellAddress, IReadOnlyList<CellTextRun>>? _richTextRunsSnapshot;
    private Dictionary<CellAddress, CellPhoneticGuide>? _phoneticGuideSnapshot;
    private List<(DataValidation Rule, GridRange AppliesTo, List<GridRange> AdditionalRanges)>? _dataValidationSnapshot;
    private List<(ConditionalFormat Rule, GridRange AppliesTo, List<GridRange> AdditionalRanges)>? _conditionalFormatSnapshot;
    private List<DataValidation>? _sourceDataValidationsSnapshot;
    private List<DataValidation>? _destinationDataValidationsSnapshot;
    private List<ConditionalFormat>? _sourceConditionalFormatsSnapshot;
    private List<ConditionalFormat>? _destinationConditionalFormatsSnapshot;
    private bool _crossSheetRulesChanged;
    private Dictionary<Guid, string?>? _cfFormulaSnapshot;
    private Dictionary<(Guid Id, int Slot), string?>? _cfThresholdSnapshot;
    private Dictionary<(Guid Id, int Slot), string?>? _dvFormulaSnapshot;
    private List<RowColumnShiftHelpers.ChartVerbatimWorkbookSnapshot>? _chartVerbatimSnapshot;
    // Charts given explicit series references because a cut moved a whole series' cells.
    private List<RowColumnShiftHelpers.ChartSeriesBeforeReferenceErrors>? _chartSeriesBeforeExplicitReferences;
    // R32-commands-clipboard-deep-1: snapshot of sheet.MergedRegions before Apply relocates any
    // merge that is fully contained in the moved _sourceRange (i.e. the merge(s) being moved along
    // with the selection), so Revert can restore the original merge geometry at the source.
    private List<GridRange>? _mergedRegionsSnapshot;
    // R38-commands-cut-move-2-1: companion snapshot of the DESTINATION sheet's MergedRegions,
    // populated only for a cross-sheet move (when a merge relocates onto a different sheet than
    // it started on), so Revert can restore the destination sheet's original merge list too.
    private List<GridRange>? _destMergedRegionsSnapshot;
    // R38-commands-cut-move-2-2: snapshots of each sheet's StructuredTables list before Apply
    // relocates any table whose Range is fully contained in the moved _sourceRange, so a cut+paste
    // of an entire table keeps Table[Column] structured references resolving against the moved
    // data instead of the now-blank source cells. _destTablesSnapshot is populated only for a
    // cross-sheet move (source and destination are different Sheet instances).
    private List<StructuredTableModel>? _sourceTablesSnapshot;
    private List<DataTableRegistration>? _dataTablesSnapshot;
    private List<DataTableBodyRefreshCommand>? _dataTableRefreshes;
    private List<StructuredTableModel>? _destTablesSnapshot;
    // R16-structural-edit-shift-sweep-1/2/3 + R16-chart-datasource-editing-2: a plain (non-verbatim)
    // chart.DataRange, workbook/sheet-scoped defined names, and a moved cell's sparkline are all
    // address-bearing state that a Cut+Paste move must relocate along with the cells themselves —
    // otherwise they keep pointing at the now-vacated source range/cell. Verbatim series formulas
    // are already handled above by _chartVerbatimSnapshot/RewriteChartVerbatimFormulas; these three
    // cover the remaining plain-range/address cases that formula rewriting does not touch.
    // R76-commands-cut-move-4-1: named ranges (both workbook- and sheet-scoped) and plain chart/
    // sparkline DataRange ARE now re-anchored to the destination sheet for a cross-sheet move too
    // (see TranslateFullyContainedNamedRanges/-ChartDataRanges/-SparklineDataRanges, which now take
    // the destination sheet explicitly) -- Excel migrates these across sheets, and each one only
    // carries a self-contained GridRange rather than living in a per-sheet collection, so re-homing
    // the range's Sheet in place is enough; no object needs to move between sheets' collections.
    // Conditional-format and data-validation rules remain a documented residual for the cross-sheet
    // case (see the isCrossSheet branch in Apply): unlike the state above, DV/CF rules live in each
    // Sheet's own DataValidations/ConditionalFormats collection, so migrating one across sheets would
    // require removing it from the source sheet's list and adding it to the destination's -- and
    // reversing that same cross-collection move again on Revert -- which is a materially larger,
    // structurally different change from the in-place range translation the rest of this file does.
    private List<RowColumnShiftHelpers.ChartDataRangeWorkbookSnapshot>? _chartDataRangeSnapshot;
    private Dictionary<string, NamedRangeSnapshot>? _namedRangeSnapshot;
    private Dictionary<(string Name, SheetId Sheet), (GridRange Range, NamedRangeMetadata Metadata)>? _scopedNamedRangeSnapshot;
    private Dictionary<CellAddress, SparklineModel>? _sparklineSnapshot;
    // R24-sparklines-1: a sparkline hosted OUTSIDE the moved range whose DataRange is fully
    // contained IN it (e.g. a sparkline anchored at F1 plotting A1:D1, when A1:D1 is cut and pasted
    // elsewhere) must have its DataRange relocated too, mirroring _chartDataRangeSnapshot/
    // TranslateFullyContainedChartDataRanges for ChartModel.DataRange. Sparklines whose own Location
    // falls inside the moved range are excluded here (handled instead via CaptureSourcePayloads/
    // CloneSparklineAt, which translates DataRange too -- R25-meta-3 -- when it is also fully
    // contained in the moved range, i.e. the sparkline and its data move together).
    private List<(SparklineModel Sparkline, GridRange OriginalDataRange)>? _sparklineDataRangeSnapshot;
    // R21-undo-redo-deep-2: pairs each relocated spill's original source anchor with its captured
    // payload (Apply already carries the destination Target alongside it) so Revert can re-establish
    // the spill back at the source once RestoreCellSnapshot has put the anchor's formula cell back —
    // mirroring the sibling fix already applied on Apply (R20-array-dynamic-spill-1).
    private List<(CellAddress Source, CellAddress Target, RangeValue Payload)>? _spillRelocations;

    public string Label => "Move Cells";

    public IReadOnlyList<CellAddress> AffectedCells => _affectedCells;

    /// <inheritdoc/>
    public int EstimatedBytes => _snapshot is null
        ? 0
        : (int)Math.Min((long)_snapshot.Count * BytesPerCell + (_headerRename?.EstimatedBytes ?? 0), int.MaxValue);

    public MoveRangeCommand(SheetId sheetId, GridRange sourceRange, CellAddress destination)
    {
        _sheetId = sheetId;
        _sourceRange = sourceRange;
        _destination = destination;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        // R38-commands-cut-move-2-1: the destination may now be on a DIFFERENT sheet than the
        // source (a cross-sheet Cut+Paste). The source range itself must still be self-consistent
        // (both endpoints on the constructor's sheet); only the destination sheet is allowed to
        // differ.
        if (_sourceRange.Start.Sheet != _sheetId || _sourceRange.End.Sheet != _sheetId)
            return new CommandOutcome(false, "Move source range must be on the constructor's sheet.");

        var isCrossSheet = _destination.Sheet != _sheetId;

        if (!WorksheetBounds.IsValidAddress(_sourceRange.Start) ||
            !WorksheetBounds.IsValidAddress(_sourceRange.End) ||
            !WorksheetBounds.IsValidAddress(_destination))
        {
            return new CommandOutcome(false, "Move range is outside the worksheet bounds.");
        }

        if (!WorksheetBounds.TryGetRectangleEnd(
                _destination,
                _sourceRange.RowCount,
                _sourceRange.ColCount,
                out var targetEnd))
        {
            return new CommandOutcome(false, "Move destination range is outside the worksheet bounds.");
        }

        var targetRange = new GridRange(_destination, targetEnd);
        if (!isCrossSheet && targetRange == _sourceRange)
        {
            // r267: dropping the range where it started -- r225's own example of this command's
            // no-op. This path writes NOTHING: it captures empty snapshots and returns, so the no-op
            // is true by construction rather than by comparison, and Revert has nothing to restore.
            _affectedCells = [];
            _payloadAffectedCells = [];
            _snapshot = [];
            _formulaSnapshot = [];
            return new CommandOutcome(true, AffectedCells: _affectedCells, IsNoOp: true);
        }

        var sourceSheet = ctx.GetSheet(_sheetId);
        Sheet destSheet;
        if (isCrossSheet)
        {
            var resolvedDestSheet = ctx.Workbook.GetSheet(_destination.Sheet);
            if (resolvedDestSheet is null)
                return new CommandOutcome(false, "Move destination sheet was not found.");
            destSheet = resolvedDestSheet;
        }
        else
        {
            destSheet = sourceSheet;
        }

        Sheet ResolveSheet(SheetId id) => id == _sheetId ? sourceSheet : destSheet;

        // R32-commands-clipboard-deep-1: a merge fully contained in _sourceRange is the merge being
        // moved (it relocates along with the selection below), not a collision -- excluding it here
        // is what lets Excel's ordinary "cut a merged cell, paste to an empty destination" gesture
        // succeed instead of being rejected against its own source-range self-overlap. Any OTHER
        // merge (only partially overlapping the source, or sitting anywhere in the target) is still
        // a real collision and remains rejected.
        var movingMerges = sourceSheet.MergedRegions.Where(range => _sourceRange.Contains(range)).ToList();
        var mergeCollision =
            sourceSheet.MergedRegions.Any(range => !movingMerges.Contains(range) && _sourceRange.Overlaps(range)) ||
            destSheet.MergedRegions.Any(range => !movingMerges.Contains(range) && targetRange.Overlaps(range));
        if (mergeCollision)
            return new CommandOutcome(false, "Cannot move a range that intersects merged cells.");

        // A fully contained table moves with the range. A partial table stays in place;
        // when the moved rectangle crosses its header, reconcile its column names as a
        // single batch after the cell payload has moved.
        var movingTables = sourceSheet.StructuredTables.Where(table => _sourceRange.Contains(table.Range)).ToList();
        var partialTables = sourceSheet.StructuredTables
            .Where(table => !movingTables.Contains(table) && _sourceRange.Overlaps(table.Range)).ToArray();
        static bool CanMovePartial(GridRange range, StructuredTableModel table)
        {
            if (table.HeaderRowCount != 0 && range.Start.Row <= table.Range.Start.Row && range.End.Row >= table.Range.Start.Row)
                return true;
            var (first, last) = StructuredTableEditEffects.GetDataBodyRowBounds(table);
            var overlapFirst = Math.Max(range.Start.Row, table.Range.Start.Row);
            var overlapLast = Math.Min(range.End.Row, table.Range.End.Row);
            return first <= last && overlapFirst >= first && overlapLast <= last;
        }
        if (partialTables.Length > 0 && (movingTables.Count > 0 || partialTables.Any(table => !CanMovePartial(_sourceRange, table))))
            return new CommandOutcome(false, "Cannot move a range that intersects part of a table.");
        var destinationTables = destSheet.StructuredTables
            .Where(table => !movingTables.Contains(table) && targetRange.Overlaps(table.Range)).ToArray();
        if (destinationTables.Length > 0 && (movingTables.Count > 0 || destinationTables.Any(table => !CanMovePartial(targetRange, table))))
            return new CommandOutcome(false, "Cannot move a range that intersects a table.");

        // A What-If Data Table moves only whole, like Excel's: cutting part of one is refused
        // ("Can't change part of a data table"), its formula cell and input values included. Only
        // its top-left cell (empty, or a two-input table's formula) can be cut on its own. Pasting
        // is refused only over its results. It stays on its sheet, by its input cells.
        var movingDataTables = isCrossSheet
            ? []
            : sourceSheet.DataTableRegistrations.Where(table => _sourceRange.Contains(table.TableRange)).ToList();
        static bool CutsPartOf(GridRange cut, DataTableRegistration table) =>
            cut.Overlaps(table.TableRange) &&
            !(cut.Start == table.TableRange.Start && cut.End == table.TableRange.Start);
        if (sourceSheet.DataTableRegistrations.Any(table => !movingDataTables.Contains(table) && CutsPartOf(_sourceRange, table)) ||
            destSheet.DataTableRegistrations.Any(table => !movingDataTables.Contains(table) && targetRange.Overlaps(table.BodyRange)))
        {
            return CommandGuards.RejectChangesPartOfDataTable();
        }

        var affected = CreateAffectedCellList(_sourceRange, targetRange);
        var sourceCells = _sourceRange.AllCells().ToList();
        var targetCells = targetRange.AllCells().ToList();
        Dictionary<CellAddress, string>? qualificationOwners = null;

        if (partialTables.Length > 0 || destinationTables.Length > 0)
        {
            foreach (var address in sourceCells)
            {
                var owner = sourceSheet.StructuredTables.FirstOrDefault(table => table.Range.Contains(address));
                if (owner is null || sourceSheet.GetCell(address)?.FormulaText is not { } formula || !formula.Contains('[')) continue;
                var target = new CellAddress(_destination.Sheet,
                    _destination.Row + (address.Row - _sourceRange.Start.Row),
                    _destination.Col + (address.Col - _sourceRange.Start.Col));
                var destinationOwner = destSheet.StructuredTables.FirstOrDefault(table => table.Range.Contains(target));
                if (ReferenceEquals(owner, destinationOwner)) continue;
                if (!StructuredFormulaMoveQualification.TryQualify(formula, owner.Name, out var qualified))
                    return new CommandOutcome(false, "Cannot safely move this table-relative formula outside its table.");
                if (qualified != formula)
                    (qualificationOwners ??= [])[target] = owner.Name;
            }
        }

        if (!isCrossSheet)
        {
            if (sourceSheet.IsProtected)
            {
                foreach (var address in affected)
                {
                    if (!CommandGuards.CanEditCell(ctx.Workbook, sourceSheet, address))
                        return CommandGuards.RejectSheetProtected();
                }

                if (HasComments(sourceSheet, affected) &&
                    !sourceSheet.ProtectionPermissions.Contains(SheetProtectionPermission.EditObjects))
                {
                    return CommandGuards.RejectSheetProtected();
                }
            }
        }
        else
        {
            if (sourceSheet.IsProtected)
            {
                foreach (var address in sourceCells)
                {
                    if (!CommandGuards.CanEditCell(ctx.Workbook, sourceSheet, address))
                        return CommandGuards.RejectSheetProtected();
                }

                if (HasComments(sourceSheet, sourceCells) &&
                    !sourceSheet.ProtectionPermissions.Contains(SheetProtectionPermission.EditObjects))
                {
                    return CommandGuards.RejectSheetProtected();
                }
            }

            if (destSheet.IsProtected)
            {
                foreach (var address in targetCells)
                {
                    if (!CommandGuards.CanEditCell(ctx.Workbook, destSheet, address))
                        return CommandGuards.RejectSheetProtected();
                }

                if (HasComments(destSheet, targetCells) &&
                    !destSheet.ProtectionPermissions.Contains(SheetProtectionPermission.EditObjects))
                {
                    return CommandGuards.RejectSheetProtected();
                }
            }
        }

        // R20-array-dynamic-spill-3: every other cell-mutating command (Copy, Paste, Autofill,
        // ClearContents, Fill, ...) rejects an edit that would touch only PART of a dynamic-array/CSE
        // spill ("You cannot change part of an array"); Move omitted this guard, silently discarding
        // a move of just a non-anchor spill member instead of rejecting it like Excel does.
        //
        // R25-spill-dynamic-deep-1: moving ONLY a live spill's anchor cell (source range is exactly
        // that one cell) is legitimate -- Excel lets a spilled array's anchor be cut/moved on its own,
        // and CaptureSourceSpillPayloads/SetSpillRange below relocates the live spill along with it.
        // RejectIfSplitsArray otherwise treats the anchor like any other array member and requires
        // every body cell to already be part of the move, which would wrongly reject this case, so
        // exclude just the anchor's own address from the check. A source range that includes the
        // anchor alongside only SOME (not all) of the body, or a non-anchor member alone, still fails
        // this narrow condition and falls through to the normal (correctly rejecting) check.
        if (!isCrossSheet)
        {
            var guardAddresses = affected;
            if (_sourceRange.CellCount == 1 &&
                sourceSheet.TryGetSpillExtent(_sourceRange.Start, out var anchorSpillRows, out var anchorSpillCols) &&
                (anchorSpillRows > 1 || anchorSpillCols > 1))
            {
                guardAddresses = affected.Where(address => address != _sourceRange.Start).ToList();
            }

            if (CommandGuards.RejectIfSplitsArray(sourceSheet, guardAddresses) is { } splitsArrayRejection)
                return splitsArrayRejection;
        }
        else
        {
            // A spill lives entirely within one sheet, so (unlike the same-sheet case above) the
            // source and destination checks can never see opposite halves of the same spill --
            // checking each sheet's affected cells separately is exact here, not an approximation.
            var sourceGuardAddresses = sourceCells;
            if (_sourceRange.CellCount == 1 &&
                sourceSheet.TryGetSpillExtent(_sourceRange.Start, out var anchorSpillRows, out var anchorSpillCols) &&
                (anchorSpillRows > 1 || anchorSpillCols > 1))
            {
                sourceGuardAddresses = sourceCells.Where(address => address != _sourceRange.Start).ToList();
            }

            if (CommandGuards.RejectIfSplitsArray(sourceSheet, sourceGuardAddresses) is { } sourceSplitRejection)
                return sourceSplitRejection;
            if (CommandGuards.RejectIfSplitsArray(destSheet, targetCells) is { } destSplitRejection)
                return destSplitRejection;
        }

        // Excel refuses to cut cells out of, or into, a pivot report.
        if (CommandGuards.RejectIfWritesIntoPivot(sourceSheet, sourceCells) is { } sourcePivotRejection)
            return sourcePivotRejection;
        if (CommandGuards.RejectIfWritesIntoPivot(destSheet, targetCells) is { } targetPivotRejection)
            return targetPivotRejection;

        _headerRename = partialTables.Length > 0 || destinationTables.Length > 0
            ? TableHeaderRenameTransaction.Capture(ctx, sourceCells.Concat(targetCells)) : null;
        _snapshot = CaptureCellSnapshots(ResolveSheet, affected);
        _commentSnapshot = CaptureDictionary(ResolveSheet, static s => s.Comments, affected);
        _commentAuthorsSnapshot = CaptureDictionary(ResolveSheet, static s => s.CommentAuthors, affected);
        _shownCommentsSnapshot = CaptureAddressSet(ResolveSheet, static s => s.ShownComments, affected);
        _threadedCommentSnapshot = CaptureDictionary(ResolveSheet, static s => s.ThreadedComments, affected);
        _hyperlinkSnapshot = CaptureDictionary(ResolveSheet, static s => s.Hyperlinks, affected);
        _hyperlinkMetadataSnapshot = CaptureDictionary(ResolveSheet, static s => s.HyperlinkMetadata, affected);
        _richTextRunsSnapshot = CaptureDictionary(ResolveSheet, static s => s.RichTextRuns, affected);
        _phoneticGuideSnapshot = CaptureDictionary(ResolveSheet, static s => s.CellPhoneticGuides, affected);
        _sparklineSnapshot = CaptureSparklinesByLocation(ResolveSheet, affected);
        _payloadAffectedCells = affected;

        var rowDelta = checked((int)((long)_destination.Row - _sourceRange.Start.Row));
        var colDelta = checked((int)((long)_destination.Col - _sourceRange.Start.Col));

        // R76-commands-cut-move-4-1: named-range migration runs for BOTH the same-sheet and
        // cross-sheet case -- a name whose range is fully contained in the cut range just carries
        // its own (Sheet, GridRange) pair, so re-homing it to the destination sheet needs no
        // collection move (see TranslateFullyContainedNamedRanges).
        _namedRangeSnapshot = RowColumnShiftHelpers.CaptureNamedRanges(ctx.Workbook);
        _scopedNamedRangeSnapshot = RowColumnShiftHelpers.CaptureScopedNamedRanges(ctx.Workbook);
        TranslateFullyContainedNamedRanges(ctx.Workbook, _sourceRange, _destination);

        if (!isCrossSheet)
        {
            (_dataValidationSnapshot, _conditionalFormatSnapshot) = RowColumnShiftHelpers.CaptureRuleRanges(sourceSheet);
            _sourceDataValidationsSnapshot = sourceSheet.DataValidations.ToList();
            ClearValidationWhereCellsLand(sourceSheet, _sourceRange, _destination);
            MoveOverlappingRules(sourceSheet, _sourceRange, _destination);
        }

        if (movingMerges.Count > 0)
        {
            _mergedRegionsSnapshot = sourceSheet.MergedRegions.ToList();
            if (!isCrossSheet)
            {
                var relocatedMerges = sourceSheet.MergedRegions.Select(range =>
                    movingMerges.Contains(range) ? TranslateRange(range, rowDelta, colDelta) : range);
                sourceSheet.ReplaceMergedRegions(relocatedMerges);
            }
            else
            {
                _destMergedRegionsSnapshot = destSheet.MergedRegions.ToList();
                sourceSheet.ReplaceMergedRegions(sourceSheet.MergedRegions.Where(range => !movingMerges.Contains(range)));
                var relocatedMerges = movingMerges.Select(range =>
                    TranslateRangeToSheet(range, _destination.Sheet, rowDelta, colDelta));
                destSheet.ReplaceMergedRegions(destSheet.MergedRegions.Concat(relocatedMerges));
            }
        }

        if (movingTables.Count > 0)
        {
            _sourceTablesSnapshot = sourceSheet.StructuredTables.ToList();
            if (!isCrossSheet)
            {
                for (var i = 0; i < sourceSheet.StructuredTables.Count; i++)
                {
                    var table = sourceSheet.StructuredTables[i];
                    if (movingTables.Contains(table))
                    {
                        sourceSheet.StructuredTables[i] =
                            CloneStructuredTableWithRange(table, TranslateRange(table.Range, rowDelta, colDelta));
                    }
                }
            }
            else
            {
                _destTablesSnapshot = destSheet.StructuredTables.ToList();
                sourceSheet.StructuredTables.RemoveAll(table => movingTables.Contains(table));
                foreach (var table in movingTables)
                {
                    destSheet.StructuredTables.Add(
                        CloneStructuredTableWithRange(table, TranslateRangeToSheet(table.Range, _destination.Sheet, rowDelta, colDelta)));
                }
            }
        }

        _formulaSnapshot = [];
        if (!isCrossSheet)
        {
            var moveOp = CreateMoveRangeOp(sourceSheet, _sourceRange, _destination);
            // Excel (COM-verified): references to the destination cells the move writes over become
            // #REF! or shrink, in the same pass that makes references to the moved cells follow them.
            RowColumnShiftHelpers.RewriteAllFormulas(ctx.Workbook, moveOp with { OverwritesDestination = true }, _formulaSnapshot);
            _namedFormulaSnapshot = [];
            _scopedNamedFormulaSnapshot = [];
            RowColumnShiftHelpers.RewriteNamedFormulas(ctx.Workbook, moveOp, _namedFormulaSnapshot, _scopedNamedFormulaSnapshot);
            _cfFormulaSnapshot = [];
            _cfThresholdSnapshot = [];
            _dvFormulaSnapshot = [];
            RowColumnShiftHelpers.RewriteRuleFormulas(ctx.Workbook, moveOp, _cfFormulaSnapshot, _cfThresholdSnapshot, _dvFormulaSnapshot);
            _chartVerbatimSnapshot = RowColumnShiftHelpers.CaptureChartVerbatimFormulas(ctx.Workbook);
            _chartSeriesBeforeExplicitReferences = RowColumnShiftHelpers.GiveMovedChartSeriesExplicitReferences(
                ctx.Workbook, sourceSheet, _sourceRange);
            RowColumnShiftHelpers.RewriteChartVerbatimFormulas(ctx.Workbook, moveOp);
        }
        else
        {
            // R38-commands-cut-move-2-1: a cross-sheet Cut is still a MOVE, not a copy -- the moved
            // formula's own references must keep pointing at exactly what they pointed at before
            // (gaining an explicit source-sheet qualifier only where the reference stays behind on
            // the source sheet), and any OTHER formula anywhere in the workbook that referenced a
            // cut cell must follow it to the new (sheet, row, col). RewriteAllFormulasCrossSheet
            // performs both directions of that fixup via its own sheet-aware AST rewrite, since the
            // existing MoveRangeOp/FormulaRewriter machinery has no notion of "the host sheet changed"
            // (RewriteCellRefMove only ever adjusts row/col, never SheetName).
            //
            var crossOp = new CrossSheetMoveOp(
                sourceSheet.Name,
                destSheet.Name,
                _sourceRange.Start.Row,
                _sourceRange.Start.Col,
                _sourceRange.End.Row,
                _sourceRange.End.Col,
                rowDelta,
                colDelta);
            RowColumnShiftHelpers.RewriteAllFormulas(ctx.Workbook, CreateOverwriteRangeOp(destSheet, targetRange), _formulaSnapshot);
            var movedFormulaSnapshot = new Dictionary<CellAddress, string>();
            RewriteAllFormulasCrossSheet(ctx.Workbook, crossOp, movedFormulaSnapshot);
            foreach (var (address, formula) in movedFormulaSnapshot)
                _formulaSnapshot.TryAdd(address, formula);
            _chartVerbatimSnapshot = RowColumnShiftHelpers.CaptureChartVerbatimFormulas(ctx.Workbook);
            RewriteChartFormulasCrossSheet(ctx.Workbook, crossOp);
            _namedFormulaSnapshot = [];
            _scopedNamedFormulaSnapshot = [];
            RewriteNamedFormulasCrossSheet(ctx.Workbook, crossOp, sourceSheet.Name, _namedFormulaSnapshot, _scopedNamedFormulaSnapshot);

            (_dataValidationSnapshot, _conditionalFormatSnapshot) = RowColumnShiftHelpers.CaptureRuleRanges(sourceSheet);
            _sourceDataValidationsSnapshot = sourceSheet.DataValidations.ToList();
            _destinationDataValidationsSnapshot = destSheet.DataValidations.ToList();
            _sourceConditionalFormatsSnapshot = sourceSheet.ConditionalFormats.ToList();
            _destinationConditionalFormatsSnapshot = destSheet.ConditionalFormats.ToList();
            _cfFormulaSnapshot = [];
            _cfThresholdSnapshot = [];
            _dvFormulaSnapshot = [];
            _crossSheetRulesChanged = MoveOverlappingRulesAcrossSheets(
                ctx.Workbook,
                sourceSheet,
                destSheet,
                _sourceRange,
                _destination,
                crossOp,
                _cfFormulaSnapshot,
                _cfThresholdSnapshot,
                _dvFormulaSnapshot);
        }

        // R76-commands-cut-move-4-1: unlike the DV/CF rules above, a plain chart/sparkline DataRange
        // is a self-contained (Sheet, GridRange) property on the chart/sparkline object itself (not a
        // member of a per-sheet collection), so re-homing it to the destination sheet for a
        // cross-sheet move needs no object to move between sheets -- runs for both move kinds.
        _chartDataRangeSnapshot = RowColumnShiftHelpers.CaptureChartDataRanges(ctx.Workbook);
        TranslateFullyContainedChartDataRanges(ctx.Workbook, _sourceRange, _destination.Sheet, rowDelta, colDelta);
        _sparklineDataRangeSnapshot = TranslateFullyContainedSparklineDataRanges(ctx.Workbook, _sourceRange, _destination.Sheet, rowDelta, colDelta);

        var payloads = CaptureSourcePayloads(sourceSheet, _sourceRange, _destination);
        if (qualificationOwners is not null)
        {
            foreach (var payload in payloads)
            {
                if (!qualificationOwners.TryGetValue(payload.Target, out var owner) || payload.Cell?.FormulaText is not { } formula) continue;
                if (!StructuredFormulaMoveQualification.TryQualify(formula, owner, out var qualified))
                {
                    Revert(ctx);
                    return new CommandOutcome(false, "Cannot safely move this table-relative formula outside its table.");
                }
                RowColumnShiftHelpers.SetFormulaTextPreservingArrayIdentity(payload.Cell, qualified);
            }
        }
        // R20-array-dynamic-spill-1: capture any live spill rooted at a source cell BEFORE
        // ClearAddress tears it down, so a moved dynamic-array anchor (e.g. =SEQUENCE with no cell
        // references, whose formula text is unchanged by a plain Move) keeps spilling at its new
        // location instead of silently collapsing to a stale scalar with a blank spill area.
        _spillRelocations = CaptureSourceSpillPayloads(sourceSheet, _sourceRange, _destination);

        foreach (var address in affected)
            ClearAddress(ResolveSheet, address);

        foreach (var payload in payloads)
            WritePayload(ResolveSheet, payload);

        // R78-formula-dynamic-spill-5-1: SetSpillRange's contract requires the caller to check
        // IsSpillBlocked first (Sheet.cs) -- mirror RecalcEngine's own spill-writing branch here.
        // Without this check, relocating a spill anchor onto a destination whose footprint overlaps
        // pre-existing unrelated content wrote live spill values straight over/around that content
        // instead of surfacing #SPILL! at the anchor, leaving orphaned phantom spill entries that
        // only stay masked by luck (Sheet.GetValue prefers _cells over _spillValues) until the real
        // content is cleared, at which point the stale spill value leaks through.
        foreach (var (_, target, spillPayload) in _spillRelocations)
        {
            var targetSheet = ResolveSheet(target.Sheet);
            if (targetSheet.IsSpillBlocked(target, spillPayload.RowCount, spillPayload.ColCount))
            {
                var anchorCell = targetSheet.GetCell(target);
                if (anchorCell is not null)
                    anchorCell.Value = ErrorValue.Spill;
            }
            else
            {
                targetSheet.SetSpillRange(target, spillPayload);
            }
        }

        // A table whose input cell is moved on its own reads it at its new address, as the
        // formulas that use it do (Excel's TABLE(,P1) after B1 is cut to P1).
        if (!isCrossSheet && sourceSheet.DataTableRegistrations.Any(table =>
                movingDataTables.Contains(table) ||
                !table.InputCellDeleted && _sourceRange.Contains(table.InputCell) ||
                table.SecondInputCell is { } second && !table.SecondInputCellDeleted && _sourceRange.Contains(second)))
        {
            _dataTablesSnapshot = [.. sourceSheet.DataTableRegistrations];
            var rows = (long)targetRange.Start.Row - _sourceRange.Start.Row;
            var columns = (long)targetRange.Start.Col - _sourceRange.Start.Col;
            CellAddress Move(CellAddress address) => _sourceRange.Contains(address)
                ? new CellAddress(address.Sheet, (uint)(address.Row + rows), (uint)(address.Col + columns))
                : address;
            // A table the cut does not take whole lies wholly outside it (one it takes part of
            // was refused above), so only its input cells can move. An input cell that was deleted
            // is #REF! for good: its old address stays as it was, as Excel keeps it.
            sourceSheet.ReplaceDataTableRanges(sourceSheet.DataTableRegistrations.Select(table => table with
            {
                TableRange = new GridRange(Move(table.TableRange.Start), Move(table.TableRange.End)),
                // The formula cell of a table that stays is where it was: a two-input table's
                // corner whose formula is cut away stays the corner, now empty, as in Excel.
                FormulaCell = movingDataTables.Contains(table) ? Move(table.FormulaCell) : table.FormulaCell,
                InputCell = table.InputCellDeleted ? table.InputCell : Move(table.InputCell),
                SecondInputCell = table.SecondInputCell is { } second
                    ? table.SecondInputCellDeleted ? second : Move(second)
                    : null,
            }));
        }

        try { _headerRename?.Apply(ctx); }
        catch (InvalidOperationException ex) { Revert(ctx); return new CommandOutcome(false, ex.Message); }

        // A table that stays where it is but whose formula cell the cut empties, or the paste
        // fills, reads that cell again: Excel shows 0 in every result when a two-input table's
        // formula is cut away, and the pasted value or formula when one is pasted there.
        var refreshedTableCells = new List<CellAddress>();
        if (ctx.Workbook.CalculationMode == WorkbookCalculationMode.Automatic)
        {
            var staying = sourceSheet.DataTableRegistrations
                .Where(table => !movingDataTables.Contains(table) && _sourceRange.Contains(table.FormulaCell))
                .Concat(destSheet.DataTableRegistrations
                    .Where(table => !movingDataTables.Contains(table) && targetRange.Contains(table.FormulaCell)))
                .Distinct()
                .ToList();
            foreach (var table in staying)
            {
                var refresh = new DataTableBodyRefreshCommand(table);
                var outcome = refresh.Apply(ctx);
                if (!outcome.Success)
                    continue;
                (_dataTableRefreshes ??= []).Add(refresh);
                refreshedTableCells.AddRange(outcome.AffectedCells ?? []);
            }
        }

        _affectedCells = MergeAffectedCells(affected, _formulaSnapshot.Keys)
            .Concat(_headerRename?.Affected ?? []).Concat(refreshedTableCells).Distinct().ToArray();
        return new CommandOutcome(
            true,
            AffectedCells: _affectedCells,
            IsNoOp: NothingChanged(ctx, sourceSheet, destSheet));
    }


    /// <summary>
    /// r267: dragging a range and dropping it where it started -- or a Cut/Paste whose destination is
    /// the source range's own top-left -- writes every cell back to itself. r225 recorded it as
    /// "reachable by dragging something and dropping it where it started"; without this the command
    /// still pushed an undo entry, and UndoRedoStack.Push clears the redo stack, destroying a real
    /// edit the user could have redone.
    ///
    /// <para>This is the widest decision in the program, because this command has the most to write:
    /// twenty-six snapshots, and Revert restores exactly those. Every one is compared here, through
    /// the comparisons r234 (cells), r265 (structured tables) and r266 (sparklines, chart verbatim
    /// formulas) built. It is long, but nothing in it is clever: each clause asks the same question
    /// of one more thing the command can write.</para>
    ///
    /// <para>Three clauses are CONSERVATIVE by design and marked below: the rewrite maps record a
    /// prior value only when a rewrite actually happened, so a non-empty map is taken as "changed"
    /// without re-reading the rule by id. That can only under-report a no-op, never over-report one --
    /// the safe direction, and why leaving the sharper comparison unbuilt is acceptable.</para>
    /// </summary>
    private bool NothingChanged(ICommandContext ctx, Sheet sourceSheet, Sheet destSheet)
    {
        if (_snapshot is null)
            return false;

        Sheet Resolve(SheetId id) => id == _sheetId ? sourceSheet : destSheet;

        foreach (var snapshot in _snapshot)
        {
            var sheet = Resolve(snapshot.Address.Sheet);
            if (!CellEditCompanionSnapshot.SameCellOrAbsent(sheet, snapshot.Address, snapshot.Cell))
                return false;
            if (sheet.GetStyleOnly(snapshot.Address.Row, snapshot.Address.Col) != snapshot.StyleOnly)
                return false;
        }

        // Formula rewrites elsewhere in the workbook: the map holds the PRIOR text of every formula
        // the rewrite touched, so comparing it against what those cells hold now is exact.
        if (_formulaSnapshot is not null)
        {
            foreach (var (address, priorFormula) in _formulaSnapshot)
            {
                var cell = Resolve(address.Sheet).GetCell(address);
                if (!string.Equals(cell?.FormulaText, priorFormula, StringComparison.Ordinal))
                    return false;
            }
        }

        if (_dataTablesSnapshot is not null && !_dataTablesSnapshot.SequenceEqual(sourceSheet.DataTableRegistrations))
            return false;

        // Conservative: a non-empty rewrite map means a rule formula or threshold was rewritten.
        if (_cfFormulaSnapshot is { Count: > 0 } || _cfThresholdSnapshot is { Count: > 0 } || _dvFormulaSnapshot is { Count: > 0 })
            return false;
        // Conservative: a non-empty map means a defined name's formula (NamedFormulas /
        // ScopedNamedFormulas) was rewritten to follow the moved cells.
        if (_namedFormulaSnapshot is { Count: > 0 } || _scopedNamedFormulaSnapshot is { Count: > 0 })
            return false;
        // Conservative: a non-empty relocation list means a spill payload moved.
        if (_spillRelocations is { Count: > 0 })
            return false;

        // Every snapshot is named HERE, in the decision, rather than only inside the helper that
        // compares it. The r237 contract reads this body, and a field visible only in a helper is a
        // field the contract cannot police -- the same structural point it made in r255, r259 and
        // r263. With twenty-six of them the parameter lists are long; that is the price of the
        // decision being readable as a list of everything this command can write.
        return CompanionStateUnchanged(
                Resolve,
                _commentSnapshot,
                _commentAuthorsSnapshot,
                _shownCommentsSnapshot,
                _threadedCommentSnapshot,
                _hyperlinkSnapshot,
                _hyperlinkMetadataSnapshot,
                _richTextRunsSnapshot,
                _phoneticGuideSnapshot,
                _sparklineSnapshot)
            && RuleRangesUnchanged(_dataValidationSnapshot, _conditionalFormatSnapshot)
            && RuleCollectionUnchanged(sourceSheet.DataValidations, _sourceDataValidationsSnapshot)
            && RuleCollectionUnchanged(destSheet.DataValidations, _destinationDataValidationsSnapshot)
            && RuleCollectionUnchanged(sourceSheet.ConditionalFormats, _sourceConditionalFormatsSnapshot)
            && RuleCollectionUnchanged(destSheet.ConditionalFormats, _destinationConditionalFormatsSnapshot)
            && !_crossSheetRulesChanged
            && SheetStructureUnchanged(
                sourceSheet,
                destSheet,
                _mergedRegionsSnapshot,
                _destMergedRegionsSnapshot,
                _sourceTablesSnapshot,
                _destTablesSnapshot)
            && WorkbookWideStateUnchanged(
                ctx.Workbook,
                Resolve,
                _namedRangeSnapshot,
                _scopedNamedRangeSnapshot,
                _chartVerbatimSnapshot,
                _chartDataRangeSnapshot,
                _sparklineDataRangeSnapshot);
    }

    private static bool RuleCollectionUnchanged<T>(IReadOnlyList<T> current, List<T>? snapshot)
        where T : class =>
        snapshot is null
        || current.Count == snapshot.Count
        && current.Select((rule, index) => ReferenceEquals(rule, snapshot[index])).All(same => same);

    /// <summary>The nine per-address companion collections, over exactly the addresses captured.</summary>
    private bool CompanionStateUnchanged(
        Func<SheetId, Sheet> resolve,
        Dictionary<CellAddress, string>? comments,
        Dictionary<CellAddress, string>? commentAuthors,
        HashSet<CellAddress>? shownComments,
        Dictionary<CellAddress, ThreadedComment>? threadedComments,
        Dictionary<CellAddress, string>? hyperlinks,
        Dictionary<CellAddress, HyperlinkMetadata>? hyperlinkMetadata,
        Dictionary<CellAddress, IReadOnlyList<CellTextRun>>? richTextRuns,
        Dictionary<CellAddress, CellPhoneticGuide>? phoneticGuides,
        Dictionary<CellAddress, SparklineModel>? sparklines) =>
        MoveRangeSnapshotComparison.SameScopedDictionary(resolve, static s => s.Comments, comments, _payloadAffectedCells, static (a, b) => string.Equals(a, b, StringComparison.Ordinal))
        && MoveRangeSnapshotComparison.SameScopedDictionary(resolve, static s => s.CommentAuthors, commentAuthors, _payloadAffectedCells, static (a, b) => string.Equals(a, b, StringComparison.Ordinal))
        && MoveRangeSnapshotComparison.SameScopedAddressSet(resolve, static s => s.ShownComments, shownComments, _payloadAffectedCells)
        && MoveRangeSnapshotComparison.SameScopedDictionary(resolve, static s => s.ThreadedComments, threadedComments, _payloadAffectedCells, static (a, b) => ReferenceEquals(a, b))
        && MoveRangeSnapshotComparison.SameScopedDictionary(resolve, static s => s.Hyperlinks, hyperlinks, _payloadAffectedCells, static (a, b) => string.Equals(a, b, StringComparison.Ordinal))
        && MoveRangeSnapshotComparison.SameScopedDictionary(resolve, static s => s.HyperlinkMetadata, hyperlinkMetadata, _payloadAffectedCells, static (a, b) => a == b)
        && MoveRangeSnapshotComparison.SameScopedDictionary(resolve, static s => s.RichTextRuns, richTextRuns, _payloadAffectedCells, static (a, b) => MoveRangeSnapshotComparison.SameList(a, b, static (x, y) => x == y))
        && MoveRangeSnapshotComparison.SameScopedDictionary(resolve, static s => s.CellPhoneticGuides, phoneticGuides, _payloadAffectedCells, static (a, b) => ReferenceEquals(a, b))
        && SparklinesUnchanged(resolve, sparklines);

    /// <summary>
    /// Sparklines live in a LIST keyed by their own Location rather than a per-address dictionary, so
    /// they get their own lookup -- the capture recorded whichever sparkline sat at each affected
    /// address, and the comparison asks what sits there now.
    /// </summary>
    private bool SparklinesUnchanged(Func<SheetId, Sheet> resolve, Dictionary<CellAddress, SparklineModel>? sparklines)
    {
        if (sparklines is null)
            return true;

        foreach (var address in _payloadAffectedCells)
        {
            var current = resolve(address.Sheet).Sparklines.FirstOrDefault(sparkline => sparkline.Location.Equals(address));
            var captured = sparklines.TryGetValue(address, out var before) ? before : null;
            if ((current is null) != (captured is null))
                return false;
            if (current is not null && !MoveRangeSnapshotComparison.SameSparkline(current, captured!))
                return false;
        }

        return true;
    }

    /// <summary>
    /// The rule-range snapshots hold each rule OBJECT alongside the ranges it had, and Revert writes
    /// those ranges back onto that same object -- so the comparison asks the object what it holds now.
    /// </summary>
    private static bool RuleRangesUnchanged(
        List<(DataValidation Rule, GridRange AppliesTo, List<GridRange> AdditionalRanges)>? dataValidations,
        List<(ConditionalFormat Rule, GridRange AppliesTo, List<GridRange> AdditionalRanges)>? conditionalFormats)
    {
        if (dataValidations is not null)
        {
            foreach (var (rule, appliesTo, additionalRanges) in dataValidations)
            {
                if (!rule.AppliesTo.Equals(appliesTo)
                    || !MoveRangeSnapshotComparison.SameList(additionalRanges, rule.AdditionalRanges, static (a, b) => a.Equals(b)))
                {
                    return false;
                }
            }
        }

        if (conditionalFormats is not null)
        {
            foreach (var (rule, appliesTo, additionalRanges) in conditionalFormats)
            {
                if (!rule.AppliesTo.Equals(appliesTo)
                    || !MoveRangeSnapshotComparison.SameList(additionalRanges, rule.AdditionalRanges ?? [], static (a, b) => a.Equals(b)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Merged regions and structured tables, at both ends of the move.</summary>
    private static bool SheetStructureUnchanged(
        Sheet sourceSheet,
        Sheet destSheet,
        List<GridRange>? sourceMergedRegions,
        List<GridRange>? destMergedRegions,
        List<StructuredTableModel>? sourceTables,
        List<StructuredTableModel>? destTables) =>
        MoveRangeSnapshotComparison.SameList(sourceMergedRegions, sourceMergedRegions is null ? null : sourceSheet.MergedRegions.ToList(), static (a, b) => a.Equals(b))
        && MoveRangeSnapshotComparison.SameList(destMergedRegions, destMergedRegions is null ? null : destSheet.MergedRegions.ToList(), static (a, b) => a.Equals(b))
        && MoveRangeSnapshotComparison.SameList(sourceTables, sourceTables is null ? null : sourceSheet.StructuredTables.ToList(), StructuredTableComparison.Same)
        && MoveRangeSnapshotComparison.SameList(destTables, destTables is null ? null : destSheet.StructuredTables.ToList(), StructuredTableComparison.Same);

    /// <summary>Named ranges, chart formulas and chart data ranges, which a move rewrites workbook-wide.</summary>
    private static bool WorkbookWideStateUnchanged(
        Workbook workbook,
        Func<SheetId, Sheet> resolve,
        Dictionary<string, NamedRangeSnapshot>? namedRanges,
        Dictionary<(string Name, SheetId Sheet), (GridRange Range, NamedRangeMetadata Metadata)>? scopedNamedRanges,
        List<RowColumnShiftHelpers.ChartVerbatimWorkbookSnapshot>? chartVerbatim,
        List<RowColumnShiftHelpers.ChartDataRangeWorkbookSnapshot>? chartDataRanges,
        List<(SparklineModel Sparkline, GridRange OriginalDataRange)>? sparklineDataRanges)
    {
        if (namedRanges is not null)
        {
            foreach (var (name, captured) in namedRanges)
            {
                if (!workbook.NamedRanges.TryGetValue(name, out var current) || !current.Equals(captured.Range))
                    return false;
            }
        }

        if (scopedNamedRanges is not null)
        {
            foreach (var (key, captured) in scopedNamedRanges)
            {
                if (!workbook.ScopedNamedRanges.TryGetValue(key, out var current) || !current.Equals(captured.Range))
                    return false;
            }
        }

        if (chartVerbatim is not null)
        {
            foreach (var hostSnapshot in chartVerbatim)
            {
                var current = RowColumnShiftHelpers.CaptureChartVerbatimFormulas(resolve(hostSnapshot.HostSheet));
                if (!MoveRangeSnapshotComparison.SameList(hostSnapshot.Charts, current, MoveRangeSnapshotComparison.SameChartVerbatim))
                    return false;
            }
        }

        if (chartDataRanges is not null)
        {
            foreach (var hostSnapshot in chartDataRanges)
            {
                var current = resolve(hostSnapshot.HostSheet).Charts.Select(chart => chart.DataRange).ToList();
                if (!MoveRangeSnapshotComparison.SameList(hostSnapshot.Ranges, current, static (a, b) => a.Equals(b)))
                    return false;
            }
        }

        if (sparklineDataRanges is not null)
        {
            foreach (var (sparkline, originalDataRange) in sparklineDataRanges)
            {
                if (!sparkline.DataRange.Equals(originalDataRange))
                    return false;
            }
        }

        return true;
    }

    public void Revert(ICommandContext ctx)
    {
        if (_snapshot is null)
            return;

        if (_dataTableRefreshes is not null)
        {
            for (var i = _dataTableRefreshes.Count - 1; i >= 0; i--)
                _dataTableRefreshes[i].Revert(ctx);
            _dataTableRefreshes = null;
        }

        _headerRename?.Revert();
        var sourceSheet = ctx.GetSheet(_sheetId);
        if (_dataTablesSnapshot is not null)
            sourceSheet.ReplaceDataTableRanges(_dataTablesSnapshot);
        var isCrossSheet = _destination.Sheet != _sheetId;
        var destSheet = isCrossSheet ? ctx.GetSheet(_destination.Sheet) : sourceSheet;
        Sheet ResolveSheet(SheetId id) => id == _sheetId ? sourceSheet : destSheet;

        if (_formulaSnapshot is not null)
            RowColumnShiftHelpers.RestoreFormulas(ctx.Workbook, _formulaSnapshot);
        RowColumnShiftHelpers.RestoreNamedFormulas(ctx.Workbook, _namedFormulaSnapshot, _scopedNamedFormulaSnapshot);
        if (_sourceDataValidationsSnapshot is not null)
        {
            sourceSheet.DataValidations.Clear();
            sourceSheet.DataValidations.AddRange(_sourceDataValidationsSnapshot);
        }
        if (_destinationDataValidationsSnapshot is not null)
        {
            destSheet.DataValidations.Clear();
            destSheet.DataValidations.AddRange(_destinationDataValidationsSnapshot);
        }
        if (_sourceConditionalFormatsSnapshot is not null)
        {
            sourceSheet.ConditionalFormats.Clear();
            sourceSheet.ConditionalFormats.AddRange(_sourceConditionalFormatsSnapshot);
        }
        if (_destinationConditionalFormatsSnapshot is not null)
        {
            destSheet.ConditionalFormats.Clear();
            destSheet.ConditionalFormats.AddRange(_destinationConditionalFormatsSnapshot);
        }
        if (_cfFormulaSnapshot is not null || _cfThresholdSnapshot is not null || _dvFormulaSnapshot is not null)
            RowColumnShiftHelpers.RestoreRuleFormulas(ctx.Workbook, _cfFormulaSnapshot ?? [], _cfThresholdSnapshot ?? [], _dvFormulaSnapshot ?? []);
        RowColumnShiftHelpers.RestoreChartVerbatimFormulas(ctx.Workbook, _chartVerbatimSnapshot);
        RowColumnShiftHelpers.RestoreChartSeriesBeforeReferenceErrors(_chartSeriesBeforeExplicitReferences);
        _chartSeriesBeforeExplicitReferences = null;
        RowColumnShiftHelpers.RestoreChartDataRanges(ctx.Workbook, _chartDataRangeSnapshot);
        RestoreSparklineDataRanges(_sparklineDataRangeSnapshot);
        RowColumnShiftHelpers.RestoreNamedRanges(ctx.Workbook, _namedRangeSnapshot);
        RowColumnShiftHelpers.RestoreScopedNamedRanges(ctx.Workbook, _scopedNamedRangeSnapshot);
        if (_mergedRegionsSnapshot is not null)
            sourceSheet.ReplaceMergedRegions(_mergedRegionsSnapshot);
        if (_destMergedRegionsSnapshot is not null)
            destSheet.ReplaceMergedRegions(_destMergedRegionsSnapshot);
        if (_sourceTablesSnapshot is not null)
        {
            sourceSheet.StructuredTables.Clear();
            sourceSheet.StructuredTables.AddRange(_sourceTablesSnapshot);
        }
        if (_destTablesSnapshot is not null)
        {
            destSheet.StructuredTables.Clear();
            destSheet.StructuredTables.AddRange(_destTablesSnapshot);
        }

        foreach (var snapshot in _snapshot)
            RestoreCellSnapshot(ResolveSheet, snapshot);

        // R21-undo-redo-deep-2: RestoreCellSnapshot above puts each relocated spill anchor's formula
        // back at its original source address, but (unlike Apply) never re-establishes the spill
        // itself there — replay the payload captured before Apply moved it so the array's spilled
        // members reappear at the source instead of staying blank after undo.
        if (_spillRelocations is not null)
        {
            foreach (var (source, _, payload) in _spillRelocations)
                sourceSheet.SetSpillRange(source, payload);
        }

        RestoreDictionary(ResolveSheet, static s => s.Comments, _commentSnapshot, _payloadAffectedCells);
        RestoreDictionary(ResolveSheet, static s => s.CommentAuthors, _commentAuthorsSnapshot, _payloadAffectedCells);
        RestoreAddressSet(ResolveSheet, static s => s.ShownComments, _shownCommentsSnapshot, _payloadAffectedCells);
        RestoreDictionary(ResolveSheet, static s => s.ThreadedComments, _threadedCommentSnapshot, _payloadAffectedCells);
        RestoreDictionary(ResolveSheet, static s => s.Hyperlinks, _hyperlinkSnapshot, _payloadAffectedCells);
        RestoreDictionary(ResolveSheet, static s => s.HyperlinkMetadata, _hyperlinkMetadataSnapshot, _payloadAffectedCells);
        RestoreDictionary(ResolveSheet, static s => s.RichTextRuns, _richTextRunsSnapshot, _payloadAffectedCells);
        RestoreDictionary(ResolveSheet, static s => s.CellPhoneticGuides, _phoneticGuideSnapshot, _payloadAffectedCells);
        RestoreSparklines(ResolveSheet, _sparklineSnapshot, _payloadAffectedCells);
        // Restore DV/CF rule ranges that were translated during the move.
        RowColumnShiftHelpers.RestoreRuleRangesInPlace(sourceSheet, _dataValidationSnapshot, _conditionalFormatSnapshot);
    }

    private static IReadOnlyList<CellAddress> CreateAffectedCellList(GridRange sourceRange, GridRange targetRange)
    {
        var seen = new HashSet<CellAddress>();
        var affected = new List<CellAddress>(GetSafeListCapacity(sourceRange.CellCount + targetRange.CellCount));

        AddRange(sourceRange);
        AddRange(targetRange);
        return affected;

        void AddRange(GridRange range)
        {
            foreach (var address in range.AllCells())
            {
                if (seen.Add(address))
                    affected.Add(address);
            }
        }
    }

    private static List<MovePayload> CaptureSourcePayloads(Sheet sheet, GridRange sourceRange, CellAddress destination)
    {
        var payloads = new List<MovePayload>(GetSafeListCapacity(sourceRange.CellCount));
        var rowDelta = (long)destination.Row - sourceRange.Start.Row;
        var colDelta = (long)destination.Col - sourceRange.Start.Col;

        // J17-style companion: sparklines are keyed by SparklineModel.Location rather than a
        // Dictionary<CellAddress,_>, so build a lookup up front (mirrors the per-address maps
        // below) to find the sparkline hosted at each moved source cell, if any.
        Dictionary<CellAddress, SparklineModel>? sparklinesByLocation = null;
        if (sheet.Sparklines.Count > 0)
        {
            sparklinesByLocation = new Dictionary<CellAddress, SparklineModel>();
            foreach (var sparkline in sheet.Sparklines)
                sparklinesByLocation[sparkline.Location] = sparkline;
        }

        foreach (var source in sourceRange.AllCells())
        {
            var target = new CellAddress(
                destination.Sheet,
                checked((uint)(source.Row + rowDelta)),
                checked((uint)(source.Col + colDelta)));
            var cell = sheet.GetCell(source)?.Clone();
            if (cell?.FormulaText is { } formulaText)
                RowColumnShiftHelpers.SetFormulaTextPreservingArrayIdentity(cell, formulaText);

            payloads.Add(new MovePayload(
                target,
                cell,
                sheet.GetStyleOnly(source.Row, source.Col),
                sheet.Comments.TryGetValue(source, out var comment) ? comment : null,
                sheet.CommentAuthors.TryGetValue(source, out var commentAuthor) ? commentAuthor : null,
                sheet.ShownComments.Contains(source),
                sheet.ThreadedComments.TryGetValue(source, out var threadedComment)
                    ? ThreadedCommentCloner.Clone(threadedComment, ThreadedCommentIdPolicy.Preserve)
                    : null,
                sheet.Hyperlinks.TryGetValue(source, out var hyperlink) ? hyperlink : null,
                sheet.HyperlinkMetadata.TryGetValue(source, out var metadata) ? metadata : null,
                sheet.RichTextRuns.TryGetValue(source, out var richRuns) ? richRuns : null,
                sheet.CellPhoneticGuides.TryGetValue(source, out var phoneticGuide) ? phoneticGuide : null,
                sparklinesByLocation is not null && sparklinesByLocation.TryGetValue(source, out var sourceSparkline)
                    ? CloneSparklineAt(
                        sourceSparkline,
                        target,
                        // R25-meta-3: when the sparkline's own DataRange is fully inside the moved
                        // sourceRange too (i.e. the sparkline and its full data move together in one
                        // MoveRange), translate DataRange by the same delta so it keeps following its
                        // data at the destination instead of pointing at the now-cleared source cells.
                        // TranslateFullyContainedSparklineDataRanges handles the opposite case (anchor
                        // OUTSIDE sourceRange, DataRange inside it) before this method runs, so the two
                        // are mutually exclusive and neither double-translates the other's case.
                        sourceRange.Contains(sourceSparkline.DataRange)
                            ? TranslateRange(sourceSparkline.DataRange, rowDelta, colDelta)
                            : sourceSparkline.DataRange)
                    : null));
        }

        return payloads;
    }

    /// <summary>
    /// Captures the live spill payload rooted at each spill-anchor cell within <paramref name="sourceRange"/>
    /// (if any), paired with both its original source address and the address it will occupy at the
    /// destination, so <see cref="Apply"/> can re-establish the spill via <see cref="Sheet.SetSpillRange"/>
    /// once the anchor's formula cell has been moved (R20-array-dynamic-spill-1), and <see cref="Revert"/>
    /// can replay the same payload back at the source once the anchor's formula cell has been restored
    /// there (R21-undo-redo-deep-2). Must be called before the source cells are cleared.
    /// </summary>
    private static List<(CellAddress Source, CellAddress Target, RangeValue Payload)> CaptureSourceSpillPayloads(
        Sheet sheet, GridRange sourceRange, CellAddress destination)
    {
        var rowDelta = (long)destination.Row - sourceRange.Start.Row;
        var colDelta = (long)destination.Col - sourceRange.Start.Col;

        List<(CellAddress, CellAddress, RangeValue)>? result = null;
        foreach (var source in sourceRange.AllCells())
        {
            var payload = sheet.CaptureSpillForRelocate(source);
            if (payload is null)
                continue;

            var target = new CellAddress(
                destination.Sheet,
                checked((uint)(source.Row + rowDelta)),
                checked((uint)(source.Col + colDelta)));
            (result ??= []).Add((source, target, payload));
        }

        return result ?? [];
    }

    /// <summary>
    /// Excel (COM-verified): formulas that pointed at the cells a cut-and-paste writes over get #REF!
    /// (or lose that edge of a range) before the moved cells' own references follow them.
    /// </summary>
    private static OverwriteRangeOp CreateOverwriteRangeOp(Sheet destinationSheet, GridRange target) =>
        new(destinationSheet.Name, target.Start.Row, target.Start.Col, target.End.Row, target.End.Col);

    private static MoveRangeOp CreateMoveRangeOp(Sheet sheet, GridRange sourceRange, CellAddress destination)
    {
        var rowDelta = checked((int)((long)destination.Row - sourceRange.Start.Row));
        var colDelta = checked((int)((long)destination.Col - sourceRange.Start.Col));
        return new MoveRangeOp(
            sheet.Name,
            sourceRange.Start.Row,
            sourceRange.Start.Col,
            sourceRange.End.Row,
            sourceRange.End.Col,
            rowDelta,
            colDelta);
    }

    private static IReadOnlyList<CellAddress> MergeAffectedCells(
        IReadOnlyList<CellAddress> movedCells,
        IEnumerable<CellAddress> formulaCells)
    {
        var seen = new HashSet<CellAddress>();
        var affected = new List<CellAddress>(movedCells.Count);
        foreach (var address in movedCells)
        {
            if (seen.Add(address))
                affected.Add(address);
        }

        foreach (var address in formulaCells)
        {
            if (seen.Add(address))
                affected.Add(address);
        }

        return affected;
    }

    private static List<CellSnapshot> CaptureCellSnapshots(Func<SheetId, Sheet> resolveSheet, IReadOnlyList<CellAddress> addresses)
    {
        var snapshots = new List<CellSnapshot>(addresses.Count);
        foreach (var address in addresses)
        {
            var sheet = resolveSheet(address.Sheet);
            snapshots.Add(new CellSnapshot(
                address,
                sheet.GetCell(address)?.Clone(),
                sheet.GetStyleOnly(address.Row, address.Col)));
        }

        return snapshots;
    }

    private static Dictionary<CellAddress, TValue> CaptureDictionary<TValue>(
        Func<SheetId, Sheet> resolveSheet,
        Func<Sheet, Dictionary<CellAddress, TValue>> selector,
        IReadOnlyList<CellAddress> addresses)
    {
        var snapshot = new Dictionary<CellAddress, TValue>();
        foreach (var address in addresses)
        {
            var source = selector(resolveSheet(address.Sheet));
            if (source.TryGetValue(address, out var value))
                snapshot[address] = value;
        }

        return snapshot;
    }

    private static HashSet<CellAddress> CaptureAddressSet(
        Func<SheetId, Sheet> resolveSheet,
        Func<Sheet, HashSet<CellAddress>> selector,
        IReadOnlyList<CellAddress> addresses)
    {
        var snapshot = new HashSet<CellAddress>();
        foreach (var address in addresses)
        {
            if (selector(resolveSheet(address.Sheet)).Contains(address))
                snapshot.Add(address);
        }

        return snapshot;
    }

    private static void ClearAddress(Func<SheetId, Sheet> resolveSheet, CellAddress address)
    {
        var sheet = resolveSheet(address.Sheet);
        sheet.ClearCell(address);
        sheet.ClearStyleOnly(address.Row, address.Col);
        sheet.Comments.Remove(address);
        sheet.CommentAuthors.Remove(address);
        sheet.ShownComments.Remove(address);
        sheet.ThreadedComments.Remove(address);
        sheet.Hyperlinks.Remove(address);
        sheet.HyperlinkMetadata.Remove(address);
        sheet.RichTextRuns.Remove(address);
        sheet.CellPhoneticGuides.Remove(address);
        RemoveSparklineAt(sheet, address);
    }

    private static void WritePayload(Func<SheetId, Sheet> resolveSheet, MovePayload payload)
    {
        var sheet = resolveSheet(payload.Target.Sheet);
        if (payload.Cell is not null)
        {
            sheet.SetCell(payload.Target, payload.Cell.Clone());
        }
        else if (payload.StyleOnly.HasValue)
        {
            sheet.ClearCell(payload.Target);
            sheet.SetStyleOnly(payload.Target.Row, payload.Target.Col, payload.StyleOnly.Value);
        }

        if (payload.Comment is not null)
            sheet.Comments[payload.Target] = payload.Comment;
        if (payload.CommentAuthor is not null)
            sheet.CommentAuthors[payload.Target] = payload.CommentAuthor;
        if (payload.CommentShown)
            sheet.ShownComments.Add(payload.Target);
        if (payload.ThreadedComment is not null)
            sheet.ThreadedComments[payload.Target] = ThreadedCommentCloner.Clone(payload.ThreadedComment, ThreadedCommentIdPolicy.Preserve);
        if (payload.Hyperlink is not null)
            sheet.Hyperlinks[payload.Target] = payload.Hyperlink;
        if (payload.HyperlinkMetadata is not null)
            sheet.HyperlinkMetadata[payload.Target] = payload.HyperlinkMetadata;
        if (payload.RichTextRuns is not null)
            sheet.RichTextRuns[payload.Target] = payload.RichTextRuns;
        if (payload.PhoneticGuide is not null)
            sheet.CellPhoneticGuides[payload.Target] = payload.PhoneticGuide;
        if (payload.Sparkline is not null)
            sheet.Sparklines.Add(payload.Sparkline);
    }

    private static void RestoreCellSnapshot(Func<SheetId, Sheet> resolveSheet, CellSnapshot snapshot)
    {
        var sheet = resolveSheet(snapshot.Address.Sheet);
        if (snapshot.Cell is null)
        {
            sheet.ClearCell(snapshot.Address);
            RestoreStyleOnly(sheet, snapshot.Address, snapshot.StyleOnly);
        }
        else
        {
            sheet.SetCell(snapshot.Address, snapshot.Cell.Clone());
        }
    }

    private static void RestoreStyleOnly(Sheet sheet, CellAddress address, StyleId? styleId)
    {
        if (styleId.HasValue)
            sheet.SetStyleOnly(address.Row, address.Col, styleId.Value);
        else
            sheet.ClearStyleOnly(address.Row, address.Col);
    }

    private static void RestoreDictionary<TValue>(
        Func<SheetId, Sheet> resolveSheet,
        Func<Sheet, Dictionary<CellAddress, TValue>> selector,
        Dictionary<CellAddress, TValue>? snapshot,
        IReadOnlyList<CellAddress> affected)
    {
        foreach (var address in affected)
            selector(resolveSheet(address.Sheet)).Remove(address);

        if (snapshot is null)
            return;

        foreach (var (address, value) in snapshot)
            selector(resolveSheet(address.Sheet))[address] = value;
    }

    private static void RestoreAddressSet(
        Func<SheetId, Sheet> resolveSheet,
        Func<Sheet, HashSet<CellAddress>> selector,
        HashSet<CellAddress>? snapshot,
        IReadOnlyList<CellAddress> affected)
    {
        foreach (var address in affected)
            selector(resolveSheet(address.Sheet)).Remove(address);

        if (snapshot is null)
            return;

        foreach (var address in snapshot)
            selector(resolveSheet(address.Sheet)).Add(address);
    }

    private static bool HasComments(Sheet sheet, IReadOnlyList<CellAddress> addresses)
    {
        foreach (var address in addresses)
        {
            if (sheet.Comments.ContainsKey(address) || sheet.ThreadedComments.ContainsKey(address))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Builds a copy of <paramref name="table"/> relocated to <paramref name="newRange"/>. A pure
    /// move never resizes the table (same row/column count, same header/data/totals split), so
    /// unlike the insert/delete-row-or-column shift path this needs no column reconciliation --
    /// Columns/FilterColumns carry over unchanged. Native sort-state XML (which may embed the old
    /// range as a raw attribute) is left verbatim: an intentional, narrow residual limitation, no
    /// worse than the pre-existing fallback path which never touched structured tables at all.
    /// </summary>
    private static StructuredTableModel CloneStructuredTableWithRange(StructuredTableModel table, GridRange newRange)
    {
        var state = table.CaptureCopyState() with
        {
            Range = newRange,
            NativeAttributes = table.NativeAttributes is null
                ? null
                : new Dictionary<string, string>(table.NativeAttributes, StringComparer.Ordinal),
            NativeChildXmls = table.NativeChildXmls?.ToArray(),
            NativeAutoFilterAttributes = table.NativeAutoFilterAttributes is null
                ? null
                : new Dictionary<string, string>(table.NativeAutoFilterAttributes, StringComparer.Ordinal),
            NativeAutoFilterChildXmls = table.NativeAutoFilterChildXmls?.ToArray(),
            NativeStyleInfoAttributes = table.NativeStyleInfoAttributes is null
                ? null
                : new Dictionary<string, string>(table.NativeStyleInfoAttributes, StringComparer.Ordinal),
            NativeStyleInfoChildXmls = table.NativeStyleInfoChildXmls?.ToArray()
        };
        return StructuredTableModel.FromCopyState(state);
    }

    /// <summary>
    /// Moves DV and CF coverage that overlaps <paramref name="sourceRange"/> with the cells. Any
    /// portion of a rule range outside the moved cells remains at its original address.
    /// </summary>
    /// <summary>
    /// Cut and paste replaces the validation of the cells it lands on, as in Excel: a list rule on
    /// H2 is gone once D2:D4 (with or without its own rule) is pasted at H2. Takes the landing cells
    /// outside the cut block out of every rule (a rule left with no cells is removed) before the
    /// moved cells' own coverage is carried over by <see cref="MoveOverlappingRules"/>.
    /// </summary>
    private static void ClearValidationWhereCellsLand(Sheet sheet, GridRange sourceRange, CellAddress destination)
    {
        var landing = new GridRange(
            destination,
            new CellAddress(destination.Sheet, destination.Row + sourceRange.RowCount - 1, destination.Col + sourceRange.ColCount - 1));
        var landingOutsideSource = GridRangeSubtraction.Subtract(landing, sourceRange).ToList();
        if (landingOutsideSource.Count == 0)
            return;

        var changed = false;
        foreach (var rule in sheet.DataValidations.ToList())
        {
            var ranges = new[] { rule.AppliesTo }.Concat(rule.AdditionalRanges).ToList();
            if (!ranges.Any(range => landingOutsideSource.Any(range.Overlaps)))
                continue;

            var remaining = ranges;
            foreach (var cut in landingOutsideSource)
                remaining = remaining.SelectMany(range => range.Overlaps(cut) ? GridRangeSubtraction.Subtract(range, cut) : [range]).ToList();

            changed = true;
            if (remaining.Count == 0)
            {
                sheet.DataValidations.Remove(rule);
                continue;
            }

            rule.AppliesTo = remaining[0];
            rule.AdditionalRanges.Clear();
            rule.AdditionalRanges.AddRange(remaining.Skip(1));
        }

        if (changed)
            sheet.DataValidations.NotifyRulesChanged();
    }

    private static void MoveOverlappingRules(Sheet sheet, GridRange sourceRange, CellAddress destination)
    {
        var rowDelta = (long)destination.Row - sourceRange.Start.Row;
        var colDelta = (long)destination.Col - sourceRange.Start.Col;

        if (rowDelta == 0 && colDelta == 0)
            return;

        bool dvChanged = false;
        foreach (var rule in sheet.DataValidations)
        {
            var originalRanges = new[] { rule.AppliesTo }.Concat(rule.AdditionalRanges).ToList();
            var movedRanges = MoveRuleRangeSupport.MoveCoveredParts(originalRanges, sourceRange, rowDelta, colDelta);
            if (originalRanges.SequenceEqual(movedRanges))
                continue;

            rule.AppliesTo = movedRanges[0];
            rule.AdditionalRanges.Clear();
            rule.AdditionalRanges.AddRange(movedRanges.Skip(1));
            dvChanged = true;
        }

        if (dvChanged)
            sheet.DataValidations.NotifyRulesChanged();

        bool cfChanged = false;
        foreach (var rule in sheet.ConditionalFormats)
        {
            var originalRanges = new[] { rule.AppliesTo }.Concat(rule.AdditionalRanges ?? []).ToList();
            var movedRanges = MoveRuleRangeSupport.MoveCoveredParts(originalRanges, sourceRange, rowDelta, colDelta);
            if (originalRanges.SequenceEqual(movedRanges))
                continue;

            rule.AppliesTo = movedRanges[0];
            rule.AdditionalRanges = movedRanges.Count > 1 ? movedRanges.Skip(1).ToList() : null;
            cfChanged = true;
        }

        if (cfChanged)
            sheet.ConditionalFormats.NotifyRulesChanged();
    }

    private static GridRange TranslateRange(GridRange range, long rowDelta, long colDelta) =>
        new GridRange(
            new CellAddress(range.Start.Sheet, (uint)(range.Start.Row + rowDelta), (uint)(range.Start.Col + colDelta)),
            new CellAddress(range.End.Sheet,   (uint)(range.End.Row   + rowDelta), (uint)(range.End.Col   + colDelta)));

    /// <summary>
    /// Same as <see cref="TranslateRange"/> but also re-homes the range onto <paramref name="newSheet"/>
    /// -- used only for a cross-sheet move (R38-commands-cut-move-2-1/2-2), where the relocated merge
    /// or table range must carry the destination sheet's id, not the source's.
    /// </summary>
    private static GridRange TranslateRangeToSheet(GridRange range, SheetId newSheet, long rowDelta, long colDelta) =>
        new GridRange(
            new CellAddress(newSheet, (uint)(range.Start.Row + rowDelta), (uint)(range.Start.Col + colDelta)),
            new CellAddress(newSheet, (uint)(range.End.Row   + rowDelta), (uint)(range.End.Col   + colDelta)));

    private static int GetSafeListCapacity(long cellCount) =>
        cellCount is > 0 and <= 1_000_000 ? (int)cellCount : 0;

    private sealed record CellSnapshot(CellAddress Address, Cell? Cell, StyleId? StyleOnly);

    private sealed record MovePayload(
        CellAddress Target,
        Cell? Cell,
        StyleId? StyleOnly,
        string? Comment,
        string? CommentAuthor,
        bool CommentShown,
        ThreadedComment? ThreadedComment,
        string? Hyperlink,
        HyperlinkMetadata? HyperlinkMetadata,
        IReadOnlyList<CellTextRun>? RichTextRuns,
        CellPhoneticGuide? PhoneticGuide,
        SparklineModel? Sparkline);

    /// <summary>
    /// Relocates workbook-scoped (<see cref="Workbook.NamedRanges"/>) and sheet-scoped
    /// (<see cref="Workbook.ScopedNamedRanges"/>) defined names whose range falls entirely inside
    /// the moved <paramref name="sourceRange"/>, so the name continues to refer to the moved data at
    /// its new location instead of the now-vacated source (R16-structural-edit-shift-sweep-1).
    /// Unlike DV/CF rule coverage, a defined name is moved only when its entire range is contained
    /// by the moved cells; a partially-overlapping name continues to refer to its original range.
    /// R76-commands-cut-move-4-1: <paramref name="destination"/>'s sheet may differ from
    /// <paramref name="sourceRange"/>'s (a cross-sheet Cut+Paste) -- the re-anchored name's range is
    /// re-homed onto that destination sheet via <see cref="TranslateRangeToSheet"/> (a same-sheet
    /// move passes a destination on the same sheet, so this is a strict superset of the previous
    /// same-sheet-only behavior).
    /// </summary>
    private static void TranslateFullyContainedNamedRanges(Workbook workbook, GridRange sourceRange, CellAddress destination)
    {
        var rowDelta = (long)destination.Row - sourceRange.Start.Row;
        var colDelta = (long)destination.Col - sourceRange.Start.Col;
        if (rowDelta == 0 && colDelta == 0 && destination.Sheet == sourceRange.Start.Sheet)
            return;

        foreach (var (name, range) in workbook.NamedRanges.ToList())
        {
            if (sourceRange.Contains(range))
                workbook.NamedRanges[name] = TranslateRangeToSheet(range, destination.Sheet, rowDelta, colDelta);
            else if (TryRewritePartiallyMovedNamedRange(workbook, range, sourceRange, destination, out var updated))
                workbook.NamedRanges[name] = updated;
        }

        foreach (var ((name, scopeSheet), range) in workbook.ScopedNamedRanges.ToList())
        {
            if (sourceRange.Contains(range))
            {
                workbook.TryGetScopedNamedRangeMetadata(name, scopeSheet, out var metadata);
                workbook.DefineNamedRange(name, TranslateRangeToSheet(range, destination.Sheet, rowDelta, colDelta), metadata, scopeSheet);
            }
            else if (TryRewritePartiallyMovedNamedRange(workbook, range, sourceRange, destination, out var updated))
            {
                workbook.TryGetScopedNamedRangeMetadata(name, scopeSheet, out var metadata);
                workbook.DefineNamedRange(name, updated, metadata, scopeSheet);
            }
        }
    }

    /// <summary>
    /// A range-typed defined name that only PARTLY overlaps the moved block follows the same rules a
    /// formula reference to that range follows (Excel-verified): a cross-sheet cut that removes a
    /// whole edge strip of the range shrinks it, and a same-sheet single-cell cut of an endpoint that
    /// lands farther out along the range's own row/column stretches it. Everything else is left alone.
    /// </summary>
    private static bool TryRewritePartiallyMovedNamedRange(
        Workbook workbook, GridRange range, GridRange sourceRange, CellAddress destination, out GridRange updated)
    {
        updated = default;
        if (range.Start.Sheet != sourceRange.Start.Sheet)
            return false;

        if (destination.Sheet != sourceRange.Start.Sheet)
        {
            if (ShrinkRangeForCrossSheetCut(
                    range.Start.Row, range.Start.Col, range.End.Row, range.End.Col,
                    sourceRange.Start.Row, sourceRange.Start.Col, sourceRange.End.Row, sourceRange.End.Col)
                is not { } shrunk)
            {
                return false;
            }

            updated = new GridRange(
                new CellAddress(range.Start.Sheet, shrunk.Top, shrunk.Left),
                new CellAddress(range.Start.Sheet, shrunk.Bottom, shrunk.Right));
            return true;
        }

        var sheet = workbook.GetSheet(range.Start.Sheet);
        if (sheet is null)
            return false;

        var moveOp = CreateMoveRangeOp(sheet, sourceRange, destination);
        var text = $"{range.Start.ToA1()}:{range.End.ToA1()}";
        var rewritten = FormulaRewriter.Rewrite(text, moveOp, sheet.Name);
        if (rewritten is null)
            return false;

        try
        {
            var ast = new Parser(new Lexer(rewritten).Tokenize()).Parse();
            if (ast is not RangeRefNode rr || rr.SheetName is not null)
                return false;

            updated = new GridRange(
                new CellAddress(sheet.Id, rr.Start.Row, rr.Start.ColumnNumber),
                new CellAddress(sheet.Id, rr.End.Row, rr.End.ColumnNumber));
            return !updated.Equals(range);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Excel's rule when a block is cut from a sheet and pasted onto ANOTHER sheet while a range
    /// reference only partly overlaps it: if the overlap covers the range's full width (or full height)
    /// and touches its top/bottom (left/right) edge, the reference loses that strip; any other partial
    /// overlap (an interior strip, a corner, a partial edge) leaves the reference unchanged. Returns
    /// null when nothing changes (no overlap, full containment, or a non-edge overlap).
    /// </summary>
    private static (uint Top, uint Left, uint Bottom, uint Right)? ShrinkRangeForCrossSheetCut(
        uint rangeTop, uint rangeLeft, uint rangeBottom, uint rangeRight,
        uint cutTop, uint cutLeft, uint cutBottom, uint cutRight)
    {
        var top = Math.Min(rangeTop, rangeBottom);
        var bottom = Math.Max(rangeTop, rangeBottom);
        var left = Math.Min(rangeLeft, rangeRight);
        var right = Math.Max(rangeLeft, rangeRight);

        var overlapTop = Math.Max(top, cutTop);
        var overlapBottom = Math.Min(bottom, cutBottom);
        var overlapLeft = Math.Max(left, cutLeft);
        var overlapRight = Math.Min(right, cutRight);
        if (overlapTop > overlapBottom || overlapLeft > overlapRight)
            return null;

        var fullWidth = overlapLeft == left && overlapRight == right;
        var fullHeight = overlapTop == top && overlapBottom == bottom;
        if (fullWidth && fullHeight)
            return null; // fully contained: the whole range moves instead

        if (fullWidth && overlapTop == top)
            return (overlapBottom + 1, left, bottom, right);
        if (fullWidth && overlapBottom == bottom)
            return (top, left, overlapTop - 1, right);
        if (fullHeight && overlapLeft == left)
            return (top, overlapRight + 1, bottom, right);
        if (fullHeight && overlapRight == right)
            return (top, left, bottom, overlapLeft - 1);

        return null;
    }

    /// <summary>
    /// Relocates a chart's plain (non-verbatim) <see cref="ChartModel.DataRange"/> when it falls
    /// entirely inside the moved range, across every sheet in the workbook (a chart can be hosted on
    /// a different sheet than the data it plots — see <c>RowColumnShiftHelpers.PrintAndCharts.cs</c>).
    /// Verbatim series formulas are already rewritten above via
    /// <see cref="RowColumnShiftHelpers.RewriteChartVerbatimFormulas(Workbook, RewriteOperation)"/>;
    /// this covers the plain-DataRange chart case that formula rewriting does not touch
    /// (R16-structural-edit-shift-sweep-1, R16-chart-datasource-editing-2). R76-commands-cut-move-4-1:
    /// <paramref name="destinationSheet"/> may differ from <paramref name="sourceRange"/>'s sheet for a
    /// cross-sheet Cut+Paste; the DataRange is re-homed onto it via <see cref="TranslateRangeToSheet"/>.
    /// </summary>
    private static void TranslateFullyContainedChartDataRanges(
        Workbook workbook, GridRange sourceRange, SheetId destinationSheet, int rowDelta, int colDelta)
    {
        if (rowDelta == 0 && colDelta == 0 && destinationSheet == sourceRange.Start.Sheet)
            return;

        foreach (var hostSheet in workbook.Sheets)
        {
            foreach (var chart in hostSheet.Charts)
            {
                if (sourceRange.Contains(chart.DataRange))
                    chart.DataRange = TranslateRangeToSheet(chart.DataRange, destinationSheet, rowDelta, colDelta);
            }
        }
    }

    /// <summary>
    /// Relocates a sparkline's plain <see cref="SparklineModel.DataRange"/> when it falls entirely
    /// inside the moved range, mirroring <see cref="TranslateFullyContainedChartDataRanges"/> for
    /// <see cref="ChartModel.DataRange"/> (R24-sparklines-1). Like charts, a sparkline can be hosted
    /// on a different sheet than the data it plots, so every sheet in the workbook is checked, not
    /// just the sheet being moved. Sparklines whose own <see cref="SparklineModel.Location"/> falls
    /// inside <paramref name="sourceRange"/> are skipped here: those are relocated by
    /// <see cref="CaptureSourcePayloads"/>/<see cref="CloneSparklineAt"/> instead, which (R25-meta-3)
    /// also translates DataRange when it is fully contained in <paramref name="sourceRange"/> -- i.e.
    /// the sparkline and its data move together -- so the two methods cover disjoint cases and never
    /// double-translate the same sparkline. Returns the original (sparkline, DataRange) pairs so
    /// <see cref="Revert"/> can restore them via <see cref="RestoreSparklineDataRanges"/>.
    /// R76-commands-cut-move-4-1: <paramref name="destinationSheet"/> may differ from
    /// <paramref name="sourceRange"/>'s sheet for a cross-sheet Cut+Paste; the DataRange is re-homed
    /// onto it via <see cref="TranslateRangeToSheet"/>.
    /// </summary>
    private static List<(SparklineModel Sparkline, GridRange OriginalDataRange)> TranslateFullyContainedSparklineDataRanges(
        Workbook workbook, GridRange sourceRange, SheetId destinationSheet, int rowDelta, int colDelta)
    {
        var snapshot = new List<(SparklineModel, GridRange)>();
        if (rowDelta == 0 && colDelta == 0 && destinationSheet == sourceRange.Start.Sheet)
            return snapshot;

        foreach (var hostSheet in workbook.Sheets)
        {
            foreach (var sparkline in hostSheet.Sparklines)
            {
                if (sourceRange.Contains(sparkline.Location))
                    continue;

                if (sourceRange.Contains(sparkline.DataRange))
                {
                    snapshot.Add((sparkline, sparkline.DataRange));
                    sparkline.DataRange = TranslateRangeToSheet(sparkline.DataRange, destinationSheet, rowDelta, colDelta);
                }
            }
        }

        return snapshot;
    }

    private static void RestoreSparklineDataRanges(List<(SparklineModel Sparkline, GridRange OriginalDataRange)>? snapshot)
    {
        if (snapshot is null)
            return;

        foreach (var (sparkline, originalDataRange) in snapshot)
            sparkline.DataRange = originalDataRange;
    }

    /// <summary>
    /// Captures the sparkline (if any) hosted at each of <paramref name="addresses"/>, keyed by its
    /// <see cref="SparklineModel.Location"/>. Sparklines live in <see cref="Sheet.Sparklines"/> — a
    /// flat list rather than a per-address dictionary like Comments/Hyperlinks — so this (and
    /// <see cref="RemoveSparklineAt"/>/<see cref="RestoreSparklines"/>/<see cref="CloneSparklineAt"/>)
    /// gives the move the same capture/clear/write/restore shape used for the dictionary-backed
    /// per-cell state above (R16-structural-edit-shift-sweep-3). Addresses are grouped by their
    /// resolved sheet so a cross-sheet move (R38-commands-cut-move-2-1) captures source-side and
    /// destination-side sparklines from their own Sheet.Sparklines list.
    /// </summary>
    private static Dictionary<CellAddress, SparklineModel> CaptureSparklinesByLocation(
        Func<SheetId, Sheet> resolveSheet, IReadOnlyList<CellAddress> addresses)
    {
        var snapshot = new Dictionary<CellAddress, SparklineModel>();
        foreach (var sheetGroup in addresses.GroupBy(address => resolveSheet(address.Sheet)))
        {
            var sheet = sheetGroup.Key;
            if (sheet.Sparklines.Count == 0)
                continue;

            var addressSet = new HashSet<CellAddress>(sheetGroup);
            foreach (var sparkline in sheet.Sparklines)
            {
                if (addressSet.Contains(sparkline.Location))
                    snapshot[sparkline.Location] = sparkline;
            }
        }

        return snapshot;
    }

    private static void RemoveSparklineAt(Sheet sheet, CellAddress address)
    {
        for (var i = sheet.Sparklines.Count - 1; i >= 0; i--)
        {
            if (sheet.Sparklines[i].Location == address)
                sheet.Sparklines.RemoveAt(i);
        }
    }

    /// <summary>
    /// Restores <see cref="Sheet.Sparklines"/> from a snapshot captured by
    /// <see cref="CaptureSparklinesByLocation"/>: removes whatever now sits at each affected address
    /// (the moved/cloned sparklines written during Apply) and re-adds the original snapshotted
    /// instances, mirroring <see cref="RestoreDictionary{TValue}"/>.
    /// </summary>
    private static void RestoreSparklines(
        Func<SheetId, Sheet> resolveSheet,
        Dictionary<CellAddress, SparklineModel>? snapshot,
        IReadOnlyList<CellAddress> affected)
    {
        foreach (var address in affected)
            RemoveSparklineAt(resolveSheet(address.Sheet), address);

        if (snapshot is null)
            return;

        foreach (var (address, sparkline) in snapshot)
            resolveSheet(address.Sheet).Sparklines.Add(sparkline);
    }

    // Manual field-by-field clone: SparklineModel is a mutable class (not a record), so there is no
    // built-in `with` copy. A clone (rather than reusing the source instance with a mutated
    // Location) is required here because the source instance is also held by _sparklineSnapshot for
    // undo — mutating it in place would corrupt that snapshot's recorded source-cell state.
    internal static SparklineModel CloneSparklineAt(SparklineModel source, CellAddress location, GridRange dataRange, Guid? id = null) => new()
    {
        Id = id ?? source.Id,
        DataRange = dataRange,
        Location = location,
        Kind = source.Kind,
        GroupId = source.GroupId,
        ShowMarkers = source.ShowMarkers,
        ShowHighPoint = source.ShowHighPoint,
        ShowLowPoint = source.ShowLowPoint,
        ShowFirstPoint = source.ShowFirstPoint,
        ShowLastPoint = source.ShowLastPoint,
        ShowNegativePoints = source.ShowNegativePoints,
        ShowAxis = source.ShowAxis,
        DisplayHidden = source.DisplayHidden,
        RightToLeft = source.RightToLeft,
        SeriesColor = source.SeriesColor,
        NegativeColor = source.NegativeColor,
        AxisColor = source.AxisColor,
        MarkersColor = source.MarkersColor,
        HighPointColor = source.HighPointColor,
        LowPointColor = source.LowPointColor,
        FirstPointColor = source.FirstPointColor,
        LastPointColor = source.LastPointColor,
        LineWeight = source.LineWeight,
        MinAxisType = source.MinAxisType,
        MaxAxisType = source.MaxAxisType,
        ManualMin = source.ManualMin,
        ManualMax = source.ManualMax,
        DisplayEmptyCellsAs = source.DisplayEmptyCellsAs,
        DateAxisRange = source.DateAxisRange,
    };

    // ── Cross-sheet formula reference rewrite (R38-commands-cut-move-2-1) ──────────────────────
    // FormulaRewriter's MoveRangeOp/RewriteCellRefMove only ever adjusts a matched reference's
    // row/col -- it has no notion of "the formula's host sheet changed" and never touches
    // CellRefNode.SheetName. That's correct for a same-sheet move (RowColumnShiftHelpers.
    // RewriteAllFormulas above), but wrong for a cross-sheet one: Excel's real Cut/Move rule is
    // that a moved formula keeps pointing at exactly what it pointed at before, so any reference
    // that stays behind on the source sheet (i.e. it is NOT part of the moved range) must gain an
    // explicit source-sheet qualifier once its host formula relocates to a different sheet, and any
    // reference that also moves (points inside the moved range, so it moves along with it) is
    // shifted by the same row/col delta and left sheet-implicit at the new (destination) host. The
    // functions below are a small, self-contained AST rewrite that implements exactly that rule,
    // reusing FormulaRewriter's own Lexer/Parser/FormulaSerializer/FormulaNode building blocks
    // (all public) without needing to add a new RewriteOperation case to FormulaRewriter.cs itself.

    private sealed record CrossSheetMoveOp(
        string SourceSheetName,
        string DestSheetName,
        uint SourceStartRow,
        uint SourceStartCol,
        uint SourceEndRow,
        uint SourceEndCol,
        int RowDelta,
        int ColDelta);

    /// <summary>
    /// Mirrors <see cref="RowColumnShiftHelpers.RewriteAllFormulas"/>'s full-workbook scan, but using
    /// <see cref="RewriteFormulaCrossSheet"/> instead of <c>FormulaRewriter.Rewrite</c> so that both
    /// the moved cells' own formulas AND any other formula elsewhere in the workbook that references
    /// a moved cell get the sheet-aware fixup described above.
    /// </summary>
    private static void RewriteAllFormulasCrossSheet(
        Workbook workbook, CrossSheetMoveOp op, Dictionary<CellAddress, string> snapshot)
    {
        foreach (var sheet in workbook.Sheets)
        {
            var hostIsSourceSheet = string.Equals(sheet.Name, op.SourceSheetName, StringComparison.OrdinalIgnoreCase);
            foreach (var addr in sheet.EnumerateFormulaCells())
            {
                var cell = sheet.GetCell(addr);
                if (cell?.FormulaText is null)
                    continue;

                var hostIsMoving = hostIsSourceSheet && IsInSourceRange(op, addr.Row, addr.Col);
                var rewritten = RewriteFormulaCrossSheet(cell.FormulaText, op, sheet.Name, hostIsMoving);
                if (rewritten is null)
                    continue;

                snapshot[addr] = cell.FormulaText;
                RowColumnShiftHelpers.SetFormulaTextPreservingArrayIdentity(cell, rewritten);
            }
        }
    }

    /// <summary>
    /// Rewrites every modeled chart source formula after a cross-sheet cell move. Charts remain
    /// anchored to their original worksheet, so unqualified references continue to resolve there;
    /// references to moved cells become explicitly qualified to the destination worksheet.
    /// The caller captures the shared chart-formula snapshot first so undo and the command no-op
    /// contract see the same workbook-wide fields.
    /// </summary>
    private static void RewriteChartFormulasCrossSheet(Workbook workbook, CrossSheetMoveOp op)
    {
        foreach (var sheet in workbook.Sheets)
        {
            foreach (var chart in sheet.Charts)
            {
                ChartFormulaFieldTransformer.Transform(
                    chart,
                    formula => RewriteChartReferenceFormulaCrossSheet(formula, op, sheet.Name));
            }
        }
    }

    private static string? RewriteChartReferenceFormulaCrossSheet(
        string? formula, CrossSheetMoveOp op, string hostSheetName)
    {
        if (formula is null)
            return null;

        var hasPrefix = formula.StartsWith('=');
        var body = hasPrefix ? formula[1..] : formula;
        var hasParenthesizedUnion = body.Length >= 2 && body[0] == '(' && body[^1] == ')';
        var inner = hasParenthesizedUnion ? body[1..^1] : body;
        var areas = hasParenthesizedUnion ? SplitOnUnquotedCommas(inner) : [inner];
        var changed = false;
        for (var i = 0; i < areas.Length; i++)
        {
            var rewritten = RewriteFormulaCrossSheet(areas[i], op, hostSheetName, hostIsMoving: false);
            if (rewritten is null || rewritten == areas[i])
                continue;

            areas[i] = rewritten;
            changed = true;
        }

        if (!changed)
            return null;

        var rewrittenBody = string.Join(',', areas);
        if (hasParenthesizedUnion)
            rewrittenBody = "(" + rewrittenBody + ")";
        return hasPrefix ? "=" + rewrittenBody : rewrittenBody;
    }

    private static string[] SplitOnUnquotedCommas(string text)
    {
        var parts = new List<string>();
        var start = 0;
        var inQuote = false;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (character == '\'')
            {
                if (inQuote && index + 1 < text.Length && text[index + 1] == '\'')
                    index++;
                else
                    inQuote = !inQuote;
            }
            else if (character == ',' && !inQuote)
            {
                parts.Add(text[start..index]);
                start = index + 1;
            }
        }

        parts.Add(text[start..]);
        return parts.ToArray();
    }

    private static bool MoveOverlappingRulesAcrossSheets(
        Workbook workbook,
        Sheet sourceSheet,
        Sheet destinationSheet,
        GridRange sourceRange,
        CellAddress destination,
        CrossSheetMoveOp op,
        Dictionary<Guid, string?> cfFormulaSnapshot,
        Dictionary<(Guid Id, int Slot), string?> cfThresholdSnapshot,
        Dictionary<(Guid Id, int Slot), string?> dvFormulaSnapshot)
    {
        var changed = false;
        var movedConditionalFormatIds = new HashSet<Guid>();
        var movedDataValidationIds = new HashSet<Guid>();
        var destinationConditionalFormats = new List<ConditionalFormat>();
        var destinationDataValidations = new List<DataValidation>();
        var nextPriority = destinationSheet.ConditionalFormats.Count == 0
            ? 1
            : destinationSheet.ConditionalFormats.Max(rule => rule.Priority) + 1;

        foreach (var rule in sourceSheet.DataValidations.ToList())
        {
            var partition = SplitRuleRangesAcrossSheets(
                new[] { rule.AppliesTo }.Concat(rule.AdditionalRanges),
                sourceRange,
                destination.Sheet,
                op.RowDelta,
                op.ColDelta);
            if (partition.DestinationRanges.Count == 0)
                continue;

            changed = true;
            if (partition.SourceRanges.Count == 0)
            {
                sourceSheet.DataValidations.Remove(rule);
            }
            else
            {
                rule.AppliesTo = partition.SourceRanges[0];
                rule.AdditionalRanges.Clear();
                rule.AdditionalRanges.AddRange(partition.SourceRanges.Skip(1));
                sourceSheet.DataValidations.NotifyRulesChanged();
            }

            var clone = rule.CloneWithNewIdentity(
                partition.DestinationRanges[0],
                partition.DestinationRanges.Skip(1));
            destinationDataValidations.Add(clone);
            movedDataValidationIds.Add(clone.Id);
        }

        foreach (var rule in sourceSheet.ConditionalFormats.ToList())
        {
            var partition = SplitRuleRangesAcrossSheets(
                new[] { rule.AppliesTo }.Concat(rule.AdditionalRanges ?? []),
                sourceRange,
                destination.Sheet,
                op.RowDelta,
                op.ColDelta);
            if (partition.DestinationRanges.Count == 0)
                continue;

            changed = true;
            if (partition.SourceRanges.Count == 0)
            {
                sourceSheet.ConditionalFormats.Remove(rule);
            }
            else
            {
                rule.AppliesTo = partition.SourceRanges[0];
                rule.AdditionalRanges = partition.SourceRanges.Count > 1
                    ? partition.SourceRanges.Skip(1).ToList()
                    : null;
                sourceSheet.ConditionalFormats.NotifyRulesChanged();
            }

            var clone = rule.Clone(Guid.NewGuid());
            clone.AppliesTo = partition.DestinationRanges[0];
            clone.AdditionalRanges = partition.DestinationRanges.Count > 1
                ? partition.DestinationRanges.Skip(1).ToList()
                : null;
            clone.Priority = nextPriority++;
            destinationConditionalFormats.Add(clone);
            movedConditionalFormatIds.Add(clone.Id);
        }

        if (destinationDataValidations.Count > 0)
        {
            destinationSheet.DataValidations.AddRange(destinationDataValidations);
            destinationSheet.DataValidations.NotifyRulesChanged();
        }
        if (destinationConditionalFormats.Count > 0)
        {
            destinationSheet.ConditionalFormats.AddRange(destinationConditionalFormats);
            destinationSheet.ConditionalFormats.NotifyRulesChanged();
        }

        foreach (var sheet in workbook.Sheets)
        {
            var sheetChanged = false;
            foreach (var rule in sheet.ConditionalFormats)
            {
                var hostIsMoving = movedConditionalFormatIds.Contains(rule.Id);
                var formulaHostSheet = hostIsMoving ? sourceSheet.Name : sheet.Name;
                if (rule.FormulaText is { } formula)
                {
                    var rewritten = RewriteFormulaCrossSheet(formula, op, formulaHostSheet, hostIsMoving);
                    if (rewritten is not null && rewritten != formula)
                    {
                        cfFormulaSnapshot[rule.Id] = formula;
                        rule.FormulaText = rewritten;
                        sheetChanged = true;
                        changed = true;
                    }
                }

                RewriteRuleThreshold(1, rule.MinThresholdType, rule.MinThresholdValue);
                RewriteRuleThreshold(2, rule.MidThresholdType, rule.MidThresholdValue);
                RewriteRuleThreshold(3, rule.MaxThresholdType, rule.MaxThresholdValue);
                RewriteRuleThreshold(4, rule.DataBarMinThresholdType, rule.DataBarMinThresholdValue);
                RewriteRuleThreshold(5, rule.DataBarMaxThresholdType, rule.DataBarMaxThresholdValue);
                for (var index = 0; index < rule.IconSetThresholds.Count; index++)
                {
                    var threshold = rule.IconSetThresholds[index];
                    if (threshold.Type != CfThresholdType.Formula || threshold.Value is not { } value)
                        continue;
                    var rewritten = RewriteFormulaCrossSheet(value, op, formulaHostSheet, hostIsMoving);
                    if (rewritten is null || rewritten == value)
                        continue;

                    cfThresholdSnapshot[(rule.Id, 10 + index)] = value;
                    rule.IconSetThresholds[index] = threshold with { Value = rewritten };
                    sheetChanged = true;
                    changed = true;
                }

                void RewriteRuleThreshold(int slot, CfThresholdType type, string? value)
                {
                    if (type != CfThresholdType.Formula || value is null)
                        return;
                    var rewritten = RewriteFormulaCrossSheet(value, op, formulaHostSheet, hostIsMoving);
                    if (rewritten is null || rewritten == value)
                        return;

                    cfThresholdSnapshot[(rule.Id, slot)] = value;
                    switch (slot)
                    {
                        case 1: rule.MinThresholdValue = rewritten; break;
                        case 2: rule.MidThresholdValue = rewritten; break;
                        case 3: rule.MaxThresholdValue = rewritten; break;
                        case 4: rule.DataBarMinThresholdValue = rewritten; break;
                        case 5: rule.DataBarMaxThresholdValue = rewritten; break;
                    }
                    sheetChanged = true;
                    changed = true;
                }
            }

            foreach (var rule in sheet.DataValidations)
            {
                var hostIsMoving = movedDataValidationIds.Contains(rule.Id);
                var formulaHostSheet = hostIsMoving ? sourceSheet.Name : sheet.Name;
                RewriteValidationFormula(rule, slot: 1, rule.Formula1);
                RewriteValidationFormula(rule, slot: 2, rule.Formula2);

                void RewriteValidationFormula(DataValidation validation, int slot, string? formula)
                {
                    if (formula is null)
                        return;
                    var rewritten = RewriteFormulaCrossSheet(formula, op, formulaHostSheet, hostIsMoving);
                    // Keep a List source's leading '=' (the serializer drops it), or "=$A$2:$A$13"
                    // would turn into the literal one-item list "$A$2:$A$13".
                    if (rewritten is not null && formula.StartsWith('=') && !rewritten.StartsWith('='))
                        rewritten = "=" + rewritten;
                    if (rewritten is null || rewritten == formula)
                        return;

                    dvFormulaSnapshot[(validation.Id, slot)] = formula;
                    if (slot == 1)
                        validation.Formula1 = rewritten;
                    else
                        validation.Formula2 = rewritten;
                    sheetChanged = true;
                    changed = true;
                }
            }

            if (sheetChanged)
            {
                sheet.ConditionalFormats.NotifyRulesChanged();
                sheet.DataValidations.NotifyRulesChanged();
            }
        }

        return changed;
    }

    private static (List<GridRange> SourceRanges, List<GridRange> DestinationRanges) SplitRuleRangesAcrossSheets(
        IEnumerable<GridRange> ranges,
        GridRange sourceRange,
        SheetId destinationSheet,
        long rowDelta,
        long columnDelta)
    {
        var sourceRanges = new List<GridRange>();
        var destinationRanges = new List<GridRange>();
        foreach (var range in ranges)
        {
            if (!range.Overlaps(sourceRange))
            {
                AddUncovered(sourceRanges, range);
                continue;
            }

            foreach (var remainder in GridRangeSubtraction.Subtract(range, sourceRange))
                AddUncovered(sourceRanges, remainder);

            var top = Math.Max(range.Start.Row, sourceRange.Start.Row);
            var bottom = Math.Min(range.End.Row, sourceRange.End.Row);
            var left = Math.Max(range.Start.Col, sourceRange.Start.Col);
            var right = Math.Min(range.End.Col, sourceRange.End.Col);
            var intersection = new GridRange(
                new CellAddress(sourceRange.Start.Sheet, top, left),
                new CellAddress(sourceRange.Start.Sheet, bottom, right));
            var moved = TranslateRangeToSheet(intersection, destinationSheet, rowDelta, columnDelta);
            AddUncovered(destinationRanges, moved);
        }

        return (sourceRanges, destinationRanges);

        static void AddUncovered(List<GridRange> target, GridRange candidate)
        {
            var uncovered = new List<GridRange> { candidate };
            foreach (var existing in target)
                uncovered = uncovered.SelectMany(range => GridRangeSubtraction.Subtract(range, existing)).ToList();
            target.AddRange(uncovered);
        }
    }

    private static void RewriteNamedFormulasCrossSheet(
        Workbook workbook,
        CrossSheetMoveOp op,
        string hostSheetName,
        Dictionary<string, string> snapshot,
        Dictionary<(string Name, SheetId Sheet), string> scopedSnapshot)
    {
        foreach (var name in workbook.NamedFormulas.Keys.ToList())
        {
            var original = workbook.NamedFormulas[name];
            var rewritten = RewriteFormulaCrossSheet(original, op, hostSheetName, hostIsMoving: false);
            if (rewritten is null || rewritten == original)
                continue;

            snapshot[name] = original;
            workbook.NamedFormulas[name] = rewritten;
        }

        foreach (var ((name, sheetId), original) in workbook.ScopedNamedFormulas.ToList())
        {
            var scopeName = workbook.GetSheet(sheetId)?.Name ?? hostSheetName;
            var rewritten = RewriteFormulaCrossSheet(original, op, scopeName, hostIsMoving: false);
            if (rewritten is null || rewritten == original)
                continue;

            scopedSnapshot[(name, sheetId)] = original;
            workbook.DefineNamedFormula(name, rewritten, sheetId);
        }
    }

    private static bool IsInSourceRange(CrossSheetMoveOp op, uint row, uint col) =>
        row >= op.SourceStartRow && row <= op.SourceEndRow &&
        col >= op.SourceStartCol && col <= op.SourceEndCol;

    private static string? RewriteFormulaCrossSheet(
        string formulaText, CrossSheetMoveOp op, string hostSheetName, bool hostIsMoving)
    {
        try
        {
            var tokens = new Lexer(formulaText).Tokenize();
            var ast = new Parser(tokens).Parse();
            bool changed = false;
            var rewritten = RewriteNodeCrossSheet(ast, op, hostSheetName, hostIsMoving, ref changed);
            return changed ? FormulaSerializer.Serialize(rewritten) : null;
        }
        catch
        {
            return null; // malformed formula — leave untouched
        }
    }

    private static FormulaNode RewriteNodeCrossSheet(
        FormulaNode node, CrossSheetMoveOp op, string hostSheetName, bool hostIsMoving, ref bool changed)
    {
        return node switch
        {
            CellRefNode cr => RewriteCellRefCrossSheet(cr, op, hostSheetName, hostIsMoving, ref changed),
            RangeRefNode rr => RewriteRangeCrossSheet(rr, op, hostSheetName, hostIsMoving, ref changed),
            FullColumnRangeRefNode fcr => RewriteFullColumnRangeCrossSheet(fcr, op, hostIsMoving, ref changed),
            FullRowRangeRefNode frr => RewriteFullRowRangeCrossSheet(frr, op, hostIsMoving, ref changed),
            BinaryOpNode b => b with
            {
                Left = RewriteNodeCrossSheet(b.Left, op, hostSheetName, hostIsMoving, ref changed),
                Right = RewriteNodeCrossSheet(b.Right, op, hostSheetName, hostIsMoving, ref changed)
            },
            UnaryOpNode u => u with
            {
                Operand = RewriteNodeCrossSheet(u.Operand, op, hostSheetName, hostIsMoving, ref changed)
            },
            FunctionCallNode f => RewriteFunctionArgsCrossSheet(f, op, hostSheetName, hostIsMoving, ref changed),
            _ => node // NumberNode, StringNode, BooleanNode, NamedRangeNode, StructuredReferenceNode,
                      // StructuredCurrentRowReferenceNode, ArrayConstantNode, ErrorNode,
                      // OmittedArgumentNode -- none carry sheet/cell-address state a Move affects.
        };
    }

    private static FunctionCallNode RewriteFunctionArgsCrossSheet(
        FunctionCallNode f, CrossSheetMoveOp op, string hostSheetName, bool hostIsMoving, ref bool changed)
    {
        var newArgs = new List<FormulaNode>(f.Arguments.Count);
        foreach (var arg in f.Arguments)
            newArgs.Add(RewriteNodeCrossSheet(arg, op, hostSheetName, hostIsMoving, ref changed));
        return f with { Arguments = newArgs };
    }

    private static FormulaNode RewriteCellRefCrossSheet(
        CellRefNode cr, CrossSheetMoveOp op, string hostSheetName, bool hostIsMoving, ref bool changed)
    {
        // An unqualified reference implicitly resolves against whatever sheet the formula
        // currently lives on (hostSheetName), the same convention FormulaRewriter itself uses.
        var effectiveSheet = cr.SheetName ?? hostSheetName;
        if (!string.Equals(effectiveSheet, op.SourceSheetName, StringComparison.OrdinalIgnoreCase))
            return cr;

        if (IsInSourceRange(op, cr.Row, cr.ColumnNumber))
        {
            long newRow = (long)cr.Row + op.RowDelta;
            long newCol = (long)cr.ColumnNumber + op.ColDelta;
            if (newRow < 1 || newRow > CellAddress.MaxRow || newCol < 1 || newCol > CellAddress.MaxCol)
            {
                changed = true;
                return new ErrorNode(ErrorValue.Ref);
            }

            changed = true;
            return cr with
            {
                Row = (uint)newRow,
                ColumnName = CellAddress.NumberToColumnName((uint)newCol),
                SheetName = hostIsMoving ? null : op.DestSheetName
            };
        }

        // The target cell stays behind on the source sheet. If the host formula itself is moving
        // to the destination sheet, an implicit reference must gain an explicit source-sheet
        // qualifier so it keeps pointing at the untouched cell instead of silently resolving
        // against the new (destination) host sheet.
        if (hostIsMoving && cr.SheetName is null)
        {
            changed = true;
            return cr with { SheetName = op.SourceSheetName };
        }

        return cr;
    }

    private static FormulaNode RewriteRangeCrossSheet(
        RangeRefNode rr, CrossSheetMoveOp op, string hostSheetName, bool hostIsMoving, ref bool changed)
    {
        if (rr.EndSheetName is not null)
            return rr; // 3-D sheet-span reference: out of scope, left untouched (matches
                       // FormulaRewriter's own conservative handling of spans for structural ops).

        // An unqualified range implicitly resolves against whatever sheet the formula currently
        // lives on (hostSheetName), the same convention FormulaRewriter itself uses.
        var effectiveSheet = rr.SheetName ?? hostSheetName;
        if (!string.Equals(effectiveSheet, op.SourceSheetName, StringComparison.OrdinalIgnoreCase))
            return rr;

        var startInSource = IsInSourceRange(op, rr.Start.Row, rr.Start.ColumnNumber);
        var endInSource = IsInSourceRange(op, rr.End.Row, rr.End.ColumnNumber);

        if (startInSource && endInSource)
        {
            var newStart = ShiftCellRefCrossSheet(rr.Start, op, ref changed);
            var newEnd = ShiftCellRefCrossSheet(rr.End, op, ref changed);
            if (newStart is ErrorNode || newEnd is ErrorNode)
            {
                changed = true;
                return new ErrorNode(ErrorValue.Ref);
            }

            changed = true;
            return rr with
            {
                Start = (CellRefNode)newStart,
                End = (CellRefNode)newEnd,
                SheetName = hostIsMoving ? null : op.DestSheetName
            };
        }

        // Partial overlap. Excel (COM-verified) shrinks the reference when the cut block removes a
        // whole edge strip of the range (e.g. SUM(E1:E3) after E3 moves to another sheet becomes
        // SUM(E1:E2)); an interior strip, a corner or a partial edge leaves it unchanged. The
        // remaining part stays on the source sheet, so a host formula that itself relocates must
        // qualify it.
        var shrunk = ShrinkRangeForCrossSheetCut(
            rr.Start.Row, rr.Start.ColumnNumber, rr.End.Row, rr.End.ColumnNumber,
            op.SourceStartRow, op.SourceStartCol, op.SourceEndRow, op.SourceEndCol);
        var sheetName = hostIsMoving && rr.SheetName is null ? op.SourceSheetName : rr.SheetName;
        if (shrunk is { } part)
        {
            changed = true;
            return rr with
            {
                Start = rr.Start with { Row = part.Top, ColumnName = CellAddress.NumberToColumnName(part.Left) },
                End = rr.End with { Row = part.Bottom, ColumnName = CellAddress.NumberToColumnName(part.Right) },
                SheetName = sheetName
            };
        }

        if (!string.Equals(sheetName, rr.SheetName, StringComparison.Ordinal))
        {
            changed = true;
            return rr with { SheetName = sheetName };
        }

        return rr;
    }

    private static FormulaNode ShiftCellRefCrossSheet(CellRefNode cr, CrossSheetMoveOp op, ref bool changed)
    {
        long newRow = (long)cr.Row + op.RowDelta;
        long newCol = (long)cr.ColumnNumber + op.ColDelta;
        if (newRow < 1 || newRow > CellAddress.MaxRow || newCol < 1 || newCol > CellAddress.MaxCol)
        {
            changed = true;
            return new ErrorNode(ErrorValue.Ref);
        }

        changed = true;
        return cr with { Row = (uint)newRow, ColumnName = CellAddress.NumberToColumnName((uint)newCol) };
    }

    private static FormulaNode RewriteFullColumnRangeCrossSheet(
        FullColumnRangeRefNode fcr, CrossSheetMoveOp op, bool hostIsMoving, ref bool changed)
    {
        // A whole-column reference is never "fully contained" in a bounded rectangular move range
        // (it spans every row), so the only cross-sheet fixup that ever applies here is requalifying
        // an implicit reference when its own host formula relocates to a different sheet.
        if (hostIsMoving && fcr.SheetName is null)
        {
            changed = true;
            return fcr with { SheetName = op.SourceSheetName };
        }

        return fcr;
    }

    private static FormulaNode RewriteFullRowRangeCrossSheet(
        FullRowRangeRefNode frr, CrossSheetMoveOp op, bool hostIsMoving, ref bool changed)
    {
        if (hostIsMoving && frr.SheetName is null)
        {
            changed = true;
            return frr with { SheetName = op.SourceSheetName };
        }

        return frr;
    }
}
