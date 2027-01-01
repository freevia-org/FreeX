using FreeX.Core.Model;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace FreeX.Core.Commands;

public sealed partial class SetChartLayoutCommand
{
    private static string? UpdateAxisTitleFormatting(string? xml, double? size = null,
        CellColor? color = null, WorkbookThemeColorReference? theme = null, bool? bold = null, bool clearColor = false)
    {
        if (string.IsNullOrEmpty(xml))
            return xml;
        try
        {
            XNamespace chart = "http://schemas.openxmlformats.org/drawingml/2006/chart";
            XNamespace drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
            var title = XElement.Parse(xml, LoadOptions.PreserveWhitespace);
            var tx = title.Element(chart + "tx");
            var rich = tx?.Element(chart + "rich");
            if (rich is not null)
            {
                foreach (var run in rich.Descendants(drawing + "r").Concat(rich.Descendants(drawing + "fld")))
                    if (run.Element(drawing + "rPr") is null)
                        run.AddFirst(new XElement(drawing + "rPr"));
                foreach (var paragraph in rich.Elements(drawing + "p"))
                {
                    var paragraphProperties = paragraph.Element(drawing + "pPr");
                    if (paragraphProperties is not null && paragraphProperties.Element(drawing + "defRPr") is null)
                        paragraphProperties.Add(new XElement(drawing + "defRPr"));
                }
            }
            else if (tx?.Element(chart + "strRef") is not null)
            {
                var properties = title.Element(chart + "txPr");
                if (properties is null)
                {
                    properties = new XElement(chart + "txPr", new XElement(drawing + "bodyPr"),
                        new XElement(drawing + "lstStyle"));
                    var extension = title.Element(chart + "extLst");
                    if (extension is null) title.Add(properties);
                    else extension.AddBeforeSelf(properties);
                }
                var paragraph = properties.Element(drawing + "p");
                if (paragraph is null)
                {
                    paragraph = new XElement(drawing + "p");
                    properties.Add(paragraph);
                }
                var paragraphProperties = paragraph.Element(drawing + "pPr");
                if (paragraphProperties is null)
                {
                    paragraphProperties = new XElement(drawing + "pPr");
                    paragraph.AddFirst(paragraphProperties);
                }
                if (paragraphProperties.Element(drawing + "defRPr") is null)
                    paragraphProperties.Add(new XElement(drawing + "defRPr"));
            }
            else
                return xml;

            var formatting = rich ?? title.Element(chart + "txPr")!;
            foreach (var properties in formatting.Descendants().Where(element =>
                         element.Name == drawing + "rPr" || element.Name == drawing + "defRPr" ||
                         element.Name == drawing + "endParaRPr"))
            {
                if (size is { } fontSize)
                    properties.SetAttributeValue("sz", ((int)Math.Round(fontSize * 100)).ToString(CultureInfo.InvariantCulture));
                if (bold is { } weight)
                    properties.SetAttributeValue("b", weight ? "1" : "0");
                if (color is null && theme is null && !clearColor)
                    continue;

                properties.Elements().Where(element => element.Name.Namespace == drawing &&
                    element.Name.LocalName is "noFill" or "solidFill" or "gradFill" or "blipFill" or "pattFill" or "grpFill").Remove();
                if (clearColor)
                    continue;
                XElement value;
                if (theme is { } reference)
                {
                    var slot = reference.Slot switch
                    {
                        WorkbookThemeColorSlot.Dark1 => "dk1", WorkbookThemeColorSlot.Light1 => "lt1",
                        WorkbookThemeColorSlot.Dark2 => "dk2", WorkbookThemeColorSlot.Light2 => "lt2",
                        WorkbookThemeColorSlot.Accent1 => "accent1", WorkbookThemeColorSlot.Accent2 => "accent2",
                        WorkbookThemeColorSlot.Accent3 => "accent3", WorkbookThemeColorSlot.Accent4 => "accent4",
                        WorkbookThemeColorSlot.Accent5 => "accent5", WorkbookThemeColorSlot.Accent6 => "accent6",
                        WorkbookThemeColorSlot.Hyperlink => "hlink", _ => "folHlink"
                    };
                    value = new XElement(drawing + "schemeClr", new XAttribute("val", slot));
                    var tint = Math.Clamp(reference.Tint, -1, 1);
                    if (tint != 0)
                    {
                        value.Add(new XElement(drawing + "lumMod", new XAttribute("val",
                            ((int)Math.Round((1 - Math.Abs(tint)) * 100000)).ToString(CultureInfo.InvariantCulture))));
                        if (tint > 0)
                            value.Add(new XElement(drawing + "lumOff", new XAttribute("val",
                                ((int)Math.Round(tint * 100000)).ToString(CultureInfo.InvariantCulture))));
                    }
                }
                else
                {
                    var rgb = color!.Value;
                    value = new XElement(drawing + "srgbClr", new XAttribute("val", $"{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}"));
                }
                var fill = new XElement(drawing + "solidFill", value);
                var line = properties.Element(drawing + "ln");
                if (line is null) properties.AddFirst(fill);
                else line.AddAfterSelf(fill);
            }
            return title.ToString(SaveOptions.DisableFormatting);
        }
        catch (XmlException)
        {
            return xml;
        }
    }

