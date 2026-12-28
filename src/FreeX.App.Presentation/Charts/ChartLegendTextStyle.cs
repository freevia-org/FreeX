using System.Globalization;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Resolves legend-wide formatting and individual legend-entry overrides.</summary>
public static class ChartLegendTextStyle
{
    public static ChartLegendEntryModel? Entry(ChartModel chart, int index, bool isTrendline = false)
    {
        if (isTrendline)
            return null;
        var pie = ChartTypeSupport.IsPieFamily(chart.Type);
        foreach (var entry in chart.LegendEntries)
        {
            var resolved = !pie && entry.Index >= 0 && entry.Index < chart.SeriesPlotOrder.Count
                ? chart.SeriesPlotOrder[entry.Index]
                : entry.Index;
            if (resolved == index)
                return entry;
        }
        return null;
    }

    public static ChartLegendEntryModel? Entry(ChartModel chart, LegendEntry entry) =>
        entry.TrendlineLegendIndex is { } index
            ? chart.LegendEntries.FirstOrDefault(e => e.Index == index)
            : Entry(chart, entry.SeriesIndex, entry.IsTrendline);

    public static double FontSize(ChartModel chart, ChartLegendEntryModel? entry)
    {
        if (entry?.TextFontSize is { } size && double.IsFinite(size) && size > 0)
            return size;
        return double.IsFinite(chart.LegendFontSize) && chart.LegendFontSize > 0 ? chart.LegendFontSize : 12;
    }

    /// <summary>Fits a legend label without splitting a Unicode text element.</summary>
    public static string FitLabel(string label, double width, ITextMeasurer measurer,
        string? fontFamily, double fontSize, bool bold, bool italic)
    {
        if (width <= 0 || string.IsNullOrEmpty(label))
            return "";
        // Layout derives available width by subtracting rectangle coordinates.
        const double layoutTolerance = 1e-6;
        var fittingWidth = width + layoutTolerance;
        if (measurer.Measure(label, fontFamily, fontSize, bold, italic).Width <= fittingWidth)
            return label;
        const string ellipsis = "…";
        if (measurer.Measure(ellipsis, fontFamily, fontSize, bold, italic).Width > fittingWidth)
            return "";
        var starts = StringInfo.ParseCombiningCharacters(label);
        var low = 0;
        var high = starts.Length;
        while (low < high)
        {
            var count = (low + high + 1) / 2;
            var end = count == starts.Length ? label.Length : starts[count];
            var candidate = label[..end] + ellipsis;
            if (measurer.Measure(candidate, fontFamily, fontSize, bold, italic).Width <= fittingWidth)
                low = count;
            else
                high = count - 1;
        }
        var length = low == starts.Length ? label.Length : starts[low];
        return label[..length] + ellipsis;
    }

    public static string? FontFamily(ChartModel chart, ChartLegendEntryModel? entry, WorkbookTheme theme)
    {
        var family = entry?.TextFontFamily ?? chart.LegendFontFamily;
        return family switch
        {
            "+mj-lt" => theme.MajorFontName,
            "+mn-lt" => theme.MinorFontName,
            _ when string.IsNullOrWhiteSpace(family) || family.StartsWith("+", StringComparison.Ordinal) => null,
            _ => family
        };
    }

    public static bool Bold(ChartModel chart, ChartLegendEntryModel? entry) => entry?.TextBold ?? chart.LegendBold ?? false;
    public static bool Italic(ChartModel chart, ChartLegendEntryModel? entry) => entry?.TextItalic ?? chart.LegendItalic ?? false;
    public static CellColor? Color(ChartModel chart, WorkbookTheme theme, ChartLegendEntryModel? entry) =>
        entry?.TextThemeColor?.Resolve(theme) ?? entry?.TextColor ?? chart.ResolveLegendTextColor(theme)
        ?? chart.ResolveChartDefaultTextColor(theme);
}
