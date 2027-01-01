using System.Globalization;
using System.Xml.Linq;
using Free.Shared.Localization;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts.Selection;

/// <summary>How a row of the docked Format pane is edited.</summary>
public enum ChartFormatRowKind
{
    /// <summary>Free text (a title).</summary>
    Text,

    /// <summary>A number, entered as text; blank is ignored.</summary>
    Number,

    /// <summary>A checkbox.</summary>
    Toggle,

    /// <summary>One of <see cref="ChartFormatPaneRow.Choices"/>.</summary>
    Choice,

    /// <summary>A push button that performs an action when invoked.</summary>
    Button,
}

public sealed record ChartFormatPaneChoice(string Id, string LabelKey);

/// <summary>One editable option of the Format pane. <see cref="Value"/> is the current value as text ("true"/"false" for toggles).</summary>
public sealed record ChartFormatPaneRow(
    string Id,
    string LabelKey,
    ChartFormatRowKind Kind,
    string Value = "",
    IReadOnlyList<ChartFormatPaneChoice>? Choices = null);

/// <summary>What the docked Format pane shows for the selected chart element.</summary>
public sealed record ChartFormatPaneModel(
    ChartElementRef Element,
    LocalizedTextDescriptor ElementName,
    IReadOnlyList<ChartFormatPaneRow> Rows,
    ChartElementFormatTarget MoreOptionsTarget);

/// <summary>
/// The shared model behind Excel's docked "Format Chart Area / Title / Legend / Axis / Series..." task
/// pane. <see cref="Build"/> lists the options of the selected element; <see cref="Plan"/> turns one
/// edit into a <see cref="ChartLayoutOptions"/> the host executes through <see cref="SetChartLayoutCommand"/>
/// (the same command the existing dialogs use, so each edit is one undo step). The pane's
/// "More Options" button opens the existing full dialog for anything not listed here.
/// </summary>
public static class ChartFormatPanePlanner
{
    public const string TitleResourceKey = "ChartFormatPane_Title";
    public const string MoreOptionsResourceKey = "ChartFormatPane_MoreOptions";
    public const string CloseResourceKey = "ChartFormatPane_Close";

    public const string RowText = "text";
    public const string RowFontSize = "fontSize";
    public const string RowTitleBold = "titleBold";
    public const string RowTitleColor = "titleColor";
    public const string RowResetPosition = "resetPosition";
    public const string RowShowLegend = "showLegend";
    public const string RowLegendPosition = "legendPosition";
    public const string RowLegendOverlay = "legendOverlay";
    public const string RowLegendTextBold = "legendTextBold";
    public const string RowLegendTextItalic = "legendTextItalic";
    public const string RowLegendFontFamily = "legendFontFamily";
    public const string RowLegendTextColor = "legendTextColor";
    public const string RowShowDataLabels = "showDataLabels";
    public const string RowShowValue = "showValue";
    public const string RowShowCategory = "showCategory";
    public const string RowShowSeries = "showSeries";
    public const string RowShowPercentage = "showPercentage";
    public const string RowLabelPosition = "labelPosition";
    public const string RowShowLabels = "showLabels";
    public const string RowLabelFontSize = "labelFontSize";
    public const string RowAxisLabelTextColor = "axisLabelTextColor";
    public const string RowLabelAngle = "labelAngle";
    public const string RowAxisLabelPosition = "axisLabelPosition";
    public const string RowMajorTickStyle = "majorTickStyle";
    public const string RowMinorTickStyle = "minorTickStyle";
    public const string RowMinorUnit = "minorUnit";
    public const string RowCategoryLabelAlignment = "categoryLabelAlignment";
    public const string RowCategoryLabelOffset = "categoryLabelOffset";
    public const string RowCategoryLabelInterval = "categoryLabelInterval";
    public const string RowCategoryTickInterval = "categoryTickInterval";
    public const string RowGridlines = "gridlines";
    public const string RowMinorGridlines = "minorGridlines";
    public const string RowMajorGridlineColor = "majorGridlineColor";
    public const string RowMinorGridlineColor = "minorGridlineColor";
    public const string RowAxisLineColor = "axisLineColor";
    public const string RowAxisLineWidth = "axisLineWidth";
    public const string RowGridlineWidth = "gridlineWidth";
    public const string RowMinimum = "minimum";
    public const string RowMaximum = "maximum";
    public const string RowMajorUnit = "majorUnit";
    public const string RowLogScale = "logScale";
    public const string RowResetBounds = "resetBounds";
    public const string RowAxisCrosses = "axisCrosses";
    public const string RowAxisCrossesAt = "axisCrossesAt";
    public const string RowAxisReverseOrder = "axisReverseOrder";
    public const string RowDisplayUnit = "displayUnit";
    public const string RowCustomDisplayUnit = "customDisplayUnit";
    public const string RowShowDisplayUnitLabel = "showDisplayUnitLabel";
    public const string RowBorderThickness = "borderThickness";
    public const string RowShowTrendline = "showTrendline";
    public const string RowTrendlineEquation = "trendlineEquation";
    public const string RowTrendlineRSquared = "trendlineRSquared";
    public const string RowTrendlineType = "trendlineType";
    public const string RowTrendlinePeriod = "trendlinePeriod";
    public const string RowTrendlineOrder = "trendlineOrder";
    public const string RowTrendlineColor = "trendlineColor";
    public const string RowTrendlineWidth = "trendlineWidth";
    public const string RowTrendlineDash = "trendlineDash";
    public const string RowShowErrorBars = "showErrorBars";
    public const string RowErrorBarCaps = "errorBarCaps";
    public const string RowSeriesFillColor = "seriesFillColor";
    public const string RowSeriesLineColor = "seriesLineColor";
    public const string RowSeriesFillTransparency = "seriesFillTransparency";
    public const string RowSeriesLineTransparency = "seriesLineTransparency";
    public const string RowSeriesLineWidth = "seriesLineWidth";
    public const string RowSeriesDashStyle = "seriesDashStyle";
    public const string RowSeriesMarkerStyle = "seriesMarkerStyle";
    public const string RowSeriesMarkerSize = "seriesMarkerSize";
    public const string RowThreeDRotationX = "threeDRotationX";
    public const string RowThreeDHeightPercent = "threeDHeightPercent";
    public const string RowThreeDRotationY = "threeDRotationY";
    public const string RowThreeDDepthPercent = "threeDDepthPercent";
    public const string RowThreeDRightAngleAxes = "threeDRightAngleAxes";
    public const string RowThreeDPerspective = "threeDPerspective";
    public const string RowSurfaceBandFillColor = "surfaceBandFillColor";
    public const string RowSurfaceBandNoFill = "surfaceBandNoFill";
    public const string RowSurfaceBandBorderColor = "surfaceBandBorderColor";
    public const string RowSurfaceBandBorderWidth = "surfaceBandBorderWidth";

