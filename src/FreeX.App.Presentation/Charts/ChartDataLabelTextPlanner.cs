using System.Globalization;
using System.Text;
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
    private static readonly XNamespace ChartNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";

    public sealed class BubbleSizeOverrideLookup
    {
        private readonly Dictionary<int, bool> _seriesOverrides = [];
        private readonly Dictionary<(int SeriesIndex, int PointIndex), bool> _pointOverrides = [];

        public BubbleSizeOverrideLookup(ChartModel chart)
        {
            ArgumentNullException.ThrowIfNull(chart);
            foreach (var format in chart.SeriesDataLabelFormats)
            {
                if (format.ShowBubbleSize is { } showBubbleSize)
                    _seriesOverrides[format.SeriesIndex] = showBubbleSize;
            }

            foreach (var format in chart.PointDataLabelFormats)
            {
                if (format.ShowBubbleSize is { } showBubbleSize)
                    _pointOverrides[(format.SeriesIndex, format.PointIndex)] = showBubbleSize;
            }
        }

        public bool? Get(int seriesIndex, int pointIndex) =>
            _pointOverrides.TryGetValue((seriesIndex, pointIndex), out var pointOverride)
                ? pointOverride
                : _seriesOverrides.TryGetValue(seriesIndex, out var seriesOverride) ? seriesOverride : null;
    }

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

    public static string GetCategory(IReadOnlyList<string> categories, int index) =>
        index >= 0 && index < categories.Count ? categories[index] : "";

    public static string FormatDataLabel(
        ChartModel chart,
        string seriesName,
        string categoryName,
        double value,
        double? bubbleSize = null,
        bool? showBubbleSizeOverride = null,
        ChartSeriesDataLabelFormat? seriesFormat = null,
        ChartPointDataLabelFormat? pointFormat = null)
    {
        ArgumentNullException.ThrowIfNull(chart);

        if (TryReadCustomDataLabelText(pointFormat, out var customText))
            return customText;

        var showSeriesName = pointFormat?.ShowSeriesName ?? seriesFormat?.ShowSeriesName ?? chart.ShowDataLabelSeriesName;
        var showCategoryName = pointFormat?.ShowCategoryName ?? seriesFormat?.ShowCategoryName ?? chart.ShowDataLabelCategoryName;
        var showValue = pointFormat?.ShowValue ?? seriesFormat?.ShowValue ?? chart.ShowDataLabelValue;
        var showPercentage = pointFormat?.ShowPercentage ?? seriesFormat?.ShowPercentage ?? chart.ShowDataLabelPercentage;
        var showLegendKey = pointFormat?.ShowLegendKey ?? seriesFormat?.ShowLegendKey ?? chart.ShowDataLabelLegendKey;
        var hasSeriesName = showSeriesName && !string.IsNullOrWhiteSpace(seriesName);
        var hasCategoryName = showCategoryName && !string.IsNullOrWhiteSpace(categoryName);
        var hasBubbleSize = chart.Type == ChartType.Bubble
            && (pointFormat?.ShowBubbleSize ?? seriesFormat?.ShowBubbleSize ?? showBubbleSizeOverride ?? chart.ShowDataLabelBubbleSize)
            && bubbleSize is not null;
        var hasValue = showValue || (!hasSeriesName && !hasCategoryName && !hasBubbleSize && !showLegendKey);
        var separator = pointFormat?.SeparatorText ?? seriesFormat?.SeparatorText ?? chart.DataLabelSeparatorText;
        separator ??= GetDataLabelSeparatorText(chart.DataLabelSeparator);
        var numberFormatSourceLinked = pointFormat?.NumberFormatSourceLinked ?? seriesFormat?.NumberFormatSourceLinked;
        var numberFormatCode = numberFormatSourceLinked == true
            ? null
            : pointFormat?.NumberFormatCode ?? seriesFormat?.NumberFormatCode;
        var parts = new List<string>(4);
        if (hasSeriesName)
            parts.Add(seriesName);
        if (hasCategoryName)
            parts.Add(categoryName);
        if (hasValue)
            parts.Add(FormatLabelValue(chart, value, numberFormatCode));
        if (hasBubbleSize)
            parts.Add(FormatLabelValue(chart, bubbleSize!.Value, numberFormatCode));

        return string.Join(separator, parts);
    }

    public static bool ShouldRenderDataLabel(ChartModel chart, int seriesIndex, int pointIndex)
    {
        ArgumentNullException.ThrowIfNull(chart);
        var seriesFormat = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == seriesIndex);
        var pointFormat = chart.PointDataLabelFormats.LastOrDefault(format =>
            format.SeriesIndex == seriesIndex && format.PointIndex == pointIndex);
        // Office applies a point's dLbl after its ancestor series/group dLbls, including explicit
        // delete=false which re-enables that one label under a deleted series default.
        if (pointFormat?.IsDeleted is { } pointDeleted)
            return !pointDeleted;
        if (seriesFormat?.IsDeleted is { } seriesDeleted)
            return !seriesDeleted;
        if (TryReadCustomDataLabelText(pointFormat, out _))
            return true;

        var hasVisibilityOverride = HasVisibilityOverride(seriesFormat) || HasVisibilityOverride(pointFormat);
        if (!hasVisibilityOverride)
            return chart.ShowDataLabels;

        return (pointFormat?.ShowValue ?? seriesFormat?.ShowValue ?? chart.ShowDataLabelValue)
            || (pointFormat?.ShowCategoryName ?? seriesFormat?.ShowCategoryName ?? chart.ShowDataLabelCategoryName)
            || (pointFormat?.ShowSeriesName ?? seriesFormat?.ShowSeriesName ?? chart.ShowDataLabelSeriesName)
            || (pointFormat?.ShowPercentage ?? seriesFormat?.ShowPercentage ?? chart.ShowDataLabelPercentage)
            || (pointFormat?.ShowBubbleSize ?? seriesFormat?.ShowBubbleSize ?? chart.ShowDataLabelBubbleSize)
            || (pointFormat?.ShowLegendKey ?? seriesFormat?.ShowLegendKey ?? chart.ShowDataLabelLegendKey);
    }

    public static bool ShouldShowLegendKey(ChartModel chart, int seriesIndex, int pointIndex)
    {
        ArgumentNullException.ThrowIfNull(chart);
        var seriesFormat = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == seriesIndex);
        var pointFormat = chart.PointDataLabelFormats.LastOrDefault(format =>
            format.SeriesIndex == seriesIndex && format.PointIndex == pointIndex);
        return pointFormat?.ShowLegendKey ?? seriesFormat?.ShowLegendKey ?? chart.ShowDataLabelLegendKey;
    }

    public static bool HasVisibleSeriesDataLabelOverrides(ChartModel chart)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return chart.SeriesDataLabelFormats.Any(format =>
            format.IsDeleted != true &&
            (format.IsDeleted == false || format.ShowValue == true || format.ShowCategoryName == true ||
             format.ShowSeriesName == true ||
             format.ShowPercentage == true || format.ShowBubbleSize == true || format.ShowLegendKey == true))
            || chart.PointDataLabelFormats.Any(format =>
                format.IsDeleted != true &&
                (format.IsDeleted == false || format.ShowValue == true || format.ShowCategoryName == true ||
                 format.ShowSeriesName == true ||
                 format.ShowPercentage == true || format.ShowBubbleSize == true || format.ShowLegendKey == true ||
                 !string.IsNullOrEmpty(format.CustomTextXml)));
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

        if (TryReadCustomDataLabelText(pointFormat, out var customText))
            return customText;

        var showSeriesName = pointFormat?.ShowSeriesName ?? seriesFormat?.ShowSeriesName ?? chart.ShowDataLabelSeriesName;
        var showCategoryName = pointFormat?.ShowCategoryName ?? seriesFormat?.ShowCategoryName ?? chart.ShowDataLabelCategoryName;
        var showValue = pointFormat?.ShowValue ?? seriesFormat?.ShowValue ?? chart.ShowDataLabelValue;
        var showPercentage = pointFormat?.ShowPercentage ?? seriesFormat?.ShowPercentage ?? chart.ShowDataLabelPercentage;
        var showLegendKey = pointFormat?.ShowLegendKey ?? seriesFormat?.ShowLegendKey ?? chart.ShowDataLabelLegendKey;
        var hasSeriesName = showSeriesName && !string.IsNullOrWhiteSpace(seriesName);
        var hasCategoryName = showCategoryName && !string.IsNullOrWhiteSpace(categoryName);
        var separator = pointFormat?.SeparatorText ?? seriesFormat?.SeparatorText ?? chart.DataLabelSeparatorText;
        separator ??= GetDataLabelSeparatorText(chart.DataLabelSeparator);
        var numberFormatSourceLinked = pointFormat?.NumberFormatSourceLinked ?? seriesFormat?.NumberFormatSourceLinked;
        var numberFormatCode = numberFormatSourceLinked == true
            ? null
            : pointFormat?.NumberFormatCode ?? seriesFormat?.NumberFormatCode;
        var parts = new List<string>(3);
        if (hasSeriesName)
            parts.Add(seriesName);
        if (hasCategoryName)
            parts.Add(categoryName);
        // Excel's fixed data-label order is Series Name, Category Name, Value, Percentage.
        // Value and Percentage are independently toggleable (showVal/showPercent) and can both
        // be set at once, so they must not be treated as mutually exclusive here. The value is
        // always the raw slice value formatted with its own number format. Pie percentages are
        // supplied separately via "fraction" below and must not affect value formatting.
        if (showValue || (!showPercentage && !showLegendKey && parts.Count == 0))
            parts.Add(FormatPieLabelValue(chart, value, numberFormatCode));
        if (showPercentage)
            parts.Add(fraction.ToString("0%", CultureInfo.InvariantCulture));

        return string.Join(separator, parts);
    }

    public static string FormatLabelValue(ChartModel chart, double value)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return ShouldRenderPercentageLabels(chart)
            ? value.ToString("0%", CultureInfo.InvariantCulture)
            : FormatAxisValue(chart.DataLabelNumberFormat, value);
    }

    private static string FormatLabelValue(ChartModel chart, double value, string? formatCode)
    {
        if (!string.IsNullOrWhiteSpace(formatCode))
        {
            try
            {
                return NumberFormatter.Format(new NumberValue(value), formatCode);
            }
            catch (FormatException)
            {
                // Retain the chart's current fallback for malformed/unsupported number-format codes.
            }
        }

        return FormatLabelValue(chart, value);
    }

    private static bool HasVisibilityOverride(ChartSeriesDataLabelFormat? format) =>
        format is not null &&
        (format.ShowValue is not null || format.ShowCategoryName is not null || format.ShowSeriesName is not null ||
         format.ShowPercentage is not null || format.ShowBubbleSize is not null || format.ShowLegendKey is not null);

    private static bool HasVisibilityOverride(ChartPointDataLabelFormat? format) =>
        format is not null &&
        (format.ShowValue is not null || format.ShowCategoryName is not null || format.ShowSeriesName is not null ||
         format.ShowPercentage is not null || format.ShowBubbleSize is not null || format.ShowLegendKey is not null ||
         !string.IsNullOrEmpty(format.CustomTextXml));

    private static bool TryReadCustomDataLabelText(ChartPointDataLabelFormat? format, out string text)
    {
        text = string.Empty;
        if (string.IsNullOrWhiteSpace(format?.CustomTextXml))
            return false;

        XElement root;
        try
        {
            root = XElement.Parse(format.CustomTextXml, LoadOptions.None);
        }
        catch (System.Xml.XmlException)
        {
            return false;
        }

        var paragraphs = root.DescendantsAndSelf(DrawingNs + "p").ToList();
        if (paragraphs.Count > 0)
        {
            text = string.Join(Environment.NewLine, paragraphs.Select(ReadDrawingParagraphText));
            return true;
        }

        var cachedPoint = root.Descendants(ChartNs + "pt")
            .FirstOrDefault(point =>
                int.TryParse(point.Attribute("idx")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)
                && index == format.PointIndex)
            ?.Element(ChartNs + "v")?.Value;
        if (cachedPoint is not null)
        {
            text = cachedPoint;
            return true;
        }

        var cachedValues = root.Descendants(ChartNs + "v").Select(value => value.Value).ToList();
        if (cachedValues.Count > 0)
        {
            text = cachedValues.Count == 1 ? cachedValues[0] : string.Join(Environment.NewLine, cachedValues);
            return true;
        }

        return false;
    }

    private static string ReadDrawingParagraphText(XElement paragraph)
    {
        var builder = new StringBuilder();
        foreach (var node in paragraph.DescendantNodes())
        {
            if (node is not XElement element)
                continue;
            if (element.Name == DrawingNs + "t")
                builder.Append(element.Value);
            else if (element.Name == DrawingNs + "br")
                builder.AppendLine();
        }

        return builder.ToString();
    }

    public static string FormatAxisValue(ChartDataLabelNumberFormat format, double value) =>
        format switch
        {
            ChartDataLabelNumberFormat.Number => value.ToString("0.00", CultureInfo.InvariantCulture),
            ChartDataLabelNumberFormat.Currency => value.ToString("$#,##0.00", CultureInfo.InvariantCulture),
            ChartDataLabelNumberFormat.Percent => value.ToString("0%", CultureInfo.InvariantCulture),
            _ => value.ToString("0.###", CultureInfo.InvariantCulture)
        };

    private static string FormatPieLabelValue(ChartModel chart, double value, string? formatCode)
    {
        if (!string.IsNullOrWhiteSpace(formatCode))
        {
            try
            {
                return NumberFormatter.Format(new NumberValue(value), formatCode);
            }
            catch (FormatException)
            {
                // Use the chart's pie-label fallback for malformed/unsupported number formats.
            }
        }

        return FormatAxisValue(chart.DataLabelNumberFormat, value);
    }

    public static string GetDataLabelSeparatorText(ChartDataLabelSeparator separator) =>
        separator switch
        {
            ChartDataLabelSeparator.Semicolon => "; ",
            ChartDataLabelSeparator.NewLine => Environment.NewLine,
            ChartDataLabelSeparator.Space => " ",
            _ => ", "
        };
}