    private static void EnforceAxisTitleSupport(ChartModel chart)
    {
        if (ChartTypeSupport.SupportsAxes(chart.Type))
            return;

        chart.XAxisTitle = null;
        chart.YAxisTitle = null;
        chart.AxisTitleTextColor = null;
        chart.AxisTitleTextThemeColor = null;
        chart.AxisTitleFontSize = 12;
    }

    private static void EnforceAxisBoundsSupport(ChartModel chart)
    {
        if (!ChartTypeSupport.SupportsXAxisBounds(chart.Type))
            ClearXAxisBounds(chart);
        if (!ChartTypeSupport.SupportsYAxisBounds(chart.Type))
            ClearYAxisBounds(chart);
    }

    private static void ClearXAxisBounds(ChartModel chart)
    {
        // A column/line chart has a category X axis, so numeric X bounds/log scale are unsupported,
        // but its label, tick, gridline, number-format, and line styling remain valid axis edits.
        // Do not reset those visual fields when a layout command carries an X-axis style delta.
        chart.XAxisMinimum = null;
        chart.XAxisMaximum = null;
        chart.XAxisMajorUnit = null;
        chart.XAxisMinorUnit = null;
        chart.XAxisLogScale = false;
    }

    private static void ClearYAxisBounds(ChartModel chart)
    {
        // Keep the Y-axis visual styling intact when only numeric bounds are unsupported.
        chart.YAxisMinimum = null;
        chart.YAxisMaximum = null;
        chart.YAxisMajorUnit = null;
        chart.YAxisMinorUnit = null;
        chart.YAxisLogScale = false;
    }

    private static void ClearSecondaryAxisBounds(ChartModel chart)
    {
        chart.SecondaryAxisMinimum = null;
        chart.SecondaryAxisMaximum = null;
        chart.SecondaryAxisMajorUnit = null;
        chart.SecondaryAxisMinorUnit = null;
        chart.SecondaryAxisLogScale = false;
    }

    private static void EnforceAxisVisualSupport(ChartModel chart)
    {
        if (ChartTypeSupport.SupportsAxes(chart.Type))
            return;

        ClearXAxisVisualStyle(chart);
        ClearYAxisVisualStyle(chart);
    }

    private static void ClearXAxisVisualStyle(ChartModel chart)
    {
        chart.XAxisNumberFormat = ChartDataLabelNumberFormat.General;
        chart.ShowXAxisMajorGridlines = false;
        chart.ShowXAxisMinorGridlines = false;
        chart.XAxisIsDateAxis = false;
        chart.XAxisMajorGridlineColor = null;
        chart.XAxisMinorGridlineColor = null;
        chart.XAxisGridlineThickness = 1;
        chart.XAxisMajorTickStyle = ChartAxisTickStyle.Outside;
        chart.XAxisMinorTickStyle = ChartAxisTickStyle.None;
        chart.ShowXAxisLabels = true;
        chart.XAxisLabelTextColor = null;
        chart.XAxisLabelTextThemeColor = null;
        chart.XAxisLabelFontSizeOverride = null;
        chart.XAxisLabelAngle = 0;
        chart.XAxisLabelSkip = 0;
        chart.XAxisTickMarkSkip = 0;
        chart.XAxisLabelOffset = 100;
        chart.XAxisLabelAlignment = ChartAxisLabelAlignment.Center;
        chart.XAxisLineSuppressed = false;
        chart.XAxisLineColor = null;
        chart.XAxisLineThickness = 1;
    }

    private static void ClearYAxisVisualStyle(ChartModel chart)
    {
        chart.YAxisNumberFormat = ChartDataLabelNumberFormat.General;
        chart.ShowYAxisMajorGridlines = false;
        chart.ShowYAxisMinorGridlines = false;
        chart.YAxisMajorGridlineColor = null;
        chart.YAxisMinorGridlineColor = null;
        chart.YAxisGridlineThickness = 1;
        chart.YAxisMajorTickStyle = ChartAxisTickStyle.Outside;
        chart.YAxisMinorTickStyle = ChartAxisTickStyle.None;
        chart.ShowYAxisLabels = true;
        chart.YAxisLabelTextColor = null;
        chart.YAxisLabelTextThemeColor = null;
        chart.YAxisLabelFontSizeOverride = null;
        chart.YAxisLabelAngle = 0;
        chart.YAxisLineSuppressed = false;
        chart.YAxisLineColor = null;
        chart.YAxisLineThickness = 1;
    }