    /// <summary>The pane's content for <paramref name="element"/> of <paramref name="chart"/>.</summary>
    public static ChartFormatPaneModel Build(ChartModel chart, ChartElementRef element, string? seriesName = null,
        WorkbookTheme? theme = null)
    {
        ArgumentNullException.ThrowIfNull(chart);

        var rows = new List<ChartFormatPaneRow>();
        switch (element.Kind)
        {
            case ChartElementKind.ChartArea:
                rows.Add(Text(RowText, "ChartFormatPane_ChartTitleText", chart.Title));
                rows.Add(Toggle(RowShowLegend, "ChartFormatPane_ShowLegend", chart.ShowLegend));
                rows.Add(Toggle(RowShowDataLabels, "ChartFormatPane_ShowDataLabels", chart.ShowDataLabels));
                if (chart.Type == ChartType.ThreeDSurface)
                    AddThreeDSurfaceRows(rows, chart);
                else if (chart.Type is ChartType.ThreeDColumn or ChartType.ThreeDBar or ChartType.ThreeDLine or ChartType.ThreeDArea)
                {
                    rows.Add(Number(RowThreeDRotationX, "ChartFormatPane_3DRotationX", chart.ThreeDView?.RotationX ?? 15));
                    rows.Add(Number(RowThreeDRotationY, "ChartFormatPane_3DRotationY", chart.ThreeDView?.RotationY ?? 20));
                    rows.Add(Number(RowThreeDDepthPercent, "ChartFormatPane_3DDepthPercent", chart.ThreeDView?.DepthPercent ?? 100));
                }
                else if (chart.Type == ChartType.ThreeDPie)
                {
                    rows.Add(Number(RowThreeDRotationX, "ChartFormatPane_3DRotationX",
                        chart.ThreeDView?.RotationX ?? 30));
                    rows.Add(Number(RowThreeDRotationY, "ChartFormatPane_3DRotationY",
                        chart.ResolveFirstSliceAngle()));
                }
                break;
            case ChartElementKind.PlotArea:
                rows.Add(Number(RowBorderThickness, "ChartFormatPane_BorderThickness", chart.PlotAreaBorderThickness));
                rows.Add(Button(RowResetPosition, "ChartFormatPane_ResetPosition"));
                break;
            case ChartElementKind.ChartTitle:
                rows.Add(Text(RowText, "ChartFormatPane_TitleText", chart.Title));
                rows.Add(Number(RowFontSize, "ChartFormatPane_FontSize", chart.ChartTitleFontSize));
                rows.Add(Toggle(RowTitleBold, "ChartFormatPane_TitleBold", chart.ChartTitleBold != false));
                var titleColor = theme is not null ? chart.ResolveChartTitleTextColor(theme) : chart.ChartTitleTextColor;
                rows.Add(Text(RowTitleColor, "ChartFormatPane_TitleTextColor", FormatHex(titleColor)));
                rows.Add(Button(RowResetPosition, "ChartFormatPane_ResetPosition"));
                break;
            case ChartElementKind.LegendEntry:
            {
                var entry = GetLegendEntry(chart, element);
                rows.Add(Number(RowFontSize, "ChartFormatPane_FontSize", ChartLegendTextStyle.FontSize(chart, entry)));
                rows.Add(Text(RowLegendFontFamily, "ChartFormatPane_LegendFontFamily", entry?.TextFontFamily));
                rows.Add(Toggle(RowLegendTextBold, "ChartFormatPane_LegendTextBold", ChartLegendTextStyle.Bold(chart, entry)));
                rows.Add(Toggle(RowLegendTextItalic, "ChartFormatPane_LegendTextItalic", ChartLegendTextStyle.Italic(chart, entry)));
                var color = theme is not null ? entry?.TextThemeColor?.Resolve(theme) ?? entry?.TextColor : entry?.TextColor;
                rows.Add(Text(RowLegendTextColor, "ChartFormatPane_LegendTextColor", FormatHex(color)));
                break;
            }
            case ChartElementKind.Legend:
                rows.Add(Toggle(RowShowLegend, "ChartFormatPane_ShowLegend", chart.ShowLegend));
                rows.Add(new ChartFormatPaneRow(
                    RowLegendPosition,
                    "ChartFormatPane_LegendPosition",
                    ChartFormatRowKind.Choice,
                    (chart.LegendPosition == ChartLegendPosition.None ? ChartLegendPosition.Right : chart.LegendPosition).ToString(),
                    LegendChoices));
                rows.Add(Toggle(RowLegendOverlay, "ChartFormatPane_LegendOverlay", chart.LegendOverlay));
                rows.Add(Number(RowFontSize, "ChartFormatPane_FontSize", chart.LegendFontSize));
                rows.Add(Text(RowLegendFontFamily, "ChartFormatPane_LegendFontFamily", chart.LegendFontFamily));
                rows.Add(Toggle(RowLegendTextBold, "ChartFormatPane_LegendTextBold", chart.LegendBold ?? false));
                rows.Add(Toggle(RowLegendTextItalic, "ChartFormatPane_LegendTextItalic", chart.LegendItalic ?? false));
                var legendColor = theme is not null ? chart.ResolveLegendTextColor(theme) : chart.LegendTextColor;
                rows.Add(Text(RowLegendTextColor, "ChartFormatPane_LegendTextColor", FormatHex(legendColor)));
                rows.Add(Button(RowResetPosition, "ChartFormatPane_ResetPosition"));
                break;
            case ChartElementKind.CategoryAxisTitle:
            case ChartElementKind.ValueAxisTitle:
                rows.Add(Text(
                    RowText,
                    "ChartFormatPane_AxisTitleText",
                    ChartElementCommandPlanner.IsHorizontalAxis(chart, element.Kind) ? chart.XAxisTitle : chart.YAxisTitle));
                var horizontalTitle = ChartElementCommandPlanner.IsHorizontalAxis(chart, element.Kind);
                rows.Add(Number(RowFontSize, "ChartFormatPane_FontSize", ChartAxisTitleStyle.FontSize(chart, horizontalTitle)));
                rows.Add(Text(RowTitleColor, "ChartFormatPane_TitleTextColor", FormatHex(AxisTitleColor(chart, theme, horizontalTitle, false))));
                rows.Add(Button(RowResetPosition, "ChartFormatPane_ResetPosition"));
                break;
            case ChartElementKind.SecondaryAxisTitle:
                rows.Add(Text(RowText, "ChartFormatPane_AxisTitleText", chart.SecondaryAxisTitle));
                rows.Add(Number(RowFontSize, "ChartFormatPane_FontSize",
                    ChartAxisTitleStyle.FontSize(chart, horizontal: false, secondary: true)));
                rows.Add(Text(RowTitleColor, "ChartFormatPane_TitleTextColor", FormatHex(AxisTitleColor(chart, theme, false, true))));
                rows.Add(Button(RowResetPosition, "ChartFormatPane_ResetPosition"));
                break;
            case ChartElementKind.CategoryAxis:
            case ChartElementKind.ValueAxis:
            case ChartElementKind.CategoryGridlines:
            case ChartElementKind.ValueGridlines:
            case ChartElementKind.CategoryMinorGridlines:
            case ChartElementKind.ValueMinorGridlines:
                AddAxisRows(rows, chart, element, theme);
                break;
            case ChartElementKind.SecondaryValueAxis:
                AddSecondaryAxisRows(rows, chart, theme);
                break;
            case ChartElementKind.DataLabels:
                if (IsValidDataPoint(chart, element))
                    AddPointDataLabelRows(rows, chart, element);
                else if (IsValidLabelSeries(chart, element.SeriesIndex))
                    AddSeriesDataLabelRows(rows, chart, element.SeriesIndex);
                else
                    AddDataLabelRows(rows, chart);
                break;
            case ChartElementKind.DataPoint when IsValidDataPoint(chart, element):
                rows.AddRange(ChartPointFormatPanePlanner.Build(chart, element.SeriesIndex, element.PointIndex,
                    theme ?? WorkbookTheme.Office));
                break;
            case ChartElementKind.Series:
                AddSeriesRows(rows, chart, element);
                break;
            case ChartElementKind.SurfaceBand:
                AddSurfaceBandRows(rows, chart, element);
                break;
            case ChartElementKind.Trendline:
            {
                // Per-series: show the selected series' own trendline settings (the chart-wide ones when the
                // element carries no series).
                var trend = element.SeriesIndex >= 0 ? chart.ResolveTrendline(element.SeriesIndex) : null;
                var source = trend ?? chart;
                var additional = element.TrendlineIndex > 0
                    ? ChartTrendlinePlanner.ReadAdditional(chart, element.SeriesIndex, element.TrendlineIndex) : null;
                rows.Add(Toggle(RowShowTrendline, "ChartFormatPane_ShowTrendline",
                    element.TrendlineIndex > 0 ? additional is not null :
                    element.SeriesIndex >= 0 ? trend is not null : chart.ShowLinearTrendline));
                rows.Add(Toggle(RowTrendlineEquation, "ChartFormatPane_TrendlineEquation", additional?.ShowEquation ?? source.ShowTrendlineEquation));
                rows.Add(Toggle(RowTrendlineRSquared, "ChartFormatPane_TrendlineRSquared", additional?.ShowRSquared ?? source.ShowTrendlineRSquared));
                var input = additional ?? ChartTrendlinePlanner.Read(chart, element.SeriesIndex);
                rows.Add(new(RowTrendlineType, "ChartFormatPane_TrendlineType", ChartFormatRowKind.Choice, input.Type.ToString(),
                    ChartTrendlinePlanner.GetTypeChoices().Select(c => new ChartFormatPaneChoice(c.Type.ToString(),
                        "ChartTrendlineType_" + c.Type)).ToArray()));
                if (input.Type == ChartTrendlineType.MovingAverage)
                    rows.Add(Number(RowTrendlinePeriod, "ChartFormatPane_TrendlinePeriod", input.Period));
                if (input.Type == ChartTrendlineType.Polynomial)
                    rows.Add(Number(RowTrendlineOrder, "ChartFormatPane_TrendlineOrder", input.Order));
                var colorTheme = theme ?? WorkbookTheme.Office;
                var color = element.TrendlineIndex > 0
                    ? ChartTrendlinePlanner.ReadAdditionalColor(chart, element.SeriesIndex, element.TrendlineIndex, colorTheme)
                    : source.ResolveTrendlineColor(colorTheme);
                rows.Add(Text(RowTrendlineColor, "ChartFormatPane_SeriesLineColor", FormatHex(color)));
                rows.Add(Number(RowTrendlineWidth, "ChartFormatPane_SeriesLineWidth", input.Thickness));
                rows.Add(new(RowTrendlineDash, "ChartFormatPane_SeriesDashStyle", ChartFormatRowKind.Choice,
                    (input.DashStyle ?? ChartLineDashStyle.Dash).ToString(), DashChoices.Where(c => c.Id.Length > 0).ToArray()));
                break;
            }
            case ChartElementKind.ErrorBars:
            {
                var bars = element.SeriesIndex >= 0 ? chart.ResolveErrorBars(element.SeriesIndex) : null;
                var source = bars ?? chart;
                rows.Add(Toggle(RowShowErrorBars, "ChartFormatPane_ShowErrorBars",
                    element.SeriesIndex >= 0 ? bars is not null : chart.ShowErrorBars));
                rows.Add(Toggle(RowErrorBarCaps, "ChartFormatPane_ErrorBarCaps", source.ErrorBarEndCaps));
                break;
            }
        }

        return new ChartFormatPaneModel(
            element,
            ChartElementCommandPlanner.Describe(element, seriesName),
            rows,
            ChartElementCommandPlanner.GetFormatTarget(chart, element));
    }

