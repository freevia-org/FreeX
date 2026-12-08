using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private BodyKeepPass? _bodyKeepPass;
    private sealed class BodyKeepPass : IDisposable
    {
        private readonly DocumentView _view;
        private readonly BodyKeepPass? _previous;
        internal readonly HashSet<int> Hidden;
        internal readonly Dictionary<int, KeepMeasuredTable> Tables = [];
        private readonly Dictionary<int, double> _capacities = [];
        private readonly double _baseCapacity;
        internal int HandledThrough = -1;
        internal BodyKeepPass(DocumentView view, IEnumerable<int> hidden)
        {
            _view = view; _previous = view._bodyKeepPass; Hidden = hidden.ToHashSet();
            // Header stabilization and footnote allocation publish capacities BETWEEN synchronous
            // RunBodyLayoutBlocks passes. Capture their values once, before any head is placed;
            // section-count/header/note convergence starts a new pass and a new certificate.
            _baseCapacity = Math.Max(0, view._surfacePlan.TextAreaHeightDip);
            foreach (var area in view._surfacePlan.HeaderBodyAreas)
                _capacities.TryAdd(area.LogicalPageIndex, Math.Max(0, _baseCapacity
                    - (area.Status == DocumentHeaderBodyAreaStatus.Reserved ? area.TopInsetDip : 0)));
            foreach (var (page, band) in view._footnoteBandHeightByPage)
                _capacities[page] = Math.Max(0, Capacity(page) - Math.Max(0, band));
            view._bodyKeepPass = this;
        }
        internal double Capacity(int page) => _capacities.TryGetValue(page, out var value) ? value : _baseCapacity;
        internal double MinimumCapacityFrom(int page)
        {
            // Checking ALL known later pages is conservative and avoids a guessed row/repeat page
            // horizon. Unmeasured pages use the same unreserved base capacity as the live surface.
            var minimum = _baseCapacity;
            foreach (var (index, capacity) in _capacities)
                if (index >= page) minimum = Math.Min(minimum, capacity);
            return minimum;
        }
        public void Dispose() { Tables.Clear(); _view._bodyKeepPass = _previous; }
    }
    private sealed record KeepMeasuredTable(Table Source, double[] Heights,
        IReadOnlyList<DocumentKeepRowGroup> Groups, int[] HeaderRows, double PageCapacity);
    private sealed record KeepMeasuredCell(TableCell Cell, int CellIndex, int StartCol, int Span,
        List<List<CellWrappedLine>> CellParas, List<(double Before, double After)> ParagraphSpacings,
        List<double> MarkerInsets, RunFormatting Fmt);
    private sealed record KeepMeasuredRow(double Height, List<KeepMeasuredCell> Cells);

    private bool BodyKeepHandled(int block) => block >= 0 && _bodyKeepPass is { } pass && block <= pass.HandledThrough;
    private double KeepPageCapacity(int page) => _bodyKeepPass is { } pass ? pass.Capacity(page)
        : AvailableBodyHeightForPage(page, _footnoteBandHeightByPage.TryGetValue(page, out var band) ? band : 0);

    private void PrepareBodyKeep(int block, Paragraph paragraph, double width, double listInset)
    {
        var pass = _bodyKeepPass;
        // Multi-column, note projections and object-wrap placement retain their existing paths.
        if (pass is null || BodyKeepHandled(block) || _viewMode != DocumentViewMode.PrintLayout || _layoutTextAreaHeight <= 0
            || _colCount != 1 || HasLiveNoteBinding
            || listInset != 0 || _wrapExclusions.Count != 0
            || !ResolveBodyParagraphLayoutFormatting(block, paragraph).KeepWithNext) return;
        // Paragraph-only chains require the same future-page proof as table-leading chains.
        if (!TryGetUniformKeepCapacity(out var uniformCapacity)) return;
        var units = new List<DocumentKeepUnit>(); var indices = new List<int>(); var terminalCertified = false;
        var page = Math.Max(0, (int)(_layoutContentY / _layoutTextAreaHeight));
        var freshCapacity = Math.Min(KeepPageCapacity(page + 1), uniformCapacity);
        var currentCapacity = Math.Min(KeepPageCapacity(page), uniformCapacity);
        for (var index = block; index < _doc.Blocks.Count; index++)
        {
            if (pass.Hidden.Contains(index)) continue;
            if (_doc.Blocks[index] is Paragraph next)
            {
                var pf = ResolveBodyParagraphLayoutFormatting(index, next);
                // A continuous section can change the layout context without a physical page
                // barrier. It is not a certificate that the outgoing keep has been cancelled.
                if (next.SectionBreak is { BreakKind: SectionBreakKind.Continuous }) return;
                if (index != block && pf.PageBreakBefore)
                {
                    units[^1] = units[^1] with { BarrierAfter = true };
                    terminalCertified = true; break;
                }
                if (!TryMeasureKeepParagraph(index, next, width, out var lines)) return;
                var full = pf.SpaceBeforePt * PxPerPoint + lines.Sum() + pf.SpaceAfterPt * PxPerPoint;
                var leadingCount = DocumentParagraphPaginationPlanner.ShouldKeepParagraphTogether(pf) ? lines.Count
                    : DocumentParagraphPaginationPlanner.IsWidowControlEffective(pf)
                        ? lines.Count <= 3 ? lines.Count : 2 : Math.Min(1, lines.Count);
                units.Add(new(full, pf.SpaceBeforePt * PxPerPoint + lines.Take(leadingCount).Sum(),
                    pf.KeepWithNext, BarrierAfter: next.SectionBreak is not null));
                indices.Add(index);
                if (!pf.KeepWithNext || next.SectionBreak is not null) { terminalCertified = true; break; }
            }
            else if (_doc.Blocks[index] is Table table && units.Count > 0)
            {
                if (!TryMeasureKeepTable(index, table, width, out var measured)) return;
                // The profile certificate also bounds pages not yet materialized in the surface.
                freshCapacity = Math.Min(freshCapacity, measured.PageCapacity);
                currentCapacity = Math.Min(currentCapacity, measured.PageCapacity);
                pass.Tables[index] = measured;
                units.Add(new(measured.Heights.Sum(), measured.Groups[0].HeightDip, false)); indices.Add(index);
                terminalCertified = true; break;
            }
            else return;
        }
        // Never suppress historical fallback for a measured prefix whose actual terminal is
        // unknown, including a trailing keep with no following source block.
        if (units.Count == 0 || !terminalCertified) return;
        var requirement = DocumentKeepWithNextPlanner.Measure(units);
        // An unknown terminal object/row keeps the historical single-paragraph fallback. A known
        // barrier, in contrast, cancels the outgoing keep edge rather than reserving across it.
        if (requirement.UnitCount < 2 && !units[0].BarrierAfter) return;
        pass.HandledThrough = indices[Math.Max(0, requirement.UnitCount - 1)];
        var position = _layoutContentY % _layoutTextAreaHeight;
        var placement = DocumentKeepWithNextPlanner.Place(requirement.HeightDip, position, currentCapacity, freshCapacity);
        if (placement != DocumentKeepPlacement.Stay)
            AdvanceToNextPageBoundary(forceAdvance: true);
        // The entire admitted chain is handled even when it exceeds one page: ordinary child flow,
        // keep-lines and widow policy remain, but no suffix repeats the fresh-head decision.
    }

    private bool TryMeasureKeepParagraph(int block, Paragraph paragraph, double width, out List<double> lines)
    {
        lines = [];
        var pf = ResolveBodyParagraphLayoutFormatting(block, paragraph);
        if (pf.ListKind != ListKind.None || pf.FirstLineIndentPt != 0 || paragraph.DropCap is not null
            || paragraph.Runs.Any(run => run.Image is not null || run.Shape is not null || run.DrawingGroup is not null
                || run.Chart is not null || run.WordArt is not null || run.SmartArt is not null || run.EmbeddedObject is not null
                || run.FieldKind != RunFieldKind.None || run.ComplexField is not null)) return false;
        if (TryFormatShapedBodyParagraph(block, paragraph, width, 0, out var shaped))
        {
            try { lines = shaped.Lines.Select(line => line.Height).ToList(); return true; }
            finally { DisposeBodyParagraphPlan(shaped); }
        }
        var cells = DisplayCells(block, paragraph, includeFlowBreaks: true);
        if (cells.Any(cell => cell.IsPageBreak || cell.IsColumnBreak || cell.Ch == '\t' || cell.EquationElement is not null)) return false;
        var measured = new double[cells.Count]; var heights = new double[cells.Count];
        var review = CurrentReviewDisplayPolicy;
        for (var index = 0; index < cells.Count; index++)
        {
            if (!review.RevisionDecision(cells[index].Revision).IsTextVisible || IsTextHiddenInCurrentView(cells[index].Fmt)) continue;
            var metric = MeasureBodyTextCell(cells[index].Ch, cells[index].Fmt); measured[index] = metric.Width; heights[index] = metric.Height;
        }
        ApplyCharacterSpacingAdvances(cells, measured);
        var text = new string(cells.Select(cell => !IsTextHiddenInCurrentView(cell.Fmt)
            && review.RevisionDecision(cell.Revision).IsTextVisible ? cell.Ch : ' ').ToArray());
        var hyphens = AutomaticHyphenationDisplayPlanner.BuildBreakOffsets(text, _doc.Page, pf)
            .Where(offset => offset > 0 && offset < cells.Count).Distinct()
            .ToDictionary(offset => offset, offset => BuildForLayout("-", cells[offset - 1].Fmt).WidthIncludingTrailingWhitespace);
        lines = MeasurePlainParagraphLineHeights(cells, measured, heights,
            Math.Max(60, width - (pf.IndentLeftPt + pf.IndentRightPt) * PxPerPoint), pf, _doc.Page,
            BodyNaturalLineHeightScale(paragraph, pf), BodyLineMetrics(paragraph, pf), text, hyphens);
        return true;
    }

    private bool TryMeasureKeepTable(int block, Table table, double width, out KeepMeasuredTable result)
    {
        result = null!;
        if (!TryGetUniformKeepCapacity(out var capacity)) return false;
        if (table.Rows.Count == 0 || table.FloatingPosition is not null || table.CellSpacingPt is > 0
            || ContainsBodyNestedTable(table) || table.Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Paragraphs)
                .SelectMany(paragraph => paragraph.Runs).Any(run => run.Image is not null || run.Shape is not null
                    || run.DrawingGroup is not null || run.Chart is not null || run.WordArt is not null || run.SmartArt is not null
                    || run.EmbeddedObject is not null || run.FieldKind != RunFieldKind.None || run.Equation is not null)) return false;
        var cols = Math.Clamp(TableGridProjection.TableWidth(table), 1, TableColumnLayoutPlanner.MaximumLaidOutColumns);
        var widths = ComputeColumnWidths(block, table, cols, width); var borders = BodyTableRowBorderBands(table, cols);
        var markers = BuildTableNumberingMarkers(_doc); var imported = UsesImportedOrdinaryTableCellSpacing(table);
        var heights = Enumerable.Range(0, table.Rows.Count).Select(row =>
            MeasureKeepTableRow(block, table, row, cols, widths, borders, markers, imported, 0, false).Height
            + (row == 0 ? borders[0] / 2 : 0) + (row == table.Rows.Count - 1 ? borders[^1] / 2 : 0)).ToArray();
        // The first fragment must be a certified whole row group. Do not invent a clamp/split for
        // an oversized atomic row, regardless of AllowBreakAcrossPages.
        var ends = Enumerable.Range(1, table.Rows.Count).ToArray();
        foreach (var group in DocumentViewLayoutPlanner.BuildTableRowFragmentIntervals(table))
            for (var row = group.FirstRow; row < group.FirstRow + group.RowCount; row++) ends[row] = group.FirstRow + group.RowCount;
        var keeps = table.Rows.Select(row => row.Cells.LastOrDefault(cell => cell.VerticalMerge != VerticalMergeState.Continue)
            ?.Paragraphs.LastOrDefault() is { } last && ResolveParagraphFmt(last).KeepWithNext).ToArray();
        var groups = DocumentKeepWithNextPlanner.GroupRows(heights, ends, keeps);
        var headers = Enumerable.Range(0, table.Rows.Count).TakeWhile(row => table.Rows[row].IsRepeatingHeader
            || row == 0 && table.Formatting.RepeatHeaderRow).ToArray();
        // Preserve the established native/WPF suppression of synthetic repeats across a
        // vertical merge; a new keep certificate must not silently enable those segments.
        if (headers.Length > 0 && table.Rows.SelectMany(row => row.Cells)
            .Any(cell => cell.VerticalMerge != VerticalMergeState.None)) return false;
        var headerHeight = headers.Sum(row => heights[row]);
        if (groups.Any(group => group.HeightDip + (group.FirstRow >= headers.Length ? headerHeight : 0) > capacity)) return false;
        result = new(table, heights, groups, headers, capacity); return true;
    }

    private bool TryGetUniformKeepCapacity(out double capacity)
    {
        capacity = 0;
        var pass = _bodyKeepPass;
        // A known-page minimum is NOT a lower bound for an unseen first/even/section header or
        // note allocation. Those profiles retain the ordinary renderer until a complete schedule
        // can be certified. This slice admits only one static, non-field header profile.
        if (pass is null || _doc.Page.DifferentFirstPage || _doc.Page.DifferentOddEvenPages
            || _doc.Sections.Count != 1 || _doc.Footnotes.Count != 0) return false;
        if (_doc.Header is { HasContent: true } header)
        {
            if (header.IsReadOnly || header.Table is not null
                || header.HasOrderedBlocks && header.OrderedBlocks!.Any(block => block is not Paragraph)) return false;
            var paragraphs = header.HasOrderedBlocks ? header.OrderedBlocks!.Cast<Paragraph>() : header.Paragraphs;
            if (paragraphs.SelectMany(paragraph => paragraph.Runs).Any(run => run.FieldKind != RunFieldKind.None
                || run.ComplexField is not null || run.Control is not null || run.Equation is not null
                || run.Image is not null || run.Shape is not null || run.DrawingGroup is not null || run.Chart is not null
                || run.WordArt is not null || run.SmartArt is not null || run.EmbeddedObject is not null)) return false;
            // Require a REAL measurement of the uniform header before extending that same
            // capacity to future pages. Initial/unmeasured passes deliberately fall back.
            if (_surfacePlan.HeaderBodyAreas.Count == 0
                || _surfacePlan.HeaderBodyAreas.Any(area => area.Status is not
                    (DocumentHeaderBodyAreaStatus.Unchanged or DocumentHeaderBodyAreaStatus.Reserved))) return false;
        }
        capacity = pass.MinimumCapacityFrom(0);
        return true;
    }

    private KeepMeasuredRow MeasureKeepTableRow(int block, Table table, int rowIndex, int cols,
        IReadOnlyList<double> widths, IReadOnlyList<double> borderBands,
        IReadOnlyDictionary<Paragraph, PreservedNumberingMarkerPlan> markers, bool imported, double spacingReservation,
        bool captureDiagnostics)
    {
        var row = table.Rows[rowIndex]; var cells = new List<KeepMeasuredCell>();
        var defaults = table.DefaultCellMargins ?? TableCellMargins.Default;
        var height = Build("Ag", RunFormatting.Default).Height + (defaults.TopPt + defaults.BottomPt) * PxPerPoint;
        foreach (var projected in TableGridProjection.ProjectRow(row))
        {
            if (projected.StartColumn >= cols) break;
            var cell = projected.Cell; var span = TableGridProjection.SpanWithinWidth(projected, cols);
            double cellWidth = 0; for (var col = 0; col < span; col++) cellWidth += widths[projected.StartColumn + col];
            var appearance = DocumentViewLayoutPlanner.BuildTableCellEffectiveFillPlan(table, rowIndex,
                projected.CellIndex, projected.StartColumn, projected.Span,
                Math.Max(table.ColumnWidthsPt.Count, TableGridProjection.TableWidth(table)));
            var fmt = cell.Paragraphs.FirstOrDefault()?.Runs.FirstOrDefault() is { } first
                ? ResolveRunFmt(first, cell.Paragraphs[0]) : RunFormatting.Default;
            if (appearance.EffectiveBold) fmt = fmt with { Bold = true };
            var margins = cell.Margins ?? defaults;
            var inner = Math.Max(10, cellWidth - (margins.LeftPt + margins.RightPt) * PxPerPoint);
            var paragraphs = cell.Paragraphs.Count > 0 ? cell.Paragraphs : [new Paragraph()];
            var insets = paragraphs.Select(paragraph => markers.TryGetValue(paragraph, out var marker)
                ? Build(marker.Text, ResolveListMarkerFormatting(paragraph, appearance.EffectiveBold)).WidthIncludingTrailingWhitespace + 6 : 0d).ToList();
            var spacings = paragraphs.Select(paragraph =>
            { var pf = ResolveParagraphFmt(paragraph); return (Before: pf.SpaceBeforeIsSet ? Math.Max(0, pf.SpaceBeforePt) * PxPerPoint : 0,
                After: pf.SpaceAfterIsSet ? Math.Max(0, pf.SpaceAfterPt) * PxPerPoint : 0); }).ToList();
            var lines = paragraphs.Select((paragraph, index) => WrapCellLines(block, imported, cell, paragraph, fmt,
                Math.Max(10, inner - insets[index]), forceBold: appearance.EffectiveBold, captureDiagnostics: captureDiagnostics)).ToList();
            height = Math.Max(height, lines.SelectMany(line => line).Sum(line => line.Height)
                + spacings.Sum(gap => gap.Before + gap.After) + (margins.TopPt + margins.BottomPt) * PxPerPoint);
            cells.Add(new(cell, projected.CellIndex, projected.StartColumn, span, lines, spacings, insets, fmt));
        }
        return new(ApplyAuthoredTableRowHeight(row, height) + spacingReservation
            + (borderBands[rowIndex] + borderBands[rowIndex + 1]) / 2, cells);
    }

    private void RenderKeepMeasuredTable(KeepMeasuredTable measured, IReadOnlyList<double> heights,
        IReadOnlyList<double> borders, Action<int, double> render)
    {
        double Height(int row) => heights[row] + (row == 0 ? borders[0] / 2 : 0)
            + (row == heights.Count - 1 ? borders[^1] / 2 : 0);
        var lastPage = -1;
        foreach (var group in measured.Groups)
        {
            var page = Math.Max(0, (int)(_layoutContentY / _layoutTextAreaHeight));
            var position = _layoutContentY % _layoutTextAreaHeight;
            var groupHeight = Enumerable.Range(group.FirstRow, group.RowCount).Sum(Height);
            var headerHeight = measured.HeaderRows.Sum(Height);
            var repeats = group.FirstRow >= measured.HeaderRows.Length && measured.HeaderRows.Length > 0;
            var changedPage = lastPage >= 0 && page != lastPage;
            var required = groupHeight + (repeats && changedPage ? headerHeight : 0);
            if (position + required > Math.Min(KeepPageCapacity(page), measured.PageCapacity) + 1e-6)
            {
                AdvanceToNextPageBoundary(forceAdvance: true);
                changedPage = lastPage >= 0;
                page = Math.Max(0, (int)(_layoutContentY / _layoutTextAreaHeight));
            }
            if (repeats && changedPage)
                foreach (var header in measured.HeaderRows) render(header, _layoutContentY);
            for (var row = group.FirstRow; row < group.FirstRow + group.RowCount; row++) render(row, _layoutContentY);
            lastPage = page;
        }
    }
}
