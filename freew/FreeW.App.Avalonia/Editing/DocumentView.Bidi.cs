using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private readonly record struct BidiElement(int Start, int Length, double X, double Width, bool Rtl);
    private sealed record BidiLine(TextLayout Layout, BidiElement[] Elements);

    private static bool CanShapeBidi(IReadOnlyList<Cell> cells, int start, int end, bool rtl)
    {
        if (start >= end) return false;
        var hasRtl = rtl;
        for (var i = start; i < end; i++)
        {
            var cell = cells[i];
            hasRtl |= cell.Ch is >= '\u0590' and <= '\u08ff' or >= '\ufb1d' and <= '\ufdff'
                or >= '\ufe70' and <= '\ufeff';
            if (cell.Fmt.Hidden || cell.Fmt.VerticalAlign != VerticalAlign.Baseline
                || cell.Revision != RevisionKind.None || cell.CommentId is not null
                || cell.Link is not null || cell.Control is not null || cell.EquationElement is not null
                || cell.IsPageBreak || cell.IsColumnBreak || char.IsControl(cell.Ch)) return false;
        }
        return hasRtl;
    }

    private BidiLine ShapeBidiLine(IReadOnlyList<Cell> cells, int start, int end, bool rtl)
    {
        var text = new string(Enumerable.Range(start, end - start).Select(i => cells[i].Ch).ToArray());
        var fmt = LayoutMetricFormatting(cells[start].Fmt);
        static Typeface Face(RunFormatting f) => new(
            f.FontFamily is { Length: > 0 } family ? new FontFamily(family) : FontFamily.Default,
            f.Italic ? FontStyle.Italic : FontStyle.Normal, f.Bold ? FontWeight.Bold : FontWeight.Normal);
        var typeface = Face(fmt);
        var spans = new List<ValueSpan<TextRunProperties>>();
        for (var index = start; index < end;)
        {
            var runFmt = cells[index].Fmt;
            var next = index + 1;
            while (next < end && cells[next].Fmt == runFmt) next++;
            if (runFmt != fmt)
                spans.Add(new ValueSpan<TextRunProperties>(index - start, next - index,
                    new GenericTextRunProperties(Face(runFmt), FontSizePx(runFmt), foregroundBrush: BrushFor(runFmt.ColorHex))));
            index = next;
        }
        var layout = new TextLayout(text, typeface, FontSizePx(fmt), BrushFor(fmt.ColorHex),
            global::Avalonia.Media.TextAlignment.Left, TextWrapping.NoWrap, TextTrimming.None, null,
            rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, textStyleOverrides: spans);
        var starts = StringInfo.ParseCombiningCharacters(text);
        var elements = new BidiElement[starts.Length];
        for (var i = 0; i < starts.Length; i++)
        {
            var length = (i + 1 < starts.Length ? starts[i + 1] : text.Length) - starts[i];
            var bounds = layout.TextLines[0].GetTextBounds(starts[i], length);
            var rect = bounds.Count > 0 ? bounds[0].Rectangle : new Rect();
            var direction = bounds.Count > 0 && bounds[0].FlowDirection == FlowDirection.RightToLeft;
            for (var b = 1; b < bounds.Count; b++) rect = rect.Union(bounds[b].Rectangle);
            elements[i] = new BidiElement(starts[i], length, rect.X, rect.Width, direction);
        }
        return new BidiLine(layout, elements);
    }

    private static void MeasureBidiElements(BidiLine line, double[] measured, int start)
    {
        foreach (var element in line.Elements)
        {
            measured[start + element.Start] = element.Width;
            for (var i = 1; i < element.Length; i++) measured[start + element.Start + i] = 0;
        }
    }

    private BidiLine? ShapeCellBidiLine(IReadOnlyList<CellWrappedItem> items, RunFormatting fmt, bool rtl)
    {
        if (items.Count == 0 || items.Any(item => item.Hidden || item.EmbeddedObject is not null
                || item.Control is not null || item.IsHardBreak)) return null;
        var cells = items.Select(item => new Cell(item.Ch, fmt)).ToArray();
        return CanShapeBidi(cells, 0, cells.Length, rtl) ? ShapeBidiLine(cells, 0, cells.Length, rtl) : null;
    }
}