    /// <summary>
    /// Turns the edit of row <paramref name="rowId"/> to <paramref name="value"/> into the layout change
    /// that applies it, or null when the value is unusable or nothing would change.
    /// </summary>
    public static ChartLayoutOptions? Plan(ChartModel chart, ChartElementRef element, string rowId, string value)
    {
        ArgumentNullException.ThrowIfNull(chart);
        value ??= string.Empty;
        var on = string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        var horizontal = ChartElementCommandPlanner.IsHorizontalAxis(chart, element.Kind);

        if (element.Kind == ChartElementKind.DataPoint)
            return null; // Point appearance is edited through ChartPointFormatPanePlanner, not layout options.
        if (element.Kind == ChartElementKind.LegendEntry)
            return PlanLegendEntry(chart, element, rowId, value.Trim(), on);
        if (element.Kind == ChartElementKind.Trendline && rowId is RowTrendlineType or RowTrendlinePeriod or
            RowTrendlineOrder or RowTrendlineColor or RowTrendlineWidth or RowTrendlineDash)
            return PlanTrendlineFormat(chart, element, rowId, value.Trim());
        if (element.Kind == ChartElementKind.DataLabels && IsValidDataPoint(chart, element))
            return PlanPointDataLabel(chart, element, rowId, value);
        if (element.Kind == ChartElementKind.DataLabels && IsValidLabelSeries(chart, element.SeriesIndex))
            return PlanSeriesDataLabel(chart, element.SeriesIndex, rowId, value);

        switch (rowId)
        {
            case RowText:
                return element.Kind switch
                {
                    ChartElementKind.ChartTitle or ChartElementKind.ChartArea => new ChartLayoutOptions(Title: value),
                    ChartElementKind.SecondaryAxisTitle => new ChartLayoutOptions { SecondaryAxisTitle = value },
                    ChartElementKind.CategoryAxisTitle or ChartElementKind.ValueAxisTitle =>
                        horizontal ? new ChartLayoutOptions(XAxisTitle: value) : new ChartLayoutOptions(YAxisTitle: value),
                    _ => null,
                };
            case RowFontSize:
                if (!TryNumber(value, 6, 72, out var size))
                    return null;
                return element.Kind switch
                {
                    ChartElementKind.ChartTitle => new ChartLayoutOptions(ChartTitleFontSize: size),
                    ChartElementKind.Legend or ChartElementKind.LegendEntry => new ChartLayoutOptions(LegendFontSize: size),
                    ChartElementKind.CategoryAxisTitle or ChartElementKind.ValueAxisTitle or ChartElementKind.SecondaryAxisTitle =>
                        new ChartLayoutOptions { AxisTitleFormatEdit = new(horizontal, element.Kind == ChartElementKind.SecondaryAxisTitle, FontSize: size) },
                    _ => null,
                };
            case RowResetPosition:
                return element.Kind switch
                {
                    ChartElementKind.ChartTitle => new ChartLayoutOptions { ClearManualLayouts = ChartManualLayoutTargets.Title },
                    ChartElementKind.Legend or ChartElementKind.LegendEntry => new ChartLayoutOptions { ClearManualLayouts = ChartManualLayoutTargets.Legend },
                    ChartElementKind.PlotArea => new ChartLayoutOptions { ClearManualLayouts = ChartManualLayoutTargets.PlotArea },
                    ChartElementKind.SecondaryAxisTitle => new ChartLayoutOptions { ClearManualLayouts = ChartManualLayoutTargets.SecondaryAxisTitle },
                    ChartElementKind.CategoryAxisTitle or ChartElementKind.ValueAxisTitle => new ChartLayoutOptions
                    {
                        ClearManualLayouts = horizontal ? ChartManualLayoutTargets.XAxisTitle : ChartManualLayoutTargets.YAxisTitle,
                    },
                    _ => null,
                };
            case RowShowLegend:
                return new ChartLayoutOptions(ShowLegend: on);
            case RowTitleBold when element.Kind == ChartElementKind.ChartTitle:
                return new ChartLayoutOptions { ChartTitleBold = on };
            case RowTitleColor when element.Kind == ChartElementKind.ChartTitle:
            {
                CellColor? color = null;
                if (value.Length > 0 && !ColorInputParser.TryParseOptionalHexColor(value, out color))
                    return null;
                return new ChartLayoutOptions { ChartTitleTextColor = color, ClearChartTitleTextColor = color is null };
            }
            case RowTitleColor when element.Kind is ChartElementKind.CategoryAxisTitle or ChartElementKind.ValueAxisTitle or ChartElementKind.SecondaryAxisTitle:
            {
                CellColor? color = null;
                if (value.Length > 0 && !ColorInputParser.TryParseOptionalHexColor(value, out color))
                    return null;
                return new ChartLayoutOptions
                {
                    AxisTitleFormatEdit = new(horizontal, element.Kind == ChartElementKind.SecondaryAxisTitle, TextColor: color, EditColor: true)
                };
            }
            case RowLegendPosition:
                return Enum.TryParse<ChartLegendPosition>(value, out var position) && position != ChartLegendPosition.None
                    ? new ChartLayoutOptions(LegendPosition: position)
                    : null;
            case RowLegendOverlay:
                return new ChartLayoutOptions(LegendOverlay: on);
            case RowLegendFontFamily when element.Kind == ChartElementKind.Legend:
            {
                var family = value.Trim();
                return new ChartLayoutOptions { LegendFontFamily = family.Length == 0 ? null : family, ClearLegendFontFamily = family.Length == 0 };
            }
            case RowLegendTextBold when element.Kind == ChartElementKind.Legend:
                return new ChartLayoutOptions { LegendBold = on };
            case RowLegendTextItalic when element.Kind == ChartElementKind.Legend:
                return new ChartLayoutOptions { LegendItalic = on };
            case RowLegendTextColor when element.Kind == ChartElementKind.Legend:
            {
                CellColor? color = null;
                if (value.Length > 0 && !ColorInputParser.TryParseOptionalHexColor(value, out color))
                    return null;
                return new ChartLayoutOptions { LegendTextColor = color, ClearLegendTextColor = color is null };
            }
            case RowShowDataLabels:
                return new ChartLayoutOptions(ShowDataLabels: on);
            case RowShowValue:
                return new ChartLayoutOptions(ShowDataLabelValue: on);
            case RowShowCategory:
                return new ChartLayoutOptions(ShowDataLabelCategoryName: on);
            case RowShowSeries:
                return new ChartLayoutOptions(ShowDataLabelSeriesName: on);
            case RowShowPercentage:
                return new ChartLayoutOptions(ShowDataLabelPercentage: on);
            case RowLabelPosition:
                return Enum.TryParse<ChartDataLabelPosition>(value, out var labelPosition)
                    ? new ChartLayoutOptions(DataLabelPosition: labelPosition)
                    : null;
            case RowBorderThickness:
                return TryNumber(value, 0, 10, out var thickness) ? new ChartLayoutOptions(PlotAreaBorderThickness: thickness) : null;
            case RowThreeDRotationX:
                return TryInteger(value, -90, 90, out var rotationX) ? new ChartLayoutOptions { ThreeDRotationX = rotationX } : null;
            case RowThreeDHeightPercent:
                return TryInteger(value, 5, 500, out var heightPercent) ? new ChartLayoutOptions { ThreeDHeightPercent = heightPercent } : null;
            case RowThreeDRotationY:
                return TryInteger(value, 0, chart.Type == ChartType.ThreeDBar ? 44 : 360, out var rotationY) ? new ChartLayoutOptions { ThreeDRotationY = rotationY } : null;
            case RowThreeDDepthPercent:
                return TryInteger(value, 20, 2000, out var depthPercent) ? new ChartLayoutOptions { ThreeDDepthPercent = depthPercent } : null;
            case RowThreeDRightAngleAxes:
                return new ChartLayoutOptions { ThreeDRightAngleAxes = on };
            case RowThreeDPerspective:
                return TryInteger(value, 0, 240, out var perspective) ? new ChartLayoutOptions { ThreeDPerspective = perspective } : null;
            case RowShowLabels:
                if (element.Kind == ChartElementKind.SecondaryValueAxis)
                    return new ChartLayoutOptions { SecondaryAxisShowLabels = on };
                return horizontal ? new ChartLayoutOptions(ShowXAxisLabels: on) : new ChartLayoutOptions(ShowYAxisLabels: on);
            case RowCategoryLabelAlignment:
                return Enum.TryParse<ChartAxisLabelAlignment>(value, out var alignment) && Enum.IsDefined(alignment) && value == alignment.ToString()
                    ? new ChartLayoutOptions { XAxisLabelAlignment = alignment } : null;
            case RowCategoryLabelInterval:
                return TryInteger(value, 0, int.MaxValue, out var labelInterval) ? new ChartLayoutOptions(XAxisLabelSkip: labelInterval) : null;
            case RowCategoryTickInterval:
                return TryInteger(value, 0, int.MaxValue, out var tickInterval) ? new ChartLayoutOptions(XAxisTickMarkSkip: tickInterval) : null;
            case RowCategoryLabelOffset:
                return TryInteger(value, 0, 1000, out var offset) ? new ChartLayoutOptions(XAxisLabelOffset: offset) : null;
            case RowAxisLabelPosition:
                if (!Enum.TryParse<ChartAxisTickLabelPosition>(value, out var axisLabelPosition) ||
                    !Enum.IsDefined(axisLabelPosition) || value != axisLabelPosition.ToString())
                    return null;
                return element.Kind == ChartElementKind.SecondaryValueAxis
                    ? new ChartLayoutOptions { SecondaryAxisTickLabelPosition = axisLabelPosition }
                    : horizontal ? new ChartLayoutOptions { XAxisTickLabelPosition = axisLabelPosition }
                    : new ChartLayoutOptions { YAxisTickLabelPosition = axisLabelPosition };
            case RowLabelAngle:
                return TryNumber(value, ChartAxisPlanner.MinLabelAngle, ChartAxisPlanner.MaxLabelAngle, out var angle)
                    ? element.Kind == ChartElementKind.SecondaryValueAxis
                        ? new ChartLayoutOptions { SecondaryAxisLabelAngle = angle }
                        : horizontal ? new ChartLayoutOptions(XAxisLabelAngle: angle) : new ChartLayoutOptions(YAxisLabelAngle: angle)
                    : null;
            case RowMajorTickStyle:
            case RowMinorTickStyle:
                if (!Enum.TryParse<ChartAxisTickStyle>(value, out var tick) || !Enum.IsDefined(tick) || value != tick.ToString())
                    return null;
                if (element.Kind == ChartElementKind.SecondaryValueAxis)
                    return rowId == RowMajorTickStyle ? new ChartLayoutOptions { SecondaryAxisMajorTickStyle = tick }
                        : new ChartLayoutOptions { SecondaryAxisMinorTickStyle = tick };
                return horizontal
                    ? rowId == RowMajorTickStyle ? new ChartLayoutOptions(XAxisMajorTickStyle: tick) : new ChartLayoutOptions(XAxisMinorTickStyle: tick)
                    : rowId == RowMajorTickStyle ? new ChartLayoutOptions(YAxisMajorTickStyle: tick) : new ChartLayoutOptions(YAxisMinorTickStyle: tick);
            case RowMinorUnit:
                if (value.Length == 0)
                    return element.Kind == ChartElementKind.SecondaryValueAxis ? new ChartLayoutOptions { ClearSecondaryAxisMinorUnit = true }
                        : horizontal ? new ChartLayoutOptions { ClearXAxisMinorUnit = true } : new ChartLayoutOptions { ClearYAxisMinorUnit = true };
                return TryNumber(value, double.Epsilon, double.MaxValue, out var minorUnit)
                    ? element.Kind == ChartElementKind.SecondaryValueAxis ? new ChartLayoutOptions { SecondaryAxisMinorUnit = minorUnit }
                        : horizontal ? new ChartLayoutOptions(XAxisMinorUnit: minorUnit) : new ChartLayoutOptions(YAxisMinorUnit: minorUnit)
                    : null;
            case RowAxisLabelTextColor when element.Kind is ChartElementKind.CategoryAxis or ChartElementKind.ValueAxis or ChartElementKind.SecondaryValueAxis:
            {
                value = value.Trim();
                CellColor? color = null;
                if (value.Length > 0 && !ColorInputParser.TryParseOptionalHexColor(value, out color))
                    return null;
                if (element.Kind == ChartElementKind.SecondaryValueAxis)
                    return new ChartLayoutOptions { SecondaryAxisLabelTextColor = color, ClearSecondaryAxisLabelTextColor = color is null };
                return horizontal
                    ? new ChartLayoutOptions { XAxisLabelTextColor = color, ClearXAxisLabelTextColor = color is null }
                    : new ChartLayoutOptions { YAxisLabelTextColor = color, ClearYAxisLabelTextColor = color is null };
            }
            case RowLabelFontSize:
                return TryNumber(value, 6, 72, out var labelSize)
                    ? element.Kind == ChartElementKind.SecondaryValueAxis
                        ? new ChartLayoutOptions { SecondaryAxisLabelFontSize = labelSize }
                        : horizontal ? new ChartLayoutOptions(XAxisLabelFontSize: labelSize) : new ChartLayoutOptions(YAxisLabelFontSize: labelSize)
                    : null;
            case RowAxisLineColor:
            {
                CellColor? color = null;
                if (value.Length > 0 && !ColorInputParser.TryParseOptionalHexColor(value, out color))
                    return null;
                if (element.Kind == ChartElementKind.SecondaryValueAxis)
                    return new ChartLayoutOptions { SecondaryAxisLineColor = color, ClearSecondaryAxisLineColor = color is null };
                return horizontal
                    ? new ChartLayoutOptions { XAxisLineColor = color, ClearXAxisLineColor = color is null }
                    : new ChartLayoutOptions { YAxisLineColor = color, ClearYAxisLineColor = color is null };
            }
            case RowAxisLineWidth:
                if (!TryNumber(value, 0.5, 10, out var axisLineWidth))
                    return null;
                return element.Kind == ChartElementKind.SecondaryValueAxis
                    ? new ChartLayoutOptions { SecondaryAxisLineThickness = axisLineWidth }
                    : horizontal ? new ChartLayoutOptions { XAxisLineThickness = axisLineWidth }
                    : new ChartLayoutOptions { YAxisLineThickness = axisLineWidth };
            case RowGridlines:
                return horizontal ? new ChartLayoutOptions(ShowXAxisMajorGridlines: on) : new ChartLayoutOptions(ShowYAxisMajorGridlines: on);
            case RowMinorGridlines:
                return horizontal ? new ChartLayoutOptions(ShowXAxisMinorGridlines: on) : new ChartLayoutOptions(ShowYAxisMinorGridlines: on);
            case RowMajorGridlineColor:
            case RowMinorGridlineColor:
            {
                CellColor? color = null;
                if (value.Length > 0 && !ColorInputParser.TryParseOptionalHexColor(value, out color))
                    return null;
                var colors = horizontal
                    ? new ChartAxisGridlineColors(chart.XAxisMajorGridlineColor, chart.XAxisMinorGridlineColor)
                    : new ChartAxisGridlineColors(chart.YAxisMajorGridlineColor, chart.YAxisMinorGridlineColor);
                colors = rowId == RowMajorGridlineColor ? colors with { Major = color } : colors with { Minor = color };
                return horizontal ? new ChartLayoutOptions { XAxisGridlineColors = colors }
                    : new ChartLayoutOptions { YAxisGridlineColors = colors };
            }
            case RowGridlineWidth:
                return TryNumber(value, ChartAxisPlanner.MinGridlineThickness, ChartAxisPlanner.MaxGridlineThickness, out var gridlineWidth)
                    ? horizontal ? new ChartLayoutOptions(XAxisGridlineThickness: gridlineWidth)
                        : new ChartLayoutOptions(YAxisGridlineThickness: gridlineWidth)
                    : null;
            case RowMinimum:
                return TryNumber(value, double.MinValue, double.MaxValue, out var min)
                    ? element.Kind == ChartElementKind.SecondaryValueAxis
                        ? new ChartLayoutOptions { SecondaryAxisMinimum = min }
                        : horizontal ? new ChartLayoutOptions(XAxisMinimum: min) : new ChartLayoutOptions(YAxisMinimum: min)
                    : null;
            case RowMaximum:
                return TryNumber(value, double.MinValue, double.MaxValue, out var max)
                    ? element.Kind == ChartElementKind.SecondaryValueAxis
                        ? new ChartLayoutOptions { SecondaryAxisMaximum = max }
                        : horizontal ? new ChartLayoutOptions(XAxisMaximum: max) : new ChartLayoutOptions(YAxisMaximum: max)
                    : null;
            case RowMajorUnit:
                return TryNumber(value, double.Epsilon, double.MaxValue, out var unit)
                    ? element.Kind == ChartElementKind.SecondaryValueAxis
                        ? new ChartLayoutOptions { SecondaryAxisMajorUnit = unit }
                        : horizontal ? new ChartLayoutOptions(XAxisMajorUnit: unit) : new ChartLayoutOptions(YAxisMajorUnit: unit)
                    : null;
            case RowLogScale:
                return element.Kind == ChartElementKind.SecondaryValueAxis
                    ? new ChartLayoutOptions { SecondaryAxisLogScale = on }
                    : horizontal ? new ChartLayoutOptions(XAxisLogScale: on) : new ChartLayoutOptions(YAxisLogScale: on);
            case RowAxisCrosses:
            case RowAxisCrossesAt:
            case RowAxisReverseOrder:
            {
                if (element.Kind is not (ChartElementKind.CategoryAxis or ChartElementKind.ValueAxis or
                    ChartElementKind.SecondaryValueAxis or ChartElementKind.CategoryGridlines or ChartElementKind.ValueGridlines or
                    ChartElementKind.CategoryMinorGridlines or ChartElementKind.ValueMinorGridlines))
                    return null;
                var secondary = element.Kind == ChartElementKind.SecondaryValueAxis;
                var current = ChartAxisPositionSettings.Read(chart, horizontal, secondary);
                ChartAxisPositionSettings next;
                if (rowId == RowAxisCrosses)
                {
                    if (!Enum.TryParse<ChartAxisCrosses>(value, out var crosses) || !Enum.IsDefined(crosses) || value != crosses.ToString())
                        return null;
                    next = current with
                    {
                        Crosses = crosses,
                        CrossesAt = crosses == ChartAxisCrosses.Custom
                            ? current.CrossesAt ?? (secondary ? chart.YAxisCrossesAt : null) ??
                              ((element.Kind is ChartElementKind.CategoryAxis or ChartElementKind.CategoryGridlines or ChartElementKind.CategoryMinorGridlines) && !chart.XAxisIsDateAxis ? 1 : 0)
                            : null,
                    };
                }
                else if (rowId == RowAxisCrossesAt)
                {
                    if (!TryNumber(value, double.MinValue, double.MaxValue, out var crossing))
                        return null;
                    next = current with { Crosses = ChartAxisCrosses.Custom, CrossesAt = crossing };
                }
                else
                    next = current with { ReverseOrder = on };

                return secondary ? new ChartLayoutOptions { SecondaryAxisPosition = next }
                    : horizontal ? new ChartLayoutOptions { XAxisPosition = next }
                    : new ChartLayoutOptions { YAxisPosition = next };
            }
            case RowDisplayUnit:
            case RowCustomDisplayUnit:
            case RowShowDisplayUnitLabel:
            {
                if (element.Kind is not (ChartElementKind.CategoryAxis or ChartElementKind.ValueAxis or
                    ChartElementKind.SecondaryValueAxis or ChartElementKind.CategoryGridlines or ChartElementKind.ValueGridlines or
                    ChartElementKind.CategoryMinorGridlines or ChartElementKind.ValueMinorGridlines))
                    return null;
                var secondary = element.Kind == ChartElementKind.SecondaryValueAxis;
                var current = ChartAxisDisplayUnitSettings.Read(chart, horizontal, secondary);
                ChartAxisDisplayUnitSettings next;
                if (rowId == RowDisplayUnit)
                {
                    if (value == "Auto")
                        next = new(null, null, false);
                    else if (value == "Custom")
                        next = current with { Unit = null, CustomUnit = current.CustomUnit ?? 1000 };
                    else if (Enum.TryParse<ChartAxisDisplayUnit>(value, out var displayUnit) &&
                             Enum.IsDefined(displayUnit) && value == displayUnit.ToString())
                        next = current with { Unit = displayUnit, CustomUnit = null };
                    else
                        return null;
                }
                else if (rowId == RowCustomDisplayUnit)
                {
                    if (!TryNumber(value, double.Epsilon, double.MaxValue, out var custom))
                        return null;
                    next = current with { Unit = null, CustomUnit = custom };
                }
                else
                    next = current with { ShowLabel = on };

                return secondary ? new ChartLayoutOptions { SecondaryAxisDisplayUnits = next }
                    : horizontal ? new ChartLayoutOptions { XAxisDisplayUnits = next }
                    : new ChartLayoutOptions { YAxisDisplayUnits = next };
            }
            case RowResetBounds:
                return element.Kind == ChartElementKind.SecondaryValueAxis
                    ? new ChartLayoutOptions { ClearSecondaryAxisBounds = true }
                    : horizontal ? new ChartLayoutOptions(ClearXAxisBounds: true) : new ChartLayoutOptions(ClearYAxisBounds: true);
            case RowShowTrendline when element.Kind == ChartElementKind.Trendline && element.TrendlineIndex > 0:
            case RowTrendlineEquation when element.Kind == ChartElementKind.Trendline && element.TrendlineIndex > 0:
            case RowTrendlineRSquared when element.Kind == ChartElementKind.Trendline && element.TrendlineIndex > 0:
            {
                if (ChartTrendlinePlanner.ReadAdditional(chart, element.SeriesIndex, element.TrendlineIndex) is not { } current)
                    return null;
                var updated = rowId switch
                {
                    RowShowTrendline => current with { ShowTrendline = on },
                    RowTrendlineEquation => current with { ShowEquation = on },
                    _ => current with { ShowRSquared = on }
                };
                return ChartTrendlinePlanner.PlanAdditional(chart, element.SeriesIndex, element.TrendlineIndex, updated);
            }
            case RowShowTrendline when !on && element.Kind == ChartElementKind.Trendline && element.SeriesIndex >= 0:
                return ChartTrendlinePlanner.PlanRemovePrimaryWithAdditional(chart, element.SeriesIndex) ??
                    new ChartLayoutOptions(ShowLinearTrendline: false) { TrendlineTargetSeriesIndex = element.SeriesIndex };
            case RowShowTrendline:
                return new ChartLayoutOptions(ShowLinearTrendline: on) { TrendlineTargetSeriesIndex = TargetSeries(element) };
            case RowTrendlineEquation:
                return new ChartLayoutOptions(ShowTrendlineEquation: on) { TrendlineTargetSeriesIndex = TargetSeries(element) };
            case RowTrendlineRSquared:
                return new ChartLayoutOptions(ShowTrendlineRSquared: on) { TrendlineTargetSeriesIndex = TargetSeries(element) };
            case RowSeriesFillColor:
            case RowSeriesLineColor:
            case RowSeriesFillTransparency:
            case RowSeriesLineTransparency:
            case RowSeriesLineWidth:
            case RowSeriesDashStyle:
            case RowSeriesMarkerStyle:
            case RowSeriesMarkerSize:
                return PlanSeriesFormat(chart, element, rowId, value);
            case RowSurfaceBandFillColor:
            case RowSurfaceBandNoFill:
            case RowSurfaceBandBorderColor:
            case RowSurfaceBandBorderWidth:
                return PlanSurfaceBandFormat(chart, element, rowId, value);
            case RowShowErrorBars:
                return new ChartLayoutOptions(ShowErrorBars: on) { ErrorBarTargetSeriesIndex = TargetSeries(element) };
            case RowErrorBarCaps:
                return new ChartLayoutOptions(ErrorBarEndCaps: on) { ErrorBarTargetSeriesIndex = TargetSeries(element) };
            default:
                return null;
        }
    }

