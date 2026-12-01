using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Free.Shared.Drawing;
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

    public static IReadOnlyList<ChartDataLabelRichRun> ReadCustomDataLabelTextRuns(ChartPointDataLabelFormat? format)
    {
        if (string.IsNullOrWhiteSpace(format?.CustomTextXml))
            return [];

        XElement root;
        try
        {
            root = XElement.Parse(format.CustomTextXml, LoadOptions.None);
        }
        catch (System.Xml.XmlException)
        {
            return [];
        }

        var paragraphs = root.DescendantsAndSelf(DrawingNs + "p").ToList();
        if (paragraphs.Count == 0)
            return [];

        var result = new List<ChartDataLabelRichRun>();
        foreach (var (paragraph, paragraphIndex) in paragraphs.Select((value, index) => (value, index)))
        {
            if (paragraphIndex > 0)
                result.Add(new ChartDataLabelRichRun(Environment.NewLine));

            var defaults = paragraph.Element(DrawingNs + "pPr")?.Element(DrawingNs + "defRPr");
            foreach (var child in paragraph.Elements())
            {
                if (child.Name == DrawingNs + "r" || child.Name == DrawingNs + "fld")
                {
                    var text = string.Concat(child.Elements(DrawingNs + "t").Select(element => element.Value));
                    if (text.Length > 0)
                        result.Add(ReadRichTextRun(text, child.Element(DrawingNs + "rPr"), defaults));
                }
                else if (child.Name == DrawingNs + "br")
                {
                    result.Add(ReadRichTextRun(Environment.NewLine, child.Element(DrawingNs + "rPr"), defaults));
                }
                else if (child.Name == DrawingNs + "tab")
                {
                    result.Add(ReadRichTextRun("\t", child.Element(DrawingNs + "rPr"), defaults));
                }
            }
        }

        return result;
    }

    private static ChartDataLabelRichRun ReadRichTextRun(string text, XElement? runProperties, XElement? defaults)
    {
        var properties = runProperties ?? defaults;
        var solidFill = properties?.Element(DrawingNs + "solidFill");
        var (color, themeColor, colorOpacity) = ReadRichTextColor(solidFill)
            ?? ReadRichTextColor(defaults?.Element(DrawingNs + "solidFill"))
            ?? (null, null, null);
        var typeface = properties?.Element(DrawingNs + "latin")?.Attribute("typeface")?.Value
            ?? defaults?.Element(DrawingNs + "latin")?.Attribute("typeface")?.Value;

        return new ChartDataLabelRichRun(
            text,
            string.IsNullOrWhiteSpace(typeface) || typeface == "+mn-lt" || typeface == "+mj-lt" ? null : typeface,
            ReadPositiveDouble(properties?.Attribute("sz")?.Value ?? defaults?.Attribute("sz")?.Value, 100),
            ReadDrawingBoolean(properties?.Attribute("b")?.Value ?? defaults?.Attribute("b")?.Value),
            ReadDrawingBoolean(properties?.Attribute("i")?.Value ?? defaults?.Attribute("i")?.Value),
            ReadUnderline(properties?.Attribute("u")?.Value ?? defaults?.Attribute("u")?.Value),
            ReadStrikethrough(properties?.Attribute("strike")?.Value ?? defaults?.Attribute("strike")?.Value),
            color,
            themeColor,
            int.TryParse(properties?.Attribute("baseline")?.Value ?? defaults?.Attribute("baseline")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var baseline)
                ? baseline
                : null,
            colorOpacity);
    }

    private static (CellColor? Color, WorkbookThemeColorReference? ThemeColor, double? Opacity)? ReadRichTextColor(XElement? solidFill)
    {
        var color = solidFill?.Elements().FirstOrDefault(element =>
            element.Name == DrawingNs + "srgbClr" || element.Name == DrawingNs + "schemeClr");
        if (color?.Name == DrawingNs + "srgbClr" &&
            color.Attribute("val")?.Value is { } rgbText &&
            rgbText.Length == 6 &&
            uint.TryParse(rgbText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            var transformed = new DrawingMlRgbColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            var opacity = 1d;
            foreach (var transform in color.Elements())
            {
                var name = transform.Name.LocalName;
                var hasValue = name is "alpha" or "alphaMod" or "alphaOff" or "lumMod" or "lumOff" or "tint" or "shade";
                var value = 0d;
                if (hasValue && !TryReadRichColorTransform(transform, out value))
                    return null;

                switch (name)
                {
                    case "alpha": opacity = value; break;
                    case "alphaMod": opacity *= value; break;
                    case "alphaOff": opacity += value; break;
                    case "comp": transformed = DrawingMlColorTransform.ApplyComplement(transformed); break;
                    case "gray": transformed = DrawingMlColorTransform.ApplyGrayscale(transformed); break;
                    case "inv": transformed = DrawingMlColorTransform.ApplyInverse(transformed); break;
                    case "gamma": transformed = DrawingMlColorTransform.ApplySrgbGamma(transformed, inverse: false); break;
                    case "invGamma": transformed = DrawingMlColorTransform.ApplySrgbGamma(transformed, inverse: true); break;
                    case "lumMod": transformed = DrawingMlColorTransform.ApplyLuminance(transformed, value, 0); break;
                    case "lumOff": transformed = DrawingMlColorTransform.ApplyLuminance(transformed, 1, value); break;
                    case "tint": transformed = DrawingMlColorTransform.ApplyTint(transformed, value); break;
                    case "shade": transformed = DrawingMlColorTransform.ApplyShade(transformed, value); break;
                    default: return null;
                }
            }

            return (new CellColor(transformed.R, transformed.G, transformed.B), null, Math.Clamp(opacity, 0, 1));
        }

        if (color?.Name != DrawingNs + "schemeClr" || color.Attribute("val")?.Value is not { } role)
            return null;

        var slot = role switch
        {
            "dk1" or "tx1" => WorkbookThemeColorSlot.Dark1,
            "lt1" or "bg1" => WorkbookThemeColorSlot.Light1,
            "dk2" or "tx2" => WorkbookThemeColorSlot.Dark2,
            "lt2" or "bg2" => WorkbookThemeColorSlot.Light2,
            "accent1" => WorkbookThemeColorSlot.Accent1,
            "accent2" => WorkbookThemeColorSlot.Accent2,
            "accent3" => WorkbookThemeColorSlot.Accent3,
            "accent4" => WorkbookThemeColorSlot.Accent4,
            "accent5" => WorkbookThemeColorSlot.Accent5,
            "accent6" => WorkbookThemeColorSlot.Accent6,
            "hlink" => WorkbookThemeColorSlot.Hyperlink,
            "folHlink" => WorkbookThemeColorSlot.FollowedHyperlink,
            _ => (WorkbookThemeColorSlot?)null,
        };
        if (slot is not { } themeSlot)
            return null;

        var themeOpacity = 1d;
        foreach (var transform in color.Elements())
        {
            if (transform.Name.LocalName is "alpha" or "alphaMod" or "alphaOff")
            {
                if (!TryReadRichColorTransform(transform, out var value))
                    return null;
                themeOpacity = transform.Name.LocalName switch
                {
                    "alpha" => value,
                    "alphaMod" => themeOpacity * value,
                    _ => themeOpacity + value,
                };
                continue;
            }

            // WorkbookThemeColorReference models tint and complement transforms. Other DrawingML
            // transforms require resolving against the active workbook theme before the run is
            // created, so leave those unsupported here instead of silently showing the wrong color.
            return null;
        }

        return (null, new WorkbookThemeColorReference(themeSlot), Math.Clamp(themeOpacity, 0, 1));
    }

    private static bool TryReadRichColorTransform(XElement transform, out double value)
    {
        value = 0;
        return double.TryParse(transform.Attribute("val")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var raw)
            && (value = raw / 100000d) >= 0
            && value <= 1;
    }

    private static double? ReadPositiveDouble(string? text, double divisor) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value / divisor
            : null;

    private static bool? ReadDrawingBoolean(string? text) =>
        text switch
        {
            "1" or "true" => true,
            "0" or "false" => false,
            _ => null,
        };

    private static bool? ReadUnderline(string? text) =>
        text is null ? null : !string.Equals(text, "none", StringComparison.OrdinalIgnoreCase);

    private static bool? ReadStrikethrough(string? text) =>
        text is null ? null : !string.Equals(text, "noStrike", StringComparison.OrdinalIgnoreCase);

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
