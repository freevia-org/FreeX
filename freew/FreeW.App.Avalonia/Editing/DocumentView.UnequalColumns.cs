using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private double[]? _nativeColumnWidths;

    private void BuildNativeColumnBands()
    {
        _nativeColumnWidths = null;
        if (!_surfacePlan.IsPrintLayout || _colCount <= 1
            || _doc.Page.ColumnWidthsPt is not { } widths || widths.Count != _colCount
            || widths.Any(width => !double.IsFinite(width) || width <= 0)
            || _doc.Sections.Count != 1) return;
        // The first physical-width cohort is ordinary BODY text. Existing structural/floating
        // layout keeps its prior representative-width policy until it owns per-column measurement.
        if (_doc.Blocks.Any(block => block is not Paragraph paragraph || paragraph.Frame is not null
            || paragraph.LegacyTextBoxFrame is not null || paragraph.DropCap is not null
            || ResolveParagraphFmt(paragraph).Rtl || ResolveParagraphFmt(paragraph).ListKind != ListKind.None
            || paragraph.PreservedNumbering is not null || paragraph.PlainText.Contains('\t')
            || ContainsUnsupportedBodyDirection(paragraph.PlainText)
            || paragraph.Runs.Any(run => ResolveRunFmt(run, paragraph).Rtl
                || !IsUnicodeLiteralRun(run) && !run.IsPageBreak && !run.IsColumnBreak))) return;
        var result = widths.Select(width => width * PxPerPoint).ToArray();
        if (result.Sum() + (_colCount - 1) * _colGap > _contentWidth + .001) return;
        _nativeColumnWidths = result;
    }

    private double NativeColumnWidth(int index) => _nativeColumnWidths is { } widths
        ? widths[Math.Clamp(index, 0, widths.Length - 1)] : _colWidth;

    private double NativeColumnOffset(int index)
    {
        index = Math.Clamp(index, 0, _colCount - 1);
        if (_nativeColumnWidths is not { } widths) return index * (_colWidth + _colGap);
        var offset = index * _colGap;
        for (var column = 0; column < index; column++) offset += widths[column];
        return offset;
    }

    private int NativeColumnIndexAt(double contentY) => _layoutTextAreaHeight > 0
        ? Math.Max(0, (int)Math.Floor(contentY / _layoutTextAreaHeight)) % Math.Max(1, _colCount) : 0;

    private double NativeColumnWidthAt(double contentY) => NativeColumnWidth(NativeColumnIndexAt(contentY));

    private double PeekContentYAt(double cursor, double height)
    {
        if (_layoutTextAreaHeight <= 0) return cursor;
        var slot = (int)(cursor / _layoutTextAreaHeight);
        var page = slot / Math.Max(1, _colCount);
        var band = _footnoteBandHeightByPage.TryGetValue(page, out var value) ? value : 0;
        var effective = Math.Max(height + 1, AvailableBodyHeightForPage(page, band));
        var position = cursor % _layoutTextAreaHeight;
        return position > 0 && position + height > effective ? cursor + _layoutTextAreaHeight - position : cursor;
    }
}
