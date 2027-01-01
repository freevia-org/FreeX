using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public sealed record ChartAxisPositionSettings(
    ChartAxisCrosses? Crosses, double? CrossesAt, bool? ReverseOrder)
{
    public static ChartAxisPositionSettings Read(ChartModel chart, bool horizontal, bool secondary = false) =>
        secondary ? new(chart.SecondaryAxisCrosses, chart.SecondaryAxisCrossesAt, chart.SecondaryAxisReverseOrder)
        : horizontal ? new(chart.XAxisCrosses, chart.XAxisCrossesAt, chart.XAxisReverseOrder)
        : new(chart.YAxisCrosses, chart.YAxisCrossesAt, chart.YAxisReverseOrder);

    public void Apply(ChartModel chart, bool horizontal, bool secondary = false)
    {
        if (secondary)
        {
            chart.SecondaryAxisCrosses = Crosses;
            chart.SecondaryAxisCrossesAt = CrossesAt;
            chart.SecondaryAxisReverseOrder = ReverseOrder;
        }
        else if (horizontal)
        {
            chart.XAxisCrosses = Crosses ?? ChartAxisCrosses.AutoZero;
            chart.XAxisCrossesAt = CrossesAt;
            chart.XAxisReverseOrder = ReverseOrder ?? false;
        }
        else
        {
            chart.YAxisCrosses = Crosses ?? ChartAxisCrosses.AutoZero;
            chart.YAxisCrossesAt = CrossesAt;
            chart.YAxisReverseOrder = ReverseOrder ?? false;
        }
    }
}

/// <summary>Optional trendline name, forecast periods and fixed intercept. Null members clear the corresponding setting.</summary>
public sealed record ChartTrendlineLabelFormat(string? Code, bool? SourceLinked);
public sealed record ChartDataLabelFormatEdit(string? Code, bool SourceLinked = false);
public sealed record ChartAxisFormatEdit(bool UseXAxis, bool UseSecondaryAxis, string? Code, bool SourceLinked = false);
public sealed record ChartAxisTitleFormatEdit(bool UseXAxis, bool UseSecondaryAxis, double? FontSize = null, CellColor? TextColor = null, bool EditColor = false);
public sealed record ChartAxisGridlineColors(CellColor? Major, CellColor? Minor);
public sealed record ChartTrendlineDetails(string? Name, double? Forward, double? Backward, double? Intercept)
{
    public ChartTrendlineLabelFormat? LabelFormat { get; init; }
}

public sealed record ChartAxisDisplayUnitSettings(
    ChartAxisDisplayUnit? Unit, double? CustomUnit, bool ShowLabel)
{
    public static ChartAxisDisplayUnitSettings Read(ChartModel chart, bool horizontal, bool secondary = false) =>
        secondary ? new(chart.SecondaryAxisDisplayUnit, chart.SecondaryAxisCustomDisplayUnit, chart.ShowSecondaryAxisDisplayUnitLabel)
        : horizontal ? new(chart.XAxisDisplayUnit, chart.XAxisCustomDisplayUnit, chart.ShowXAxisDisplayUnitLabel)
        : new(chart.YAxisDisplayUnit, chart.YAxisCustomDisplayUnit, chart.ShowYAxisDisplayUnitLabel);

    public void Apply(ChartModel chart, bool horizontal, bool secondary = false)
    {
        if (secondary)
        {
            chart.SecondaryAxisDisplayUnit = Unit;
            chart.SecondaryAxisCustomDisplayUnit = CustomUnit;
            chart.ShowSecondaryAxisDisplayUnitLabel = ShowLabel;
        }
        else if (horizontal)
        {
            chart.XAxisDisplayUnit = Unit;
            chart.XAxisCustomDisplayUnit = CustomUnit;
            chart.ShowXAxisDisplayUnitLabel = ShowLabel;
        }
        else
        {
            chart.YAxisDisplayUnit = Unit;
            chart.YAxisCustomDisplayUnit = CustomUnit;
            chart.ShowYAxisDisplayUnitLabel = ShowLabel;
        }
    }
}

