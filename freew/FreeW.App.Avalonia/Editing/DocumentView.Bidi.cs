using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using TextAlignment = FreeW.Core.Model.TextAlignment;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private readonly record struct BidiElement(int Start, int Length, double X, double Width, bool Rtl, double Scale = 1);
    private readonly record struct BidiScaleSlice(double NaturalLeft, double NaturalRight, double Left, double Scale);
    private sealed record BidiLine(TextLayout Layout, BidiElement[] Elements,
        Dictionary<IBrush, RunFormatting> Formats, TrackedShapeLine? Tracking = null, double HorizontalScale = 1,
        BidiScaleSlice[]? ScaleSlices = null);

    // Scale visual grapheme intervals after shaping and bidi ordering. Keep the original layout
    // for drawing, and use the same transformed intervals for wrapping, caret and PDF geometry.
    private static BidiLine ScaleShapedLine(BidiLine line, IReadOnlyList<Cell> cells, int start)
    {
        if (line.Elements.Length == 0) return line;
        var scales = line.Elements.Select(e => cells[start + e.Start].CharacterScale).Distinct().ToArray();
        if (scales.Length == 1)
        {
            var scale = scales[0];
            return scale == 1 ? line : line with
            {
                Elements = line.Elements.Select(e => e with { X = e.X * scale, Width = e.Width * scale, Scale = scale }).ToArray(),
                HorizontalScale = scale
            };
        }

        var elements = line.Elements.ToArray();
        var slices = new List<BidiScaleSlice>();
        var shift = 0d;
        foreach (var i in Enumerable.Range(0, elements.Length).OrderBy(i => elements[i].X))
        {
            var element = elements[i];
            var scale = cells[start + element.Start].CharacterScale;
            var left = element.X + shift;
            elements[i] = element with { X = left, Width = element.Width * scale, Scale = scale };
            if (slices.Count > 0 && slices[^1].Scale == scale
                && Math.Abs(slices[^1].NaturalRight - element.X) < 0.01)
                slices[^1] = slices[^1] with { NaturalRight = element.X + element.Width };
            else
                slices.Add(new BidiScaleSlice(element.X, element.X + element.Width, left, scale));
            shift += element.Width * (scale - 1);
        }
        return line with { Elements = elements, ScaleSlices = slices.ToArray() };
    }

    private static bool HasScaledShape(IReadOnlyList<Cell> cells) =>
        cells.Any(c => c.CharacterScale != 1) && cells.Any(c => c.Ch > 127)
        && cells.All(IsScalableShapeCell);

    private static bool IsScalableShapeCell(Cell cell) =>
        !cell.Fmt.Hidden && cell.Fmt.TextEffects is null && cell.Control is null
        && cell.Revision == RevisionKind.None && cell.EquationElement is null
        && cell.FootnoteId is null && cell.EndnoteId is null && cell.RubyRun is null
        && !cell.IsPageBreak && !cell.IsColumnBreak
        && !char.IsControl(cell.Ch)
        && (cell.SourceRun is not { } run || IsScalableLiteralRun(run));

    private static bool IsScalableLiteralRun(Run run) =>
        run.Image is null && run.Shape is null && run.Chart is null && run.WordArt is null
        && run.SmartArt is null && run.DrawingGroup is null && run.Equation is null && run.FieldKind == RunFieldKind.None
        && !run.FieldCodeVisible && run.ComplexField is null && run.TableFormula is null
        && run.CrossReference is null && run.FootnoteId is null && run.EndnoteId is null
        && run.Ruby is null && run.Control is null && !IsFloatingDrawingRun(run);
    private IReadOnlyDictionary<string, string>? _bidiRevisionColors;

    private bool CanShapeBidi(IReadOnlyList<Cell> cells, int start, int end, bool rtl)
    {
        if (start >= end) return false;
        var hasRtl = rtl;
        var visibleCount = 0;
        var hasHiddenRevision = false;
        for (var i = start; i < end; i++)
        {
            var cell = cells[i];
            if (cell.Fmt.Hidden
                || cell.Control is not null || cell.EquationElement is not null
                || cell.IsPageBreak || cell.IsColumnBreak || char.IsControl(cell.Ch)) return false;
            if (!CurrentReviewDisplayPolicy.IsRevisionTextVisible(cell.Revision))
            {
                hasHiddenRevision = true;
                continue;
            }
            visibleCount++;
            hasRtl |= cell.Ch is >= '\u0590' and <= '\u08ff' or >= '\ufb1d' and <= '\ufdff'
                or >= '\ufe70' and <= '\ufeff';
        }
        if (!hasRtl || visibleCount == 0) return false;
        if (!hasHiddenRevision) return true;

        var offsets = VisibleBidiOffsets(cells, start, end);
        var text = new string(offsets.Select(i => cells[i].Ch).ToArray());
        var elements = StringInfo.ParseCombiningCharacters(text);
        for (var i = 0; i < elements.Length; i++)
        {
            var limit = i + 1 < elements.Length ? elements[i + 1] : text.Length;
            for (var j = elements[i] + 1; j < limit; j++)
                if (offsets[j] != offsets[j - 1] + 1)
                    return false; // A hidden revision splits a grapheme; retain the ordinary layout path.
        }
        return true;
    }

    private int[] VisibleBidiOffsets(IReadOnlyList<Cell> cells, int start, int end) =>
        Enumerable.Range(start, end - start)
            .Where(i => CurrentReviewDisplayPolicy.IsRevisionTextVisible(cells[i].Revision)).ToArray();

    private BidiLine ShapeBidiLine(IReadOnlyList<Cell> cells, int start, int end, bool rtl, double justifyWidth = 0)
    {
        var offsets = VisibleBidiOffsets(cells, start, end);
        var text = new string(offsets.Select(i => cells[i].Ch).ToArray());
        // A grapheme is one visual unit even when its source spans differently scaled runs.
        // Use the leading character's scale for every shaped span in that grapheme.
        var clusterScales = new Dictionary<int, double>();
        var hasScale = offsets.Any(i => cells[i].CharacterScale != 1);
        var clusterStarts = StringInfo.ParseCombiningCharacters(text);
        for (var n = 0; n < clusterStarts.Length; n++)
        {
            var limit = n + 1 < clusterStarts.Length ? clusterStarts[n + 1] : text.Length;
            var scale = cells[offsets[clusterStarts[n]]].CharacterScale;
            for (var i = clusterStarts[n]; i < limit; i++) clusterScales[offsets[i]] = scale;
        }
        RunFormatting FormatAt(int index)
        {
            var cell = cells[index];
            var formatting = LayoutMetricFormatting(cell.Fmt);
            if (hasScale && clusterScales.TryGetValue(index, out var scale))
                formatting = formatting with { CharacterScalePercent = (int)Math.Round(scale * 100) };
            if (cell.Link is { HasTarget: true })
                formatting = formatting with
                {
                    ColorHex = string.IsNullOrWhiteSpace(formatting.ColorHex) ? HyperlinkColorHex : formatting.ColorHex,
                    Underline = true
                };
            var policy = CurrentReviewDisplayPolicy;
            if (policy.RevisionDecision(cell.Revision).IsRevisionStylingApplied)
            {
                _bidiRevisionColors ??= ReviewRevisionColorPlanner.BuildAuthorColors(_doc);
                formatting = formatting with
                {
                    ColorHex = ReviewRevisionColorPlanner.ResolveColorHex(_bidiRevisionColors, cell.RevisionAuthor)
                };
            }
            else if (cell.FormatRevision is { } revision && policy.ShouldHighlightFormattingChanges
                && string.IsNullOrWhiteSpace(formatting.ColorHex))
            {
                _bidiRevisionColors ??= ReviewRevisionColorPlanner.BuildAuthorColors(_doc);
                formatting = formatting with
                {
                    ColorHex = ReviewRevisionColorPlanner.ResolveColorHex(_bidiRevisionColors, revision.Author)
                };
            }
            return formatting;
        }
        // The layout's default baseline must remain normal even when the first run is a script.
        var fmt = FormatAt(offsets[0]) with { VerticalAlign = VerticalAlign.Baseline };
        static Typeface Face(RunFormatting f) => new(
            DocumentFontFamily.Resolve(f.FontFamily),
            f.Italic ? FontStyle.Italic : FontStyle.Normal, f.Bold ? FontWeight.Bold : FontWeight.Normal);
        var typeface = Face(fmt);
        var formats = new Dictionary<IBrush, RunFormatting>(ReferenceEqualityComparer.Instance);
        IBrush SpanBrush(RunFormatting formatting)
        {
            var brush = new SolidColorBrush(BrushFor(formatting.ColorHex) is ISolidColorBrush solid
                ? solid.Color : Colors.Black);
            formats.Add(brush, formatting);
            return brush;
        }
        var baseBrush = SpanBrush(fmt);
        var spans = new List<ValueSpan<TextRunProperties>>();
        for (var index = 0; index < offsets.Length;)
        {
            var runFmt = FormatAt(offsets[index]);
            var next = index + 1;
            while (next < offsets.Length && FormatAt(offsets[next]) == runFmt) next++;
            if (runFmt != fmt)
                spans.Add(new ValueSpan<TextRunProperties>(index, next - index,
                    new GenericTextRunProperties(Face(runFmt), FontSizePx(runFmt), foregroundBrush: SpanBrush(runFmt),
                        baselineAlignment: runFmt.VerticalAlign switch
                        {
                            VerticalAlign.Superscript => BaselineAlignment.Superscript,
                            VerticalAlign.Subscript => BaselineAlignment.Subscript,
                            _ => BaselineAlignment.Baseline
                        })));
            index = next;
        }
        var layout = new TextLayout(text, typeface, FontSizePx(fmt), baseBrush,
            global::Avalonia.Media.TextAlignment.Left, TextWrapping.NoWrap, TextTrimming.None, null,
            rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, textStyleOverrides: spans);
        var justificationEnd = text.TrimEnd(' ').Length;
        if (justifyWidth > 0 && offsets.Any(i => cells[i].CharacterScale != 1))
        {
            var natural = BuildTrackedShapeLine(layout.TextLines[0], 0, [], applyCharacterSpacing: false);
            var visible = natural.Clusters.Where(c => c.Start < justificationEnd).ToArray();
            var naturalWidth = visible.Sum(c => c.Width);
            var scaledWidth = visible.Sum(c => c.Width * cells[offsets[c.Start]].CharacterScale);
            var spaceScales = Enumerable.Range(0, justificationEnd)
                .Where(i => text[i] == ' ').Select(i => cells[offsets[i]].CharacterScale).ToArray();
            if (spaceScales.Length > 0)
                justifyWidth = naturalWidth + Math.Max(0, justifyWidth - scaledWidth) / spaceScales.Average();
        }
        var tracking = justifyWidth > 0
            ? BuildTrackedShapeLine(layout.TextLines[0], 0, [], justifyWidth, justificationEnd,
                applyCharacterSpacing: false)
            : null;
        var starts = StringInfo.ParseCombiningCharacters(text);
        var elements = new List<BidiElement>(end - start);
        for (var i = 0; i < starts.Length; i++)
        {
            var length = (i + 1 < starts.Length ? starts[i + 1] : text.Length) - starts[i];
            var bounds = layout.TextLines[0].GetTextBounds(starts[i], length);
            var rect = bounds.Count > 0 ? bounds[0].Rectangle : new Rect();
            var direction = bounds.Count > 0 && bounds[0].FlowDirection == FlowDirection.RightToLeft;
            for (var b = 1; b < bounds.Count; b++) rect = rect.Union(bounds[b].Rectangle);
            if (tracking is not null)
                rect = tracking.MapBounds(rect, starts[i]);
            elements.Add(new BidiElement(offsets[starts[i]] - start, length, rect.X, rect.Width, direction));
        }
        // Keep one zero-width entry per hidden source character so placement and editing offsets
        // remain aligned with the document, without putting hidden text in the shaped layout.
        if (offsets.Length != end - start)
        {
            var visible = elements.ToArray();
            for (var index = start; index < end; index++)
            {
                var insertion = Array.BinarySearch(offsets, index);
                if (insertion >= 0) continue;
                insertion = ~insertion;
                var neighbor = insertion < offsets.Length
                    ? visible.First(e => e.Start == offsets[insertion] - start)
                    : visible[^1];
                var x = insertion < offsets.Length
                    ? (neighbor.Rtl ? neighbor.X + neighbor.Width : neighbor.X)
                    : (neighbor.Rtl ? neighbor.X : neighbor.X + neighbor.Width);
                elements.Add(new BidiElement(index - start, 1, x, 0, neighbor.Rtl));
            }
            elements.Sort((a, b) => a.Start.CompareTo(b.Start));
        }
        return ScaleShapedLine(new BidiLine(layout, elements.ToArray(), formats, tracking), cells, start);
    }

    private static void MeasureBidiElements(BidiLine line, double[] measured, int start)
    {
        foreach (var element in line.Elements)
        {
            measured[start + element.Start] = element.Width;
            for (var i = 1; i < element.Length; i++) measured[start + element.Start + i] = 0;
        }
    }

    private double PlaceBidiFloatingTextFragments(
        IReadOnlyList<Cell> cells, int from, int to, IReadOnlyList<DocumentFloatRect> fragments,
        FragmentFit fit, bool rtl, TextAlignment alignment, int firstPlaced)
    {
        var starts = fit.Starts.Keys.OrderBy(i => i).ToArray();
        var caretX = 0.0;
        for (var s = 0; s < starts.Length; s++)
        {
            var start = starts[s];
            var end = s + 1 < starts.Length ? starts[s + 1] : to;
            var fragment = fragments.First(f => Math.Abs(f.LeftDip - fit.Starts[start]) < 0.01);
            if (VisibleBidiOffsets(cells, start, end).Length == 0)
                continue;
            var line = ShapeBidiLine(cells, start, end, rtl);
            var width = line.Elements.Max(e => e.X + e.Width);
            if (starts.Length == 1)
            {
                var candidates = fragments.Where(f => f.WidthDip >= width);
                var center = (fragments[0].LeftDip + fragments[^1].RightDip) / 2;
                fragment = alignment switch
                {
                    TextAlignment.Center => candidates.OrderBy(f => Math.Abs(f.CenterXDip - center)).FirstOrDefault() ?? fragment,
                    TextAlignment.Right => candidates.OrderByDescending(f => f.RightDip).FirstOrDefault() ?? fragment,
                    _ => candidates.OrderBy(f => f.LeftDip).FirstOrDefault() ?? fragment
                };
            }
            var slack = Math.Max(0, fragment.WidthDip - width);
            var origin = fragment.LeftDip + (alignment switch
            {
                TextAlignment.Center => slack / 2,
                TextAlignment.Right => slack,
                _ => 0
            });
            foreach (var element in line.Elements)
            {
                for (var k = 0; k < element.Length; k++)
                {
                    var index = firstPlaced + start - from + element.Start + k;
                    _placed[index] = _placed[index] with
                    {
                        X = origin + element.X,
                        W = k == 0 ? element.Width : 0,
                        IsBidiGlyph = true,
                        IsRightToLeft = element.Rtl,
                        BidiLayout = element.Start == 0 && k == 0 ? line : null,
                        BidiOriginOffset = -element.X
                    };
                }
            }
            var last = line.Elements[^1];
            caretX = origin + (last.Rtl ? last.X : last.X + last.Width);
        }
        return caretX;
    }

    private BidiLine? ShapeCellBidiLine(IReadOnlyList<CellWrappedItem> items, Paragraph paragraph, bool rtl, bool forceBold,
        ImportedTableStyleCellFormat? tableStyle = null)
    {
        if (items.Count == 0 || items.Any(item => item.Hidden || item.EmbeddedObject is not null
                || item.Control is not null || item.IsHardBreak || item.Equation is not null
                || item.SourceLength != 1 || item.RunIndex < 0 || item.RunIndex >= paragraph.Runs.Count)) return null;
        var cells = new Cell[items.Count];
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            var run = paragraph.Runs[item.RunIndex];
            if (run.FieldKind != RunFieldKind.None || run.ComplexField is not null
                || run.FootnoteId is not null || run.EndnoteId is not null) return null;
            LinkInfo? link = !string.IsNullOrEmpty(run.HyperlinkUrl) || !string.IsNullOrEmpty(run.HyperlinkAnchor)
                ? new LinkInfo(run.HyperlinkUrl, run.HyperlinkAnchor, run.HyperlinkTooltip) : null;
            cells[index] = new Cell(item.Ch, ResolveCellRunFmt(run, paragraph, forceBold, tableStyle),
                CommentId: run.CommentId, Revision: run.Revision, RevisionAuthor: run.RevisionAuthor,
                Link: link, FormatRevision: run.FormatRevision);
        }
        return CanShapeBidi(cells, 0, cells.Length, rtl) ? ShapeBidiLine(cells, 0, cells.Length, rtl) : null;
    }

    private bool TryMoveVisualBidiCaret(int delta, bool extend, out int logicalDelta)
    {
        logicalDelta = delta;
        if (delta is not (-1 or 1)) return false;
        if (!TryGetCaretRect(out var caretRect)) return false;
        var cell = _cellCaret;
        var rotated = TryGetRotatedCellPlacement(out var placement);
        var caretX = rotated ? placement.CaretX : caretRect.X;
        var lineY = rotated ? placement.Y : caretRect.Y;
        bool OnLine(PlacedChar p) => p.Block == _caret.Block && !p.IsTextElementContinuation
            && Math.Abs(p.Y - lineY) < 0.5
            && (cell is { } cc
                ? p.IsCell && p.CellRow == cc.Row && p.CellCol == cc.Col && p.CellParaIdx == cc.ParaIdx
                : !p.IsCell);
        var line = _placed.Where(OnLine).ToArray();
        if (!line.Any(p => p.IsBidiGlyph)) return false;
        var candidates = line.Where(p => delta < 0 ? p.CaretX < caretX - 0.1 : p.CaretX > caretX + 0.1)
            .OrderBy(p => Math.Abs(p.CaretX - caretX)).ToArray();
        if (candidates.Length == 0)
        {
            var paragraph = cell is { } cc ? GetCellParagraph(cc.TableBlock, cc.Row, cc.Col, cc.ParaIdx)
                : _caret.Block >= 0 && _caret.Block < _doc.Blocks.Count ? _doc.Blocks[_caret.Block] as Paragraph : null;
            if (paragraph is not null && ResolveParagraphFmt(paragraph).Rtl) logicalDelta = -delta;
            return false;
        }

        var target = candidates[0];
        if (cell is { } current)
            ApplyCaretNavigation(new DocumentCaretNavigationResult(default,
                new DocumentTableCaretPosition(current.TableBlock, current.Row, current.Col, current.ParaIdx,
                    target.CellParaOffset)), extend);
        else
            ApplyCaretNavigation(new DocumentCaretNavigationResult(new DocumentTextPosition(target.Block, target.Offset)), extend);
        return true;
    }
}
