using FreeX.App.Presentation.Text;

namespace FreeX.App.Presentation.PageLayout;

/// <summary>Positions formatted header and footer runs for print preview.</summary>
public static class HeaderFooterTextLayoutPlanner
{
    public static IReadOnlyList<HeaderFooterTextSpan> Plan(
        IReadOnlyList<HeaderFooterFormattedRun> runs, LayoutRect bounds, PageTextAlignment alignment,
        ITextMeasurer measurer, double fontScale = 1)
    {
        var lines = PagePrintTextPlanner.SplitRunsIntoLines(runs);
        var defaultSize = PageContentRenderModelBuilder.PrintFontSize;
        if (!double.IsFinite(fontScale) || fontScale <= 0)
            fontScale = 1;
        var lineHeights = lines.Select(line => Math.Max(defaultSize,
            line.Select(run => run.FontSize ?? defaultSize).DefaultIfEmpty(defaultSize).Max()) *
            PrintedCellTextLayoutPlanner.LineHeightRatio * fontScale).ToArray();
        var top = bounds.Top + Math.Max(0, (bounds.Height - lineHeights.Sum()) / 2);
        var result = new List<HeaderFooterTextSpan>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var measured = line.Select(run =>
            {
                var font = new PageTextFont(run.FontName ?? PageContentRenderModelBuilder.PrintFontFamily,
                    run.ResolveFontSize(defaultSize) * fontScale, run.Bold, run.Italic,
                    run.Color ?? PrintPreviewInstructionBuilder.HeadingTextColor);
                var width = measurer.Measure(run.Text, font.FontFamily, font.FontSize, font.Bold, font.Italic).Width;
                return (Run: run, Font: font, Width: width);
            }).ToArray();
            var width = measured.Sum(item => item.Width);
            var x = bounds.Left + (alignment switch
            {
                PageTextAlignment.Center => Math.Max(0, (bounds.Width - width) / 2),
                PageTextAlignment.Right => Math.Max(0, bounds.Width - width),
                _ => 0
            });
            var baseline = top + lineHeights[i] * PrintedCellTextLayoutPlanner.AscentRatio /
                PrintedCellTextLayoutPlanner.LineHeightRatio;
            foreach (var item in measured)
            {
                result.Add(new HeaderFooterTextSpan(item.Run.Text, item.Font, x,
                    baseline - item.Run.ResolveBaselineShift(defaultSize) * fontScale, item.Width,
                    item.Run.Underline, item.Run.DoubleUnderline, item.Run.Strikethrough));
                x += item.Width;
            }
            top += lineHeights[i];
        }
        return result;
    }
}
