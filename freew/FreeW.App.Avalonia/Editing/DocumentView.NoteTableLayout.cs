using Avalonia;
using Avalonia.Media;
using Free.Shared.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Reuse the existing value-only table surface/painter; these have no H/F editing owner.
    private readonly List<HfTableSurface> _noteTableSurfaces = [];

    private double LayoutOrderedNoteContent(string number, DocumentNoteBlockRange range,
        double x, double y, double width, bool emitItems, NoteRowLayout layout,
        Action<NoteRenderItem>? observeItem, Action<HfTableSurface>? observeSurface, double? availableHeightDip = null)
    {
        var owner = range.Projection.Owner;
        _ = owner.Roots; // Validate the captured canonical owner before reading any cell.
        var text = range.Projection.TextProjection;
        var firstItem = _noteItems.Count;
        var firstPlan = _noteTextPlans.Count;
        var firstSurface = _noteTableSurfaces.Count;
        var originY = y;
        var markerPending = true;
        var observing = true;
        var forwarding = true;
        Action<HfTableSurface>? collectSurface = null;
        void PublishSurface(HfTableSurface surface)
        {
            if (!observing) return;
            collectSurface?.Invoke(surface);
            if (forwarding) observeSurface?.Invoke(surface);
        }
        var suppressRepeatedMarks = false;

        double LayoutParagraph(Paragraph paragraph, DocumentNoteTextRange selected, double left,
            double top, double available, bool emit, bool tableBold, Rect? clip, bool wrap = true)
        {
            var label = markerPending ? number : string.Empty;
            markerPending = false;
            void Publish(NoteRenderItem item)
            {
                item.Clip = clip;
                if (observing && forwarding) observeItem?.Invoke(item);
            }
            return LayoutRichNoteContent(label, selected, left, top, available, emit, layout,
                Publish, paragraph, tableBold, wrap, suppressReferenceMarks: suppressRepeatedMarks);
        }

        DocumentNoteTextRange ParagraphRange(Paragraph paragraph)
        {
            var snapshot = text.Paragraphs.Single(p => ReferenceEquals(p.SourceParagraph, paragraph));
            return text.Slice(snapshot.DisplayStartUtf16, snapshot.DisplayLengthUtf16);
        }

        double LayoutBlocks(IReadOnlyList<Block> blocks, double left, double top, double available,
            bool emit, bool tableBold, Rect? clip, bool wrap = true)
        {
            foreach (var block in blocks)
                top = block is Table table ? LayoutTable(table, left, top, available, emit, clip)
                    : LayoutParagraph((Paragraph)block, ParagraphRange((Paragraph)block), left, top,
                        available, emit, tableBold, clip, wrap);
            return top;
        }

        double LayoutTable(Table table, double left, double top, double available, bool emit, Rect? clip,
            int firstRow = 0, int? rowCount = null, bool reserveExterior = true)
        {
            var preliminary = HeaderFooterTableLayoutPlanner.Build(table, available, _doc.UsesLegacyCompatibilityLayout);
            var measurements = new List<HeaderFooterTableCellMeasurement>();
            var markerBeforeMeasurement = markerPending;
            var wasObserving = observing; observing = false;
            foreach (var cell in preliminary.Cells)
            {
                // Measurement borrows no published render state and is disposed by the retained
                // paragraph emitter. Mark placement is replayed identically during final emission.
                var end = LayoutBlocks(owner.ContainerBlocks(owner.CellContainer(cell.SourceCell)),
                    left + cell.ContentBounds.XDip, 0, Math.Max(1, cell.ContentBounds.WidthDip),
                    false, cell.Fill.EffectiveBold, null, cell.SourceCell.WrapText);
                measurements.Add(new(cell.RowIndex, cell.CellIndex, end));
            }
            markerPending = markerBeforeMeasurement; observing = wasObserving;
            var plan = HeaderFooterTableLayoutPlanner.Build(table, available, _doc.UsesLegacyCompatibilityLayout, measurements);
            if (plan.RowHeightsDip.Count == 0) return top;
            var count = rowCount ?? table.Rows.Count;
            var endRow = firstRow + count;
            var sourceOffset = plan.RowHeightsDip.Take(firstRow).Sum();
            var cells = plan.Cells.Where(cell => cell.RowIndex >= firstRow && cell.RowIndex + cell.RowSpan <= endRow).ToArray();
            // Centered strokes own ink beyond the nominal grid. Reserve it before/after the
            // block so a thick border cannot collide with the preceding/following root paragraph.
            var topOutset = 0d; var bottomOutset = 0d;
            foreach (var cell in cells)
            {
                var ink = NoteTableInkBounds(new Rect(cell.Bounds.XDip, cell.Bounds.YDip - sourceOffset,
                    cell.Bounds.WidthDip, cell.Bounds.HeightDip), cell.Borders);
                topOutset = Math.Max(topOutset, -ink.Top);
                bottomOutset = Math.Max(bottomOutset, ink.Bottom - plan.RowHeightsDip.Skip(firstRow).Take(count).Sum());
            }
            if (!reserveExterior) topOutset = bottomOutset = 0;
            var rowCapacity = availableHeightDip is { } budget && clip is null
                ? Math.Max(0, budget - (top - originY) - topOutset - bottomOutset) : double.MaxValue;
            var fragment = DocumentViewLayoutPlanner.BuildMeasuredTableRowFragment(table, plan.RowHeightsDip,
                firstRow, count, rowCapacity);
            if (emit && fragment.UsedHeightDip > fragment.AvailableHeightDip)
                throw new InvalidOperationException("The selected measured note rows no longer fit their allocated page.");
            top += topOutset;
            var rowTops = fragment.RenderRows.ToDictionary(row => row.SourceRowIndex, row => row.PageOffsetYDip);
            // Parent surfaces precede nested surfaces; children are clipped to their actual cells.
            foreach (var cell in cells)
            {
                var bounds = new Rect(left + cell.Bounds.XDip, top + rowTops[cell.RowIndex],
                    cell.Bounds.WidthDip, cell.Bounds.HeightDip);
                var surface = new HfTableSurface(bounds, cell.Fill, cell.Borders,
                    PageIndexFromPageSpaceY(bounds.Y + .01), clip);
                if (emit) _noteTableSurfaces.Add(surface);
                PublishSurface(surface);
            }
            foreach (var cell in cells)
            {
                var bounds = new Rect(left + cell.Bounds.XDip, top + rowTops[cell.RowIndex],
                    cell.Bounds.WidthDip, cell.Bounds.HeightDip);
                var childClip = clip is { } parent ? bounds.Intersect(parent) : bounds;
                LayoutBlocks(owner.ContainerBlocks(owner.CellContainer(cell.SourceCell)),
                    left + cell.ContentBounds.XDip, top + rowTops[cell.RowIndex] + (cell.ContentBounds.YDip - cell.Bounds.YDip) + cell.ContentOffsetDip,
                    Math.Max(1, cell.ContentBounds.WidthDip), emit, cell.Fill.EffectiveBold, childClip, cell.SourceCell.WrapText);
            }
            return top + fragment.UsedHeightDip + bottomOutset;
        }

        double LayoutCellFragment(Table table, int rowIndex, IReadOnlyList<DocumentNoteBlockUnit> units, double top, double left, double available, Rect? parentClip)
        {
            var grid = HeaderFooterTableLayoutPlanner.Build(table, available, _doc.UsesLegacyCompatibilityLayout);
            var cells = grid.Cells.Where(cell => cell.RowIndex == rowIndex).ToArray();
            var selected = units.SelectMany(unit => unit.CellLines!).ToArray();
            var markerBefore = markerPending;
            double CellContent(HeaderFooterTableCellLayout cell, double cellTop, bool emit, Rect? clip, bool publish)
            {
                var lines = selected.Where(line => ReferenceEquals(line.SourceCell, cell.SourceCell)).ToArray();
                var at = cellTop;
                for (var index = 0; index < lines.Length;)
                {
                    var first = lines[index]; var end = index + 1;
                    while (end < lines.Length && ReferenceEquals(lines[end].SourceParagraph, first.SourceParagraph)
                        && lines[end - 1].DisplayStartUtf16 + lines[end - 1].DisplayLengthUtf16 == lines[end].DisplayStartUtf16) end++;
                    var last = lines[end - 1];
                    var piece = text.Slice(first.DisplayStartUtf16,
                        last.DisplayStartUtf16 + last.DisplayLengthUtf16 - first.DisplayStartUtf16);
                    var label = markerPending ? number : string.Empty; markerPending = false;
                    void Publish(NoteRenderItem item)
                    {
                        item.Clip = clip;
                        if (publish && observing && forwarding) observeItem?.Invoke(item);
                    }
                    at = LayoutRichNoteContent(label, piece, left + cell.ContentBounds.XDip, at,
                        Math.Max(1, cell.ContentBounds.WidthDip), emit, layout, Publish,
                        first.SourceParagraph, cell.Fill.EffectiveBold, cell.SourceCell.WrapText,
                        last.EndsWithDiscretionaryHyphen);
                    index = end;
                }
                return at;
            }
            var height = 0d;
            foreach (var cell in cells)
            {
                var content = CellContent(cell, 0, false, null, false);
                var topMargin = cell.ContentBounds.YDip - cell.Bounds.YDip;
                var bottomMargin = cell.Bounds.YDip + cell.Bounds.HeightDip - cell.ContentBounds.YDip - cell.ContentBounds.HeightDip;
                height = Math.Max(height, topMargin + content + bottomMargin);
            }
            markerPending = markerBefore;
            if (units[0].CellLineOrdinal == 0 && table.Rows[rowIndex].HeightPt is { } authoredMinimum)
                height = Math.Max(height, authoredMinimum * PxPerPoint);
            // Exterior ink is reserved once by LayoutPhysicalTableFragment, not at each
            // row seam. Whole and partial rows share these exact nominal grid coordinates.
            if (emitItems && availableHeightDip is { } capacity && top - originY + height > capacity)
                throw new InvalidOperationException("Captured note cell lines no longer fit their allocated physical page.");
            foreach (var cell in cells)
            {
                var bounds = new Rect(left + cell.Bounds.XDip, top, cell.Bounds.WidthDip, height);
                var surface = new HfTableSurface(bounds, cell.Fill, cell.Borders, PageIndexFromPageSpaceY(top + .01), parentClip);
                if (emitItems) _noteTableSurfaces.Add(surface);
                PublishSurface(surface);
                var topMargin = cell.ContentBounds.YDip - cell.Bounds.YDip;
                CellContent(cell, top + topMargin, emitItems, parentClip is { } parent ? bounds.Intersect(parent) : bounds, true);
            }
            return top + height;
        }

        double LayoutStructuralContent(HeaderFooterTableCellLayout cell, IReadOnlyList<DocumentNoteCellContentSlice> content,
            double left, double top, bool emit, Rect? clip, bool publish)
        {
            for (var index = 0; index < content.Count;)
            {
                var slice = content[index];
                // The container itself validates the complete canonical ancestor path.
                _ = owner.ContainerBlocks(slice.Container);
                if (slice.Line is { } first)
                {
                    var end = index + 1;
                    while (end < content.Count && content[end].Line is { } next
                        && ReferenceEquals(next.SourceParagraph, first.SourceParagraph)
                        && content[end - 1].Line!.DisplayStartUtf16 + content[end - 1].Line!.DisplayLengthUtf16 == next.DisplayStartUtf16) end++;
                    var last = content[end - 1].Line!;
                    var selected = text.Slice(first.DisplayStartUtf16, last.DisplayStartUtf16 + last.DisplayLengthUtf16 - first.DisplayStartUtf16);
                    var label = markerPending ? number : string.Empty; markerPending = false;
                    void Publish(NoteRenderItem item)
                    { item.Clip = clip; if (publish && observing && forwarding) observeItem?.Invoke(item); }
                    top = LayoutRichNoteContent(label, selected, left, top, Math.Max(1, cell.ContentBounds.WidthDip),
                        emit, layout, Publish, first.SourceParagraph, cell.Fill.EffectiveBold, cell.SourceCell.WrapText,
                        last.EndsWithDiscretionaryHyphen, suppressRepeatedMarks);
                    index = end;
                }
                else if (slice.NestedTable is { } nested)
                {
                    var end = index + 1;
                    while (end < content.Count && ReferenceEquals(content[end].NestedTable, nested)) end++;
                    var selected = content.Skip(index).Take(end - index).SelectMany(part => part.NestedUnits!).ToArray();
                    top = LayoutPhysicalTableFragment(nested, selected, top, left, Math.Max(1, cell.ContentBounds.WidthDip), clip, emit);
                    index = end;
                }
                else { top += slice.PaddingDip; index++; }
            }
            return top;
        }

        double LayoutStructuralFragment(IReadOnlyList<DocumentNoteBlockUnit> units, double left, double top, bool emit, Rect? parentClip)
        {
            var beforeMarker = markerPending; var beforeObserving = observing;
            NoteStructuralFragmentPlan fragment;
            observing = false;
            try
            {
                fragment = PlanNoteStructuralFragment(units, (cell, content) =>
                    LayoutStructuralContent(cell, content, left + cell.ContentBounds.XDip, 0, false, null, false));
            }
            finally { markerPending = beforeMarker; observing = beforeObserving; }
            if (emit && availableHeightDip is { } capacity && top - originY + fragment.HeightDip > capacity)
                throw new InvalidOperationException("Captured structural note ranges no longer fit their measured page.");
            foreach (var cell in fragment.Cells)
            {
                var source = cell.Source;
                var bounds = new Rect(left + source.Bounds.XDip, top + cell.TopDip, source.Bounds.WidthDip, cell.HeightDip);
                var surface = new HfTableSurface(bounds, source.Fill, source.Borders, PageIndexFromPageSpaceY(bounds.Y + .01), parentClip);
                if (emit) _noteTableSurfaces.Add(surface); PublishSurface(surface);
            }
            foreach (var cell in fragment.Cells)
            {
                var source = cell.Source;
                var bounds = new Rect(left + source.Bounds.XDip, top + cell.TopDip, source.Bounds.WidthDip, cell.HeightDip);
                var clip = parentClip is { } parent ? bounds.Intersect(parent) : bounds;
                var margin = source.ContentBounds.YDip - source.Bounds.YDip;
                LayoutStructuralContent(source, cell.Content, left + source.ContentBounds.XDip, top + cell.TopDip + margin, emit, clip, true);
            }
            return top + fragment.HeightDip;
        }

        double LayoutTableUnits(Table table, IReadOnlyList<DocumentNoteBlockUnit> units, double top, bool emit, double left, double available, Rect? clip)
        {
            var previousEmit = emitItems; emitItems = emit;
            try
            {
                if (units[0].FirstTableRow >= NoteRepeatedHeaderCount(table) && NoteRepeatedHeaderCount(table) > 0)
                {
                    var markerBeforeHeader = markerPending; markerPending = false;
                    suppressRepeatedMarks = true;
                    try { top = LayoutTable(table, left, top, available, emit, clip, 0, NoteRepeatedHeaderCount(table), reserveExterior: false); }
                    finally { suppressRepeatedMarks = false; markerPending = markerBeforeHeader; }
                }
                for (var index = 0; index < units.Count;)
                {
                    var unit = units[index]; var end = index + 1;
                    if (unit.StructuralCells is not null)
                    {
                        while (end < units.Count && units[end].FirstTableRow == unit.FirstTableRow
                            && units[end].TableRowCount == unit.TableRowCount && units[end].StructuralCells is not null) end++;
                        top = LayoutStructuralFragment(units.Skip(index).Take(end - index).ToArray(), left, top, emit, clip);
                    }
                    else if (unit.CellLines is not null)
                    {
                        while (end < units.Count && units[end].FirstTableRow == unit.FirstTableRow && units[end].CellLines is not null) end++;
                        top = LayoutCellFragment(table, unit.FirstTableRow, units.Skip(index).Take(end - index).ToArray(), top, left, available, clip);
                    }
                    else
                    {
                        var first = unit.FirstTableRow; var count = unit.TableRowCount;
                        if (first >= 0)
                            while (end < units.Count && units[end].CellLines is null && units[end].StructuralCells is null && units[end].FirstTableRow == first + count)
                            { count += units[end].TableRowCount; end++; }
                        top = LayoutTable(table, left, top, available, emit, clip,
                            first >= 0 ? first : 0, first >= 0 ? count : null, reserveExterior: false);
                    }
                    index = end;
                }
                return top;
            }
            finally { emitItems = previousEmit; }
        }

        double LayoutPhysicalTableFragment(Table table, IReadOnlyList<DocumentNoteBlockUnit> units, double top, double left, double available, Rect? parentClip, bool emit)
        {
            var inkTop = top; var inkBottom = top;
            var previousCollector = collectSurface; var previousForwarding = forwarding; var markerBefore = markerPending;
            var previousObserving = observing; observing = true;
            double measuredEnd;
            forwarding = false;
            collectSurface = surface =>
            {
                var ink = NoteTableInkBounds(surface.Bounds, surface.Borders);
                if (surface.Clip is { } clip) ink = ink.Intersect(clip);
                if (ink.Width <= 0 || ink.Height <= 0) return;
                inkTop = Math.Min(inkTop, ink.Top); inkBottom = Math.Max(inkBottom, ink.Bottom);
            };
            try { measuredEnd = LayoutTableUnits(table, units, top, false, left, available, parentClip); }
            finally
            { collectSurface = previousCollector; forwarding = previousForwarding; markerPending = markerBefore; observing = previousObserving; }
            var topOutset = Math.Max(0, top - inkTop);
            var bottomOutset = Math.Max(0, inkBottom - measuredEnd);
            var end = LayoutTableUnits(table, units, top + topOutset, emit, left, available, parentClip) + bottomOutset;
            if (emit && availableHeightDip is { } capacity && end - originY > capacity)
                throw new InvalidOperationException("The measured exterior table ink no longer fits its allocated physical page.");
            return end;
        }

        try
        {
            var units = range.Units;
            for (var index = 0; index < units.Count;)
            {
                var unit = units[index];
                if (unit.Source is Table table)
                {
                    var tableEnd = index + 1;
                    while (tableEnd < units.Count && ReferenceEquals(units[tableEnd].Source, table)) tableEnd++;
                    y = LayoutPhysicalTableFragment(table, units.Skip(index).Take(tableEnd - index).ToArray(), y, x, width, null, emitItems);
                    index = tableEnd; continue;
                }
                var end = index + 1;
                while (end < units.Count && ReferenceEquals(units[end].Source, unit.Source)) end++;
                var last = units[end - 1];
                var selected = text.Slice(unit.DisplayStartUtf16,
                    last.DisplayStartUtf16 + last.DisplayLengthUtf16 - unit.DisplayStartUtf16);
                y = LayoutParagraph((Paragraph)unit.Source, selected, x, y, width, emitItems, false, null);
                index = end;
            }
            return y;
        }
        catch
        {
            _noteItems.RemoveRange(firstItem, _noteItems.Count - firstItem);
            _noteTableSurfaces.RemoveRange(firstSurface, _noteTableSurfaces.Count - firstSurface);
            foreach (var plan in _noteTextPlans.Skip(firstPlan)) plan.Dispose();
            _noteTextPlans.RemoveRange(firstPlan, _noteTextPlans.Count - firstPlan);
            throw;
        }
    }

    private static Rect NoteTableInkBounds(Rect bounds, TableCellBorderVisualPlan borders)
    {
        var ink = bounds;
        foreach (var edge in borders.Edges.Where(edge => edge.IsVisible))
            foreach (var segment in TableCellBorderVisualPlanner.BuildStrokeSegments(edge,
                bounds.Left, bounds.Top, bounds.Right, bounds.Bottom, waveRegistrationDip: -4.0))
            {
                var half = edge.WidthDip / 2;
                var stroke = new Rect(Math.Min(segment.X1Dip, segment.X2Dip) - half,
                    Math.Min(segment.Y1Dip, segment.Y2Dip) - half,
                    Math.Abs(segment.X2Dip - segment.X1Dip) + 2 * half,
                    Math.Abs(segment.Y2Dip - segment.Y1Dip) + 2 * half);
                ink = ink.Union(stroke);
            }
        return ink;
    }

    private void DrawNoteTableSurfaces(DrawingContext context)
    {
        foreach (var surface in _noteTableSurfaces)
        {
            using var clip = surface.Clip is { } bounds ? context.PushClip(bounds) : (IDisposable?)null;
            if (surface.Fill.EffectiveFillHex is { Length: > 0 } fill) context.FillRectangle(BrushFor(fill), surface.Bounds);
            DrawCellBorderEdges(context, surface.Bounds, surface.Borders);
        }
    }

    private IReadOnlyList<PdfDrawOp> ClipNoteTablePdf(NoteRenderItem item, int page, double pageHeight,
        IReadOnlyList<PdfDrawOp> operations)
    {
        if (item.Clip is not { } clip) return operations;
        var bounds = HeaderFooterPdfBounds(clip, page, pageHeight);
        return [new PdfClipGroup(bounds.X, bounds.Y, bounds.Width, bounds.Height, operations)];
    }

    private void ProjectNoteTableSurfaces(Func<double, double, Point> move)
    {
        Rect Move(Rect bounds) => new(move(bounds.X, bounds.Y), bounds.Size);
        for (var index = 0; index < _noteTableSurfaces.Count; index++)
        {
            var surface = _noteTableSurfaces[index];
            _noteTableSurfaces[index] = surface with { Bounds = Move(surface.Bounds),
                Clip = surface.Clip is { } clip ? Move(clip) : null };
        }
    }
}