    private static void EnforcePieAndDoughnutSupport(ChartModel chart)
    {
        if (!ChartTypeSupport.SupportsDoughnutHoleSize(chart.Type))
            chart.DoughnutHoleSize = 0.55;
        if (!ChartTypeSupport.SupportsFirstSliceAngle(chart.Type))
            chart.FirstSliceAngle = 0;
        if (!ChartTypeSupport.SupportsExplodedSlices(chart.Type))
        {
            chart.ExplodedSliceIndex = -1;
            chart.ExplodedSliceDistance = 0.1;
        }
    }

    private static void EnforcePercentageDataLabelSupport(ChartModel chart)
    {
        if (ChartTypeSupport.SupportsPercentageDataLabels(chart))
            return;

        chart.ShowDataLabelPercentage = false;
    }

    private static void EnforceTrendlineSupport(ChartModel chart)
        => ChartTrendlineSupportPolicy.NormalizeUnsupported(
            chart,
            UnsupportedChartTrendlineState.LabelFormatting);

    private static void EnforceSecondaryAxisSupport(ChartModel chart)
    {
        if (ChartTypeSupport.SupportsSecondaryAxis(chart.Type)
            && (!chart.ShowSecondaryAxis || chart.SecondaryAxisSeriesIndexes.Count > 0))
            return;

        chart.ShowSecondaryAxis = false;
        chart.SecondaryAxisSeriesIndexes = [];
    }

    private static void EnforceComboLineOverlaySupport(ChartModel chart)
    {
        if (ChartTypeSupport.SupportsComboLineOverlay(chart)
            && (!chart.UseComboLineForSecondarySeries || chart.ComboLineSeriesIndexes.Count > 0))
            return;

        chart.UseComboLineForSecondarySeries = false;
        chart.ComboLineSeriesIndexes = [];
    }

    private static ChartPointDataLabelFormat ClampPointDataLabelFormat(ChartPointDataLabelFormat format) =>
        format with
        {
            BorderThickness = format.BorderThickness is { } borderThickness
                ? ClampFinite(borderThickness, 0, 10)
                : null,
            FontSize = format.FontSize is { } fontSize
                ? ClampFinite(fontSize, 6, 72)
                : null,
            Position = ValidNullableEnumOrNull(format.Position)
        };

    private static ChartSeriesDataLabelFormat ClampSeriesDataLabelFormat(ChartSeriesDataLabelFormat format) =>
        format with
        {
            BorderThickness = format.BorderThickness is { } borderThickness
                ? ClampFinite(borderThickness, 0, 10)
                : null,
            FontSize = format.FontSize is { } fontSize
                ? ClampFinite(fontSize, 6, 72)
                : null,
            Position = ValidNullableEnumOrNull(format.Position)
        };

    private static ChartSurfaceFormatModel ClampSurfaceFormat(ChartSurfaceFormatModel format) => new()
    {
        NoFill = format.NoFill,
        FillColor = format.NoFill ? null : format.FillColor,
        FillThemeColor = format.NoFill ? null : format.FillThemeColor,
        BorderColor = format.BorderColor,
        BorderThemeColor = format.BorderThemeColor,
        BorderThickness = format.BorderThickness is { } thickness ? ClampFinite(thickness, 0, 10) : null,
    };

    private static bool HasSurfaceFormat(ChartSurfaceFormatModel format) =>
        format.NoFill || format.FillColor is not null || format.FillThemeColor is not null ||
        format.BorderColor is not null || format.BorderThemeColor is not null || format.BorderThickness is not null;

    private static ChartSeriesFormat ClampSeriesFormat(ChartType chartType, ChartSeriesFormat format)
    {
        var supportsMarkers = ChartTypeSupport.SupportsSeriesMarkers(chartType);
        var supportsSmooth = chartType is ChartType.Line or ChartType.ThreeDLine or ChartType.Scatter;
        var supportsInvertIfNegative = ChartTypeSupport.SupportsInvertIfNegative(chartType);
        return format with
        {
            StrokeThickness = format.StrokeThickness is { } strokeThickness
                ? ClampFinite(strokeThickness, 0.5, 10)
                : null,
            MarkerSize = supportsMarkers && format.MarkerSize is { } markerSize
                ? ClampFinite(markerSize, 1, 30)
                : null,
            DashStyle = ValidNullableEnumOrNull(format.DashStyle),
            MarkerStyle = supportsMarkers ? ValidNullableEnumOrNull(format.MarkerStyle) : null,
            Smooth = supportsSmooth ? format.Smooth : null,
            MarkerBorderColor = supportsMarkers ? format.MarkerBorderColor : null,
            MarkerBorderThemeColor = supportsMarkers ? format.MarkerBorderThemeColor : null,
            MarkerBorderThickness = supportsMarkers && format.MarkerBorderThickness is { } markerBorderThickness
                ? ClampFinite(markerBorderThickness, 0, 10)
                : null,
            InvertIfNegative = supportsInvertIfNegative ? format.InvertIfNegative : null
        };
    }