    // Excel's Format Data Series pane: fill and line colour, line width, dash, marker and the
    // trendline / error-bar toggles of the series. Edits reuse the Format Series dialog's planner so one
    // pane edit and one dialog edit produce the same SeriesFormats change.
    private static CellColor? AxisTitleColor(ChartModel chart, WorkbookTheme? theme, bool horizontal, bool secondary)
    {
        if (theme is not null)
            return ChartAxisTitleStyle.Color(chart, theme, horizontal, secondary);
        return (secondary ? chart.SecondaryAxisTitleTextColor : horizontal ? chart.XAxisTitleTextColor : chart.YAxisTitleTextColor)
            ?? chart.AxisTitleTextColor;
    }

    private static void AddSurfaceBandRows(List<ChartFormatPaneRow> rows, ChartModel chart, ChartElementRef element)
    {
        if (element.BandIndex < 0)
            return;
        var format = chart.SurfaceBandFormats.FirstOrDefault(band => band.Index == element.BandIndex)?.Format;
        rows.Add(Text(RowSurfaceBandFillColor, "ChartFormatPane_SeriesFillColor", FormatHex(format?.FillColor)));
        rows.Add(Toggle(RowSurfaceBandNoFill, "ChartFormatPane_SurfaceBandNoFill", format?.NoFill == true));
        rows.Add(Text(RowSurfaceBandBorderColor, "ChartFormatPane_SurfaceBandBorderColor", FormatHex(format?.BorderColor)));
        rows.Add(Number(RowSurfaceBandBorderWidth, "ChartFormatPane_SurfaceBandBorderWidth", format?.BorderThickness));
    }

    private static void AddThreeDSurfaceRows(List<ChartFormatPaneRow> rows, ChartModel chart)
    {
        var view = chart.ThreeDView;
        rows.Add(Number(RowThreeDRotationX, "ChartFormatPane_3DRotationX", view?.RotationX ?? 15));
        rows.Add(Number(RowThreeDHeightPercent, "ChartFormatPane_3DHeightPercent", view?.HeightPercent ?? 100));
        rows.Add(Number(RowThreeDRotationY, "ChartFormatPane_3DRotationY", view?.RotationY ?? 20));
        rows.Add(Number(RowThreeDDepthPercent, "ChartFormatPane_3DDepthPercent", view?.DepthPercent ?? 100));
        rows.Add(Toggle(RowThreeDRightAngleAxes, "ChartFormatPane_3DRightAngleAxes", view?.RightAngleAxes ?? false));
        rows.Add(Number(RowThreeDPerspective, "ChartFormatPane_3DPerspective", view?.Perspective ?? 0));
    }

