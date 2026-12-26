using System.Globalization;
using System.Xml.Linq;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>
/// UI-free chart data-label text and number formatting shared by renderers and print overlays.
/// Hosts decide where/how to paint the returned text.
/// </summary>
public static class ChartDataLabelTextPlanner
{
    public static string[] SplitLines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal)
        .Replace('\r', '\n').Split('\n');

    /// <summary>Families that support Excel's option to display labels beyond axis bounds.</summary>
    public static bool SupportsAxisBoundedLabels(ChartType type) =>
        type is ChartType.Column or ChartType.StackedColumn or ChartType.PercentStackedColumn
            or ChartType.Bar or ChartType.StackedBar or ChartType.PercentStackedBar
            or ChartType.Line or ChartType.Area or ChartType.StackedArea or ChartType.PercentStackedArea
            or ChartType.Scatter or ChartType.Bubble;

    public static bool ShouldRenderPercentageLabels(ChartModel chart)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return chart.ShowDataLabelPercentage
            && ChartTypeSupport.SupportsPercentageDataLabels(chart.Type);
    }

    public static bool IsPercentStackedChart(ChartModel chart)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return chart.Type is ChartType.PercentStackedColumn or ChartType.PercentStackedBar;
    }

    public static bool ShouldRenderLabel(ChartModel chart, int seriesIndex, int pointIndex)
    {
        ArgumentNullException.ThrowIfNull(chart);
        var series = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == seriesIndex);
        var point = chart.PointDataLabelFormats.LastOrDefault(format =>
            format.SeriesIndex == seriesIndex && format.PointIndex == pointIndex);
        if (point?.IsDeleted == true)
            return false;

        if (series?.IsDeleted == true && point?.IsDeleted != false && string.IsNullOrEmpty(point?.CustomTextXml))
            return false;

        if (point?.IsDeleted == false || series?.IsDeleted == false || !string.IsNullOrEmpty(point?.CustomTextXml))
            return true;

        var hasOverrides = HasVisibilityOverride(series, point);
        if (!hasOverrides)
            return chart.ShowDataLabels;

        return (point?.ShowValue ?? series?.ShowValue ?? chart.ShowDataLabelValue)
            || (point?.ShowCategoryName ?? series?.ShowCategoryName ?? chart.ShowDataLabelCategoryName)
            || (point?.ShowSeriesName ?? series?.ShowSeriesName ?? chart.ShowDataLabelSeriesName)
            || (point?.ShowPercentage ?? series?.ShowPercentage ?? chart.ShowDataLabelPercentage)
            || (point?.ShowBubbleSize ?? series?.ShowBubbleSize ?? chart.ShowDataLabelBubbleSize)
            || (point?.ShowLegendKey ?? series?.ShowLegendKey ?? chart.ShowDataLabelLegendKey);
    }

    public static ChartDataLabelPosition ResolvePosition(ChartModel chart, int seriesIndex, int pointIndex)
    {
        ArgumentNullException.ThrowIfNull(chart);
        var series = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == seriesIndex);
        var point = chart.PointDataLabelFormats.LastOrDefault(format =>
            format.SeriesIndex == seriesIndex && format.PointIndex == pointIndex);
        return point?.Position ?? series?.Position ?? chart.DataLabelPosition;
    }

    public static bool ShowLegendKey(ChartModel chart, int seriesIndex, int pointIndex)
    {
        var series = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == seriesIndex);
        var point = chart.PointDataLabelFormats.LastOrDefault(format =>
            format.SeriesIndex == seriesIndex && format.PointIndex == pointIndex);
        return point?.ShowLegendKey ?? series?.ShowLegendKey ?? chart.ShowDataLabelLegendKey;
    }

    public static double ResolveFontSize(ChartModel chart, int seriesIndex, int pointIndex)
    {
        ArgumentNullException.ThrowIfNull(chart);
        var fallback = double.IsFinite(chart.DataLabelFontSize) && chart.DataLabelFontSize > 0
            ? chart.DataLabelFontSize
            : 10;
        var series = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == seriesIndex);
        var point = chart.PointDataLabelFormats.LastOrDefault(format =>
            format.SeriesIndex == seriesIndex && format.PointIndex == pointIndex);
        var requested = point?.FontSize ?? series?.FontSize;
        return requested is { } size && double.IsFinite(size) && size > 0
            ? Math.Clamp(size, 6, 72)
            : fallback;
    }

    public static string GetCategory(IReadOnlyList<string> categories, int index) =>
        index >= 0 && index < categories.Count ? categories[index] : "";

    public static string FormatDataLabel(
        ChartModel chart,
        string seriesName,
        string categoryName,
        double value,
        ChartSeriesDataLabelFormat? seriesFormat = null,
        ChartPointDataLabelFormat? pointFormat = null,
        double? bubbleSize = null,
        double? percentageFraction = null)
    {
        ArgumentNullException.ThrowIfNull(chart);

        if (TryReadCustomLabelText(pointFormat?.CustomTextXml, out var customText))
            return customText;

        var showSeriesName = pointFormat?.ShowSeriesName ?? seriesFormat?.ShowSeriesName ?? chart.ShowDataLabelSeriesName;
        var showCategoryName = pointFormat?.ShowCategoryName ?? seriesFormat?.ShowCategoryName ?? chart.ShowDataLabelCategoryName;
        var showValue = pointFormat?.ShowValue ?? seriesFormat?.ShowValue ?? chart.ShowDataLabelValue;
        var showBubbleSize = pointFormat?.ShowBubbleSize ?? seriesFormat?.ShowBubbleSize ?? chart.ShowDataLabelBubbleSize;
        var hasSeriesName = showSeriesName && !string.IsNullOrWhiteSpace(seriesName);
        var hasCategoryName = showCategoryName && !string.IsNullOrWhiteSpace(categoryName);
        var hasBubbleSize = showBubbleSize && bubbleSize.HasValue;
        var hasVisibilityOverride = HasVisibilityOverride(seriesFormat, pointFormat);
        var showPercentage = pointFormat?.ShowPercentage ?? seriesFormat?.ShowPercentage ?? chart.ShowDataLabelPercentage;
        var showLegendKey = pointFormat?.ShowLegendKey ?? seriesFormat?.ShowLegendKey ?? chart.ShowDataLabelLegendKey;
        var hasValue = showValue || (!showLegendKey && bubbleSize is null && !hasSeriesName && !hasCategoryName && !hasBubbleSize &&
            !hasVisibilityOverride && !(percentageFraction.HasValue && showPercentage));
        var formatCode = pointFormat?.NumberFormatCode ?? seriesFormat?.NumberFormatCode ?? chart.DataLabelNumberFormatCode;
        var valueText = hasValue ? FormatLabelValue(chart, value, formatCode, showPercentage && !percentageFraction.HasValue) : "";
        var bubbleText = hasBubbleSize ? FormatLabelValue(chart, bubbleSize!.Value, formatCode, showPercentage: false) : "";
        var separator = ResolveSeparator(chart, seriesFormat?.SeparatorText, pointFormat?.SeparatorText);

        var parts = new List<string>(4);
        if (hasSeriesName)
            parts.Add(seriesName);
        if (hasCategoryName)
            parts.Add(categoryName);
        if (hasValue)
            parts.Add(valueText);
        if (percentageFraction is { } fraction && showPercentage)
            parts.Add(FormatLabelValue(chart, fraction, null, showPercentage: true));
        if (hasBubbleSize)
            parts.Add(bubbleText);
        return string.Join(separator, parts);
    }

    public static string FormatPieDataLabel(
        ChartModel chart,
        string seriesName,
        string categoryName,
        double value,
        double fraction,
        ChartSeriesDataLabelFormat? seriesFormat = null,
        ChartPointDataLabelFormat? pointFormat = null)
    {
        ArgumentNullException.ThrowIfNull(chart);

        if (TryReadCustomLabelText(pointFormat?.CustomTextXml, out var customText))
            return customText;

        var separator = ResolveSeparator(chart, seriesFormat?.SeparatorText, pointFormat?.SeparatorText);
        var showSeriesName = pointFormat?.ShowSeriesName ?? seriesFormat?.ShowSeriesName ?? chart.ShowDataLabelSeriesName;
        var showCategoryName = pointFormat?.ShowCategoryName ?? seriesFormat?.ShowCategoryName ?? chart.ShowDataLabelCategoryName;
        var showValue = pointFormat?.ShowValue ?? seriesFormat?.ShowValue ?? chart.ShowDataLabelValue;
        var showPercentage = pointFormat?.ShowPercentage ?? seriesFormat?.ShowPercentage ?? chart.ShowDataLabelPercentage;
        var hasSeriesName = showSeriesName && !string.IsNullOrWhiteSpace(seriesName);
        var hasCategoryName = showCategoryName && !string.IsNullOrWhiteSpace(categoryName);
        var parts = new List<string>(3);
        if (hasSeriesName)
            parts.Add(seriesName);
        if (hasCategoryName)
            parts.Add(categoryName);
        // Excel's fixed data-label order is Series Name, Category Name, Value, Percentage.
        // Value and Percentage are independently toggleable (showVal/showPercent) and can both
        // be set at once, so they must not be treated as mutually exclusive here. The value is
        // always the raw slice value formatted with its own number format - FormatLabelValue
        // must not be used here because it reformats as a percentage whenever percentage labels
        // are enabled, which would corrupt the value (the percentage is supplied separately via
        // "fraction" below).
        var formatCode = pointFormat?.NumberFormatCode ?? seriesFormat?.NumberFormatCode ?? chart.DataLabelNumberFormatCode;
        var hasVisibilityOverride = HasVisibilityOverride(seriesFormat, pointFormat);
        var showLegendKey = pointFormat?.ShowLegendKey ?? seriesFormat?.ShowLegendKey ?? chart.ShowDataLabelLegendKey;
        if (showValue || (!showLegendKey && !showPercentage && parts.Count == 0 && !hasVisibilityOverride))
            parts.Add(FormatLabelValue(chart, value, formatCode, showPercentage: false));
        if (showPercentage)
            parts.Add(fraction.ToString("0%", CultureInfo.InvariantCulture));

        return string.Join(separator, parts);
    }

    public static string FormatLabelValue(ChartModel chart, double value)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return ShouldRenderPercentageLabels(chart)
            ? value.ToString("0%", CultureInfo.InvariantCulture)
            : FormatLabelValue(chart, value, chart.DataLabelNumberFormatCode, showPercentage: false);
    }

    private static string FormatLabelValue(ChartModel chart, double value, string? formatCode, bool showPercentage) =>
        !string.IsNullOrWhiteSpace(formatCode)
            ? NumberFormatter.Format(new NumberValue(value), formatCode)
            : showPercentage && ChartTypeSupport.SupportsPercentageDataLabels(chart.Type)
                ? value.ToString("0%", CultureInfo.InvariantCulture)
                : FormatAxisValue(chart.DataLabelNumberFormat, value);

    private static bool HasVisibilityOverride(
        ChartSeriesDataLabelFormat? seriesFormat,
        ChartPointDataLabelFormat? pointFormat) =>
        seriesFormat?.ShowValue is not null || seriesFormat?.ShowCategoryName is not null ||
        seriesFormat?.ShowSeriesName is not null || seriesFormat?.ShowLegendKey is not null ||
        seriesFormat?.ShowPercentage is not null || seriesFormat?.ShowBubbleSize is not null ||
        pointFormat?.ShowValue is not null || pointFormat?.ShowCategoryName is not null ||
        pointFormat?.ShowSeriesName is not null || pointFormat?.ShowLegendKey is not null ||
        pointFormat?.ShowPercentage is not null || pointFormat?.ShowBubbleSize is not null;

    private static string ResolveSeparator(ChartModel chart, string? seriesSeparator, string? pointSeparator) =>
        pointSeparator ?? seriesSeparator ??
        (chart.DataLabelSeparator == ChartDataLabelSeparator.Custom
            ? chart.DataLabelSeparatorText ?? GetDataLabelSeparatorText(chart.DataLabelSeparator)
            : GetDataLabelSeparatorText(chart.DataLabelSeparator));

    private static bool TryReadCustomLabelText(string? xml, out string text)
    {
        text = string.Empty;
        if (string.IsNullOrWhiteSpace(xml))
            return false;

        try
        {
            var root = XDocument.Parse(xml).Root;
            if (root is null)
                return false;

            var paragraphs = root.Descendants()
                .Where(element => element.Name.LocalName == "p")
                .Select(paragraph => string.Concat(paragraph.Descendants()
                    .Where(element => element.Name.LocalName is "t" or "br")
                    .Select(element => element.Name.LocalName == "br" ? "\n" : element.Value)))
                .ToArray();
            if (paragraphs.Length > 0)
            {
                text = string.Join("\n", paragraphs);
                return true;
            }

            var value = root.Descendants().FirstOrDefault(element => element.Name.LocalName == "v");
            if (value is not null)
            {
                text = value.Value;
                return true;
            }
        }
        catch (System.Xml.XmlException)
        {
            return false;
        }

        return false;
    }

    public static string FormatAxisValue(ChartDataLabelNumberFormat format, double value, string? formatCode) =>
        string.IsNullOrWhiteSpace(formatCode)
            ? FormatAxisValue(format, value)
            : NumberFormatter.Format(new NumberValue(value), formatCode);

    public static string FormatAxisValue(ChartDataLabelNumberFormat format, double value) =>
        format switch
        {
            ChartDataLabelNumberFormat.Number => value.ToString("0.00", CultureInfo.InvariantCulture),
            ChartDataLabelNumberFormat.Currency => value.ToString("$#,##0.00", CultureInfo.InvariantCulture),
            ChartDataLabelNumberFormat.Percent => value.ToString("0%", CultureInfo.InvariantCulture),
            _ => value.ToString("0.###", CultureInfo.InvariantCulture)
        };

    public static string GetDataLabelSeparatorText(ChartDataLabelSeparator separator) =>
        separator switch
        {
            ChartDataLabelSeparator.Semicolon => "; ",
            ChartDataLabelSeparator.NewLine => Environment.NewLine,
            ChartDataLabelSeparator.Space => " ",
            _ => ", "
        };
}