public sealed record ChartLayoutOptions(
    string? Title = null,
    string? XAxisTitle = null,
    string? YAxisTitle = null,
    CellColor? ChartTitleTextColor = null,
    double? ChartTitleFontSize = null,
    CellColor? AxisTitleTextColor = null,
    double? AxisTitleFontSize = null,
    CellColor? ChartAreaFillColor = null,
    CellColor? PlotAreaFillColor = null,
    CellColor? PlotAreaBorderColor = null,
    double? PlotAreaBorderThickness = null,
    CellColor? LegendTextColor = null,
    CellColor? LegendFillColor = null,
    CellColor? LegendBorderColor = null,
    double? LegendBorderThickness = null,
    double? LegendFontSize = null,
    IReadOnlyList<ChartLegendEntryModel>? LegendEntries = null,
    double? DoughnutHoleSize = null,
    double? FirstSliceAngle = null,
    int? ExplodedSliceIndex = null,
    double? ExplodedSliceDistance = null,
    IReadOnlyList<ChartPointExplosion>? ExplodedSlices = null,
    double? XAxisMinimum = null,
    double? XAxisMaximum = null,
    double? XAxisMajorUnit = null,
    double? XAxisMinorUnit = null,
    bool? XAxisLogScale = null,
    ChartDataLabelNumberFormat? XAxisNumberFormat = null,
    bool? ShowXAxisMajorGridlines = null,
    bool? ShowXAxisMinorGridlines = null,
    bool? XAxisIsDateAxis = null,
    CellColor? XAxisMajorGridlineColor = null,
    CellColor? XAxisMinorGridlineColor = null,
    double? XAxisGridlineThickness = null,
    ChartAxisTickStyle? XAxisMajorTickStyle = null,
    ChartAxisTickStyle? XAxisMinorTickStyle = null,
    bool? ShowXAxisLabels = null,
    CellColor? XAxisLabelTextColor = null,
    double? XAxisLabelFontSize = null,
    double? XAxisLabelAngle = null,
    int? XAxisLabelSkip = null,
    int? XAxisTickMarkSkip = null,
    int? XAxisLabelOffset = null,
    CellColor? XAxisLineColor = null,
    double? XAxisLineThickness = null,
    double? YAxisMinimum = null,
    double? YAxisMaximum = null,
    double? YAxisMajorUnit = null,
    double? YAxisMinorUnit = null,
    bool? YAxisLogScale = null,
    ChartDataLabelNumberFormat? YAxisNumberFormat = null,
    bool? ShowYAxisMajorGridlines = null,
    bool? ShowYAxisMinorGridlines = null,
    CellColor? YAxisMajorGridlineColor = null,
    CellColor? YAxisMinorGridlineColor = null,
    double? YAxisGridlineThickness = null,
    ChartAxisTickStyle? YAxisMajorTickStyle = null,
    ChartAxisTickStyle? YAxisMinorTickStyle = null,
    bool? ShowYAxisLabels = null,
    CellColor? YAxisLabelTextColor = null,
    double? YAxisLabelFontSize = null,
    double? YAxisLabelAngle = null,
    CellColor? YAxisLineColor = null,
    double? YAxisLineThickness = null,
    bool ClearXAxisBounds = false,
    bool ClearYAxisBounds = false,
    ChartLegendPosition? LegendPosition = null,
    bool? LegendOverlay = null,
    bool? ShowLegend = null,
    bool? ShowDataLabels = null,
    ChartDataLabelPosition? DataLabelPosition = null,
    bool? ShowDataLabelValue = null,
    bool? ShowDataLabelLegendKey = null,
    bool? ShowDataLabelBubbleSize = null,
    bool? ShowDataLabelCategoryName = null,
    bool? ShowDataLabelSeriesName = null,
    bool? ShowDataLabelPercentage = null,
    ChartDataLabelSeparator? DataLabelSeparator = null,
    ChartDataLabelNumberFormat? DataLabelNumberFormat = null,
    bool? ShowDataLabelCallouts = null,
    CellColor? DataLabelFillColor = null,
    CellColor? DataLabelBorderColor = null,
    CellColor? DataLabelTextColor = null,
    double? DataLabelBorderThickness = null,
    double? DataLabelFontSize = null,
    double? DataLabelAngle = null,
    CellColor? DataLabelLeaderLineColor = null,
    double? DataLabelLeaderLineThickness = null,
    ChartLineDashStyle? DataLabelLeaderLineDashStyle = null,
    bool? ShowLinearTrendline = null,
    ChartTrendlineType? TrendlineType = null,
    int? TrendlinePeriod = null,
    int? TrendlineOrder = null,
    bool? ShowTrendlineEquation = null,
    bool? ShowTrendlineRSquared = null,
    CellColor? TrendlineColor = null,
    double? TrendlineThickness = null,
    ChartLineDashStyle? TrendlineDashStyle = null,
    bool? ShowErrorBars = null,
    ChartErrorBarKind? ErrorBarKind = null,
    ChartErrorBarDirection? ErrorBarDirection = null,
    double? ErrorBarValue = null,
    bool? ErrorBarEndCaps = null,
    CellColor? ErrorBarColor = null,
    double? ErrorBarThickness = null,
    ChartLineDashStyle? ErrorBarDashStyle = null,
    CellColor? DropLineColor = null,
    double? DropLineThickness = null,
    ChartLineDashStyle? DropLineDashStyle = null,
    CellColor? HighLowLineColor = null,
    double? HighLowLineThickness = null,
    ChartLineDashStyle? HighLowLineDashStyle = null,
    int? UpDownBarGapWidth = null,
    CellColor? UpBarFillColor = null,
    CellColor? UpBarBorderColor = null,
    double? UpBarBorderThickness = null,
    CellColor? DownBarFillColor = null,
    CellColor? DownBarBorderColor = null,
    double? DownBarBorderThickness = null,
    bool? ShowSecondaryAxis = null,
    IReadOnlyList<int>? SecondaryAxisSeriesIndexes = null,
    IReadOnlyList<int>? ComboLineSeriesIndexes = null,
    IReadOnlyList<ChartSeriesFormat>? SeriesFormats = null,
    IReadOnlyList<ChartSeriesDataLabelFormat>? SeriesDataLabelFormats = null,
    IReadOnlyList<ChartPointDataLabelFormat>? PointDataLabelFormats = null,
    bool? UseComboLineForSecondarySeries = null,
    int? BarGapWidth = null,
    int? BarOverlap = null,
    int? BubbleScale = null,
    bool? ShowNegativeBubbles = null,
    ChartBubbleSizeRepresents? BubbleSizeRepresents = null,
    WorkbookThemeColorReference? ChartAreaFillThemeColor = null,
    WorkbookThemeColorReference? PlotAreaFillThemeColor = null,
    WorkbookThemeColorReference? PlotAreaBorderThemeColor = null,
    WorkbookThemeColorReference? LegendTextThemeColor = null,
    WorkbookThemeColorReference? LegendFillThemeColor = null,
    WorkbookThemeColorReference? LegendBorderThemeColor = null,
    WorkbookThemeColorReference? DataLabelFillThemeColor = null,
    WorkbookThemeColorReference? DataLabelBorderThemeColor = null,
    WorkbookThemeColorReference? DataLabelTextThemeColor = null,
    WorkbookThemeColorReference? DataLabelLeaderLineThemeColor = null,
    WorkbookThemeColorReference? TrendlineThemeColor = null,
    WorkbookThemeColorReference? ErrorBarThemeColor = null,
    WorkbookThemeColorReference? DropLineThemeColor = null,
    WorkbookThemeColorReference? HighLowLineThemeColor = null,
    WorkbookThemeColorReference? UpBarFillThemeColor = null,
    WorkbookThemeColorReference? UpBarBorderThemeColor = null,
    WorkbookThemeColorReference? DownBarFillThemeColor = null,
    WorkbookThemeColorReference? DownBarBorderThemeColor = null,
    WorkbookThemeColorReference? ChartTitleTextThemeColor = null,
    WorkbookThemeColorReference? AxisTitleTextThemeColor = null,
    WorkbookThemeColorReference? XAxisLabelTextThemeColor = null,
    WorkbookThemeColorReference? YAxisLabelTextThemeColor = null,
    // io-chart-legend-6-3 (round 67): snapshot-only field, restored by RestoreLayout on undo.
    // Never set as forward input by a caller -- ApplyOptions derives chart.LegendPositionExplicit
    // itself (from options.LegendPosition being non-null), it does not read this back out of options.
    bool? LegendPositionExplicit = null)
{
    public bool ReplaceLinkedTitle { get; init; }
    public IReadOnlyList<int>? ComboScatterSeriesIndexes { get; init; }
    public IReadOnlyList<int>? ComboAreaSeriesIndexes { get; init; }
    public bool ReplaceLinkedXAxisTitle { get; init; }
    public bool ReplaceLinkedYAxisTitle { get; init; }
    public ChartAxisLabelAlignment? XAxisLabelAlignment { get; init; }
    public int? ThreeDRotationX { get; init; }
    public int? ThreeDHeightPercent { get; init; }
    public int? ThreeDRotationY { get; init; }
    public int? ThreeDDepthPercent { get; init; }
    public bool? ThreeDRightAngleAxes { get; init; }
    public int? ThreeDPerspective { get; init; }
    /// <summary>The secondary value axis title (null leaves it unchanged; empty clears it). Init-only so the positional constructor stays binary-compatible.</summary>
    public string? SecondaryAxisTitle { get; init; }
    public double? SecondaryAxisMinimum { get; init; }
    public double? SecondaryAxisMaximum { get; init; }
    public double? SecondaryAxisMajorUnit { get; init; }
    public double? SecondaryAxisMinorUnit { get; init; }
    public ChartAxisTickStyle? SecondaryAxisMajorTickStyle { get; init; }
    public ChartAxisTickStyle? SecondaryAxisMinorTickStyle { get; init; }
    public bool ClearXAxisMinorUnit { get; init; }
    public bool ClearYAxisMinorUnit { get; init; }
    public bool ClearSecondaryAxisMinorUnit { get; init; }
    public bool? SecondaryAxisLogScale { get; init; }
    public ChartDataLabelNumberFormat? SecondaryAxisNumberFormat { get; init; }
    public string? XAxisNumberFormatCode { get; init; }
    public string? YAxisNumberFormatCode { get; init; }
    public string? SecondaryAxisNumberFormatCode { get; init; }
    public string? DataLabelNumberFormatCode { get; init; }
    public bool? DataLabelNumberFormatSourceLinked { get; init; }
    public ChartDataLabelFormatEdit? DataLabelFormatEdit { get; init; }
    public ChartAxisFormatEdit? AxisFormatEdit { get; init; }
    public ChartAxisTitleFormatEdit? AxisTitleFormatEdit { get; init; }
    public bool? XAxisNumberFormatSourceLinked { get; init; }
    public bool? YAxisNumberFormatSourceLinked { get; init; }
    public bool? SecondaryAxisNumberFormatSourceLinked { get; init; }
    public bool ClearSecondaryAxisBounds { get; init; }
    // A settings value can clear either color to restore the automatic gridline color.
    public ChartAxisGridlineColors? XAxisGridlineColors { get; init; }
    public ChartAxisGridlineColors? YAxisGridlineColors { get; init; }

    // A settings value can explicitly clear the unit and custom divisor.
    public ChartAxisDisplayUnitSettings? XAxisDisplayUnits { get; init; }
    public ChartAxisDisplayUnitSettings? YAxisDisplayUnits { get; init; }
    public ChartAxisDisplayUnitSettings? SecondaryAxisDisplayUnits { get; init; }
    public ChartAxisPositionSettings? XAxisPosition { get; init; }
    public ChartAxisPositionSettings? YAxisPosition { get; init; }
    public ChartAxisPositionSettings? SecondaryAxisPosition { get; init; }

    /// <summary>Whether the chart title may overlap the plot; null leaves it unchanged.</summary>
    public bool? TitleOverlay { get; init; }
    public bool ClearLegendTextColor { get; init; }
    public bool? ChartTitleBold { get; init; }
    public bool ClearChartTitleTextColor { get; init; }
    public string? LegendFontFamily { get; init; }
    public bool ClearLegendFontFamily { get; init; }
    public bool? LegendBold { get; init; }
    public bool? LegendItalic { get; init; }
    public bool ClearLegendFillColor { get; init; }
    public bool ClearLegendBorderColor { get; init; }
    public bool ClearTrendlineColor { get; init; }

    /// <summary>Manual (dragged) position of the chart title; null leaves it unchanged. Init-only so the positional constructor stays binary-compatible.</summary>
    public ChartManualLayoutModel? TitleLayout { get; init; }

    /// <summary>Manual (dragged) position of the legend; null leaves it unchanged.</summary>
    public ChartManualLayoutModel? LegendLayout { get; init; }

    /// <summary>Manual position and size of the plot area; null leaves it unchanged.</summary>
    public ChartManualLayoutModel? PlotAreaLayout { get; init; }

    /// <summary>Manual (dragged) position of the category axis title; null leaves it unchanged.</summary>
    public ChartManualLayoutModel? XAxisTitleLayout { get; init; }

    /// <summary>Manual (dragged) position of the value axis title; null leaves it unchanged.</summary>
    public ChartManualLayoutModel? YAxisTitleLayout { get; init; }
    public ChartManualLayoutModel? SecondaryAxisTitleLayout { get; init; }
    internal string? SecondaryAxisTitleVerbatimXml { get; init; }
    internal string? TitleFormula { get; init; }
    internal bool AutoTitleDeleted { get; init; }
    internal bool AutoTitleKept { get; init; }
    internal string? TitleVerbatimXml { get; init; }
    internal string? XAxisTitleVerbatimXml { get; init; }
    internal string? YAxisTitleVerbatimXml { get; init; }
    internal double? XAxisTitleFontSize { get; init; }
    internal double? YAxisTitleFontSize { get; init; }
    internal CellColor? XAxisTitleTextColor { get; init; }
    internal CellColor? YAxisTitleTextColor { get; init; }
    internal CellColor? SecondaryAxisTitleTextColor { get; init; }
    internal WorkbookThemeColorReference? XAxisTitleTextThemeColor { get; init; }
    internal WorkbookThemeColorReference? YAxisTitleTextThemeColor { get; init; }
    internal WorkbookThemeColorReference? SecondaryAxisTitleTextThemeColor { get; init; }
    public double? SecondaryAxisTitleFontSize { get; init; }
    public double? SecondaryAxisLabelFontSize { get; init; }
    public CellColor? SecondaryAxisLabelTextColor { get; init; }
    public WorkbookThemeColorReference? SecondaryAxisLabelTextThemeColor { get; init; }
    public bool ClearXAxisLabelTextColor { get; init; }
    public bool ClearYAxisLabelTextColor { get; init; }
    public bool ClearSecondaryAxisLabelTextColor { get; init; }
    public bool ClearSecondaryAxisLabelFontSize { get; init; }
    public bool ClearSecondaryAxisLineThickness { get; init; }
    public double? SecondaryAxisLabelAngle { get; init; }
    public ChartAxisTickLabelPosition? XAxisTickLabelPosition { get; init; }
    public ChartAxisTickLabelPosition? YAxisTickLabelPosition { get; init; }
    public ChartAxisTickLabelPosition? SecondaryAxisTickLabelPosition { get; init; }
    public bool? SecondaryAxisShowLabels { get; init; }
    public CellColor? SecondaryAxisLineColor { get; init; }
    public double? SecondaryAxisLineThickness { get; init; }
    public bool? XAxisLineSuppressed { get; init; }
    public bool? YAxisLineSuppressed { get; init; }
    public bool? SecondaryAxisLineSuppressed { get; init; }
    public bool ClearXAxisLineColor { get; init; }
    public bool ClearYAxisLineColor { get; init; }
    public bool ClearSecondaryAxisLineColor { get; init; }

    /// <summary>Manual layouts to drop back to automatic placement (Excel's Reset to Match Style).</summary>
    public ChartManualLayoutTargets ClearManualLayouts { get; init; }

    /// <summary>
    /// When set, the <c>ShowLinearTrendline</c>/<c>Trendline*</c> options edit (or add, or with
    /// <c>ShowLinearTrendline: false</c> remove) only the trendline of this series (the <c>c:idx</c>),
    /// the way Excel's per-series trendlines work; other series keep theirs. When null the options keep
    /// their chart-wide "every series" meaning.
    /// </summary>
    public int? TrendlineTargetSeriesIndex { get; init; }

    /// <summary>Error-bar counterpart of <see cref="TrendlineTargetSeriesIndex"/>.</summary>
    public int? ErrorBarTargetSeriesIndex { get; init; }

    /// <summary>Replaces custom error-bar references and their cached values.</summary>
    public ChartErrorBarRanges? ErrorBarRanges { get; init; }

    /// <summary>Replaces the optional trendline name, forecast and intercept settings.</summary>
    public ChartTrendlineDetails? TrendlineDetails { get; init; }

    /// <summary>Replaces the per-series trendline entries wholesale (also the undo snapshot); null leaves them unchanged.</summary>
    public IReadOnlyList<ChartSeriesTrendline>? SeriesTrendlines { get; init; }

    /// <summary>Replaces preserved additional trendlines, including in undo snapshots.</summary>
    public IReadOnlyList<ChartSeriesRawXmlEntry>? AdditionalSeriesTrendlinesXml { get; init; }

    /// <summary>Replaces preserved additional error bars, including in undo snapshots.</summary>
    public IReadOnlyList<ChartSeriesRawXmlEntry>? AdditionalSeriesErrorBarsXml { get; init; }

    /// <summary>Replaces the per-series error-bar entries wholesale (also the undo snapshot); null leaves them unchanged.</summary>
    public IReadOnlyList<ChartSeriesErrorBars>? SeriesErrorBars { get; init; }

    /// <summary>Replaces explicit surface-band formats wholesale (also used by the command undo snapshot).</summary>
    public IReadOnlyList<ChartSurfaceBandFormatModel>? SurfaceBandFormats { get; init; }
}