    private static ChartLayoutOptions? PlanSurfaceBandFormat(ChartModel chart, ChartElementRef element, string rowId, string value)
    {
        return TryPlanSurfaceBandEdits(chart, element, [(rowId, value)], out var options) ? options : null;
    }

    /// <summary>Stages multiple edits to one band without changing the chart. Null options mean no change.</summary>
    public static bool TryPlanSurfaceBandEdits(ChartModel chart, ChartElementRef element,
        IEnumerable<(string RowId, string Value)> edits, out ChartLayoutOptions? options)
    {
        options = null;
        if (element.Kind != ChartElementKind.SurfaceBand || element.BandIndex is < 0 or >= 48)
            return false;

        var original = chart.SurfaceBandFormats.FirstOrDefault(band => band.Index == element.BandIndex)?.Format;
        var format = new ChartSurfaceFormatModel
        {
            NoFill = original?.NoFill == true,
            FillColor = original?.FillColor,
            FillThemeColor = original?.FillThemeColor,
            BorderColor = original?.BorderColor,
            BorderThemeColor = original?.BorderThemeColor,
            BorderThickness = original?.BorderThickness,
        };

        foreach (var (rowId, rawValue) in edits)
        {
            var value = rawValue.Trim();
            switch (rowId)
            {
                case RowSurfaceBandFillColor:
                    CellColor? fill = null;
                    if (value.Length > 0 && !ColorInputParser.TryParseOptionalHexColor(value, out fill))
                        return false;
                    format.FillColor = fill;
                    format.FillThemeColor = null;
                    if (fill is not null)
                        format.NoFill = false;
                    break;
                case RowSurfaceBandNoFill:
                    format.NoFill = string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
                    if (format.NoFill)
                    {
                        format.FillColor = null;
                        format.FillThemeColor = null;
                    }
                    break;
                case RowSurfaceBandBorderColor:
                    CellColor? border = null;
                    if (value.Length > 0 && !ColorInputParser.TryParseOptionalHexColor(value, out border))
                        return false;
                    format.BorderColor = border;
                    format.BorderThemeColor = null;
                    break;
                case RowSurfaceBandBorderWidth:
                    if (value.Length == 0)
                        format.BorderThickness = null;
                    else if (TryNumber(value, 0, 10, out var width))
                        format.BorderThickness = width;
                    else
                        return false;
                    break;
                default:
                    return false;
            }

        }

        if (original is not null &&
            original.NoFill == format.NoFill &&
            original.FillColor == format.FillColor &&
            original.FillThemeColor == format.FillThemeColor &&
            original.BorderColor == format.BorderColor &&
            original.BorderThemeColor == format.BorderThemeColor &&
            original.BorderThickness == format.BorderThickness)
        {
            return true;
        }
        if (original is null && !format.NoFill && format.FillColor is null && format.FillThemeColor is null &&
            format.BorderColor is null && format.BorderThemeColor is null && format.BorderThickness is null)
        {
            return true;
        }

        var formats = chart.SurfaceBandFormats.Where(band => band.Index != element.BandIndex).ToList();
        if (format.NoFill || format.FillColor is not null || format.FillThemeColor is not null ||
            format.BorderColor is not null || format.BorderThemeColor is not null || format.BorderThickness is not null)
            formats.Add(new ChartSurfaceBandFormatModel(element.BandIndex, format));

        options = new ChartLayoutOptions { SurfaceBandFormats = formats.OrderBy(band => band.Index).ToArray() };
        return true;
    }

    private static void AddSeriesRows(List<ChartFormatPaneRow> rows, ChartModel chart, ChartElementRef element)
    {
        if (element.SeriesIndex < 0)
            return;

        var input = ChartSeriesFormatPlanner.Read(chart, element.SeriesIndex);
        var format = chart.SeriesFormats.FirstOrDefault(item => item.SeriesIndex == element.SeriesIndex);
        rows.Add(Text(RowSeriesFillColor, "ChartFormatPane_SeriesFillColor", FormatHex(input.FillColor)));
        rows.Add(Number(RowSeriesFillTransparency, "ChartFormatPane_SeriesFillTransparency", ToTransparency(format?.FillAlpha)));
        rows.Add(Text(RowSeriesLineColor, "ChartFormatPane_SeriesLineColor", FormatHex(input.StrokeColor)));
        rows.Add(Number(RowSeriesLineTransparency, "ChartFormatPane_SeriesLineTransparency", ToTransparency(format?.StrokeAlpha)));
        rows.Add(Number(RowSeriesLineWidth, "ChartFormatPane_SeriesLineWidth", input.StrokeThickness));
        rows.Add(new ChartFormatPaneRow(
            RowSeriesDashStyle,
            "ChartFormatPane_SeriesDashStyle",
            ChartFormatRowKind.Choice,
            input.DashStyle?.ToString() ?? string.Empty,
            DashChoices));
        if (ChartRenderPolicyPlanner.SupportsSeriesMarkers(chart, element.SeriesIndex))
        {
            rows.Add(new ChartFormatPaneRow(
                RowSeriesMarkerStyle,
                "ChartFormatPane_SeriesMarkerStyle",
                ChartFormatRowKind.Choice,
                input.MarkerStyle is { } marker && marker != ChartMarkerStyle.Auto ? marker.ToString() : string.Empty,
                MarkerChoices));
            rows.Add(Number(RowSeriesMarkerSize, "ChartFormatPane_SeriesMarkerSize", input.MarkerSize));
        }

        if (ChartTypeSupport.SupportsTrendlines(chart.Type))
            rows.Add(Toggle(RowShowTrendline, "ChartFormatPane_ShowTrendline", chart.ResolveTrendline(element.SeriesIndex) is not null));
        if (ChartTypeSupport.SupportsErrorBars(chart.Type))
            rows.Add(Toggle(RowShowErrorBars, "ChartFormatPane_ShowErrorBars", chart.ResolveErrorBars(element.SeriesIndex) is not null));
    }

    private static ChartLayoutOptions? PlanSeriesFormat(ChartModel chart, ChartElementRef element, string rowId, string value)
    {
        if (element.Kind != ChartElementKind.Series || element.SeriesIndex < 0)
            return null;

        var input = ChartSeriesFormatPlanner.Read(chart, element.SeriesIndex);
        value = value.Trim();
        if (rowId is RowSeriesFillTransparency or RowSeriesLineTransparency)
        {
            double? opacity = null;
            if (value.Length > 0)
            {
                if (!TryNumber(value, 0, 100, out var transparency))
                    return null;
                opacity = 1 - transparency / 100;
            }

            var formats = chart.SeriesFormats.ToList();
            var index = formats.FindIndex(item => item.SeriesIndex == element.SeriesIndex);
            var current = index >= 0 ? formats[index] : new ChartSeriesFormat(element.SeriesIndex);
            var updated = rowId == RowSeriesFillTransparency
                ? current with { FillAlpha = opacity }
                : current with { StrokeAlpha = opacity };
            if (rowId == RowSeriesFillTransparency && current.RawFillXml is { Length: > 0 } rawFill)
            {
                try
                {
                    var xml = XElement.Parse(rawFill);
                    xml.Descendants().Where(node => node.Name.NamespaceName == "http://schemas.openxmlformats.org/drawingml/2006/main" &&
                        node.Name.LocalName is "alpha" or "alphaMod" or "alphaOff").Remove();
                    updated = updated with { RawFillXml = xml.ToString(SaveOptions.DisableFormatting) };
                }
                catch (System.Xml.XmlException)
                {
                    return null;
                }
            }
            // DrawingML stores opacity on a color. Materialize the inherited color when
            // needed so an opacity-only edit survives XLSX export.
            if (opacity is not null && rowId == RowSeriesFillTransparency &&
                current.FillColor is null && current.FillThemeColor is null && !current.NoFill && current.RawFillXml is null)
                updated = updated with
                {
                    FillColor = current.StrokeColor,
                    FillThemeColor = current.StrokeThemeColor ??
                        (current.StrokeColor is null ? ChartStylePlanner.GetSeriesPaletteReference(element.SeriesIndex) : null)
                };
            if (opacity is not null && rowId == RowSeriesLineTransparency &&
                current.StrokeColor is null && current.StrokeThemeColor is null && !current.NoLine)
                updated = updated with
                {
                    StrokeColor = current.FillColor,
                    StrokeThemeColor = current.FillThemeColor ??
                        (current.FillColor is null ? ChartStylePlanner.GetSeriesPaletteReference(element.SeriesIndex) : null)
                };
            if (updated == current) return null;
            if (index >= 0) formats[index] = updated;
            else formats.Add(updated);
            return new ChartLayoutOptions(SeriesFormats: formats);
        }
        switch (rowId)
        {
            case RowSeriesFillColor:
                CellColor? fill = null;
                if (value.Length > 0 && !ColorInputParser.TryParseOptionalHexColor(value, out fill))
                    return null;
                input = input with { FillColor = fill };
                break;
            case RowSeriesLineColor:
                CellColor? stroke = null;
                if (value.Length > 0 && !ColorInputParser.TryParseOptionalHexColor(value, out stroke))
                    return null;
                input = input with { StrokeColor = stroke };
                break;
            case RowSeriesLineWidth:
                if (value.Length == 0)
                {
                    input = input with { StrokeThickness = null };
                    break;
                }

                if (!TryNumber(value, 0.5, 10, out var width))
                    return null;
                input = input with { StrokeThickness = width };
                break;
            case RowSeriesDashStyle:
                if (value.Length == 0)
                    input = input with { DashStyle = null };
                else if (Enum.TryParse<ChartLineDashStyle>(value, out var dash) && Enum.IsDefined(dash))
                    input = input with { DashStyle = dash };
                else
                    return null;
                break;
            case RowSeriesMarkerStyle:
                if (value.Length == 0)
                    input = input with { MarkerStyle = null };
                else if (Enum.TryParse<ChartMarkerStyle>(value, out var marker) && Enum.IsDefined(marker))
                    input = input with { MarkerStyle = marker };
                else
                    return null;
                break;
            case RowSeriesMarkerSize:
                if (value.Length == 0)
                {
                    input = input with { MarkerSize = null };
                    break;
                }

                if (!TryNumber(value, 1, 30, out var markerSize))
                    return null;
                input = input with { MarkerSize = markerSize };
                break;
            default:
                return null;
        }

        return ChartSeriesFormatPlanner.Plan(chart, input);
    }

