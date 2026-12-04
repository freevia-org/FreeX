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
        Action<NoteRenderItem>? observeItem, Action<HfTableSurface>? observeSurface)
    {
        var owner = range.Projection.Owner;
        _ = owner.Roots; // Validate the captured canonical owner before reading any cell.
        var text = range.Projection.TextProjection;
        var firstItem = _noteItems.Count;
        var firstPlan = _noteTextPlans.Count;
        var firstSurface = _noteTableSurfaces.Count;
        var markerPending = true;
        var observing = true;

        double LayoutParagraph(Paragraph paragraph, DocumentNoteTextRange selected, double left,
            double top, double available, bool emit, bool tableBold, Rect? clip, bool wrap = true)
        {
            var label = markerPending ? number : string.Empty;
            markerPending = false;
            void Publish(NoteRenderItem item)
            {
                item.Clip = clip;
                if (observing) observeItem?.Invoke(item);
            }
            return LayoutRichNoteContent(label, selected, left, top, available, emit, layout,
                Publish, paragraph, tableBold, wrap);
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

        double LayoutTable(Table table, double left, double top, double available, bool emit, Rect? clip)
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
            // Parent surfaces precede nested surfaces; children are clipped to their actual cells.
            foreach (var cell in plan.Cells)
            {
                var bounds = new Rect(left + cell.Bounds.XDip, top + cell.Bounds.YDip,
                    cell.Bounds.WidthDip, cell.Bounds.HeightDip);
                var surface = new HfTableSurface(bounds, cell.Fill, cell.Borders,
                    PageIndexFromPageSpaceY(bounds.Y + .01), clip);
                if (emit) _noteTableSurfaces.Add(surface);
                if (observing) observeSurface?.Invoke(surface);
            }
            foreach (var cell in plan.Cells)
            {
                var bounds = new Rect(left + cell.Bounds.XDip, top + cell.Bounds.YDip,
                    cell.Bounds.WidthDip, cell.Bounds.HeightDip);
                var childClip = clip is { } parent ? bounds.Intersect(parent) : bounds;
                LayoutBlocks(owner.ContainerBlocks(owner.CellContainer(cell.SourceCell)),
                    left + cell.ContentBounds.XDip, top + cell.ContentBounds.YDip + cell.ContentOffsetDip,
                    Math.Max(1, cell.ContentBounds.WidthDip), emit, cell.Fill.EffectiveBold, childClip, cell.SourceCell.WrapText);
            }
            return top + plan.HeightDip;
        }

        try
        {
            var units = range.Units;
            for (var index = 0; index < units.Count;)
            {
                var unit = units[index];
                if (unit.Source is Table table)
                {
                    y = LayoutTable(table, x, y, width, emitItems, null);
                    index++;
                    continue;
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