/// <summary>The chart elements whose manual layout <see cref="ChartLayoutOptions.ClearManualLayouts"/> can reset.</summary>
[Flags]
public enum ChartManualLayoutTargets
{
    None = 0,
    Title = 1,
    Legend = 2,
    PlotArea = 4,
    XAxisTitle = 8,
    YAxisTitle = 16,
    SecondaryAxisTitle = 32,
}

public sealed partial class SetChartLayoutCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly Guid _chartId;
    private readonly ChartLayoutOptions _options;
    private ChartLayoutOptions? _previous;

    public string Label => "Format Chart Layout";

    public SetChartLayoutCommand(SheetId sheetId, Guid chartId, ChartLayoutOptions options)
    {
        _sheetId = sheetId;
        _chartId = chartId;
        _options = options;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (!ChartCommandGuards.TryFindChart(sheet, _chartId, out var chart))
            return ChartCommandGuards.ChartNotFound();

        // R112-model-drawing-object-lock-1-1: layer in the per-chart Locked override so an
        // author-unlocked chart's layout stays editable even while the sheet blocks "Edit objects".
        if (ChartCommandGuards.RejectIfEditObjectsBlocked(sheet, chart) is { } protectedOutcome)
            return protectedOutcome;

        // r210: an equal-value setter -- see SetChartStyleCommand.
        // Capture returns the same record type the options come in, so this is a value compare.
        if (Capture(chart) == _options)
            return new CommandOutcome(true, IsNoOp: true);

        _previous = Capture(chart);
        _previousThreeDView = chart.ThreeDView is { } view
            ? new Chart3DViewModel
            {
                RotationX = view.RotationX,
                HeightPercent = view.HeightPercent,
                RotationY = view.RotationY,
                DepthPercent = view.DepthPercent,
                RightAngleAxes = view.RightAngleAxes,
                Perspective = view.Perspective,
            }
            : null;
        _previousThreeDViewCaptured = true;
        ApplyOptions(chart, _options);
        return new CommandOutcome(true, AffectedCells: [chart.DataRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (_previous is null)
            return;

        if (!ChartCommandGuards.TryFindChart(ctx.GetSheet(_sheetId), _chartId, out var chart))
            return;

        RestoreLayout(chart, _previous);
        if (_previousThreeDViewCaptured)
        {
            chart.ThreeDView = _previousThreeDView is { } view
                ? new Chart3DViewModel
                {
                    RotationX = view.RotationX,
                    HeightPercent = view.HeightPercent,
                    RotationY = view.RotationY,
                    DepthPercent = view.DepthPercent,
                    RightAngleAxes = view.RightAngleAxes,
                    Perspective = view.Perspective,
                }
                : null;
        }
    }

    private static ChartLayoutOptions Capture(ChartModel chart) =>
        new(
            chart.Title,
            chart.XAxisTitle,
            chart.YAxisTitle,
            chart.ChartTitleTextColor,
            chart.ChartTitleFontSize,
            chart.AxisTitleTextColor,
            chart.AxisTitleFontSize,
            chart.ChartAreaFillColor,
            chart.PlotAreaFillColor,
            chart.PlotAreaBorderColor,
            chart.PlotAreaBorderThickness,
            chart.LegendTextColor,
            chart.LegendFillColor,
            chart.LegendBorderColor,
            chart.LegendBorderThickness,
            chart.LegendFontSize,
            chart.LegendEntries.ToArray(),
            chart.DoughnutHoleSize,
            chart.FirstSliceAngle,
            chart.ExplodedSliceIndex,
            chart.ExplodedSliceDistance,
            chart.ExplodedSlices.ToArray(),
            chart.XAxisMinimum,
            chart.XAxisMaximum,
            chart.XAxisMajorUnit,
            chart.XAxisMinorUnit,
            chart.XAxisLogScale,
            chart.XAxisNumberFormat,
            chart.ShowXAxisMajorGridlines,
            chart.ShowXAxisMinorGridlines,
            chart.XAxisIsDateAxis,
            chart.XAxisMajorGridlineColor,
            chart.XAxisMinorGridlineColor,
            chart.XAxisGridlineThickness,
            chart.XAxisMajorTickStyle,
            chart.XAxisMinorTickStyle,
            chart.ShowXAxisLabels,
            chart.XAxisLabelTextColor,
            chart.XAxisLabelFontSizeOverride,
            chart.XAxisLabelAngle,
            chart.XAxisLabelSkip,
            chart.XAxisTickMarkSkip,
            chart.XAxisLabelOffset,
            chart.XAxisLineColor,
            chart.XAxisLineThickness,
            chart.YAxisMinimum,
            chart.YAxisMaximum,
            chart.YAxisMajorUnit,
            chart.YAxisMinorUnit,
            chart.YAxisLogScale,
            chart.YAxisNumberFormat,
            chart.ShowYAxisMajorGridlines,
            chart.ShowYAxisMinorGridlines,
            chart.YAxisMajorGridlineColor,
            chart.YAxisMinorGridlineColor,
            chart.YAxisGridlineThickness,
            chart.YAxisMajorTickStyle,
            chart.YAxisMinorTickStyle,
            chart.ShowYAxisLabels,
            chart.YAxisLabelTextColor,
            chart.YAxisLabelFontSizeOverride,
            chart.YAxisLabelAngle,
            chart.YAxisLineColor,
            chart.YAxisLineThickness,
            false,
            false,
            chart.LegendPosition,
            chart.LegendOverlay,
            chart.ShowLegend,
            chart.ShowDataLabels,
            chart.DataLabelPosition,
            chart.ShowDataLabelValue,
            chart.ShowDataLabelLegendKey,
            chart.ShowDataLabelBubbleSize,
            chart.ShowDataLabelCategoryName,
            chart.ShowDataLabelSeriesName,
            chart.ShowDataLabelPercentage,
            chart.DataLabelSeparator,
            chart.DataLabelNumberFormat,
            chart.ShowDataLabelCallouts,
            chart.DataLabelFillColor,
            chart.DataLabelBorderColor,
            chart.DataLabelTextColor,
            chart.DataLabelBorderThickness,
            chart.DataLabelFontSize,
            chart.DataLabelAngle,
            chart.DataLabelLeaderLineColor,
            chart.DataLabelLeaderLineThickness,
            chart.DataLabelLeaderLineDashStyle,
            chart.ShowLinearTrendline,
            chart.TrendlineType,
            chart.TrendlinePeriod,
            chart.TrendlineOrder,
            chart.ShowTrendlineEquation,
            chart.ShowTrendlineRSquared,
            chart.TrendlineColor,
            chart.TrendlineThickness,
            chart.TrendlineDashStyle,
            chart.ShowErrorBars,
            chart.ErrorBarKind,
            chart.ErrorBarDirection,
            chart.ErrorBarValue,
            chart.ErrorBarEndCaps,
            chart.ErrorBarColor,
            chart.ErrorBarThickness,
            chart.ErrorBarDashStyle,
            chart.DropLineColor,
            chart.DropLineThickness,
            chart.DropLineDashStyle,
            chart.HighLowLineColor,
            chart.HighLowLineThickness,
            chart.HighLowLineDashStyle,
            chart.UpDownBarGapWidth,
            chart.UpBarFillColor,
            chart.UpBarBorderColor,
            chart.UpBarBorderThickness,
            chart.DownBarFillColor,
            chart.DownBarBorderColor,
            chart.DownBarBorderThickness,
            chart.ShowSecondaryAxis,
            chart.SecondaryAxisSeriesIndexes.ToArray(),
            chart.ComboLineSeriesIndexes.ToArray(),
            chart.SeriesFormats.ToArray(),
            chart.SeriesDataLabelFormats.ToArray(),
            chart.PointDataLabelFormats.ToArray(),
            chart.UseComboLineForSecondarySeries,
            BarGapWidth: chart.BarGapWidth,
            BarOverlap: chart.BarOverlap,
            BubbleScale: chart.BubbleScale,
            ShowNegativeBubbles: chart.ShowNegativeBubbles,
            BubbleSizeRepresents: chart.BubbleSizeRepresents,
            ChartAreaFillThemeColor: chart.ChartAreaFillThemeColor,
            PlotAreaFillThemeColor: chart.PlotAreaFillThemeColor,
            PlotAreaBorderThemeColor: chart.PlotAreaBorderThemeColor,
            LegendTextThemeColor: chart.LegendTextThemeColor,
            LegendFillThemeColor: chart.LegendFillThemeColor,
            LegendBorderThemeColor: chart.LegendBorderThemeColor,
            DataLabelFillThemeColor: chart.DataLabelFillThemeColor,
            DataLabelBorderThemeColor: chart.DataLabelBorderThemeColor,
            DataLabelTextThemeColor: chart.DataLabelTextThemeColor,
            DataLabelLeaderLineThemeColor: chart.DataLabelLeaderLineThemeColor,
            TrendlineThemeColor: chart.TrendlineThemeColor,
            ErrorBarThemeColor: chart.ErrorBarThemeColor,
            DropLineThemeColor: chart.DropLineThemeColor,
            HighLowLineThemeColor: chart.HighLowLineThemeColor,
            UpBarFillThemeColor: chart.UpBarFillThemeColor,
            UpBarBorderThemeColor: chart.UpBarBorderThemeColor,
            DownBarFillThemeColor: chart.DownBarFillThemeColor,
            DownBarBorderThemeColor: chart.DownBarBorderThemeColor,
            ChartTitleTextThemeColor: chart.ChartTitleTextThemeColor,
            AxisTitleTextThemeColor: chart.AxisTitleTextThemeColor,
            XAxisLabelTextThemeColor: chart.XAxisLabelTextThemeColor,
            YAxisLabelTextThemeColor: chart.YAxisLabelTextThemeColor,
            LegendPositionExplicit: chart.LegendPositionExplicit)
        {
            XAxisPosition = ChartAxisPositionSettings.Read(chart, true),
            YAxisPosition = ChartAxisPositionSettings.Read(chart, false),
            SecondaryAxisPosition = ChartAxisPositionSettings.Read(chart, false, true),
            XAxisDisplayUnits = ChartAxisDisplayUnitSettings.Read(chart, true),
            YAxisDisplayUnits = ChartAxisDisplayUnitSettings.Read(chart, false),
            SecondaryAxisDisplayUnits = ChartAxisDisplayUnitSettings.Read(chart, false, true),
            XAxisLabelAlignment = chart.XAxisLabelAlignment,
            SecondaryAxisTitle = chart.SecondaryAxisTitle,
            SecondaryAxisTitleLayout = chart.SecondaryAxisTitleLayout,
            SecondaryAxisTitleVerbatimXml = chart.SecondaryAxisTitleVerbatimXml,
            TitleFormula = chart.TitleFormula,
            AutoTitleDeleted = chart.AutoTitleDeleted,
            AutoTitleKept = chart.AutoTitleKept,
            TitleVerbatimXml = chart.TitleVerbatimXml,
            XAxisTitleVerbatimXml = chart.XAxisTitleVerbatimXml,
            YAxisTitleVerbatimXml = chart.YAxisTitleVerbatimXml,
            XAxisTitleFontSize = chart.XAxisTitleFontSize,
            YAxisTitleFontSize = chart.YAxisTitleFontSize,
            XAxisTitleTextColor = chart.XAxisTitleTextColor,
            YAxisTitleTextColor = chart.YAxisTitleTextColor,
            SecondaryAxisTitleTextColor = chart.SecondaryAxisTitleTextColor,
            XAxisTitleTextThemeColor = chart.XAxisTitleTextThemeColor,
            YAxisTitleTextThemeColor = chart.YAxisTitleTextThemeColor,
            SecondaryAxisTitleTextThemeColor = chart.SecondaryAxisTitleTextThemeColor,
            SecondaryAxisTitleFontSize = chart.SecondaryAxisTitleFontSize,
            SecondaryAxisLabelFontSize = chart.SecondaryAxisLabelFontSize,
            SecondaryAxisLabelTextColor = chart.SecondaryAxisLabelTextColor,
            SecondaryAxisLabelTextThemeColor = chart.SecondaryAxisLabelTextThemeColor,
            SecondaryAxisLabelAngle = chart.SecondaryAxisLabelAngle,
            XAxisTickLabelPosition = chart.XAxisTickLabelPosition,
            YAxisTickLabelPosition = chart.YAxisTickLabelPosition,
            SecondaryAxisTickLabelPosition = chart.SecondaryAxisTickLabelPosition,
            SecondaryAxisShowLabels = chart.SecondaryAxisShowLabels,
            XAxisLineSuppressed = chart.XAxisLineSuppressed,
            YAxisLineSuppressed = chart.YAxisLineSuppressed,
            SecondaryAxisLineSuppressed = chart.SecondaryAxisLineSuppressed,
            SecondaryAxisLineColor = chart.SecondaryAxisLineColor,
            SecondaryAxisLineThickness = chart.SecondaryAxisLineThickness,
            SecondaryAxisMajorTickStyle = chart.SecondaryAxisMajorTickStyle,
            SecondaryAxisMinorTickStyle = chart.SecondaryAxisMinorTickStyle,
            SecondaryAxisMinimum = chart.SecondaryAxisMinimum,
            SecondaryAxisMaximum = chart.SecondaryAxisMaximum,
            SecondaryAxisMajorUnit = chart.SecondaryAxisMajorUnit,
            SecondaryAxisMinorUnit = chart.SecondaryAxisMinorUnit,
            SecondaryAxisLogScale = chart.SecondaryAxisLogScale,
            SecondaryAxisNumberFormat = chart.SecondaryAxisNumberFormat,
            XAxisNumberFormatCode = chart.XAxisNumberFormatCode,
            YAxisNumberFormatCode = chart.YAxisNumberFormatCode,
            SecondaryAxisNumberFormatCode = chart.SecondaryAxisNumberFormatCode,
            DataLabelNumberFormatCode = chart.DataLabelNumberFormatCode,
            DataLabelNumberFormatSourceLinked = chart.DataLabelNumberFormatSourceLinked,
            XAxisNumberFormatSourceLinked = chart.XAxisNumberFormatSourceLinked,
            YAxisNumberFormatSourceLinked = chart.YAxisNumberFormatSourceLinked,
            ComboScatterSeriesIndexes = chart.ComboScatterSeriesIndexes.ToArray(),
            ComboAreaSeriesIndexes = chart.ComboAreaSeriesIndexes.ToArray(),
            SecondaryAxisNumberFormatSourceLinked = chart.SecondaryAxisNumberFormatSourceLinked,
            TitleOverlay = chart.TitleOverlay,
            TitleLayout = chart.TitleLayout,
            LegendLayout = chart.LegendLayout,
            PlotAreaLayout = chart.PlotAreaLayout,
            XAxisTitleLayout = chart.XAxisTitleLayout,
            YAxisTitleLayout = chart.YAxisTitleLayout,
            SeriesTrendlines = chart.SeriesTrendlines.ToArray(),
            TrendlineDetails = new(chart.TrendlineName, chart.TrendlineForward, chart.TrendlineBackward, chart.TrendlineIntercept)
            {
                LabelFormat = new(chart.TrendlineLabelNumberFormatCode, chart.TrendlineLabelNumberFormatSourceLinked)
            },
            AdditionalSeriesTrendlinesXml = chart.AdditionalSeriesTrendlinesXml.ToArray(),
            ChartTitleBold = chart.ChartTitleBold,
            LegendFontFamily = chart.LegendFontFamily,
            LegendBold = chart.LegendBold,
            LegendItalic = chart.LegendItalic,
            SeriesErrorBars = chart.SeriesErrorBars.ToArray(),
            AdditionalSeriesErrorBarsXml = chart.AdditionalSeriesErrorBarsXml.ToArray(),
            ErrorBarRanges = new(chart.ErrorBarPlusRangeFormula, chart.ErrorBarMinusRangeFormula,
                chart.ErrorBarPlusRangeCacheXml, chart.ErrorBarMinusRangeCacheXml),
            SurfaceBandFormats = chart.SurfaceBandFormats
                .Select(band => new ChartSurfaceBandFormatModel(band.Index, new ChartSurfaceFormatModel
                {
                    NoFill = band.Format.NoFill,
                    FillColor = band.Format.FillColor,
                    FillThemeColor = band.Format.FillThemeColor,
                    BorderColor = band.Format.BorderColor,
                    BorderThemeColor = band.Format.BorderThemeColor,
                    BorderThickness = band.Format.BorderThickness,
                }))
                .ToArray(),
        };

}