    private static ChartLayoutOptions? PlanTrendlineFormat(ChartModel chart, ChartElementRef element, string row, string value)
    {
        var additional = element.TrendlineIndex > 0;
        var current = additional
            ? ChartTrendlinePlanner.ReadAdditional(chart, element.SeriesIndex, element.TrendlineIndex)
            : ChartTrendlinePlanner.Read(chart, element.SeriesIndex);
        if (current is not { } input)
            return null;

        ChartLayoutOptions options;
        switch (row)
        {
            case RowTrendlineType:
                if (!Enum.TryParse<ChartTrendlineType>(value, out var type) || !Enum.IsDefined(type) || value != type.ToString()) return null;
                input = input with { Type = type };
                options = new() { TrendlineType = type };
                break;
            case RowTrendlinePeriod:
                if (!TryInteger(value, ChartTrendlinePlanner.MinPeriod, ChartTrendlinePlanner.MaxPeriod, out var period)) return null;
                input = input with { Period = period };
                options = new() { TrendlinePeriod = period };
                break;
            case RowTrendlineOrder:
                if (!TryInteger(value, ChartTrendlinePlanner.MinOrder, ChartTrendlinePlanner.MaxOrder, out var order)) return null;
                input = input with { Order = order };
                options = new() { TrendlineOrder = order };
                break;
            case RowTrendlineColor:
                CellColor? color = null;
                if (value.Length > 0 && !ColorInputParser.TryParseOptionalHexColor(value, out color)) return null;
                input = input with { Color = color };
                options = new() { TrendlineColor = color, ClearTrendlineColor = color is null };
                break;
            case RowTrendlineWidth:
                if (!TryNumber(value, ChartTrendlinePlanner.MinLineThickness, ChartTrendlinePlanner.MaxLineThickness, out var width)) return null;
                input = input with { Thickness = width };
                options = new() { TrendlineThickness = width };
                break;
            case RowTrendlineDash:
                if (!Enum.TryParse<ChartLineDashStyle>(value, out var dash) || !Enum.IsDefined(dash) || value != dash.ToString()) return null;
                input = input with { DashStyle = dash };
                options = new() { TrendlineDashStyle = dash };
                break;
            default:
                return null;
        }
        return additional
            ? ChartTrendlinePlanner.PlanAdditional(chart, element.SeriesIndex, element.TrendlineIndex, input,
                clearColor: row == RowTrendlineColor && value.Length == 0)
            : options with { TrendlineTargetSeriesIndex = TargetSeries(element) };
    }

    private static int LegendEntryXmlIndex(ChartModel chart, int entryIndex)
    {
        if (entryIndex < 0 || ChartTypeSupport.IsPieFamily(chart.Type))
            return entryIndex;
        var plottedIndex = chart.SeriesPlotOrder.IndexOf(entryIndex);
        return plottedIndex >= 0 ? plottedIndex : entryIndex;
    }

    private static ChartLegendEntryModel? GetLegendEntry(ChartModel chart, ChartElementRef element) =>
        chart.LegendEntries.FirstOrDefault(entry => entry.Index == (element.LegendXmlIndex ?? LegendEntryXmlIndex(chart, element.SeriesIndex)));

    /// <summary>Cycles the selected legend entry's effective font size, retaining other entries.</summary>
    public static ChartLayoutOptions? PlanLegendEntryQuickFontSize(ChartModel chart, ChartElementRef element)
    {
        ArgumentNullException.ThrowIfNull(chart);
        if (element.Kind != ChartElementKind.LegendEntry || element.SeriesIndex < 0)
            return null;

        var size = ChartQuickFormatCycler.NextLegendFontSize(ChartLegendTextStyle.FontSize(chart, GetLegendEntry(chart, element)));
        return PlanLegendEntry(chart, element, RowFontSize, size.ToString("R", CultureInfo.InvariantCulture), false);
    }

    private static ChartLayoutOptions? PlanLegendEntry(ChartModel chart, ChartElementRef element, string rowId, string value, bool on)
    {
        if (element.SeriesIndex < 0)
            return null;

        var xmlIndex = element.LegendXmlIndex ?? LegendEntryXmlIndex(chart, element.SeriesIndex);
        var entries = chart.LegendEntries.ToList();
        var existing = entries.FindIndex(entry => entry.Index == xmlIndex);
        var current = existing >= 0 ? entries[existing] : new ChartLegendEntryModel(xmlIndex, null);
        ChartLegendEntryModel? updated = rowId switch
        {
            RowFontSize when TryNumber(value, 6, 72, out var size) => current with { TextFontSize = size },
            RowLegendFontFamily => current with { TextFontFamily = value.Length == 0 ? null : value },
            RowLegendTextBold => current with { TextBold = on },
            RowLegendTextItalic => current with { TextItalic = on },
            _ => null
        };
        if (rowId == RowLegendTextColor)
        {
            CellColor? color = null;
            if (value.Length > 0 && !ColorInputParser.TryParseOptionalHexColor(value, out color))
                return null;
            updated = current with { TextColor = color, TextThemeColor = null };
        }
        if (updated is null)
            return null;
        if (updated == current)
            return new ChartLayoutOptions(LegendEntries: entries);

        if (existing >= 0)
            entries[existing] = updated;
        else
            entries.Add(updated);
        return new ChartLayoutOptions(LegendEntries: entries);
    }

    private static string FormatHex(CellColor? color) =>
        color is { } c ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : string.Empty;

    private static readonly IReadOnlyList<ChartFormatPaneChoice> DashChoices =
    [
        new(string.Empty, "ChartFormatPane_StyleAutomatic"),
        new(nameof(ChartLineDashStyle.Solid), "ChartFormatPane_DashSolid"),
        new(nameof(ChartLineDashStyle.Dash), "ChartFormatPane_DashDash"),
        new(nameof(ChartLineDashStyle.Dot), "ChartFormatPane_DashDot"),
    ];

    private static readonly IReadOnlyList<ChartFormatPaneChoice> MarkerChoices =
    [
        new(string.Empty, "ChartFormatPane_StyleAutomatic"),
        new(nameof(ChartMarkerStyle.None), "ChartFormatPane_MarkerNone"),
        new(nameof(ChartMarkerStyle.Circle), "ChartFormatPane_MarkerCircle"),
        new(nameof(ChartMarkerStyle.Square), "ChartFormatPane_MarkerSquare"),
        new(nameof(ChartMarkerStyle.Diamond), "ChartFormatPane_MarkerDiamond"),
        new(nameof(ChartMarkerStyle.Triangle), "ChartFormatPane_MarkerTriangle"),
        new(nameof(ChartMarkerStyle.X), "ChartFormatPane_MarkerX"),
        new(nameof(ChartMarkerStyle.Star), "ChartFormatPane_MarkerStar"),
        new(nameof(ChartMarkerStyle.Plus), "ChartFormatPane_MarkerPlus"),
        new(nameof(ChartMarkerStyle.Dot), "ChartFormatPane_MarkerDot"),
        new(nameof(ChartMarkerStyle.Dash), "ChartFormatPane_MarkerDash"),
    ];

    /// <summary>The series a trendline / error-bar pane row edits (null = the chart-wide "every series" meaning).</summary>
    private static int? TargetSeries(ChartElementRef element) =>
        element.SeriesIndex >= 0 ? element.SeriesIndex : null;

    private static void AddAxisRows(List<ChartFormatPaneRow> rows, ChartModel chart, ChartElementRef element, WorkbookTheme? theme)
    {
        var horizontal = ChartElementCommandPlanner.IsHorizontalAxis(chart, element.Kind);
        rows.Add(Toggle(RowShowLabels, "ChartFormatPane_ShowAxisLabels", horizontal ? chart.ShowXAxisLabels : chart.ShowYAxisLabels));
        rows.Add(Number(RowLabelFontSize, "ChartFormatPane_LabelFontSize", horizontal ? chart.XAxisLabelFontSize : chart.YAxisLabelFontSize));
        if (element.Kind is ChartElementKind.CategoryAxis or ChartElementKind.ValueAxis)
        {
            var labelColor = theme is null
                ? horizontal ? chart.XAxisLabelTextColor : chart.YAxisLabelTextColor
                : ChartAxisLabelStyle.Color(chart, theme, horizontal);
            rows.Add(Text(RowAxisLabelTextColor, "ChartFormatPane_LabelTextColor", FormatHex(labelColor)));
        }
        AddAxisLabelPositionRow(rows, horizontal ? chart.XAxisTickLabelPosition : chart.YAxisTickLabelPosition);
        AddAxisTextAndTickRows(rows,
            horizontal ? chart.XAxisLabelAngle : chart.YAxisLabelAngle,
            horizontal ? chart.XAxisMajorTickStyle : chart.YAxisMajorTickStyle,
            horizontal ? chart.XAxisMinorTickStyle : chart.YAxisMinorTickStyle);
        if (element.Kind == ChartElementKind.CategoryAxis && chart.Type is not (ChartType.Scatter or ChartType.Bubble) && !chart.XAxisIsDateAxis)
        {
            rows.Add(new ChartFormatPaneRow(RowCategoryLabelAlignment, "ChartFormatPane_CategoryLabelAlignment",
                ChartFormatRowKind.Choice, chart.XAxisLabelAlignment.ToString(), CategoryAlignmentChoices));
            rows.Add(Number(RowCategoryLabelOffset, "ChartFormatPane_CategoryLabelOffset", chart.XAxisLabelOffset));
            rows.Add(Number(RowCategoryLabelInterval, "ChartFormatPane_CategoryLabelInterval", chart.XAxisLabelSkip));
            rows.Add(Number(RowCategoryTickInterval, "ChartFormatPane_CategoryTickInterval", chart.XAxisTickMarkSkip));
        }
        AddAxisLineRows(rows, horizontal ? chart.XAxisLineColor : chart.YAxisLineColor,
            horizontal ? chart.XAxisLineThickness : chart.YAxisLineThickness);
        rows.Add(Toggle(RowGridlines, "ChartFormatPane_MajorGridlines", horizontal ? chart.ShowXAxisMajorGridlines : chart.ShowYAxisMajorGridlines));
        rows.Add(Toggle(RowMinorGridlines, "ChartFormatPane_MinorGridlines", horizontal ? chart.ShowXAxisMinorGridlines : chart.ShowYAxisMinorGridlines));
        rows.Add(Text(RowMajorGridlineColor, "ChartFormatPane_MajorGridlineColor", FormatHex(horizontal ? chart.XAxisMajorGridlineColor : chart.YAxisMajorGridlineColor)));
        rows.Add(Text(RowMinorGridlineColor, "ChartFormatPane_MinorGridlineColor", FormatHex(horizontal ? chart.XAxisMinorGridlineColor : chart.YAxisMinorGridlineColor)));
        rows.Add(Number(RowGridlineWidth, "ChartFormatPane_GridlineWidth", horizontal ? chart.XAxisGridlineThickness : chart.YAxisGridlineThickness));
        AddPositionRows(rows, ChartAxisPositionSettings.Read(chart, horizontal), horizontal ? chart.XAxisReverseOrder : chart.YAxisReverseOrder);

        var supportsBounds = horizontal
            ? ChartTypeSupport.SupportsXAxisBounds(chart.Type)
            : ChartTypeSupport.SupportsYAxisBounds(chart.Type);
        if (!supportsBounds)
            return;

        rows.Add(Number(RowMinimum, "ChartFormatPane_AxisMinimum", horizontal ? chart.XAxisMinimum : chart.YAxisMinimum));
        rows.Add(Number(RowMaximum, "ChartFormatPane_AxisMaximum", horizontal ? chart.XAxisMaximum : chart.YAxisMaximum));
        rows.Add(Number(RowMajorUnit, "ChartFormatPane_AxisMajorUnit", horizontal ? chart.XAxisMajorUnit : chart.YAxisMajorUnit));
        rows.Add(PreciseNumber(RowMinorUnit, "ChartFormatPane_AxisMinorUnit", horizontal ? chart.XAxisMinorUnit : chart.YAxisMinorUnit));
        rows.Add(Toggle(RowLogScale, "ChartFormatPane_LogScale", horizontal ? chart.XAxisLogScale : chart.YAxisLogScale));
        rows.Add(Button(RowResetBounds, "ChartFormatPane_ResetBounds"));
        AddDisplayUnitRows(rows, ChartAxisDisplayUnitSettings.Read(chart, horizontal));
    }