    private static TEnum ValidEnumOrDefault<TEnum>(TEnum value, TEnum defaultValue)
        where TEnum : struct, Enum =>
        Enum.IsDefined(value) ? value : defaultValue;

    private static TEnum? ValidNullableEnumOrNull<TEnum>(TEnum? value)
        where TEnum : struct, Enum =>
        value is { } enumValue && Enum.IsDefined(enumValue) ? enumValue : null;

    private static double? FiniteOrNull(double value) =>
        double.IsFinite(value) ? value : null;

    private static double PositiveFiniteOrMin(double value, double min) =>
        double.IsFinite(value) && value > min ? value : min;

    private static double ClampFinite(double value, double min, double max) =>
        double.IsNaN(value) ? min : Math.Clamp(value, min, max);

    private static void RestoreLayout(ChartModel chart, ChartLayoutOptions snapshot)
    {
        snapshot.XAxisPosition?.Apply(chart, true);
        snapshot.YAxisPosition?.Apply(chart, false);
        snapshot.SecondaryAxisPosition?.Apply(chart, false, true);
        snapshot.XAxisDisplayUnits?.Apply(chart, true);
        snapshot.YAxisDisplayUnits?.Apply(chart, false);
        snapshot.SecondaryAxisDisplayUnits?.Apply(chart, false, true);
        chart.Title = snapshot.Title;
        chart.AutoTitleDeleted = snapshot.AutoTitleDeleted;
        chart.AutoTitleKept = snapshot.AutoTitleKept;
        chart.TitleFormula = snapshot.TitleFormula;
        chart.TitleVerbatimXml = snapshot.TitleVerbatimXml;
        chart.XAxisTitle = snapshot.XAxisTitle;
        chart.YAxisTitle = snapshot.YAxisTitle;
        chart.XAxisTitleVerbatimXml = snapshot.XAxisTitleVerbatimXml;
        chart.YAxisTitleVerbatimXml = snapshot.YAxisTitleVerbatimXml;
        chart.XAxisTitleFontSize = snapshot.XAxisTitleFontSize;
        chart.YAxisTitleFontSize = snapshot.YAxisTitleFontSize;
        chart.XAxisTitleTextColor = snapshot.XAxisTitleTextColor;
        chart.YAxisTitleTextColor = snapshot.YAxisTitleTextColor;
        chart.SecondaryAxisTitleTextColor = snapshot.SecondaryAxisTitleTextColor;
        chart.XAxisTitleTextThemeColor = snapshot.XAxisTitleTextThemeColor;
        chart.YAxisTitleTextThemeColor = snapshot.YAxisTitleTextThemeColor;
        chart.SecondaryAxisTitleTextThemeColor = snapshot.SecondaryAxisTitleTextThemeColor;
        chart.SecondaryAxisTitle = snapshot.SecondaryAxisTitle;
        chart.SecondaryAxisTitleLayout = snapshot.SecondaryAxisTitleLayout;
        chart.SecondaryAxisTitleVerbatimXml = snapshot.SecondaryAxisTitleVerbatimXml;
        chart.SecondaryAxisTitleFontSize = snapshot.SecondaryAxisTitleFontSize;
        chart.SecondaryAxisLabelFontSize = snapshot.SecondaryAxisLabelFontSize;
        chart.SecondaryAxisLabelTextColor = snapshot.SecondaryAxisLabelTextColor;
        chart.SecondaryAxisLabelTextThemeColor = snapshot.SecondaryAxisLabelTextThemeColor;
        chart.SecondaryAxisLabelAngle = snapshot.SecondaryAxisLabelAngle;
        chart.XAxisTickLabelPosition = snapshot.XAxisTickLabelPosition ?? ChartAxisTickLabelPosition.NextTo;
        chart.YAxisTickLabelPosition = snapshot.YAxisTickLabelPosition ?? ChartAxisTickLabelPosition.NextTo;
        chart.SecondaryAxisTickLabelPosition = snapshot.SecondaryAxisTickLabelPosition;
        chart.SecondaryAxisShowLabels = snapshot.SecondaryAxisShowLabels;
        chart.SecondaryAxisLineSuppressed = snapshot.SecondaryAxisLineSuppressed;
        chart.SecondaryAxisLineColor = snapshot.SecondaryAxisLineColor;
        chart.SecondaryAxisLineThickness = snapshot.SecondaryAxisLineThickness;
        chart.SecondaryAxisMajorTickStyle = snapshot.SecondaryAxisMajorTickStyle;
        chart.SecondaryAxisMinorTickStyle = snapshot.SecondaryAxisMinorTickStyle;
        chart.TitleOverlay = snapshot.TitleOverlay ?? false;
        chart.TitleLayout = snapshot.TitleLayout;
        chart.LegendLayout = snapshot.LegendLayout;
        chart.PlotAreaLayout = snapshot.PlotAreaLayout;
        chart.XAxisTitleLayout = snapshot.XAxisTitleLayout;
        chart.YAxisTitleLayout = snapshot.YAxisTitleLayout;
        chart.ChartTitleTextColor = snapshot.ChartTitleTextColor;
        chart.ChartTitleTextThemeColor = snapshot.ChartTitleTextThemeColor;
        chart.ChartTitleFontSize = snapshot.ChartTitleFontSize ?? 16;
        chart.ChartTitleBold = snapshot.ChartTitleBold;
        chart.AxisTitleTextColor = snapshot.AxisTitleTextColor;
        chart.AxisTitleTextThemeColor = snapshot.AxisTitleTextThemeColor;
        chart.AxisTitleFontSize = snapshot.AxisTitleFontSize ?? 12;
        chart.ChartAreaFillColor = snapshot.ChartAreaFillColor;
        chart.ChartAreaFillThemeColor = snapshot.ChartAreaFillThemeColor;
        chart.PlotAreaFillColor = snapshot.PlotAreaFillColor;
        chart.PlotAreaFillThemeColor = snapshot.PlotAreaFillThemeColor;
        chart.PlotAreaBorderColor = snapshot.PlotAreaBorderColor;
        chart.PlotAreaBorderThemeColor = snapshot.PlotAreaBorderThemeColor;
        chart.PlotAreaBorderThickness = snapshot.PlotAreaBorderThickness ?? 1;
        chart.LegendTextColor = snapshot.LegendTextColor;
        chart.LegendTextThemeColor = snapshot.LegendTextThemeColor;
        chart.LegendFillColor = snapshot.LegendFillColor;
        chart.LegendFillThemeColor = snapshot.LegendFillThemeColor;
        chart.LegendBorderColor = snapshot.LegendBorderColor;
        chart.LegendBorderThemeColor = snapshot.LegendBorderThemeColor;
        chart.LegendBorderThickness = snapshot.LegendBorderThickness ?? 0;
        chart.LegendFontSize = snapshot.LegendFontSize ?? 12;
        chart.LegendFontFamily = snapshot.LegendFontFamily;
        chart.LegendBold = snapshot.LegendBold;
        chart.LegendItalic = snapshot.LegendItalic;
        chart.LegendEntries = snapshot.LegendEntries?.ToList() ?? [];
        chart.DoughnutHoleSize = snapshot.DoughnutHoleSize ?? 0.55;
        chart.FirstSliceAngle = snapshot.FirstSliceAngle ?? 0;
        chart.ExplodedSliceIndex = snapshot.ExplodedSliceIndex ?? -1;
        chart.ExplodedSliceDistance = snapshot.ExplodedSliceDistance ?? 0.1;
        // R18-meta-1: restore the per-point exploded-slice collection too, so undo of an
        // explode/un-explode edit does not leave the (writer-authoritative) collection stale.
        chart.ExplodedSlices = snapshot.ExplodedSlices?.ToList() ?? [];
        chart.XAxisMinimum = snapshot.XAxisMinimum;
        chart.XAxisMaximum = snapshot.XAxisMaximum;
        chart.XAxisMajorUnit = snapshot.XAxisMajorUnit;
        chart.XAxisMinorUnit = snapshot.XAxisMinorUnit;
        chart.XAxisLogScale = snapshot.XAxisLogScale ?? false;
        chart.XAxisNumberFormat = snapshot.XAxisNumberFormat ?? ChartDataLabelNumberFormat.General;
        chart.XAxisNumberFormatCode = snapshot.XAxisNumberFormatCode;
        chart.XAxisNumberFormatSourceLinked = snapshot.XAxisNumberFormatSourceLinked;
        chart.ShowXAxisMajorGridlines = snapshot.ShowXAxisMajorGridlines ?? false;
        chart.ShowXAxisMinorGridlines = snapshot.ShowXAxisMinorGridlines ?? false;
        chart.XAxisIsDateAxis = snapshot.XAxisIsDateAxis ?? false;
        chart.XAxisMajorGridlineColor = snapshot.XAxisMajorGridlineColor;
        chart.XAxisMinorGridlineColor = snapshot.XAxisMinorGridlineColor;
        chart.XAxisGridlineThickness = snapshot.XAxisGridlineThickness ?? 1;
        chart.XAxisMajorTickStyle = snapshot.XAxisMajorTickStyle ?? ChartAxisTickStyle.Outside;
        chart.XAxisMinorTickStyle = snapshot.XAxisMinorTickStyle ?? ChartAxisTickStyle.None;
        chart.ShowXAxisLabels = snapshot.ShowXAxisLabels ?? true;
        chart.XAxisLabelTextColor = snapshot.XAxisLabelTextColor;
        chart.XAxisLabelTextThemeColor = snapshot.XAxisLabelTextThemeColor;
        chart.XAxisLabelFontSizeOverride = snapshot.XAxisLabelFontSize;
        chart.XAxisLabelAngle = snapshot.XAxisLabelAngle ?? 0;
        chart.XAxisLabelSkip = snapshot.XAxisLabelSkip ?? 0;
        chart.XAxisTickMarkSkip = snapshot.XAxisTickMarkSkip ?? 0;
        chart.XAxisLabelOffset = snapshot.XAxisLabelOffset ?? 100;
        chart.XAxisLabelAlignment = snapshot.XAxisLabelAlignment ?? ChartAxisLabelAlignment.Center;
        chart.XAxisLineSuppressed = snapshot.XAxisLineSuppressed ?? false;
        chart.XAxisLineColor = snapshot.XAxisLineColor;
        chart.XAxisLineThickness = snapshot.XAxisLineThickness ?? 1;
        chart.YAxisMinimum = snapshot.YAxisMinimum;
        chart.YAxisMaximum = snapshot.YAxisMaximum;
        chart.YAxisMajorUnit = snapshot.YAxisMajorUnit;
        chart.YAxisMinorUnit = snapshot.YAxisMinorUnit;
        chart.YAxisLogScale = snapshot.YAxisLogScale ?? false;
        chart.YAxisNumberFormat = snapshot.YAxisNumberFormat ?? ChartDataLabelNumberFormat.General;
        chart.YAxisNumberFormatCode = snapshot.YAxisNumberFormatCode;
        chart.YAxisNumberFormatSourceLinked = snapshot.YAxisNumberFormatSourceLinked;
        chart.ShowYAxisMajorGridlines = snapshot.ShowYAxisMajorGridlines ?? false;
        chart.ShowYAxisMinorGridlines = snapshot.ShowYAxisMinorGridlines ?? false;
        chart.YAxisMajorGridlineColor = snapshot.YAxisMajorGridlineColor;
        chart.YAxisMinorGridlineColor = snapshot.YAxisMinorGridlineColor;
        chart.YAxisGridlineThickness = snapshot.YAxisGridlineThickness ?? 1;
        chart.YAxisMajorTickStyle = snapshot.YAxisMajorTickStyle ?? ChartAxisTickStyle.Outside;
        chart.YAxisMinorTickStyle = snapshot.YAxisMinorTickStyle ?? ChartAxisTickStyle.None;
        chart.ShowYAxisLabels = snapshot.ShowYAxisLabels ?? true;
        chart.YAxisLabelTextColor = snapshot.YAxisLabelTextColor;
        chart.YAxisLabelTextThemeColor = snapshot.YAxisLabelTextThemeColor;
        chart.YAxisLabelFontSizeOverride = snapshot.YAxisLabelFontSize;
        chart.YAxisLabelAngle = snapshot.YAxisLabelAngle ?? 0;
        chart.YAxisLineSuppressed = snapshot.YAxisLineSuppressed ?? false;
        chart.YAxisLineColor = snapshot.YAxisLineColor;
        chart.YAxisLineThickness = snapshot.YAxisLineThickness ?? 1;
        chart.SecondaryAxisMinimum = snapshot.SecondaryAxisMinimum;
        chart.SecondaryAxisMaximum = snapshot.SecondaryAxisMaximum;
        chart.SecondaryAxisMajorUnit = snapshot.SecondaryAxisMajorUnit;
        chart.SecondaryAxisMinorUnit = snapshot.SecondaryAxisMinorUnit;
        chart.SecondaryAxisLogScale = snapshot.SecondaryAxisLogScale;
        chart.SecondaryAxisNumberFormat = snapshot.SecondaryAxisNumberFormat ?? ChartDataLabelNumberFormat.General;
        chart.SecondaryAxisNumberFormatCode = snapshot.SecondaryAxisNumberFormatCode;
        chart.SecondaryAxisNumberFormatSourceLinked = snapshot.SecondaryAxisNumberFormatSourceLinked;
        chart.LegendPosition = snapshot.LegendPosition ?? ChartLegendPosition.Right;
        // io-chart-legend-6-3 (round 67): restore the provenance flag captured in Capture() too, or
        // an undo would leave a freshly-explicit chart's legend position looking like it was never
        // touched (or vice versa), corrupting the writer's classic-default heuristic on the next save.
        chart.LegendPositionExplicit = snapshot.LegendPositionExplicit;
        chart.LegendOverlay = snapshot.LegendOverlay ?? false;
        chart.ShowLegend = snapshot.ShowLegend ?? true;
        chart.ShowDataLabels = snapshot.ShowDataLabels ?? false;
        chart.DataLabelPosition = snapshot.DataLabelPosition ?? ChartDataLabelPosition.BestFit;
        chart.ShowDataLabelValue = snapshot.ShowDataLabelValue ?? true;
        chart.ShowDataLabelLegendKey = snapshot.ShowDataLabelLegendKey ?? false;
        chart.ShowDataLabelBubbleSize = snapshot.ShowDataLabelBubbleSize ?? false;
        chart.ShowDataLabelCategoryName = snapshot.ShowDataLabelCategoryName ?? false;
        chart.ShowDataLabelSeriesName = snapshot.ShowDataLabelSeriesName ?? false;
        chart.ShowDataLabelPercentage = snapshot.ShowDataLabelPercentage ?? false;
        chart.DataLabelSeparator = snapshot.DataLabelSeparator ?? ChartDataLabelSeparator.Comma;
        chart.DataLabelNumberFormat = snapshot.DataLabelNumberFormat ?? ChartDataLabelNumberFormat.General;
        chart.DataLabelNumberFormatCode = snapshot.DataLabelNumberFormatCode;
        chart.DataLabelNumberFormatSourceLinked = snapshot.DataLabelNumberFormatSourceLinked;
        chart.ShowDataLabelCallouts = snapshot.ShowDataLabelCallouts ?? false;
        chart.DataLabelFillColor = snapshot.DataLabelFillColor;
        chart.DataLabelFillThemeColor = snapshot.DataLabelFillThemeColor;
        chart.DataLabelBorderColor = snapshot.DataLabelBorderColor;
        chart.DataLabelBorderThemeColor = snapshot.DataLabelBorderThemeColor;
        chart.DataLabelTextColor = snapshot.DataLabelTextColor;
        chart.DataLabelTextThemeColor = snapshot.DataLabelTextThemeColor;
        chart.DataLabelBorderThickness = snapshot.DataLabelBorderThickness ?? 0;
        chart.DataLabelFontSize = snapshot.DataLabelFontSize ?? 11;
        chart.DataLabelAngle = snapshot.DataLabelAngle ?? 0;
        chart.DataLabelLeaderLineColor = snapshot.DataLabelLeaderLineColor;
        chart.DataLabelLeaderLineThemeColor = snapshot.DataLabelLeaderLineThemeColor;
        chart.DataLabelLeaderLineThickness = snapshot.DataLabelLeaderLineThickness ?? 1;
        chart.DataLabelLeaderLineDashStyle = snapshot.DataLabelLeaderLineDashStyle ?? ChartLineDashStyle.Solid;
        chart.ShowLinearTrendline = snapshot.ShowLinearTrendline ?? false;
        chart.SeriesTrendlines = snapshot.SeriesTrendlines?.ToList() ?? [];
        chart.AdditionalSeriesTrendlinesXml = snapshot.AdditionalSeriesTrendlinesXml?.ToList() ?? [];
        chart.SeriesErrorBars = snapshot.SeriesErrorBars?.ToList() ?? [];
        chart.AdditionalSeriesErrorBarsXml = snapshot.AdditionalSeriesErrorBarsXml?.ToList() ?? [];
        chart.TrendlineName = snapshot.TrendlineDetails?.Name;
        chart.TrendlineForward = snapshot.TrendlineDetails?.Forward;
        chart.TrendlineBackward = snapshot.TrendlineDetails?.Backward;
        chart.TrendlineIntercept = snapshot.TrendlineDetails?.Intercept;
        chart.TrendlineLabelNumberFormatCode = snapshot.TrendlineDetails?.LabelFormat?.Code;
        chart.TrendlineLabelNumberFormatSourceLinked = snapshot.TrendlineDetails?.LabelFormat?.SourceLinked;
        chart.TrendlineType = snapshot.TrendlineType ?? ChartTrendlineType.Linear;
        chart.TrendlinePeriod = snapshot.TrendlinePeriod ?? 2;
        chart.TrendlineOrder = snapshot.TrendlineOrder ?? 2;
        chart.ShowTrendlineEquation = snapshot.ShowTrendlineEquation ?? false;
        chart.ShowTrendlineRSquared = snapshot.ShowTrendlineRSquared ?? false;
        chart.TrendlineColor = snapshot.TrendlineColor;
        chart.TrendlineThemeColor = snapshot.TrendlineThemeColor;
        chart.TrendlineThickness = snapshot.TrendlineThickness ?? 1.5;
        chart.TrendlineDashStyle = snapshot.TrendlineDashStyle ?? ChartLineDashStyle.Dash;
        chart.ShowErrorBars = snapshot.ShowErrorBars ?? false;
        chart.ErrorBarPlusRangeFormula = snapshot.ErrorBarRanges?.PlusFormula;
        chart.ErrorBarMinusRangeFormula = snapshot.ErrorBarRanges?.MinusFormula;
        chart.ErrorBarPlusRangeCacheXml = snapshot.ErrorBarRanges?.PlusCacheXml;
        chart.ErrorBarMinusRangeCacheXml = snapshot.ErrorBarRanges?.MinusCacheXml;
        chart.ErrorBarKind = snapshot.ErrorBarKind ?? ChartErrorBarKind.StandardError;
        chart.ErrorBarDirection = snapshot.ErrorBarDirection ?? ChartErrorBarDirection.Both;
        chart.ErrorBarValue = snapshot.ErrorBarValue ?? 5;
        chart.ErrorBarEndCaps = snapshot.ErrorBarEndCaps ?? true;
        chart.ErrorBarColor = snapshot.ErrorBarColor;
        chart.ErrorBarThemeColor = snapshot.ErrorBarThemeColor;
        chart.ErrorBarThickness = snapshot.ErrorBarThickness ?? 1;
        chart.ErrorBarDashStyle = snapshot.ErrorBarDashStyle ?? ChartLineDashStyle.Solid;
        chart.DropLineColor = snapshot.DropLineColor;
        chart.DropLineThemeColor = snapshot.DropLineThemeColor;
        chart.DropLineThickness = snapshot.DropLineThickness ?? 1;
        chart.DropLineDashStyle = snapshot.DropLineDashStyle ?? ChartLineDashStyle.Solid;
        chart.HighLowLineColor = snapshot.HighLowLineColor;
        chart.HighLowLineThemeColor = snapshot.HighLowLineThemeColor;
        chart.HighLowLineThickness = snapshot.HighLowLineThickness ?? 1;
        chart.HighLowLineDashStyle = snapshot.HighLowLineDashStyle ?? ChartLineDashStyle.Solid;
        chart.UpDownBarGapWidth = snapshot.UpDownBarGapWidth;
        chart.UpBarFillColor = snapshot.UpBarFillColor;
        chart.UpBarFillThemeColor = snapshot.UpBarFillThemeColor;
        chart.UpBarBorderColor = snapshot.UpBarBorderColor;
        chart.UpBarBorderThemeColor = snapshot.UpBarBorderThemeColor;
        chart.UpBarBorderThickness = snapshot.UpBarBorderThickness;
        chart.DownBarFillColor = snapshot.DownBarFillColor;
        chart.DownBarFillThemeColor = snapshot.DownBarFillThemeColor;
        chart.DownBarBorderColor = snapshot.DownBarBorderColor;
        chart.DownBarBorderThemeColor = snapshot.DownBarBorderThemeColor;
        chart.DownBarBorderThickness = snapshot.DownBarBorderThickness;
        chart.ShowSecondaryAxis = snapshot.ShowSecondaryAxis ?? false;
        chart.SecondaryAxisSeriesIndexes = snapshot.SecondaryAxisSeriesIndexes?.ToList() ?? [];
        chart.ComboLineSeriesIndexes = snapshot.ComboLineSeriesIndexes?.ToList() ?? [];
        chart.ComboScatterSeriesIndexes = snapshot.ComboScatterSeriesIndexes?.ToList() ?? [];
        chart.ComboAreaSeriesIndexes = snapshot.ComboAreaSeriesIndexes?.ToList() ?? [];
        chart.SeriesFormats = snapshot.SeriesFormats?.ToList() ?? [];
        chart.SurfaceBandFormats = snapshot.SurfaceBandFormats?
            .Select(band => new ChartSurfaceBandFormatModel(band.Index, ClampSurfaceFormat(band.Format)))
            .ToList() ?? [];
        chart.SeriesDataLabelFormats = snapshot.SeriesDataLabelFormats?.ToList() ?? [];
        chart.PointDataLabelFormats = snapshot.PointDataLabelFormats?.ToList() ?? [];
        chart.UseComboLineForSecondarySeries = snapshot.UseComboLineForSecondarySeries ?? false;
        chart.BarGapWidth = snapshot.BarGapWidth;
        chart.BarOverlap = snapshot.BarOverlap;
        chart.BubbleScale = snapshot.BubbleScale ?? 100;
        chart.ShowNegativeBubbles = snapshot.ShowNegativeBubbles ?? false;
        chart.BubbleSizeRepresents = snapshot.BubbleSizeRepresents ?? ChartBubbleSizeRepresents.Area;
    }

    private static double NormalizeAngle(double value)
    {
        var normalized = value % 360;
        return normalized < 0 ? normalized + 360 : normalized;
    }
}
