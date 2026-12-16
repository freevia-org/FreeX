using System.Globalization;
using Free.Shared.Localization;
using FreeX.App.Presentation.Charts.Editing;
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
    public const string RowResetPosition = "resetPosition";
    public const string RowShowLegend = "showLegend";
    public const string RowLegendPosition = "legendPosition";
    public const string RowLegendOverlay = "legendOverlay";
    public const string RowShowDataLabels = "showDataLabels";
    public const string RowShowDataLabelsOverMaximum = "showDataLabelsOverMaximum";
    public const string RowShowValue = "showValue";
    public const string RowShowCategory = "showCategory";
    public const string RowShowSeries = "showSeries";
    public const string RowShowLegendKey = "showLegendKey";
    public const string RowShowPercentage = "showPercentage";
    public const string RowLabelPosition = "labelPosition";
    public const string RowShowLabels = "showLabels";
    public const string RowLabelFontSize = "labelFontSize";
    public const string RowGridlines = "gridlines";
    public const string RowMinimum = "minimum";
    public const string RowMaximum = "maximum";
    public const string RowMajorUnit = "majorUnit";
    public const string RowLogScale = "logScale";
    public const string RowResetBounds = "resetBounds";
    public const string RowBorderThickness = "borderThickness";
    public const string RowShowTrendline = "showTrendline";
    public const string RowTrendlineEquation = "trendlineEquation";
    public const string RowTrendlineRSquared = "trendlineRSquared";
    public const string RowShowErrorBars = "showErrorBars";
    public const string RowErrorBarCaps = "errorBarCaps";
    public const string RowSeriesFillColor = "seriesFillColor";
    public const string RowSeriesLineColor = "seriesLineColor";
    public const string RowSeriesLineWidth = "seriesLineWidth";
    public const string RowSeriesDashStyle = "seriesDashStyle";
    public const string RowSeriesMarkerStyle = "seriesMarkerStyle";
    public const string RowSeriesMarkerSize = "seriesMarkerSize";
    public const string RowBoxWhiskerInnerPoints = "boxWhiskerInnerPoints";
    public const string RowBoxWhiskerOutliers = "boxWhiskerOutliers";
    public const string RowBoxWhiskerMeanMarker = "boxWhiskerMeanMarker";
    public const string RowBoxWhiskerMeanLine = "boxWhiskerMeanLine";
    public const string RowThreeDRotationX = "threeDRotationX";
    public const string RowThreeDHeightPercent = "threeDHeightPercent";
    public const string RowThreeDRotationY = "threeDRotationY";
    public const string RowThreeDDepthPercent = "threeDDepthPercent";
    public const string RowThreeDPerspective = "threeDPerspective";

    /// <summary>The pane's content for <paramref name="element"/> of <paramref name="chart"/>.</summary>
    public static ChartFormatPaneModel Build(ChartModel chart, ChartElementRef element, string? seriesName = null)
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
                break;
            case ChartElementKind.PlotArea:
                rows.Add(Number(RowBorderThickness, "ChartFormatPane_BorderThickness", chart.PlotAreaBorderThickness));
                rows.Add(Button(RowResetPosition, "ChartFormatPane_ResetPosition"));
                break;
            case ChartElementKind.ChartTitle:
                rows.Add(Text(RowText, "ChartFormatPane_TitleText", chart.Title));
                rows.Add(Number(RowFontSize, "ChartFormatPane_FontSize", chart.ChartTitleFontSize));
                rows.Add(Button(RowResetPosition, "ChartFormatPane_ResetPosition"));
                break;
            case ChartElementKind.Legend:
            case ChartElementKind.LegendEntry:
                rows.Add(Toggle(RowShowLegend, "ChartFormatPane_ShowLegend", chart.ShowLegend));
                rows.Add(new ChartFormatPaneRow(
                    RowLegendPosition,
                    "ChartFormatPane_LegendPosition",
                    ChartFormatRowKind.Choice,
                    (chart.LegendPosition == ChartLegendPosition.None ? ChartLegendPosition.Right : chart.LegendPosition).ToString(),
                    LegendChoices));
                rows.Add(Toggle(RowLegendOverlay, "ChartFormatPane_LegendOverlay", chart.LegendOverlay));
                rows.Add(Number(RowFontSize, "ChartFormatPane_FontSize", chart.LegendFontSize));
                rows.Add(Button(RowResetPosition, "ChartFormatPane_ResetPosition"));
                break;
            case ChartElementKind.CategoryAxisTitle:
            case ChartElementKind.ValueAxisTitle:
                rows.Add(Text(
                    RowText,
                    "ChartFormatPane_AxisTitleText",
                    ChartElementCommandPlanner.IsHorizontalAxis(chart, element.Kind) ? chart.XAxisTitle : chart.YAxisTitle));
                rows.Add(Number(RowFontSize, "ChartFormatPane_FontSize", chart.AxisTitleFontSize));
                rows.Add(Button(RowResetPosition, "ChartFormatPane_ResetPosition"));
                break;
            case ChartElementKind.SecondaryAxisTitle:
                rows.Add(Text(RowText, "ChartFormatPane_AxisTitleText", chart.SecondaryAxisTitle));
                break;
            case ChartElementKind.CategoryAxis:
            case ChartElementKind.ValueAxis:
            case ChartElementKind.SecondaryValueAxis:
            case ChartElementKind.CategoryGridlines:
            case ChartElementKind.ValueGridlines:
                AddAxisRows(rows, chart, element);
                break;
            case ChartElementKind.DataLabels:
                AddDataLabelRows(rows, chart, element);
                break;
            case ChartElementKind.Series:
                AddSeriesRows(rows, chart, element);
                break;
            case ChartElementKind.Trendline:
            {
                // Per-series: show the selected series' own trendline settings (the chart-wide ones when the
                // element carries no series).
                var trend = element.SeriesIndex >= 0 ? chart.ResolveTrendline(element.SeriesIndex) : null;
                var source = trend ?? chart;
                rows.Add(Toggle(RowShowTrendline, "ChartFormatPane_ShowTrendline",
                    element.SeriesIndex >= 0 ? trend is not null : chart.ShowLinearTrendline));
                rows.Add(Toggle(RowTrendlineEquation, "ChartFormatPane_TrendlineEquation", source.ShowTrendlineEquation));
                rows.Add(Toggle(RowTrendlineRSquared, "ChartFormatPane_TrendlineRSquared", source.ShowTrendlineRSquared));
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
                    ChartElementKind.CategoryAxisTitle or ChartElementKind.ValueAxisTitle => new ChartLayoutOptions(AxisTitleFontSize: size),
                    _ => null,
                };
            case RowResetPosition:
                return element.Kind switch
                {
                    ChartElementKind.ChartTitle => new ChartLayoutOptions { ClearManualLayouts = ChartManualLayoutTargets.Title },
                    ChartElementKind.Legend or ChartElementKind.LegendEntry => new ChartLayoutOptions { ClearManualLayouts = ChartManualLayoutTargets.Legend },
                    ChartElementKind.PlotArea => new ChartLayoutOptions { ClearManualLayouts = ChartManualLayoutTargets.PlotArea },
                    ChartElementKind.CategoryAxisTitle or ChartElementKind.ValueAxisTitle => new ChartLayoutOptions
                    {
                        ClearManualLayouts = horizontal ? ChartManualLayoutTargets.XAxisTitle : ChartManualLayoutTargets.YAxisTitle,
                    },
                    _ => null,
                };
            case RowShowLegend:
                return new ChartLayoutOptions(ShowLegend: on);
            case RowLegendPosition:
                return Enum.TryParse<ChartLegendPosition>(value, out var position) && position != ChartLegendPosition.None
                    ? new ChartLayoutOptions(LegendPosition: position)
                    : null;
            case RowLegendOverlay:
                return new ChartLayoutOptions(LegendOverlay: on);
            case RowShowDataLabels:
                if (element.Kind == ChartElementKind.DataLabels && element.SeriesIndex >= 0)
                    return PlanSeriesDataLabelFormat(chart, element.SeriesIndex, format =>
                    {
                        if (!on)
                            return format with { IsDeleted = true };

                        var enabled = format with { IsDeleted = null };
                        return HasAnyVisibleLabelComponent(chart, enabled)
                            ? enabled
                            : enabled with { ShowValue = true };
                    });
                return new ChartLayoutOptions(ShowDataLabels: on);
            case RowShowDataLabelsOverMaximum:
                return ChartTypeSupport.SupportsDataLabelsOverMaximum(chart.Type)
                    ? new ChartLayoutOptions { ShowDataLabelsOverMaximum = on }
                    : null;
            case RowShowValue:
                return element.Kind == ChartElementKind.DataLabels && element.SeriesIndex >= 0
                    ? PlanSeriesDataLabelFormat(chart, element.SeriesIndex, format => format with { ShowValue = on, IsDeleted = null })
                    : new ChartLayoutOptions(ShowDataLabelValue: on);
            case RowShowCategory:
                return element.Kind == ChartElementKind.DataLabels && element.SeriesIndex >= 0
                    ? PlanSeriesDataLabelFormat(chart, element.SeriesIndex, format => format with { ShowCategoryName = on, IsDeleted = null })
                    : new ChartLayoutOptions(ShowDataLabelCategoryName: on);
            case RowShowSeries:
                return element.Kind == ChartElementKind.DataLabels && element.SeriesIndex >= 0
                    ? PlanSeriesDataLabelFormat(chart, element.SeriesIndex, format => format with { ShowSeriesName = on, IsDeleted = null })
                    : new ChartLayoutOptions(ShowDataLabelSeriesName: on);
            case RowShowLegendKey:
                return element.Kind == ChartElementKind.DataLabels && element.SeriesIndex >= 0
                    ? PlanSeriesDataLabelFormat(chart, element.SeriesIndex, format => format with { ShowLegendKey = on, IsDeleted = null })
                    : new ChartLayoutOptions(ShowDataLabelLegendKey: on);
            case RowShowPercentage:
                return element.Kind == ChartElementKind.DataLabels && element.SeriesIndex >= 0
                    ? PlanSeriesDataLabelFormat(chart, element.SeriesIndex, format => format with { ShowPercentage = on, IsDeleted = null })
                    : new ChartLayoutOptions(ShowDataLabelPercentage: on);
            case RowLabelPosition:
                if (!Enum.TryParse<ChartDataLabelPosition>(value, out var labelPosition))
                    return null;
                return element.Kind == ChartElementKind.DataLabels && element.SeriesIndex >= 0
                    ? PlanSeriesDataLabelFormat(chart, element.SeriesIndex, format => format with { Position = labelPosition })
                    : new ChartLayoutOptions(DataLabelPosition: labelPosition);
            case RowBorderThickness:
                return TryNumber(value, 0, 10, out var thickness) ? new ChartLayoutOptions(PlotAreaBorderThickness: thickness) : null;
            case RowThreeDRotationX:
                return TryInteger(value, -90, 90, out var rotationX)
                    ? new ChartLayoutOptions { ThreeDRotationX = rotationX }
                    : null;
            case RowThreeDHeightPercent:
                return TryInteger(value, 5, 500, out var heightPercent)
                    ? new ChartLayoutOptions { ThreeDHeightPercent = heightPercent }
                    : null;
            case RowThreeDRotationY:
                return TryInteger(value, 0, 360, out var rotationY)
                    ? new ChartLayoutOptions { ThreeDRotationY = rotationY }
                    : null;
            case RowThreeDDepthPercent:
                return TryInteger(value, 20, 2000, out var depthPercent)
                    ? new ChartLayoutOptions { ThreeDDepthPercent = depthPercent }
                    : null;
            case RowThreeDPerspective:
                return TryInteger(value, 0, 100, out var perspective)
                    ? new ChartLayoutOptions { ThreeDPerspective = perspective }
                    : null;
            case RowShowLabels:
                return horizontal ? new ChartLayoutOptions(ShowXAxisLabels: on) : new ChartLayoutOptions(ShowYAxisLabels: on);
            case RowLabelFontSize:
                return TryNumber(value, 6, 72, out var labelSize)
                    ? horizontal ? new ChartLayoutOptions(XAxisLabelFontSize: labelSize) : new ChartLayoutOptions(YAxisLabelFontSize: labelSize)
                    : null;
            case RowGridlines:
                return horizontal ? new ChartLayoutOptions(ShowXAxisMajorGridlines: on) : new ChartLayoutOptions(ShowYAxisMajorGridlines: on);
            case RowMinimum:
                return TryNumber(value, double.MinValue, double.MaxValue, out var min)
                    ? horizontal ? new ChartLayoutOptions(XAxisMinimum: min) : new ChartLayoutOptions(YAxisMinimum: min)
                    : null;
            case RowMaximum:
                return TryNumber(value, double.MinValue, double.MaxValue, out var max)
                    ? horizontal ? new ChartLayoutOptions(XAxisMaximum: max) : new ChartLayoutOptions(YAxisMaximum: max)
                    : null;
            case RowMajorUnit:
                return TryNumber(value, double.Epsilon, double.MaxValue, out var unit)
                    ? horizontal ? new ChartLayoutOptions(XAxisMajorUnit: unit) : new ChartLayoutOptions(YAxisMajorUnit: unit)
                    : null;
            case RowLogScale:
                return horizontal ? new ChartLayoutOptions(XAxisLogScale: on) : new ChartLayoutOptions(YAxisLogScale: on);
            case RowResetBounds:
                return horizontal ? new ChartLayoutOptions(ClearXAxisBounds: true) : new ChartLayoutOptions(ClearYAxisBounds: true);
            case RowShowTrendline:
                return new ChartLayoutOptions(ShowLinearTrendline: on) { TrendlineTargetSeriesIndex = TargetSeries(element) };
            case RowTrendlineEquation:
                return new ChartLayoutOptions(ShowTrendlineEquation: on) { TrendlineTargetSeriesIndex = TargetSeries(element) };
            case RowTrendlineRSquared:
                return new ChartLayoutOptions(ShowTrendlineRSquared: on) { TrendlineTargetSeriesIndex = TargetSeries(element) };
            case RowSeriesFillColor:
            case RowSeriesLineColor:
            case RowSeriesLineWidth:
            case RowSeriesDashStyle:
            case RowSeriesMarkerStyle:
            case RowSeriesMarkerSize:
                return PlanSeriesFormat(chart, element, rowId, value);
            case RowShowErrorBars:
                return new ChartLayoutOptions(ShowErrorBars: on) { ErrorBarTargetSeriesIndex = TargetSeries(element) };
            case RowErrorBarCaps:
                return new ChartLayoutOptions(ErrorBarEndCaps: on) { ErrorBarTargetSeriesIndex = TargetSeries(element) };
            case RowBoxWhiskerInnerPoints:
            case RowBoxWhiskerOutliers:
            case RowBoxWhiskerMeanMarker:
            case RowBoxWhiskerMeanLine:
                return PlanBoxWhiskerVisibility(chart, element, rowId, on);
            default:
                return null;
        }
    }

    // Excel's Format Data Series pane: fill and line colour, line width, dash, marker and the
    // trendline / error-bar toggles of the series. Edits reuse the Format Series dialog's planner so one
    // pane edit and one dialog edit produce the same SeriesFormats change.
    private static void AddSeriesRows(List<ChartFormatPaneRow> rows, ChartModel chart, ChartElementRef element)
    {
        if (element.SeriesIndex < 0)
            return;

        var input = ChartSeriesFormatPlanner.Read(chart, element.SeriesIndex);
        rows.Add(Text(RowSeriesFillColor, "ChartFormatPane_SeriesFillColor", FormatHex(input.FillColor)));
        rows.Add(Text(RowSeriesLineColor, "ChartFormatPane_SeriesLineColor", FormatHex(input.StrokeColor)));
        rows.Add(Number(RowSeriesLineWidth, "ChartFormatPane_SeriesLineWidth", input.StrokeThickness));
        rows.Add(new ChartFormatPaneRow(
            RowSeriesDashStyle,
            "ChartFormatPane_SeriesDashStyle",
            ChartFormatRowKind.Choice,
            input.DashStyle?.ToString() ?? string.Empty,
            DashChoices));
        if (ChartTypeSupport.SupportsSeriesMarkers(chart.Type))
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
        rows.Add(Toggle(RowShowErrorBars, "ChartFormatPane_ShowErrorBars", chart.ResolveErrorBars(element.SeriesIndex) is not null));

        if (chart.Type == ChartType.BoxAndWhisker)
        {
            var visibility = chart.BoxWhiskerSeriesVisibilities.LastOrDefault(option => option.SeriesIndex == element.SeriesIndex);
            rows.Add(Toggle(RowBoxWhiskerInnerPoints, "ChartFormatPane_BoxWhiskerInnerPoints", visibility?.ShowInnerPoints ?? false));
            rows.Add(Toggle(RowBoxWhiskerOutliers, "ChartFormatPane_BoxWhiskerOutliers", visibility?.ShowOutliers ?? true));
            rows.Add(Toggle(RowBoxWhiskerMeanMarker, "ChartFormatPane_BoxWhiskerMeanMarker", visibility?.ShowMeanMarker ?? false));
            rows.Add(Toggle(RowBoxWhiskerMeanLine, "ChartFormatPane_BoxWhiskerMeanLine", visibility?.ShowMeanLine ?? false));
        }
    }

    private static ChartLayoutOptions? PlanBoxWhiskerVisibility(ChartModel chart, ChartElementRef element, string rowId, bool enabled)
    {
        if (chart.Type != ChartType.BoxAndWhisker || element.Kind != ChartElementKind.Series || element.SeriesIndex < 0)
            return null;

        var current = chart.BoxWhiskerSeriesVisibilities.LastOrDefault(option => option.SeriesIndex == element.SeriesIndex)
            ?? new ChartBoxWhiskerSeriesVisibility(element.SeriesIndex);
        var updated = rowId switch
        {
            RowBoxWhiskerInnerPoints => current with { ShowInnerPoints = enabled },
            RowBoxWhiskerOutliers => current with { ShowOutliers = enabled },
            RowBoxWhiskerMeanMarker => current with { ShowMeanMarker = enabled },
            RowBoxWhiskerMeanLine => current with { ShowMeanLine = enabled },
            _ => null,
        };
        if (updated is null)
            return null;

        var entries = chart.BoxWhiskerSeriesVisibilities
            .Where(option => option.SeriesIndex != element.SeriesIndex)
            .Append(updated)
            .OrderBy(option => option.SeriesIndex)
            .ToArray();
        return new ChartLayoutOptions { BoxWhiskerSeriesVisibilities = entries };
    }

    private static ChartLayoutOptions? PlanSeriesFormat(ChartModel chart, ChartElementRef element, string rowId, string value)
    {
        if (element.Kind != ChartElementKind.Series || element.SeriesIndex < 0)
            return null;

        var input = ChartSeriesFormatPlanner.Read(chart, element.SeriesIndex);
        value = value.Trim();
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

    private static void AddAxisRows(List<ChartFormatPaneRow> rows, ChartModel chart, ChartElementRef element)
    {
        var horizontal = ChartElementCommandPlanner.IsHorizontalAxis(chart, element.Kind);
        rows.Add(Toggle(RowShowLabels, "ChartFormatPane_ShowAxisLabels", horizontal ? chart.ShowXAxisLabels : chart.ShowYAxisLabels));
        rows.Add(Number(RowLabelFontSize, "ChartFormatPane_LabelFontSize", horizontal ? chart.XAxisLabelFontSize : chart.YAxisLabelFontSize));
        rows.Add(Toggle(RowGridlines, "ChartFormatPane_MajorGridlines", horizontal ? chart.ShowXAxisMajorGridlines : chart.ShowYAxisMajorGridlines));

        var supportsBounds = horizontal
            ? ChartTypeSupport.SupportsXAxisBounds(chart.Type)
            : ChartTypeSupport.SupportsYAxisBounds(chart.Type);
        if (!supportsBounds)
            return;

        rows.Add(Number(RowMinimum, "ChartFormatPane_AxisMinimum", horizontal ? chart.XAxisMinimum : chart.YAxisMinimum));
        rows.Add(Number(RowMaximum, "ChartFormatPane_AxisMaximum", horizontal ? chart.XAxisMaximum : chart.YAxisMaximum));
        rows.Add(Number(RowMajorUnit, "ChartFormatPane_AxisMajorUnit", horizontal ? chart.XAxisMajorUnit : chart.YAxisMajorUnit));
        rows.Add(Toggle(RowLogScale, "ChartFormatPane_LogScale", horizontal ? chart.XAxisLogScale : chart.YAxisLogScale));
        rows.Add(Button(RowResetBounds, "ChartFormatPane_ResetBounds"));
    }

    private static void AddThreeDSurfaceRows(List<ChartFormatPaneRow> rows, ChartModel chart)
    {
        var view = chart.ThreeDView;
        rows.Add(Number(RowThreeDRotationX, "ChartFormatPane_3DRotationX", view?.RotationX ?? 15));
        rows.Add(Number(RowThreeDHeightPercent, "ChartFormatPane_3DHeightPercent", view?.HeightPercent ?? 100));
        rows.Add(Number(RowThreeDRotationY, "ChartFormatPane_3DRotationY", view?.RotationY ?? 20));
        rows.Add(Number(RowThreeDDepthPercent, "ChartFormatPane_3DDepthPercent", view?.DepthPercent ?? 100));
        rows.Add(Number(RowThreeDPerspective, "ChartFormatPane_3DPerspective", Math.Clamp(view?.Perspective ?? 0, 0, 100)));
    }

    private static void AddDataLabelRows(List<ChartFormatPaneRow> rows, ChartModel chart, ChartElementRef element)
    {
        var format = element.SeriesIndex >= 0
            ? chart.SeriesDataLabelFormats.FirstOrDefault(candidate => candidate.SeriesIndex == element.SeriesIndex)
            : null;
        rows.Add(Toggle(RowShowDataLabels, "ChartFormatPane_ShowDataLabels", IsSeriesDataLabelsVisible(chart, format)));
        rows.Add(Toggle(RowShowValue, "ChartFormatPane_LabelValue", format?.ShowValue ?? chart.ShowDataLabelValue));
        rows.Add(Toggle(RowShowCategory, "ChartFormatPane_LabelCategory", format?.ShowCategoryName ?? chart.ShowDataLabelCategoryName));
        rows.Add(Toggle(RowShowSeries, "ChartFormatPane_LabelSeries", format?.ShowSeriesName ?? chart.ShowDataLabelSeriesName));
        rows.Add(Toggle(RowShowLegendKey, "ChartDataLabels_LegendKey", format?.ShowLegendKey ?? chart.ShowDataLabelLegendKey));
        if (ChartTypeSupport.SupportsPercentageDataLabels(chart.Type))
            rows.Add(Toggle(RowShowPercentage, "ChartFormatPane_LabelPercentage", format?.ShowPercentage ?? chart.ShowDataLabelPercentage));
        if (ChartTypeSupport.SupportsDataLabelsOverMaximum(chart.Type))
            rows.Add(Toggle(RowShowDataLabelsOverMaximum, "ChartFormatPane_ShowDataLabelsOverMaximum", chart.ShowDataLabelsOverMaximum));
        rows.Add(new ChartFormatPaneRow(
            RowLabelPosition,
            "ChartFormatPane_LabelPosition",
            ChartFormatRowKind.Choice,
            (format?.Position ?? chart.DataLabelPosition).ToString(),
            LabelPositionChoices));
    }

    /// <summary>Plans a series-scoped data-label removal without changing the chart-wide defaults.</summary>
    public static ChartLayoutOptions? PlanDeleteSeriesDataLabels(ChartModel chart, int seriesIndex)
    {
        ArgumentNullException.ThrowIfNull(chart);
        if (seriesIndex < 0)
            return null;

        var format = chart.SeriesDataLabelFormats.FirstOrDefault(candidate => candidate.SeriesIndex == seriesIndex);
        if (!IsSeriesDataLabelsVisible(chart, format))
            return null;

        return PlanSeriesDataLabelFormat(chart, seriesIndex, current => current with { IsDeleted = true });
    }

    private static ChartLayoutOptions PlanSeriesDataLabelFormat(
        ChartModel chart,
        int seriesIndex,
        Func<ChartSeriesDataLabelFormat, ChartSeriesDataLabelFormat> update)
    {
        var formats = chart.SeriesDataLabelFormats.ToList();
        var index = formats.FindIndex(format => format.SeriesIndex == seriesIndex);
        var current = index >= 0 ? formats[index] : new ChartSeriesDataLabelFormat(seriesIndex);
        var updated = update(current);
        if (index >= 0)
            formats[index] = updated;
        else
            formats.Add(updated);
        return new ChartLayoutOptions(SeriesDataLabelFormats: formats);
    }

    private static bool IsSeriesDataLabelsVisible(ChartModel chart, ChartSeriesDataLabelFormat? format)
    {
        if (format?.IsDeleted == true)
            return false;

        return HasAnyVisibleLabelComponent(chart, format) ||
            (format is null || !HasSeriesVisibilityOverrides(format)) && chart.ShowDataLabels;
    }

    private static bool HasAnyVisibleLabelComponent(ChartModel chart, ChartSeriesDataLabelFormat? format) =>
        (format?.ShowValue ?? chart.ShowDataLabelValue) ||
        (format?.ShowCategoryName ?? chart.ShowDataLabelCategoryName) ||
        (format?.ShowSeriesName ?? chart.ShowDataLabelSeriesName) ||
        (format?.ShowPercentage ?? chart.ShowDataLabelPercentage) ||
        (format?.ShowBubbleSize ?? chart.ShowDataLabelBubbleSize) ||
        (format?.ShowLegendKey ?? chart.ShowDataLabelLegendKey);

    private static bool HasSeriesVisibilityOverrides(ChartSeriesDataLabelFormat format) =>
        format.ShowValue is not null ||
        format.ShowCategoryName is not null ||
        format.ShowSeriesName is not null ||
        format.ShowPercentage is not null ||
        format.ShowBubbleSize is not null ||
        format.ShowLegendKey is not null;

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
        return TryNumber(text, min, max, out var parsed) &&
            parsed == Math.Truncate(parsed) &&
            (number = (int)parsed) == parsed;
    }
}