    private static void AddSecondaryAxisRows(List<ChartFormatPaneRow> rows, ChartModel chart, WorkbookTheme? theme)
    {
        if (!ChartTypeSupport.SupportsSecondaryAxis(chart.Type))
            return;

        AddPositionRows(rows, ChartAxisPositionSettings.Read(chart, false, true),
            chart.SecondaryAxisReverseOrder ?? chart.YAxisReverseOrder, chart.YAxisCrosses, chart.YAxisCrossesAt);
        rows.Add(Number(RowMinimum, "ChartFormatPane_AxisMinimum", chart.SecondaryAxisMinimum));
        rows.Add(Number(RowMaximum, "ChartFormatPane_AxisMaximum", chart.SecondaryAxisMaximum));
        rows.Add(Number(RowMajorUnit, "ChartFormatPane_AxisMajorUnit", chart.SecondaryAxisMajorUnit));
        rows.Add(PreciseNumber(RowMinorUnit, "ChartFormatPane_AxisMinorUnit", chart.SecondaryAxisMinorUnit));
        rows.Add(Number(RowLabelFontSize, "ChartFormatPane_LabelFontSize",
            ChartAxisLabelStyle.FontSize(chart, horizontal: false, secondary: true)));
        var labelColor = theme is null
            ? chart.SecondaryAxisLabelTextColor ?? chart.YAxisLabelTextColor
            : ChartAxisLabelStyle.Color(chart, theme, horizontal: false, secondary: true);
        rows.Add(Text(RowAxisLabelTextColor, "ChartFormatPane_LabelTextColor", FormatHex(labelColor)));
        AddAxisLineRows(rows, chart.SecondaryAxisLineColor ?? chart.YAxisLineColor,
            chart.SecondaryAxisLineThickness ?? chart.YAxisLineThickness);
        rows.Add(Toggle(RowShowLabels, "ChartFormatPane_ShowAxisLabels", chart.SecondaryAxisShowLabels ?? chart.ShowYAxisLabels));
        AddAxisLabelPositionRow(rows, chart.SecondaryAxisTickLabelPosition ?? chart.YAxisTickLabelPosition);
        AddAxisTextAndTickRows(rows, chart.SecondaryAxisLabelAngle ?? chart.YAxisLabelAngle,
            chart.SecondaryAxisMajorTickStyle ?? chart.YAxisMajorTickStyle,
            chart.SecondaryAxisMinorTickStyle ?? chart.YAxisMinorTickStyle);
        rows.Add(Toggle(RowLogScale, "ChartFormatPane_LogScale", chart.SecondaryAxisLogScale == true));
        rows.Add(Button(RowResetBounds, "ChartFormatPane_ResetBounds"));
        AddDisplayUnitRows(rows, ChartAxisDisplayUnitSettings.Read(chart, false, true));
    }

    private static void AddAxisLineRows(List<ChartFormatPaneRow> rows, CellColor? color, double width)
    {
        rows.Add(Text(RowAxisLineColor, "ChartFormatPane_AxisLineColor", FormatHex(color)));
        rows.Add(Number(RowAxisLineWidth, "ChartFormatPane_AxisLineWidth", width));
    }

    private static readonly IReadOnlyList<ChartFormatPaneChoice> AxisLabelPositionChoices =
    [
        new(nameof(ChartAxisTickLabelPosition.NextTo), "ChartFormatPane_AxisLabelNextTo"),
        new(nameof(ChartAxisTickLabelPosition.Low), "ChartFormatPane_AxisLabelLow"),
        new(nameof(ChartAxisTickLabelPosition.High), "ChartFormatPane_AxisLabelHigh"),
    ];

    private static void AddAxisLabelPositionRow(List<ChartFormatPaneRow> rows, ChartAxisTickLabelPosition position) =>
        rows.Add(new(RowAxisLabelPosition, "ChartFormatPane_AxisLabelPosition", ChartFormatRowKind.Choice,
            position.ToString(), AxisLabelPositionChoices));

    private static readonly IReadOnlyList<ChartFormatPaneChoice> TickStyleChoices =
    [
        new(nameof(ChartAxisTickStyle.None), "Common_None"),
        new(nameof(ChartAxisTickStyle.Inside), "ChartFormatPane_TickInside"),
        new(nameof(ChartAxisTickStyle.Outside), "ChartFormatPane_TickOutside"),
        new(nameof(ChartAxisTickStyle.Cross), "ChartFormatPane_TickCross"),
    ];

    private static void AddAxisTextAndTickRows(List<ChartFormatPaneRow> rows, double? angle,
        ChartAxisTickStyle major, ChartAxisTickStyle minor)
    {
        rows.Add(PreciseNumber(RowLabelAngle, "ChartFormatPane_AxisLabelAngle", angle ?? 0));
        rows.Add(new(RowMajorTickStyle, "ChartFormatPane_MajorTickMarks", ChartFormatRowKind.Choice,
            major.ToString(), TickStyleChoices));
        rows.Add(new(RowMinorTickStyle, "ChartFormatPane_MinorTickMarks", ChartFormatRowKind.Choice,
            minor.ToString(), TickStyleChoices));
    }

    public static readonly IReadOnlyList<ChartFormatPaneChoice> AxisCrossesChoices =
    [
        new(nameof(ChartAxisCrosses.AutoZero), "ChartFormatPane_AxisCrossesAuto"),
        new(nameof(ChartAxisCrosses.Minimum), "ChartFormatPane_AxisCrossesMinimum"),
        new(nameof(ChartAxisCrosses.Maximum), "ChartFormatPane_AxisCrossesMaximum"),
        new(nameof(ChartAxisCrosses.Custom), "ChartFormatPane_AxisCrossesCustom"),
    ];

    private static void AddPositionRows(List<ChartFormatPaneRow> rows, ChartAxisPositionSettings settings, bool reverse,
        ChartAxisCrosses fallback = ChartAxisCrosses.AutoZero, double? fallbackAt = null)
    {
        var crosses = settings.Crosses ?? fallback;
        rows.Add(new ChartFormatPaneRow(RowAxisCrosses, "ChartFormatPane_AxisCrosses", ChartFormatRowKind.Choice,
            crosses.ToString(), AxisCrossesChoices));
        if (crosses == ChartAxisCrosses.Custom)
            rows.Add(new ChartFormatPaneRow(RowAxisCrossesAt, "ChartFormatPane_AxisCrossesAt", ChartFormatRowKind.Number,
                (settings.CrossesAt ?? fallbackAt ?? 0).ToString("R", CultureInfo.InvariantCulture)));
        rows.Add(Toggle(RowAxisReverseOrder, "ChartFormatPane_AxisReverseOrder", settings.ReverseOrder ?? reverse));
    }

    public static bool TryParseAxisPosition(string id, string? crossingText, bool reverse, out ChartAxisPositionSettings settings)
    {
        settings = new(null, null, null);
        if (!Enum.TryParse<ChartAxisCrosses>(id, out var crosses) || !Enum.IsDefined(crosses) || id != crosses.ToString())
            return false;
        if (crosses == ChartAxisCrosses.Custom)
        {
            if (!TryNumber(crossingText ?? "", double.MinValue, double.MaxValue, out var crossing))
                return false;
            settings = new(crosses, crossing, reverse);
        }
        else
            settings = new(crosses, null, reverse);
        return true;
    }

    public static string DisplayUnitId(ChartAxisDisplayUnitSettings settings) =>
        settings.CustomUnit is > 0 ? "Custom" : settings.Unit?.ToString() ?? "Auto";

    public static bool TryParseDisplayUnits(string id, string? customText, bool showLabel, out ChartAxisDisplayUnitSettings settings)
    {
        settings = new(null, null, showLabel);
        if (id == "Auto")
        {
            settings = new(null, null, false);
            return true;
        }
        if (id == "Custom")
        {
            if (!TryNumber(customText ?? "", double.Epsilon, double.MaxValue, out var custom))
                return false;
            settings = new(null, custom, showLabel);
            return true;
        }
        if (!Enum.TryParse<ChartAxisDisplayUnit>(id, out var unit) || !Enum.IsDefined(unit) || id != unit.ToString())
            return false;
        settings = new(unit, null, showLabel);
        return true;
    }

    private static void AddDisplayUnitRows(List<ChartFormatPaneRow> rows, ChartAxisDisplayUnitSettings settings)
    {
        var selected = DisplayUnitId(settings);
        rows.Add(new ChartFormatPaneRow(RowDisplayUnit, "ChartFormatPane_DisplayUnit",
            ChartFormatRowKind.Choice, selected, DisplayUnitChoices));
        if (selected == "Custom")
            rows.Add(new ChartFormatPaneRow(RowCustomDisplayUnit, "ChartFormatPane_CustomDisplayUnit",
                ChartFormatRowKind.Number, settings.CustomUnit!.Value.ToString("R", CultureInfo.InvariantCulture)));
        if (selected != "Auto")
            rows.Add(Toggle(RowShowDisplayUnitLabel, "ChartFormatPane_ShowDisplayUnitLabel", settings.ShowLabel));
    }

    public static readonly IReadOnlyList<ChartFormatPaneChoice> DisplayUnitChoices =
    [
        new("Auto", "ChartFormatPane_DisplayUnitAuto"),
        new("Custom", "ChartFormatPane_DisplayUnitCustom"),
        .. Enum.GetValues<ChartAxisDisplayUnit>().Select(unit =>
            new ChartFormatPaneChoice(unit.ToString(), "ChartFormatPane_DisplayUnit" + unit)),
    ];

    private static bool IsValidLabelSeries(ChartModel chart, int seriesIndex) =>
        seriesIndex >= 0 && seriesIndex < ChartTypeSupport.GetDataSeriesCount(chart);

    private static bool IsValidDataPoint(ChartModel chart, ChartElementRef element) =>
        IsValidLabelSeries(chart, element.SeriesIndex) &&
        element.PointIndex >= 0 && element.PointIndex < ChartTypeSupport.GetDataPointCount(chart);

