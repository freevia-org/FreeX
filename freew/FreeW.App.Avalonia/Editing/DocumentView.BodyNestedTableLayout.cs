using Avalonia;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record BodyNestedFlowItem(BodyNestedParagraph? Paragraph, List<CellWrappedLine>? Lines,
        BodyNestedTableMeasure? Table, double Before, double After, double MarkerInset, string? Marker, RunFormatting Format)
    { public double Height => Table?.Height ?? Before + Lines!.Sum(line => line.Height) + After; }
    private sealed record BodyNestedCellMeasure(TableCell Cell, int Row, int Column, int Span, double Width,
        IReadOnlyList<BodyNestedFlowItem> Flow, double Top, double Left, double Bottom, string? Fill, bool Borders);
    private sealed record BodyNestedRowMeasure(TableRow Row, double Height, IReadOnlyList<BodyNestedCellMeasure> Cells);
    private sealed record BodyNestedTableMeasure(Table Table, IReadOnlyList<double> Widths, IReadOnlyList<BodyNestedRowMeasure> Rows)
    { public double Height => Rows.Sum(row => row.Height); }

    private void LayoutRecursiveBodyTable(int block, Table table, double width)
    {
        var markers = BuildTableNumberingMarkers(_doc);
        var active = new HashSet<Table>(ReferenceEqualityComparer.Instance);
        var measure = Measure(table, width, []);
        var glyphOffset = 0;
        var rootBorders = new List<BodyTableBorderSource>();
        foreach (var row in measure.Rows)
        {
            var y = ReserveContentY(row.Height);
            PlaceRow(measure, row, ColumnLeftFor(y), ContentYToPageSpaceY(y), rootBorders);
            _layoutContentY = y + row.Height;
        }
        RegisterBodyTableBorderGroup(rootBorders, table);
        _layoutContentY += 8;
        BodyNestedTableMeasure Measure(Table current, double available, IReadOnlyList<(int RowIndex, int CellStartColumn, int NestedTableIndex)> ancestors)
        {
            if (ancestors.Count > 64 || !active.Add(current))
                throw new InvalidOperationException("Nested body tables must be acyclic and at most 64 levels deep.");
            var widths = ComputeColumnWidths(block, current, Math.Max(1, TableGridProjection.TableWidth(current)), available);
            var rows = new List<BodyNestedRowMeasure>(); var style = current.TableStyleId is { } id ? DocumentTableStyle.FindById(id) : null;
            var importedStyle = ImportedTableStyle.TryResolve(_doc.Styles, current.TableStyleId);
            for (var r = 0; r < current.Rows.Count; r++)
            {
                var cells = new List<BodyNestedCellMeasure>(); var height = Build("Ag", _doc.DefaultRun).Height;
                foreach (var projected in TableGridProjection.ProjectRow(current.Rows[r]))
                {
                    var cell = projected.Cell; var span = TableGridProjection.SpanWithinWidth(projected, widths.Length);
                    if (cell.VerticalMerge == VerticalMergeState.Continue || span == 0) continue;
                    var cellWidth = widths.Skip(projected.StartColumn).Take(span).Sum();
                    var margin = cell.Margins ?? current.DefaultCellMargins ?? TableCellMargins.Default; var left = margin.LeftPt * PxPerPoint; var top = margin.TopPt * PxPerPoint; var bottom = margin.BottomPt * PxPerPoint;
                    var inner = Math.Max(10, cellWidth - left - margin.RightPt * PxPerPoint);
                    var appearance = style?.ResolveCellStyle(r, current.Rows.Count, projected.StartColumn == 0,
                        projected.StartColumn + span == widths.Length, current.Formatting);
                    var flow = new List<BodyNestedFlowItem>();
                    foreach (var item in BodyCellOrderedBlocks(cell))
                    {
                        if (item is Table nested) { flow.Add(new(null, null, Measure(nested, inner, ancestors.Append((r, projected.StartColumn, cell.NestedTables.IndexOf(nested))).ToArray()), 0, 0, 0, null, _doc.DefaultRun)); continue; }
                        var paragraph = (Paragraph)item;
                        var fmt = paragraph.Runs.FirstOrDefault() is { } firstRun ? ResolveRunFmt(firstRun, paragraph)
                            : ResolveRunFmt(ParagraphMarkFormatting.GetRawSeed(paragraph), paragraph, null);
                        if (appearance?.Bold == true) fmt = fmt with { Bold = true };
                        var pf = ResolveParagraphFmt(paragraph);
                        var spacing = (Before: pf.SpaceBeforeIsSet ? Math.Max(0, pf.SpaceBeforePt) * PxPerPoint : 0,
                            After: pf.SpaceAfterIsSet ? Math.Max(0, pf.SpaceAfterPt) * PxPerPoint : 0);
                        var marker = markers.TryGetValue(paragraph, out var number) ? number.Text : null;
                        var inset = marker is null ? 0 : Build(marker, fmt).WidthIncludingTrailingWhitespace + 6;
                        var lines = WrapCellLines(block, UsesImportedOrdinaryTableCellSpacing(current), cell, paragraph, fmt,
                            Math.Max(10, inner - inset), appearance?.Bold == true, captureDiagnostics: true);
                        flow.Add(new(CaptureBodyNestedParagraph(block, current, cell, r, projected.StartColumn,
                            cell.Paragraphs.IndexOf(paragraph), ancestors), lines, null, spacing.Before, spacing.After, inset, marker, fmt));
                    }
                    height = Math.Max(height, top + flow.Sum(item => item.Height) + bottom);
                    cells.Add(new(cell, r, projected.StartColumn, span, cellWidth, flow, top, left, bottom,
                        cell.ShadingColorHex ?? (importedStyle is null ? appearance?.FillHex
                            : importedStyle.ResolveCell(current.Formatting, r, current.Rows.Count,
                                projected.StartColumn, span, widths.Length).FillHex),
                        style?.Borders ?? current.Formatting.Borders));
                }
                rows.Add(new(current.Rows[r], ApplyAuthoredTableRowHeight(current.Rows[r], height), cells));
            }
            active.Remove(current);
            return new(current, widths, rows);
        }
        void PlaceTable(BodyNestedTableMeasure nested, double x, double y)
        {
            var borders = new List<BodyTableBorderSource>();
            foreach (var row in nested.Rows) { PlaceRow(nested, row, x, y, borders); y += row.Height; }
            RegisterBodyTableBorderGroup(borders, nested.Table);
        }
        void PlaceRow(BodyNestedTableMeasure measured, BodyNestedRowMeasure row, double x, double y, List<BodyTableBorderSource> borders)
        {
            foreach (var cell in row.Cells)
            {
                var left = x + measured.Widths.Take(cell.Column).Sum();
                var height = TableCellVerticalLayoutPlanner.ResolveRegionHeight(measured.Table, measured.Rows.Select(item => item.Height).ToArray(), cell.Row, cell.Column);
                var rect = new Rect(left, y, cell.Width, height);
                var border = TableCellBorderVisualPlanner.Build(cell.Cell.Borders, PxPerPoint);
                var surface = _rects.Count;
                borders.Add(new(surface, cell.Cell.Borders));
                _rects.Add((rect, cell.Fill is null ? null : BrushFor(cell.Fill), cell.Borders, border.HasVisibleEdges ? border : null));
                var cy = y + cell.Top + TableCellVerticalLayoutPlanner.ResolveContentOffset(cell.Cell.VerticalAlignment,
                    height, cell.Flow.Sum(item => item.Height), (cell.Top + cell.Bottom) / 2);
                foreach (var item in cell.Flow)
                {
                    if (item.Table is { } nested) { PlaceTable(nested, left + cell.Left, cy); cy += nested.Height; continue; }
                    var target = item.Paragraph!; var source = target.Source; cy += item.Before;
                    var hitBounds = new Rect(left + cell.Left, cy, Math.Max(10, cell.Width - cell.Left), item.Lines!.Sum(line => line.Height));
                    var paragraphPlacedStart = _placed.Count;
                    var paragraphTop = cy;
                    if (item.Marker is { } marker) _markers.Add(new(left + cell.Left, cy, marker, item.Format, source, ListMarkerOwnerKind.BodyTableCell));
                    var endX = left + cell.Left + item.MarkerInset; var endY = cy; var endHeight = Build("Ag", item.Format).Height; var endOffset = 0;
                    foreach (var line in item.Lines!)
                    {
                        var margin = cell.Cell.Margins ?? measured.Table.DefaultCellMargins ?? TableCellMargins.Default;
                        var available = Math.Max(10, Math.Max(10, cell.Width - cell.Left - margin.RightPt * PxPerPoint) - item.MarkerInset);
                        var tx = left + cell.Left + item.MarkerInset + CellLineAlignmentOffset(cell.Cell, source, line, available);
                        endX = tx; endY = cy; endHeight = line.Height;
                        if (line.LiteralPlan is not null)
                        {
                            var placedStart = _placed.Count; var literalStart = _cellLiteralLines.Count;
                            PlaceCellLiteralLine(block, target.Row, target.Column, target.ParagraphIndex, line, tx, cy, rect, ref glyphOffset);
                            for (var index = placedStart; index < _placed.Count; index++) _placed[index] = _placed[index] with { BodyTarget = target };
                            for (var index = literalStart; index < _cellLiteralLines.Count; index++) _cellLiteralLines[index] = _cellLiteralLines[index] with { BodyTarget = target };
                            endX = tx + line.LiteralLine!.Line.WidthIncludingTrailingWhitespace;
                        }
                        else foreach (var glyph in line.Items)
                        {
                            var run = source.Runs[glyph.RunIndex];
                            if (glyph.EmbeddedObject is { } embedded)
                                _inlineEmbeddedObjects.Add(new(new(tx, cy + Math.Max(0, line.Height - glyph.Height), glyph.Width, glyph.Height),
                                    embedded, embedded.Icon is null ? null : DecodeRenderedImage(embedded.Icon), block, glyph.RunIndex,
                                    target.Row, target.Column, target.ParagraphIndex));
                            var link = run.HyperlinkUrl is { Length: > 0 } || run.HyperlinkAnchor is { Length: > 0 }
                                ? new LinkInfo(run.HyperlinkUrl, run.HyperlinkAnchor, run.HyperlinkTooltip) : (LinkInfo?)null;
                            _placed.Add(new(block, glyphOffset++, tx, cy, glyph.Width, line.Height,
                                glyph.Hidden ? glyph.Formatting with { Hidden = true } : glyph.Formatting, glyph.Ch, false,
                                target.Row, target.Column, target.ParagraphIndex, glyph.DisplayOffset, CommentId: run.CommentId,
                                Revision: run.Revision, RevisionAuthor: run.RevisionAuthor, Link: link,
                                HasFormatRevision: run.FormatRevision is not null, EquationElement: glyph.EquationElement,
                                Control: glyph.Control, IsLegacyFormField: run.ComplexField?.FormField is not null, BodyTarget: target));
                            tx += glyph.Width; endX = tx;
                        }
                        endOffset = line.EndDisplayOffset; cy += line.Height;
                    }
                    _placed.Add(new(block, glyphOffset++, endX, endY, 0, endHeight, item.Format, '\0', true,
                        target.Row, target.Column, target.ParagraphIndex, endOffset, BodyTarget: target));
                    // A single glyph can exceed a narrow cell's wrap width. Include the actual
                    // placed glyph/caret extents, using only this paragraph's newly placed glyph range.
                    for (var index = paragraphPlacedStart; index < _placed.Count; index++)
                    {
                        var placed = _placed[index];
                        hitBounds = hitBounds.Union(new Rect(placed.X, placed.Y,
                            placed.Sentinel ? BodyNestedCaretWidth : placed.W, placed.LineHeight));
                    }
                    _bodyNestedRegions.Add((surface, rect, hitBounds.Intersect(rect), target));
                    CaptureBodyCellParagraphDecoration(surface, cell.Cell, target.ParagraphIndex,
                        left + cell.Left + item.MarkerInset, paragraphTop,
                        Math.Max(0, cell.Width - cell.Left - (cell.Cell.Margins ?? measured.Table.DefaultCellMargins ?? TableCellMargins.Default).RightPt * PxPerPoint - item.MarkerInset),
                        cy - paragraphTop, item.After);
                    cy += item.After;
                }
            }
        }
    }
}
