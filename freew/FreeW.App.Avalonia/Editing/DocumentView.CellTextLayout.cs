using System.Collections.Immutable;
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Free.Shared.Pdf;
using FreeW.Core.Model;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Avalonia.Pdf;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private readonly Dictionary<CellLiteralKey, CellLiteralPlan?> _cellLiteralPlans = [];
    private readonly List<CellLiteralVisualLine> _cellLiteralLines = [];
    private readonly record struct CellLiteralKey(int Block, Paragraph Paragraph, TableCell Cell, double Width,
        bool ForceBold, RunFormatting StrutFormatting, BodyParagraphLineSpacingPlan? ImportedSpacing);
    private readonly record struct CellLiteralAddress(int Table, int Row, int Column, int Paragraph);
    private sealed record CellLiteralAffinity(CellLiteralAddress Owner, int Offset, int Start, int End, int Occurrence, string SourceText);
    private CellLiteralAffinity? _cellLiteralAffinity;
    private CellLiteralAffinity? _pendingCellLiteralAffinity;
    private sealed class CellLiteralPlan(string text, int[] stops, List<LiteralTextPiece> pieces,
        List<PreparedLiteralLine> lines, TextRunCache shapeCache) : IDisposable
    {
        public string Text { get; } = text;
        public int[] Stops { get; } = stops;
        public List<LiteralTextPiece> Pieces { get; } = pieces;
        public List<PreparedLiteralLine> Lines { get; } = lines;
        public void Dispose()
        {
            try { foreach (var item in Lines) item.Line.Dispose(); }
            finally { shapeCache.Dispose(); }
        }
    }
    private sealed record CellLiteralVisualLine(CellLiteralAddress Owner, CellLiteralPlan Plan,
        PreparedLiteralLine Prepared, int Anchor, double AnchorDistance, int Occurrence, Rect CellBounds, Point InitialOrigin, NativeNoteParagraph? NoteTarget = null, BodyNestedParagraph? BodyTarget = null);

    private void ClearCellTextLayouts()
    {
        _cellLiteralLines.Clear();
        foreach (var plan in _cellLiteralPlans.Values) plan?.Dispose();
        _cellLiteralPlans.Clear();
        _pendingCellLiteralAffinity = null;
    }

    private bool TryWrapCellLiteral(int block, bool imported, TableCell cell, Paragraph paragraph,
        RunFormatting strutFormatting, double width, bool forceBold, out List<CellWrappedLine> result)
    {
        result = [];
        if (!CellLiteralEligible(block, cell, paragraph)) return false;
        var pf = ResolveParagraphFmt(paragraph);
        var spacing = ImportedCellLineSpacing(imported, cell, paragraph, pf);
        var key = new CellLiteralKey(block, paragraph, cell, width, forceBold, strutFormatting, spacing);
        if (!_cellLiteralPlans.TryGetValue(key, out var plan))
        {
            var text = paragraph.PlainText;
            var stops = StringInfo.ParseCombiningCharacters(text).Append(text.Length).ToArray();
            var (pieces, spans) = BuildLiteralTextPieces(paragraph, run =>
            {
                var format = ResolveRunFmt(run, paragraph);
                return forceBold ? format with { Bold = true } : format;
            });
            var properties = new GenericTextParagraphProperties(spans[0].Properties, textWrapping: TextWrapping.Wrap);
            var strut = Build("Ag", strutFormatting).Height;
            double Advance(TextLine line)
            {
                var natural = Math.Max(strut, line.Height);
                return spacing is { } source ? source.Advance(natural, PxPerPoint) : ApplyLineSpacing(natural, pf);
            }
            var formatted = FormatLiteralTextLines(new HeaderFooterTextSource(text, spans), properties,
                _ => (0, Math.Max(10, width)), Advance);
            plan = new CellLiteralPlan(text, stops, pieces, formatted.Lines, formatted.ShapeCache);
            try
            {
                if (plan.Lines.Count == 0 || !LiteralClustersHaveSingleTextElements(plan.Text, plan.Stops, plan.Lines))
                {
                    // Multi-grapheme ligature interiors need a separate caret contract.
                    // Decline the entire paragraph, never disable features or paint half a plan.
                    plan.Dispose(); plan = null;
                }
                _cellLiteralPlans.Add(key, plan);
            }
            catch { plan?.Dispose(); throw; }
        }
        if (plan is null) return false;
        foreach (var item in plan.Lines)
        {
            var end = Math.Min(plan.Text.Length, item.Line.FirstTextSourceIndex + item.Line.Length);
            result.Add(new CellWrappedLine(item.Height, [], 0, end, plan, item));
        }
        return true;
    }

    private bool CellLiteralEligible(int block, TableCell cell, Paragraph paragraph)
    {
        if (!HeaderFooterTextServicesAvailable() || paragraph.PlainText.Length == 0
            || block < 0 || block >= _doc.Blocks.Count || _doc.Blocks[block] is not Table table
            || table.FloatingPosition is not null || table.BlockContentControl is not null || table.BlockCustomXml is not null
            || table.Rows.Any(row => row.IsRepeatingHeader || row.RowContentControl is not null || row.RowRevision != RevisionKind.None)
            || table.Formatting.RepeatHeaderRow || cell.CellContentControl is not null
            || cell.TextDirection != CellTextDirection.Horizontal || cell.FitText || !cell.WrapText
            || cell.NestedTables.Count != 0 || _wrapExclusions.Count != 0 || paragraph.DropCap is not null
            || paragraph.BlockContentControl is not null || paragraph.BlockCustomXml is not null
            || paragraph.Frame is not null || paragraph.LegacyTextBoxFrame is not null || paragraph.FrameHorizontalAlignment is not null
            || paragraph.MarkFormatting is not null || paragraph.MarkRevision != RevisionKind.None || paragraph.ParagraphFormatRevision is not null
            || paragraph.PreservedNumbering is not null || paragraph.SpanningFieldStart is not null
            || paragraph.SpanningFieldOwner is not null || paragraph.EndsSpanningField)
            return false;
        var text = paragraph.PlainText;
        var stops = StringInfo.ParseCombiningCharacters(text);
        // ASCII, NFC and NFD use the same intact formatter and resolved Word-feature policy.
        var pf = ResolveParagraphFmt(paragraph);
        if (pf.Rtl || ContainsUnsupportedBodyDirection(text) || pf.Alignment != FreeW.Core.Model.TextAlignment.Left
            || pf.IndentLeftPt != 0 || pf.IndentRightPt != 0 || pf.FirstLineIndentPt != 0 || pf.ListKind != ListKind.None
            || _doc.Page.AutoHyphenation && !pf.SuppressAutoHyphens || text.Any(character => char.IsControl(character) || IsBodySoftLineBreak(character))) return false;
        var offset = 0;
        RunFormatting? previous = null;
        for (var index = 0; index < paragraph.Runs.Count; index++)
        {
            var run = paragraph.Runs[index];
            if (!IsUnicodeLiteralRun(run) || run.Control is not null || run.TableFormula is not null
                || run.CrossReference is not null || run.Citation is not null || run.Ruby is not null
                || run.PreservedDrawing is not null || run.SubDocument is not null || run.EmbeddedObject is not null || run.IsPageBreak || run.IsColumnBreak
                || run.IsCommentReference || run.CommentId is not null || run.HyperlinkUrl is not null
                || run.HyperlinkAnchor is not null || run.HyperlinkTooltip is not null || run.Revision != RevisionKind.None || run.FormatRevision is not null
                || run.NestedRevision is not null || run.MoveRevisionId is not null
                || ResolveRunDisplayProjection(paragraph, run, index, block, isTableCell: true).DisplayText != run.Text)
                return false;
            var format = ResolveRunFmt(run, paragraph);
            if (IsTextHiddenInCurrentView(format) || format.Rtl || format.VerticalAlign != VerticalAlign.Baseline
                || RunBaselinePositionPlanner.ResolveOffsetDip(format, PxPerPoint) != 0
                || RunCharacterSpacingPlanner.ResolveAdvanceDip(format, PxPerPoint) != 0
                || format.CharacterBorder is not null || format.DoubleStrikethrough
                || format.SmallCaps || format.AllCaps || format.SymbolFont is not null
                || format.CharacterScalePercent is not (0 or 100)
                || RunDecorationVisualPlanner.Build(format, PxPerPoint).HasBackground)
                return false;
            // Calt-only metadata changes glyph choice, not geometry effects. Keep every other
            // effect on its complete legacy path; never mutate or strip the authored effect record.
            if (format.TextEffects is { } effects && !(effects with { ContextualAlternates = null }).IsEmpty)
                return false;
            // NoneExplicit and omitted kern are ordinary current Word-policy inputs, not exclusions.
            if (run.Text.Length > 0)
            {
                if (offset > 0 && Array.BinarySearch(stops, offset) < 0 && previous != format) return false;
                previous = format; offset += run.Text.Length;
            }
        }
        for (var index = 0; index < text.Length; index++)
            if (char.IsHighSurrogate(text[index]))
            {
                if (++index >= text.Length || !char.IsLowSurrogate(text[index])) return false;
            }
            else if (char.IsLowSurrogate(text[index])) return false;
        return true;
    }

    private double CellLineAlignmentOffset(TableCell cell, Paragraph? paragraph, CellWrappedLine line, double availableWidth)
    {
        if (paragraph is null) return 0;
        var format = ResolveParagraphFmt(paragraph);
        if (format.Alignment is not (FreeW.Core.Model.TextAlignment.Center or FreeW.Core.Model.TextAlignment.Right)) return 0;
        // Keep the existing direction, indentation, list and tab layout paths intact.
        // These need their own paragraph extents/tab-stop contract rather than a whole-line shift.
        if (cell.TextDirection != CellTextDirection.Horizontal || cell.FitText || !cell.WrapText
            || format.Rtl || format.IndentLeftPt != 0 || format.IndentRightPt != 0
            || format.FirstLineIndentPt != 0 || format.ListKind != ListKind.None
            || paragraph.PreservedNumbering is not null || paragraph.PlainText.Contains('\t')
            || ContainsUnsupportedBodyDirection(paragraph.PlainText)
            || paragraph.Runs.Any(run => ResolveRunFmt(run, paragraph).Rtl)) return 0;
        var width = line.LiteralLine?.Line.WidthIncludingTrailingWhitespace
            ?? line.Items.Sum(item => item.Width) + line.AutomaticHyphenWidth;
        return AlignmentOffset(format.Alignment, availableWidth, width);
    }

    private void PlaceCellLiteralLine(int block, int row, int column, int paragraph, CellWrappedLine wrapped,
        double x, double y, Rect cellBounds, ref int glyphOffset)
    {
        var plan = wrapped.LiteralPlan!; var item = wrapped.LiteralLine!;
        var start = Math.Min(plan.Text.Length, item.Line.FirstTextSourceIndex);
        var end = Math.Min(plan.Text.Length, start + item.Line.Length);
        var sourceBaseGlyph = glyphOffset;
        var anchor = _placed.Count;
        var anchorDistance = LiteralInsertionDistance(item.Line, plan.Stops, start);
        var firstStop = Array.BinarySearch(plan.Stops, start);
        firstStop = firstStop >= 0 ? firstStop : ~firstStop;
        for (var index = firstStop; index < plan.Stops.Length && plan.Stops[index] <= end; index++)
        {
            var stop = plan.Stops[index];
            var next = index + 1;
            var length = next < plan.Stops.Length ? Math.Min(end, plan.Stops[next]) - stop : 0;
            var distance = LiteralInsertionDistance(item.Line, plan.Stops, stop);
            var advance = length > 0 ? LiteralInsertionDistance(item.Line, plan.Stops, stop + length) - distance : 0;
            var format = BodyPieceAtOffset(plan.Pieces, stop).Formatting;
            _placed.Add(new PlacedChar(block, sourceBaseGlyph + stop - start, x + distance, y,
                Math.Max(0, advance), item.Height, format, length > 0 ? plan.Text[stop] : '\0',
                Sentinel: length == 0, CellRow: row, CellCol: column, CellParaIdx: paragraph,
                CellParaOffset: stop, ShapedText: plan.Text.Substring(stop, length)));
        }
        // Preserve the old table-wide UTF-16 glyph coordinate space, including absorbed source units.
        glyphOffset += end - start;
        _cellLiteralLines.Add(new(new(block, row, column, paragraph), plan, item, anchor,
            anchorDistance, _cellLiteralLines.Count, cellBounds, new(x, y)));
    }

    private Point CellLiteralOrigin(CellLiteralVisualLine item)
    {
        var anchor = _placed[item.Anchor];
        return new(anchor.X - item.AnchorDistance, anchor.Y);
    }
    private CellLiteralVisualLine? CellLiteralLineForCaret()
    {
        if (_hfCaret is not null || _shapeCaret is not null || _cellCaret is not { } caret) return null;
        ValidateCellLiteralAffinity();
        var owner = new CellLiteralAddress(caret.TableBlock, caret.Row, caret.Col, caret.ParaIdx);
        var lines = _cellLiteralLines.Where(item => item.Owner == owner).ToArray();
        if (_cellLiteralAffinity is { } affinity && affinity.Owner == owner && affinity.Offset == caret.Offset)
        {
            var preferred = lines.FirstOrDefault(item => item.Occurrence == affinity.Occurrence
                && item.Plan.Text == affinity.SourceText
                && item.Prepared.Line.FirstTextSourceIndex == affinity.Start
                && Math.Min(item.Plan.Text.Length, affinity.Start + item.Prepared.Line.Length) == affinity.End);
            if (preferred is not null) return preferred;
            _cellLiteralAffinity = null; // Reflow no longer contains that source/visual occurrence.
        }
        return lines.LastOrDefault(item => caret.Offset >= item.Prepared.Line.FirstTextSourceIndex
            && caret.Offset <= Math.Min(item.Plan.Text.Length, item.Prepared.Line.FirstTextSourceIndex + item.Prepared.Line.Length));
    }
    private bool TryGetCellLiteralCaret(out Rect rect)
    {
        rect = default;
        if (_cellCaret is not { } caret || CellLiteralLineForCaret() is not { } item) return false;
        var origin = CellLiteralOrigin(item);
        rect = new(origin.X + LiteralInsertionDistance(item.Prepared.Line, item.Plan.Stops, caret.Offset),
            origin.Y, 1.5, item.Prepared.Height);
        return true;
    }
    private bool TryHitCellLiteral(Point point, out DocPosition position, CellLiteralAddress? requestedOwner = null)
    {
        position = _caret;
        var item = _cellLiteralLines.Where(item => item.NoteTarget is null && item.BodyTarget is null &&
                (requestedOwner is { } owner ? item.Owner == owner
                    : item.CellBounds.Translate(CellLiteralOrigin(item) - item.InitialOrigin).Contains(point))
                && (!_surfacePlan.UsesProjectedPageFlow
                    || RenderedPageIndexForPoint(point.X, point.Y) == RenderedPageIndexForPoint(CellLiteralOrigin(item).X, CellLiteralOrigin(item).Y)))
            .OrderBy(item => Math.Abs(point.Y - CellLiteralOrigin(item).Y - item.Prepared.Height / 2)).FirstOrDefault();
        if (item is null) return false;
        var origin = CellLiteralOrigin(item);
        var hit = item.Prepared.Line.GetCharacterHitFromDistance(point.X - origin.X);
        var offset = Math.Clamp(hit.FirstCharacterIndex + hit.TrailingLength,
            item.Prepared.Line.FirstTextSourceIndex, Math.Min(item.Plan.Text.Length, item.Prepared.Line.FirstTextSourceIndex + item.Prepared.Line.Length));
        var boundary = Array.BinarySearch(item.Plan.Stops, offset);
        if (boundary < 0) offset = item.Plan.Stops[Math.Max(0, ~boundary - 1)];
        var owner = item.Owner;
        _cellCaret = (owner.Table, owner.Row, owner.Column, owner.Paragraph, offset);
        _pendingCellLiteralAffinity = new(owner, offset, item.Prepared.Line.FirstTextSourceIndex,
            Math.Min(item.Plan.Text.Length, item.Prepared.Line.FirstTextSourceIndex + item.Prepared.Line.Length), item.Occurrence, item.Plan.Text);
        position = new(owner.Table, FindCellGlyphOffset(owner.Table, owner.Row, owner.Column, owner.Paragraph, offset));
        return true;
    }
    private void ValidateCellLiteralAffinity()
    {
        if (_cellLiteralAffinity is { } affinity && (_cellCaret is not { } caret
            || affinity.Owner != new CellLiteralAddress(caret.TableBlock, caret.Row, caret.Col, caret.ParaIdx)
            || affinity.Offset != caret.Offset
            || GetCellParagraph(caret.TableBlock, caret.Row, caret.Col, caret.ParaIdx)?.PlainText != affinity.SourceText))
            _cellLiteralAffinity = null;
    }
    private CellLiteralAffinity? CaptureCellLiteralAffinity()
    {
        ValidateCellLiteralAffinity();
        if (_laidOutWidth >= 0) _ = CellLiteralLineForCaret();
        return _cellLiteralAffinity;
    }
    private bool TryGetCellLiteralLineEdge(bool toStart, out int edge, out CellLiteralAffinity? affinity)
    {
        edge = 0; affinity = null;
        if (CellLiteralLineForCaret() is not { } item) return false;
        var start = item.Prepared.Line.FirstTextSourceIndex;
        var end = Math.Min(item.Plan.Text.Length, start + item.Prepared.Line.Length);
        edge = toStart ? start : end;
        affinity = new(item.Owner, edge, start, end, item.Occurrence, item.Plan.Text);
        return true;
    }
    private bool TryGetCellLiteralVerticalPoint(int direction, Rect caret, out Point point)
    {
        point = default;
        if (CellLiteralLineForCaret() is not { } current) return false;
        var lines = _cellLiteralLines.Where(item => item.Owner == current.Owner).ToArray();
        var index = Array.IndexOf(lines, current) + Math.Sign(direction);
        if (index < 0 || index >= lines.Length) return false;
        var adjacent = lines[index]; var origin = CellLiteralOrigin(adjacent);
        point = new(caret.X, origin.Y + adjacent.Prepared.Height / 2);
        return true;
    }
    private void DrawCellLiteralText(DrawingContext context, IEnumerable<CellLiteralVisualLine> lines)
    {
        var noteOwnersCurrent = NativeNoteSelectionOwnersCurrent();
        var bodyOwnersCurrent = BodyNestedSelectionOwnersCurrent();
        foreach (var item in lines)
        {
            var origin = CellLiteralOrigin(item);
            if (item.BodyTarget is { } bodyTarget
                && TryBodyNestedSelectedDisplayRange(bodyTarget, bodyOwnersCurrent, out var from, out var to))
            {
                var start = Math.Max(from, item.Prepared.Line.FirstTextSourceIndex);
                var end = Math.Min(to, item.Prepared.Line.FirstTextSourceIndex + item.Prepared.Line.Length);
                if (end > start) foreach (var bounds in item.Prepared.Line.GetTextBounds(start, end - start))
                    if (bounds.Rectangle.Width > 0) context.FillRectangle(SelectionBrush, bounds.Rectangle.Translate(new Vector(origin.X, origin.Y)));
            }
            else if (item.NoteTarget is { } noteTarget && _nativeNoteCaret is { } note && _nativeNoteAnchor is { } noteAnchor
                && noteOwnersCurrent
                && ReferenceEquals(note.Target.Address.Paragraph, noteTarget.Address.Paragraph)
                && ReferenceEquals(noteAnchor.Target.Address.Paragraph, noteTarget.Address.Paragraph))
            {
                var start = Math.Max(Math.Min(note.Offset, noteAnchor.Offset), item.Prepared.Line.FirstTextSourceIndex);
                var end = Math.Min(Math.Max(note.Offset, noteAnchor.Offset), item.Prepared.Line.FirstTextSourceIndex + item.Prepared.Line.Length);
                if (end > start) foreach (var bounds in item.Prepared.Line.GetTextBounds(start, end - start))
                    if (bounds.Rectangle.Width > 0) context.FillRectangle(SelectionBrush, bounds.Rectangle.Translate(new Vector(origin.X, origin.Y)));
            }
            else if (item.NoteTarget is null && item.BodyTarget is null && _cellAnchor is { } anchor && _cellCaret is { } caret
                && anchor.TableBlock == item.Owner.Table && caret.TableBlock == item.Owner.Table
                && anchor.Row == item.Owner.Row && caret.Row == item.Owner.Row
                && anchor.Col == item.Owner.Column && caret.Col == item.Owner.Column)
            {
                var ordered = CompareCellEndpoints(anchor, caret) <= 0 ? (anchor, caret) : (caret, anchor);
                if (item.Owner.Paragraph >= ordered.Item1.ParaIdx && item.Owner.Paragraph <= ordered.Item2.ParaIdx)
                {
                    var start = item.Owner.Paragraph == ordered.Item1.ParaIdx ? ordered.Item1.Offset : 0;
                    var end = item.Owner.Paragraph == ordered.Item2.ParaIdx ? ordered.Item2.Offset : item.Plan.Text.Length;
                    start = Math.Max(start, item.Prepared.Line.FirstTextSourceIndex);
                    end = Math.Min(end, item.Prepared.Line.FirstTextSourceIndex + item.Prepared.Line.Length);
                    if (end > start)
                        foreach (var bounds in item.Prepared.Line.GetTextBounds(start, end - start))
                            if (bounds.Rectangle.Width > 0) context.FillRectangle(SelectionBrush, bounds.Rectangle.Translate(new Vector(origin.X, origin.Y)));
                }
            }
            item.Prepared.Line.Draw(context, origin);
        }
    }

    private readonly record struct CellPdfGlyphSpan(int Start, int End, ShapedTextRun Run, double Distance);

    private void AppendCellLiteralPdfText(List<List<PdfDrawOp>> pages, double pageHeightPt, ShapedPdfExportSource? fonts,
        IEnumerable<CellLiteralVisualLine> lines)
    {
        foreach (var item in lines)
        {
            var origin = CellLiteralOrigin(item); var page = PageIndexFromPageSpaceY(origin.Y + 0.01);
            if (page < 0) continue;
            var spans = new List<CellPdfGlyphSpan>();
            var source = item.Prepared.Line.FirstTextSourceIndex; var distance = item.Prepared.Line.Start;
            foreach (var run in item.Prepared.Line.TextRuns)
            {
                if (run is ShapedTextRun shaped)
                {
                    spans.Add(new(source, source + run.Length, shaped, distance));
                    distance += shaped.Size.Width;
                }
                source += run.Length;
            }
            var decorated = item.Plan.Pieces.Any(piece => piece.Formatting.Underline || piece.Formatting.Strikethrough);
            ImmutableArray<RetainedPdfPaintedOwner> painted = [];
            if (decorated)
            {
                // Copy and validate this actual retained painter while its line/cache/font
                // scope is alive. Never construct a fake body owner or infer pen metrics.
                if (!TryCopyRetainedPdfDecorations(item.Prepared.Line, origin, out painted, out var unsupported))
                    throw new NotSupportedException($"Table cell PDF decorations cannot be preserved: {unsupported}");
                // Cells emit one glyph span per shaped run. Preserve its exact UTF-16 range
                // and actual paint order, including owners with a validated flat no-op pen.
                if (painted.Length != spans.Count || spans.Where((span, index) =>
                    span.Start != painted[index].Start || span.End != painted[index].End).Any())
                    throw new NotSupportedException("Table cell PDF text and retained decoration ownership do not agree.");
            }
            var lineOps = new List<PdfDrawOp>();
            for (var index = 0; index < spans.Count; index++)
            {
                var span = spans[index]; var shaped = span.Run;
                var format = BodyPieceAtOffset(item.Plan.Pieces, span.Start).Formatting;
                PdfShapedText? shaping = null;
                var family = PdfFamilyForSelectedGlyphs(format.FontFamily, shaped.ShapedBuffer.GlyphTypeface, retainUnembeddedName: true);
                if (fonts is not null && fonts.TryCapture(shaped, DocumentEmbeddedFontScope.Face(format.Bold, format.Italic), out var key, out var captured))
                { family = key; shaping = captured; }
                var face = (format.Bold, format.Italic) switch
                {
                    (true, true) => PdfFontFace.BoldItalic, (true, false) => PdfFontFace.Bold,
                    (false, true) => PdfFontFace.Italic, _ => PdfFontFace.Regular,
                };
                var x = (origin.X + span.Distance - _surfacePlan.RenderedPageLeftDip(page)) / PxPerPoint;
                var y = pageHeightPt - (origin.Y - _surfacePlan.PageTopDip(page) + item.Prepared.Line.Baseline) / PxPerPoint;
                var size = shaped.GlyphRun.FontRenderingEmSize / PxPerPoint;
                lineOps.Add(new PdfText(x, y, size,
                    face, ParseColor(format.ColorHex), shaped.Text.ToString(), family) { Shaping = shaping });
                if (decorated)
                    foreach (var stroke in painted[index].Strokes)
                        lineOps.Add(new PdfLine(
                            (stroke.Left - _surfacePlan.RenderedPageLeftDip(page)) / PxPerPoint,
                            pageHeightPt - (stroke.Y - _surfacePlan.PageTopDip(page)) / PxPerPoint,
                            (stroke.Right - _surfacePlan.RenderedPageLeftDip(page)) / PxPerPoint,
                            pageHeightPt - (stroke.Y - _surfacePlan.PageTopDip(page)) / PxPerPoint,
                            stroke.Color, stroke.Thickness / PxPerPoint));
            }
            // Commit a complete line only after its glyph/font and native pen capture succeeds.
            while (pages.Count <= page) pages.Add([]);
            pages[page].AddRange(lineOps);
        }
    }
}