    private static void AddSeriesDataLabelRows(List<ChartFormatPaneRow> rows, ChartModel chart, int seriesIndex)
    {
        var series = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == seriesIndex);
        rows.Add(Toggle(RowShowDataLabels, "ChartFormatPane_ShowDataLabels", IsSeriesDataLabelVisible(chart, seriesIndex)));
        rows.Add(Toggle(RowShowValue, "ChartFormatPane_LabelValue", series?.ShowValue ?? chart.ShowDataLabelValue));
        rows.Add(Toggle(RowShowCategory, "ChartFormatPane_LabelCategory", series?.ShowCategoryName ?? chart.ShowDataLabelCategoryName));
        rows.Add(Toggle(RowShowSeries, "ChartFormatPane_LabelSeries", series?.ShowSeriesName ?? chart.ShowDataLabelSeriesName));
        if (ChartTypeSupport.SupportsPercentageDataLabels(chart))
            rows.Add(Toggle(RowShowPercentage, "ChartFormatPane_LabelPercentage", series?.ShowPercentage ?? chart.ShowDataLabelPercentage));
        rows.Add(new ChartFormatPaneRow(RowLabelPosition, "ChartFormatPane_LabelPosition", ChartFormatRowKind.Choice,
            (series?.Position ?? chart.DataLabelPosition).ToString(), LabelPositionChoices));
        rows.Add(Number(RowLabelFontSize, "ChartFormatPane_LabelFontSize",
            ChartDataLabelTextPlanner.ResolveFontSize(chart, seriesIndex, -1)));
    }

    public static bool IsSeriesDataLabelVisible(ChartModel chart, int seriesIndex)
    {
        var series = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == seriesIndex);
        return ChartDataLabelTextPlanner.ShouldRenderLabel(chart, seriesIndex, -1) ||
            chart.PointDataLabelFormats.Any(point => point.SeriesIndex == seriesIndex && point.IsDeleted != true &&
                (point.IsDeleted == false || !string.IsNullOrEmpty(point.CustomTextXml) ||
                 series?.IsDeleted != true && (point.ShowValue == true || point.ShowCategoryName == true ||
                    point.ShowSeriesName == true || point.ShowPercentage == true || point.ShowLegendKey == true || point.ShowBubbleSize == true)));
    }

    public static ChartLayoutOptions SetSeriesDataLabelVisibility(ChartModel chart, int seriesIndex, bool visible)
    {
        ArgumentNullException.ThrowIfNull(chart);
        if (!IsValidLabelSeries(chart, seriesIndex))
            throw new ArgumentOutOfRangeException(nameof(seriesIndex));
        var series = chart.SeriesDataLabelFormats.ToList();
        var index = series.FindIndex(format => format.SeriesIndex == seriesIndex);
        var current = index < 0 ? new ChartSeriesDataLabelFormat(seriesIndex) : series[index];
        var updated = current with { IsDeleted = !visible };
        if (index < 0)
            series.Add(updated);
        else
            series[index] = updated;
        var points = chart.PointDataLabelFormats.Select(point => point.SeriesIndex == seriesIndex
            ? point with { IsDeleted = !visible } : point).ToList();
        return new ChartLayoutOptions(SeriesDataLabelFormats: series, PointDataLabelFormats: points);
    }

    private static ChartLayoutOptions? PlanSeriesDataLabel(ChartModel chart, int seriesIndex, string rowId, string value)
    {
        var isBoolean = bool.TryParse(value, out var on);
        if (rowId == RowShowDataLabels && isBoolean)
            return SetSeriesDataLabelVisibility(chart, seriesIndex, on);
        var formats = chart.SeriesDataLabelFormats.ToList();
        var index = formats.FindIndex(format => format.SeriesIndex == seriesIndex);
        var current = index < 0 ? new ChartSeriesDataLabelFormat(seriesIndex) : formats[index];
        ChartSeriesDataLabelFormat? updated = rowId switch
        {
            RowShowValue when isBoolean => current with { ShowValue = on },
            RowShowCategory when isBoolean => current with { ShowCategoryName = on },
            RowShowSeries when isBoolean => current with { ShowSeriesName = on },
            RowShowPercentage when isBoolean && ChartTypeSupport.SupportsPercentageDataLabels(chart) => current with { ShowPercentage = on },
            RowLabelPosition when Enum.TryParse<ChartDataLabelPosition>(value, out var position) &&
                LabelPositionChoices.Any(choice => choice.Id == position.ToString()) => current with { Position = position },
            RowLabelFontSize when TryNumber(value, 6, 72, out var size) => current with { FontSize = size },
            _ => null
        };
        if (updated is null)
            return null;
        if (index < 0)
            formats.Add(updated);
        else
            formats[index] = updated;
        return new ChartLayoutOptions(SeriesDataLabelFormats: formats);
    }

    private static void AddPointDataLabelRows(List<ChartFormatPaneRow> rows, ChartModel chart, ChartElementRef element)
    {
        var series = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == element.SeriesIndex);
        var point = chart.PointDataLabelFormats.LastOrDefault(format =>
            format.SeriesIndex == element.SeriesIndex && format.PointIndex == element.PointIndex);
        rows.Add(Toggle(RowShowDataLabels, "ChartFormatPane_ShowDataLabels",
            ChartDataLabelTextPlanner.ShouldRenderLabel(chart, element.SeriesIndex, element.PointIndex)));
        rows.Add(Toggle(RowShowValue, "ChartFormatPane_LabelValue", point?.ShowValue ?? series?.ShowValue ?? chart.ShowDataLabelValue));
        rows.Add(Toggle(RowShowCategory, "ChartFormatPane_LabelCategory", point?.ShowCategoryName ?? series?.ShowCategoryName ?? chart.ShowDataLabelCategoryName));
        rows.Add(Toggle(RowShowSeries, "ChartFormatPane_LabelSeries", point?.ShowSeriesName ?? series?.ShowSeriesName ?? chart.ShowDataLabelSeriesName));
        if (ChartTypeSupport.SupportsPercentageDataLabels(chart))
            rows.Add(Toggle(RowShowPercentage, "ChartFormatPane_LabelPercentage", point?.ShowPercentage ?? series?.ShowPercentage ?? chart.ShowDataLabelPercentage));
        rows.Add(new ChartFormatPaneRow(RowLabelPosition, "ChartFormatPane_LabelPosition", ChartFormatRowKind.Choice,
            ChartDataLabelTextPlanner.ResolvePosition(chart, element.SeriesIndex, element.PointIndex).ToString(), LabelPositionChoices));
        rows.Add(Number(RowLabelFontSize, "ChartFormatPane_LabelFontSize",
            ChartDataLabelTextPlanner.ResolveFontSize(chart, element.SeriesIndex, element.PointIndex)));
    }

    private static ChartLayoutOptions? PlanPointDataLabel(ChartModel chart, ChartElementRef element, string rowId, string value)
    {
        var formats = chart.PointDataLabelFormats.ToList();
        var index = formats.FindIndex(format => format.SeriesIndex == element.SeriesIndex && format.PointIndex == element.PointIndex);
        var current = index < 0 ? new ChartPointDataLabelFormat(element.SeriesIndex, element.PointIndex) : formats[index];
        var isBoolean = bool.TryParse(value, out var on);
        ChartPointDataLabelFormat? updated = rowId switch
        {
            RowShowDataLabels when isBoolean => current with { IsDeleted = !on },
            RowShowValue when isBoolean => current with { IsDeleted = false, ShowValue = on },
            RowShowCategory when isBoolean => current with { IsDeleted = false, ShowCategoryName = on },
            RowShowSeries when isBoolean => current with { IsDeleted = false, ShowSeriesName = on },
            RowShowPercentage when isBoolean && ChartTypeSupport.SupportsPercentageDataLabels(chart) =>
                current with { IsDeleted = false, ShowPercentage = on },
            RowLabelPosition when Enum.TryParse<ChartDataLabelPosition>(value, out var position) &&
                LabelPositionChoices.Any(choice => choice.Id == position.ToString()) =>
                current with { IsDeleted = false, Position = position },
            RowLabelFontSize when TryNumber(value, 6, 72, out var size) => current with { IsDeleted = false, FontSize = size },
            _ => null
        };
        if (updated is null)
            return null;
        if (index < 0)
            formats.Add(updated);
        else
            formats[index] = updated;
        return new ChartLayoutOptions(PointDataLabelFormats: formats);
    }

    private static void AddDataLabelRows(List<ChartFormatPaneRow> rows, ChartModel chart)
    {
        rows.Add(Toggle(RowShowDataLabels, "ChartFormatPane_ShowDataLabels", chart.ShowDataLabels));
        rows.Add(Toggle(RowShowValue, "ChartFormatPane_LabelValue", chart.ShowDataLabelValue));
        rows.Add(Toggle(RowShowCategory, "ChartFormatPane_LabelCategory", chart.ShowDataLabelCategoryName));
        rows.Add(Toggle(RowShowSeries, "ChartFormatPane_LabelSeries", chart.ShowDataLabelSeriesName));
        if (ChartTypeSupport.SupportsPercentageDataLabels(chart))
            rows.Add(Toggle(RowShowPercentage, "ChartFormatPane_LabelPercentage", chart.ShowDataLabelPercentage));
        rows.Add(new ChartFormatPaneRow(
            RowLabelPosition,
            "ChartFormatPane_LabelPosition",
            ChartFormatRowKind.Choice,
            chart.DataLabelPosition.ToString(),
            LabelPositionChoices));
    }

    private static readonly IReadOnlyList<ChartFormatPaneChoice> CategoryAlignmentChoices =
    [
        new(nameof(ChartAxisLabelAlignment.Left), "ChartFormatPane_PositionLeft"),
        new(nameof(ChartAxisLabelAlignment.Center), "ChartFormatPane_PositionCenter"),
        new(nameof(ChartAxisLabelAlignment.Right), "ChartFormatPane_PositionRight"),
    ];

    private static readonly IReadOnlyList<ChartFormatPaneChoice> LegendChoices =
    [
        new(nameof(ChartLegendPosition.Top), "ChartFormatPane_PositionTop"),
        new(nameof(ChartLegendPosition.Bottom), "ChartFormatPane_PositionBottom"),
        new(nameof(ChartLegendPosition.Left), "ChartFormatPane_PositionLeft"),
        new(nameof(ChartLegendPosition.Right), "ChartFormatPane_PositionRight"),
        new(nameof(ChartLegendPosition.TopRight), "ChartFormatPane_PositionTopRight"),
    ];

    private static readonly IReadOnlyList<ChartFormatPaneChoice> LabelPositionChoices =
    [
        new(nameof(ChartDataLabelPosition.BestFit), "ChartFormatPane_PositionBestFit"),
        new(nameof(ChartDataLabelPosition.Center), "ChartFormatPane_PositionCenter"),
        new(nameof(ChartDataLabelPosition.InsideEnd), "ChartFormatPane_PositionInsideEnd"),
        new(nameof(ChartDataLabelPosition.OutsideEnd), "ChartFormatPane_PositionOutsideEnd"),
    ];

    private static ChartFormatPaneRow Text(string id, string key, string? value) =>
        new(id, key, ChartFormatRowKind.Text, value ?? string.Empty);

    private static ChartFormatPaneRow Toggle(string id, string key, bool value) =>
        new(id, key, ChartFormatRowKind.Toggle, value ? "true" : "false");

    private static double? ToTransparency(double? opacity) =>
        opacity is { } value && double.IsFinite(value) ? (1 - Math.Clamp(value, 0, 1)) * 100 : null;

    private static ChartFormatPaneRow PreciseNumber(string id, string key, double? value) =>
        new(id, key, ChartFormatRowKind.Number, value?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty);

    private static ChartFormatPaneRow Number(string id, string key, double? value) =>
        new(id, key, ChartFormatRowKind.Number, value is { } v ? v.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty);

    private static ChartFormatPaneRow Button(string id, string key) => new(id, key, ChartFormatRowKind.Button);

    private static bool TryNumber(string text, double min, double max, out double number)
    {
        number = 0;
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
               double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out parsed)
            ? double.IsFinite(parsed) && parsed >= min && parsed <= max && (number = parsed) == parsed
            : false;
    }

    private static bool TryInteger(string text, int min, int max, out int number)
    {
        number = 0;
        if (!TryNumber(text, min, max, out var parsed) || parsed != Math.Truncate(parsed))
            return false;
        number = (int)parsed;
        return true;
    }
}
