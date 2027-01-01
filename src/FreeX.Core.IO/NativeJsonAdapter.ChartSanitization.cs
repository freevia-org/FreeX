using FreeX.Core.Model;

namespace FreeX.Core.IO;

public sealed partial class NativeJsonAdapter
{
    private static void SanitizeLoadedChart(ChartModel chart)
    {
        chart.Type = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.Type, ChartType.Column);
        chart.ChartDefaultFontSize = Math.Clamp(chart.ChartDefaultFontSize, 6, 72);
        chart.ChartTitleFontSize = Math.Clamp(chart.ChartTitleFontSize, 6, 72);
        chart.AxisTitleFontSize = Math.Clamp(chart.AxisTitleFontSize, 6, 72);
        chart.BlankDisplayMode = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.BlankDisplayMode, ChartBlankDisplayMode.Gap);
        if (!ChartTypeSupport.SupportsAxes(chart.Type))
        {
            chart.XAxisTitle = null;
            chart.YAxisTitle = null;
            chart.AxisTitleTextColor = null;
            chart.AxisTitleTextThemeColor = null;
            chart.AxisTitleFontSize = 12;
        }
        chart.PlotAreaBorderThickness = Math.Clamp(chart.PlotAreaBorderThickness, 0, 10);
        chart.LegendBorderThickness = Math.Clamp(chart.LegendBorderThickness, 0, 10);
        chart.ChartAreaBorderThickness = ClampNullableDouble(chart.ChartAreaBorderThickness, 0, 10);
        chart.LegendFontSize = Math.Clamp(chart.LegendFontSize, 6, 72);
        chart.DoughnutHoleSize = Math.Clamp(chart.DoughnutHoleSize, 0.1, 0.9);
        chart.FirstSliceAngle = NormalizeChartAngle(chart.FirstSliceAngle);
        chart.ExplodedSliceDistance = Math.Clamp(chart.ExplodedSliceDistance, 0, 0.5);
        if (!ChartTypeSupport.SupportsDoughnutHoleSize(chart.Type))
            chart.DoughnutHoleSize = 0.55;
        chart.OfPieSplitType = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.OfPieSplitType, ChartOfPieSplitType.Auto);
        if (chart.OfPieSplitPosition is { } splitPosition && !double.IsFinite(splitPosition))
            chart.OfPieSplitPosition = null;
        chart.OfPieCustomSplitPoints = chart.OfPieCustomSplitPoints.Where(index => index >= 0).Distinct().Order().ToList();
        chart.OfPieSecondPlotSize = Math.Clamp(chart.OfPieSecondPlotSize, 5, 200);
        chart.OfPieGapWidth = Math.Clamp(chart.OfPieGapWidth, 0, 500);
        if (!ChartTypeSupport.SupportsFirstSliceAngle(chart.Type))
            chart.FirstSliceAngle = 0;
        if (!ChartTypeSupport.SupportsExplodedSlices(chart.Type))
        {
            chart.ExplodedSliceIndex = -1;
            chart.ExplodedSliceDistance = 0.1;
        }
        chart.XAxisMajorUnit = ClampPositiveAxisUnit(chart.XAxisMajorUnit);
        chart.XAxisMinorUnit = ClampPositiveAxisUnit(chart.XAxisMinorUnit);
        chart.XAxisNumberFormat = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.XAxisNumberFormat, ChartDataLabelNumberFormat.General);
        chart.XAxisNumberFormatCode = string.IsNullOrWhiteSpace(chart.XAxisNumberFormatCode) ? null : chart.XAxisNumberFormatCode;
        chart.XAxisGridlineThickness = Math.Clamp(chart.XAxisGridlineThickness, 0.25, 10);
        chart.XAxisMinorGridlineThickness = chart.XAxisMinorGridlineThickness is { } xaxisWidth && double.IsFinite(xaxisWidth)
            ? Math.Clamp(xaxisWidth, 0.25, 10) : null;
        chart.XAxisMajorTickStyle = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.XAxisMajorTickStyle, ChartAxisTickStyle.Outside);
        chart.XAxisMinorTickStyle = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.XAxisMinorTickStyle, ChartAxisTickStyle.None);
        chart.XAxisTickLabelPosition = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.XAxisTickLabelPosition, ChartAxisTickLabelPosition.NextTo);
        chart.XAxisLabelAlignment = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.XAxisLabelAlignment, ChartAxisLabelAlignment.Center);
        chart.XAxisBaseTimeUnit = NativeJsonValueSanitizer.ValidNullableEnumOrNull(chart.XAxisBaseTimeUnit);
        chart.XAxisMajorTimeUnit = NativeJsonValueSanitizer.ValidNullableEnumOrNull(chart.XAxisMajorTimeUnit);
        chart.XAxisMinorTimeUnit = NativeJsonValueSanitizer.ValidNullableEnumOrNull(chart.XAxisMinorTimeUnit);
        chart.XAxisCrosses = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.XAxisCrosses, ChartAxisCrosses.AutoZero);
        chart.XAxisCrossBetween = NativeJsonValueSanitizer.ValidNullableEnumOrNull(chart.XAxisCrossBetween);
        chart.XAxisDisplayUnit = NativeJsonValueSanitizer.ValidNullableEnumOrNull(chart.XAxisDisplayUnit);
        if (chart.XAxisLabelFontSizeOverride is { } xSize)
            chart.XAxisLabelFontSizeOverride = Math.Clamp(xSize, 6, 72);
        chart.XAxisLabelAngle = Math.Clamp(chart.XAxisLabelAngle, -90, 90);
        chart.XAxisLabelSkip = Math.Max(0, chart.XAxisLabelSkip);
        chart.XAxisTickMarkSkip = Math.Max(0, chart.XAxisTickMarkSkip);
        chart.XAxisLabelOffset = Math.Clamp(chart.XAxisLabelOffset, 0, 1000);
        chart.XAxisLineThickness = Math.Clamp(chart.XAxisLineThickness, 0.5, 10);
        chart.YAxisMajorUnit = ClampPositiveAxisUnit(chart.YAxisMajorUnit);
        chart.YAxisMinorUnit = ClampPositiveAxisUnit(chart.YAxisMinorUnit);
        chart.YAxisNumberFormat = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.YAxisNumberFormat, ChartDataLabelNumberFormat.General);
        chart.YAxisNumberFormatCode = string.IsNullOrWhiteSpace(chart.YAxisNumberFormatCode) ? null : chart.YAxisNumberFormatCode;
        chart.YAxisGridlineThickness = Math.Clamp(chart.YAxisGridlineThickness, 0.25, 10);
        chart.YAxisMinorGridlineThickness = chart.YAxisMinorGridlineThickness is { } yaxisWidth && double.IsFinite(yaxisWidth)
            ? Math.Clamp(yaxisWidth, 0.25, 10) : null;
        chart.YAxisMajorTickStyle = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.YAxisMajorTickStyle, ChartAxisTickStyle.Outside);
        chart.YAxisMinorTickStyle = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.YAxisMinorTickStyle, ChartAxisTickStyle.None);
        chart.YAxisTickLabelPosition = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.YAxisTickLabelPosition, ChartAxisTickLabelPosition.NextTo);
        chart.YAxisCrosses = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.YAxisCrosses, ChartAxisCrosses.AutoZero);
        chart.YAxisCrossBetween = NativeJsonValueSanitizer.ValidNullableEnumOrNull(chart.YAxisCrossBetween);
        chart.YAxisDisplayUnit = NativeJsonValueSanitizer.ValidNullableEnumOrNull(chart.YAxisDisplayUnit);
        if (chart.YAxisLabelFontSizeOverride is { } ySize)
            chart.YAxisLabelFontSizeOverride = Math.Clamp(ySize, 6, 72);
        chart.YAxisLabelAngle = Math.Clamp(chart.YAxisLabelAngle, -90, 90);
        chart.YAxisLineThickness = Math.Clamp(chart.YAxisLineThickness, 0.5, 10);
        chart.SecondaryAxisNumberFormat = NativeJsonValueSanitizer.ValidEnumOrDefault(
            chart.SecondaryAxisNumberFormat, ChartDataLabelNumberFormat.General);
        chart.SecondaryAxisNumberFormatCode = string.IsNullOrWhiteSpace(chart.SecondaryAxisNumberFormatCode)
            ? null : chart.SecondaryAxisNumberFormatCode;
        chart.SecondaryAxisMajorTickStyle = NativeJsonValueSanitizer.ValidNullableEnumOrNull(chart.SecondaryAxisMajorTickStyle);
        chart.SecondaryAxisMinorTickStyle = NativeJsonValueSanitizer.ValidNullableEnumOrNull(chart.SecondaryAxisMinorTickStyle);
        chart.SecondaryAxisCrosses = NativeJsonValueSanitizer.ValidNullableEnumOrNull(chart.SecondaryAxisCrosses);
        chart.SecondaryAxisCrossBetween = NativeJsonValueSanitizer.ValidNullableEnumOrNull(chart.SecondaryAxisCrossBetween);
        chart.SecondaryAxisDisplayUnit = NativeJsonValueSanitizer.ValidNullableEnumOrNull(chart.SecondaryAxisDisplayUnit);
        chart.SecondaryAxisTitleFontSize = ClampNullableDouble(chart.SecondaryAxisTitleFontSize, 6, 72);
        chart.SecondaryAxisLabelFontSize = ClampNullableDouble(chart.SecondaryAxisLabelFontSize, 6, 72);
        chart.SecondaryAxisLabelAngle = ClampNullableDouble(chart.SecondaryAxisLabelAngle, -90, 90);
        chart.SecondaryAxisTickLabelPosition = NativeJsonValueSanitizer.ValidNullableEnumOrNull(chart.SecondaryAxisTickLabelPosition);
        chart.SecondaryAxisLineThickness = ClampNullableDouble(chart.SecondaryAxisLineThickness, 0.5, 10);
        chart.SecondaryAxisCustomDisplayUnit = PositiveFiniteOrNull(chart.SecondaryAxisCustomDisplayUnit);
        chart.SecondaryAxisMajorUnit = PositiveFiniteOrNull(chart.SecondaryAxisMajorUnit);
        chart.SecondaryAxisMinorUnit = PositiveFiniteOrNull(chart.SecondaryAxisMinorUnit);
        if (!ChartTypeSupport.SupportsAxes(chart.Type))
        {
            ClearXAxisBounds(chart);
            ClearYAxisBounds(chart);
        }
        else
        {
            if (!ChartTypeSupport.SupportsXAxisBounds(chart.Type))
                ClearXAxisValueBounds(chart, keepDateAxisUnits: chart.XAxisIsDateAxis);
            if (!ChartTypeSupport.SupportsYAxisBounds(chart.Type))
                ClearYAxisValueBounds(chart);
        }
        chart.LegendPosition = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.LegendPosition, ChartLegendPosition.Right);
        chart.XAxisPosition = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.XAxisPosition, ChartAxisPosition.Bottom);
        chart.YAxisPosition = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.YAxisPosition, ChartAxisPosition.Left);
        chart.DataLabelPosition = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.DataLabelPosition, ChartDataLabelPosition.BestFit);
        chart.DataLabelSeparator = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.DataLabelSeparator, ChartDataLabelSeparator.Comma);
        chart.DataLabelNumberFormat = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.DataLabelNumberFormat, ChartDataLabelNumberFormat.General);
        chart.DataLabelNumberFormatCode = string.IsNullOrWhiteSpace(chart.DataLabelNumberFormatCode) ? null : chart.DataLabelNumberFormatCode;
        chart.DrawingAnchorKind = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.DrawingAnchorKind, ChartDrawingAnchorKind.Absolute);
        if (chart.DrawingAnchorEditAs is { } drawingAnchorEditAs && !Enum.IsDefined(drawingAnchorEditAs))
            chart.DrawingAnchorEditAs = null;
        chart.StockSubtype = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.StockSubtype, StockChartSubtype.HighLowClose);
        chart.LineGrouping = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.LineGrouping, ChartLineGrouping.Standard);
        chart.BarShape = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.BarShape, ChartBarShape.Box);
        chart.SeriesBarShapes = chart.SeriesBarShapes
            .Where(entry => entry.Key >= 0 && Enum.IsDefined(entry.Value))
            .ToDictionary(entry => entry.Key, entry => entry.Value);
        if (chart.Type is not (ChartType.ThreeDColumn or ChartType.ThreeDBar))
        {
            chart.BarShape = ChartBarShape.Box;
            chart.SeriesBarShapes = [];
        }

        if (chart.Type is not (ChartType.Surface or ChartType.ThreeDSurface))
            chart.SurfaceWireframe = false;
        if (chart.Type != ChartType.Stock)
            chart.StockSubtype = StockChartSubtype.HighLowClose;
        chart.PivotSourceFormatId = ClampNullableInt(chart.PivotSourceFormatId, 0, int.MaxValue);
        chart.BubbleScale = Math.Clamp(chart.BubbleScale, 0, 300);
        chart.BubbleSizeRepresents = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.BubbleSizeRepresents, ChartBubbleSizeRepresents.Area);
        if (chart.Type != ChartType.Bubble)
        {
            chart.BubbleScale = 100;
            chart.ShowNegativeBubbles = false;
            chart.BubbleSizeRepresents = ChartBubbleSizeRepresents.Area;
        }
        if (chart.ThreeDView is { } threeDView)
        {
            threeDView.RotationX = ClampNullableInt(threeDView.RotationX, -90, 90);
            threeDView.HeightPercent = ClampNullableInt(threeDView.HeightPercent, 5, 500);
            threeDView.RotationY = ClampNullableInt(threeDView.RotationY, 0, 360);
            threeDView.DepthPercent = ClampNullableInt(threeDView.DepthPercent, 20, 2000);
            threeDView.Perspective = ClampNullableInt(threeDView.Perspective, 0, 240);
            if (threeDView.RotationX is null
                && threeDView.HeightPercent is null
                && threeDView.RotationY is null
                && threeDView.DepthPercent is null
                && threeDView.RightAngleAxes is null
                && threeDView.Perspective is null)
            {
                chart.ThreeDView = null;
            }
        }
        chart.DataLabelBorderThickness = Math.Clamp(chart.DataLabelBorderThickness, 0, 10);
        chart.DataLabelFontSize = Math.Clamp(chart.DataLabelFontSize, 6, 72);
        chart.DataLabelAngle = Math.Clamp(chart.DataLabelAngle, -90, 90);
        chart.DataLabelLeaderLineThickness = Math.Clamp(chart.DataLabelLeaderLineThickness, 0.5, 10);
        chart.DataLabelLeaderLineDashStyle = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.DataLabelLeaderLineDashStyle, ChartLineDashStyle.Solid);
        if (!ChartTypeSupport.SupportsPercentageDataLabels(chart))
            chart.ShowDataLabelPercentage = false;
        chart.TrendlineType = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.TrendlineType, ChartTrendlineType.Linear);
        chart.TrendlinePeriod = Math.Max(2, chart.TrendlinePeriod);
        chart.TrendlineOrder = Math.Clamp(chart.TrendlineOrder, 2, 6);
        chart.TrendlineName = string.IsNullOrWhiteSpace(chart.TrendlineName) ? null : chart.TrendlineName;
        chart.TrendlineForward = ClampNullableDouble(chart.TrendlineForward, 0, 1000);
        chart.TrendlineBackward = ClampNullableDouble(chart.TrendlineBackward, 0, 1000);
        chart.TrendlineIntercept = chart.TrendlineIntercept is { } intercept && double.IsFinite(intercept) ? intercept : null;
        chart.TrendlineLabelNumberFormatCode = string.IsNullOrWhiteSpace(chart.TrendlineLabelNumberFormatCode)
            ? null
            : chart.TrendlineLabelNumberFormatCode;
        chart.TrendlineLabelBorderThickness = ClampNullableDouble(chart.TrendlineLabelBorderThickness, 0, 10);
        chart.TrendlineLabelFontSize = ClampNullableDouble(chart.TrendlineLabelFontSize, 6, 72);
        chart.TrendlineLabelAngle = ClampNullableDouble(chart.TrendlineLabelAngle, -90, 90);
        chart.TrendlineThickness = Math.Clamp(chart.TrendlineThickness, 0.5, 10);
        chart.TrendlineDashStyle = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.TrendlineDashStyle, ChartLineDashStyle.Dash);
        chart.ErrorBarKind = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.ErrorBarKind, ChartErrorBarKind.StandardError);
        chart.ErrorBarAxisDirection = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.ErrorBarAxisDirection, ChartErrorBarAxisDirection.Y);
        chart.ErrorBarDirection = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.ErrorBarDirection, ChartErrorBarDirection.Both);
        chart.ErrorBarValue = Math.Clamp(chart.ErrorBarValue, 0, 1000);
        chart.ErrorBarPlusRangeFormula = string.IsNullOrWhiteSpace(chart.ErrorBarPlusRangeFormula) ? null : chart.ErrorBarPlusRangeFormula;
        chart.ErrorBarMinusRangeFormula = string.IsNullOrWhiteSpace(chart.ErrorBarMinusRangeFormula) ? null : chart.ErrorBarMinusRangeFormula;
        chart.ErrorBarPlusRangeCacheXml = string.IsNullOrWhiteSpace(chart.ErrorBarPlusRangeCacheXml) ? null : chart.ErrorBarPlusRangeCacheXml;
        chart.ErrorBarMinusRangeCacheXml = string.IsNullOrWhiteSpace(chart.ErrorBarMinusRangeCacheXml) ? null : chart.ErrorBarMinusRangeCacheXml;
        chart.ErrorBarThickness = Math.Clamp(chart.ErrorBarThickness, 0.5, 10);
        chart.ErrorBarDashStyle = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.ErrorBarDashStyle, ChartLineDashStyle.Solid);
        chart.DropLineThickness = Math.Clamp(chart.DropLineThickness, 0.5, 10);
        chart.DropLineDashStyle = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.DropLineDashStyle, ChartLineDashStyle.Solid);
        chart.HighLowLineThickness = Math.Clamp(chart.HighLowLineThickness, 0.5, 10);
        chart.HighLowLineDashStyle = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.HighLowLineDashStyle, ChartLineDashStyle.Solid);
        chart.SeriesLineThickness = Math.Clamp(chart.SeriesLineThickness, 0.5, 10);
        chart.SeriesLineDashStyle = NativeJsonValueSanitizer.ValidEnumOrDefault(chart.SeriesLineDashStyle, ChartLineDashStyle.Solid);
        if (!ChartTypeSupport.SupportsSeriesLines(chart.Type) && chart.Type != ChartType.Waterfall)
        {
            chart.ShowSeriesLines = false;
            chart.SeriesLineColor = null;
            chart.SeriesLineThemeColor = null;
            chart.SeriesLineThickness = 1;
            chart.SeriesLineDashStyle = ChartLineDashStyle.Solid;
        }
        chart.UpDownBarGapWidth = ClampNullableInt(chart.UpDownBarGapWidth, 0, 500);
        chart.UpBarBorderThickness = ClampNullableDouble(chart.UpBarBorderThickness, 0, 10);
        chart.DownBarBorderThickness = ClampNullableDouble(chart.DownBarBorderThickness, 0, 10);
        SanitizeChartSurfaceFormat(chart.FloorFormat);
        SanitizeChartSurfaceFormat(chart.SideWallFormat);
        SanitizeChartSurfaceFormat(chart.BackWallFormat);
        chart.SurfaceBandFormats = chart.SurfaceBandFormats
            .Where(band => band.Index >= 0 && band.Format is not null)
            .GroupBy(band => band.Index)
            .Select(group => group.Last())
            .OrderBy(band => band.Index)
            .ToList();
        foreach (var band in chart.SurfaceBandFormats)
            SanitizeChartSurfaceFormat(band.Format);
        ChartTrendlineSupportPolicy.NormalizeUnsupported(
            chart,
            UnsupportedChartTrendlineState.LabelFormatting |
            UnsupportedChartTrendlineState.ExtendedDefinition);

        var dataPointCount = ChartTypeSupport.GetDataPointCount(chart);
        if (chart.ExplodedSliceIndex < 0 || chart.ExplodedSliceIndex >= dataPointCount)
            chart.ExplodedSliceIndex = -1;
        chart.WaterfallTotalPointIndices = SanitizeWaterfallTotalPointIndices(chart.Type, chart.WaterfallTotalPointIndices);

        if (string.IsNullOrWhiteSpace(chart.Hyperlink?.Target))
            chart.Hyperlink = null;
        chart.QuartileMethod = chart.QuartileMethod is "inclusive" or "exclusive" ? chart.QuartileMethod : null;
        chart.SeriesColumnMappings = chart.SeriesColumnMappings
            .Where(mapping => mapping.SeriesXmlIndex >= 0 && mapping.ValueColumn is > 0 and <= CellAddress.MaxCol)
            .DistinctBy(mapping => mapping.SeriesXmlIndex)
            .ToList();
        chart.SeriesPlotOrder = chart.SeriesPlotOrder.Where(index => index >= 0).Distinct().ToList();
        if (chart.EmbeddedSeriesData is { } embedded)
            chart.EmbeddedSeriesData = embedded
                .Where(series => series.SeriesIndex >= 0)
                .DistinctBy(series => series.SeriesIndex)
                .Select(series => series with
                {
                    Categories = (series.Categories ?? []).Select(category => category ?? "").ToArray(),
                    Values = (series.Values ?? []).ToArray(),
                    SizeValues = series.SizeValues?.ToArray(),
                    StockVolumeValues = series.StockVolumeValues?.ToArray()
                }).ToList();
        if (chart.VerbatimSeriesFormulas is { } formulas)
            chart.VerbatimSeriesFormulas = formulas.Where(formula => formula.SeriesIndex >= 0)
                .DistinctBy(formula => formula.SeriesIndex).ToList();

        var seriesCount = ChartTypeSupport.GetDataSeriesCount(chart);
        ChartSeriesIndexSanitizer.SanitizeSecondaryAxisAndComboLineIndexes(chart, seriesCount);
        chart.SeriesTrendlines = chart.SeriesTrendlines
            .Where(entry => entry.SeriesIndex >= 0 && entry.SeriesIndex < seriesCount)
            .GroupBy(entry => entry.SeriesIndex)
            .Select(group => group.Last())
            .Select(t => t with
            {
                Type = NativeJsonValueSanitizer.ValidEnumOrDefault(t.Type, ChartTrendlineType.Linear),
                Period = Math.Max(2, t.Period),
                Order = Math.Clamp(t.Order, 2, 6),
                Thickness = double.IsFinite(t.Thickness) ? Math.Clamp(t.Thickness, 0.5, 10) : 1.5,
                DashStyle = NativeJsonValueSanitizer.ValidEnumOrDefault(t.DashStyle, ChartLineDashStyle.Dash),
            })
            .OrderBy(entry => entry.SeriesIndex)
            .ToList();
        chart.SeriesErrorBars = chart.SeriesErrorBars
            .Where(entry => entry.SeriesIndex >= 0 && entry.SeriesIndex < seriesCount)
            .GroupBy(entry => (entry.SeriesIndex, entry.AxisDirection))
            .Select(group => group.Last())
            .OrderBy(entry => entry.SeriesIndex)
            .ToList();
        chart.SeriesFormats = chart.SeriesFormats
            .Where(format => format.SeriesIndex >= 0 && format.SeriesIndex < seriesCount)
            .GroupBy(format => format.SeriesIndex)
            .Select(group => ClampSeriesFormat(chart.Type, group.Last()))
            .Where(ChartFormatPresence.HasSeriesFormatting)
            .OrderBy(format => format.SeriesIndex)
            .ToList();
        chart.PointFillColors = chart.PointFillColors
            .Where(format => format.SeriesIndex >= 0
                && format.SeriesIndex < seriesCount
                && format.PointIndex >= 0
                && format.PointIndex < dataPointCount
                && (format.FillColor is not null || format.FillThemeColor is not null || format.StrokeColor is not null
                    || format.StrokeThemeColor is not null || format.StrokeThickness is not null || format.NoLine))
            .GroupBy(format => (format.SeriesIndex, format.PointIndex))
            .Select(group => group.Last() with
            {
                FillAlpha = ClampNullableDouble(group.Last().FillAlpha, 0, 1),
                StrokeAlpha = ClampNullableDouble(group.Last().StrokeAlpha, 0, 1),
                StrokeThickness = ClampNullableDouble(group.Last().StrokeThickness, 0, 10)
            })
            .OrderBy(format => format.SeriesIndex)
            .ThenBy(format => format.PointIndex)
            .ToList();
        chart.PointMarkerFormats = chart.PointMarkerFormats
            .Where(format => format.SeriesIndex >= 0 && format.SeriesIndex < seriesCount
                && format.PointIndex >= 0 && format.PointIndex < dataPointCount)
            .GroupBy(format => (format.SeriesIndex, format.PointIndex))
            .Select(group => group.Last() with
            {
                FillAlpha = ClampNullableDouble(group.Last().FillAlpha, 0, 1),
                BorderAlpha = ClampNullableDouble(group.Last().BorderAlpha, 0, 1)
            })
            .OrderBy(format => format.SeriesIndex)
            .ThenBy(format => format.PointIndex)
            .ToList();
        chart.SeriesDataLabelFormats = chart.SeriesDataLabelFormats
            .Where(format => format.SeriesIndex >= 0 && format.SeriesIndex < seriesCount)
            .GroupBy(format => format.SeriesIndex)
            .Select(group => ClampSeriesDataLabelFormat(group.Last()))
            .Where(format => ChartFormatPresence.HasSeriesDataLabelFormatting(format))
            .OrderBy(format => format.SeriesIndex)
            .ToList();
        chart.PointDataLabelFormats = chart.PointDataLabelFormats
            .Where(format => format.SeriesIndex >= 0
                && format.SeriesIndex < seriesCount
                && format.PointIndex >= 0
                && format.PointIndex < dataPointCount)
            .GroupBy(format => (format.SeriesIndex, format.PointIndex))
            .Select(group => ClampPointDataLabelFormat(group.Last()))
            .Where(format => ChartFormatPresence.HasPointDataLabelFormatting(format))
            .OrderBy(format => format.SeriesIndex)
            .ThenBy(format => format.PointIndex)
            .ToList();
        chart.SeriesRangeDataLabels = chart.SeriesRangeDataLabels
            .Where(labels => labels.SeriesIndex >= 0 && labels.SeriesIndex < seriesCount)
            .GroupBy(labels => labels.SeriesIndex)
            .Select(group => group.Last())
            .OrderBy(labels => labels.SeriesIndex)
            .ToList();
        // The flat RangeDataLabels list (consumed by the renderer) is derived from the
        // per-series definitions and is not persisted in the DTO — rebuild it on load.
        chart.RangeDataLabels = chart.SeriesRangeDataLabels
            .SelectMany(labels => (labels.Points ?? [])
                .Where(point => point.PointIndex >= 0 && !string.IsNullOrEmpty(point.Text))
                .Select(point => new ChartRangeDataLabel(labels.SeriesIndex, point.PointIndex, point.Text)))
            .ToList();
    }

    private static double? ClampPositiveAxisUnit(double? value) =>
        value is null ? null : Math.Max(double.Epsilon, value.Value);

    private static double? PositiveFiniteOrNull(double? value) =>
        value is { } number && double.IsFinite(number) && number > 0 ? number : null;

    private static int? ClampNullableInt(int? value, int min, int max) =>
        value is { } intValue ? Math.Clamp(intValue, min, max) : null;

    private static double? ClampNullableDouble(double? value, double min, double max) =>
        value is { } doubleValue && double.IsFinite(doubleValue)
            ? Math.Clamp(doubleValue, min, max)
            : null;

    private static void SanitizeChartSurfaceFormat(ChartSurfaceFormatModel? format)
    {
        if (format is null)
            return;

        if (format.NoFill)
        {
            format.FillColor = null;
            format.FillThemeColor = null;
        }

        format.BorderThickness = ClampNullableDouble(format.BorderThickness, 0, 10);
    }

    private static double NormalizeChartAngle(double value)
    {
        var normalized = value % 360;
        return normalized < 0 ? normalized + 360 : normalized;
    }

    private static List<int>? SanitizeWaterfallTotalPointIndices(ChartType chartType, IEnumerable<int>? indices)
    {
        if (indices is null || chartType != ChartType.Waterfall)
            return null;

        return indices
            .Where(index => index >= 0)
            .Distinct()
            .Order()
            .ToList();
    }

    private static void ClearXAxisValueBounds(ChartModel chart, bool keepDateAxisUnits = false)
    {
        if (!keepDateAxisUnits)
        {
            chart.XAxisMinimum = null;
            chart.XAxisMaximum = null;
            chart.XAxisMajorUnit = null;
            chart.XAxisMinorUnit = null;
        }
        chart.XAxisLogScale = false;
    }

    private static void ClearXAxisBounds(ChartModel chart)
    {
        ClearXAxisValueBounds(chart);
        chart.XAxisNumberFormat = ChartDataLabelNumberFormat.General;
        chart.XAxisNumberFormatCode = null;
        chart.XAxisNumberFormatSourceLinked = null;
        chart.ShowXAxisMajorGridlines = false;
        chart.ShowXAxisMinorGridlines = false;
        chart.XAxisMajorGridlineColor = null;
        chart.XAxisMinorGridlineColor = null;
        chart.XAxisGridlineThickness = 1;
        chart.XAxisMinorGridlineThickness = null;
        chart.XAxisMajorTickStyle = ChartAxisTickStyle.Outside;
        chart.XAxisMinorTickStyle = ChartAxisTickStyle.None;
        chart.ShowXAxisLabels = true;
        chart.XAxisLabelTextColor = null;
        chart.XAxisLabelTextThemeColor = null;
        chart.XAxisLabelFontSizeOverride = null;
        chart.XAxisLabelAngle = 0;
        chart.XAxisLineSuppressed = false;
        chart.XAxisLineColor = null;
        chart.XAxisLineThickness = 1;
    }

    private static void ClearYAxisValueBounds(ChartModel chart)
    {
        chart.YAxisMinimum = null;
        chart.YAxisMaximum = null;
        chart.YAxisMajorUnit = null;
        chart.YAxisMinorUnit = null;
        chart.YAxisLogScale = false;
    }

    private static void ClearYAxisBounds(ChartModel chart)
    {
        ClearYAxisValueBounds(chart);
        chart.YAxisNumberFormat = ChartDataLabelNumberFormat.General;
        chart.YAxisNumberFormatCode = null;
        chart.YAxisNumberFormatSourceLinked = null;
        chart.ShowYAxisMajorGridlines = false;
        chart.ShowYAxisMinorGridlines = false;
        chart.YAxisMajorGridlineColor = null;
        chart.YAxisMinorGridlineColor = null;
        chart.YAxisGridlineThickness = 1;
        chart.YAxisMinorGridlineThickness = null;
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

    private static ChartSeriesFormat ClampSeriesFormat(ChartType chartType, ChartSeriesFormat format)
    {
        // A radar series keeps its marker (symbol "none" on a plain radar chart) as .xlsx does.
        var supportsMarkers = ChartTypeSupport.SupportsSeriesMarkers(chartType) || chartType == ChartType.Radar;
        var supportsSmooth = chartType is ChartType.Line or ChartType.ThreeDLine or ChartType.Scatter;
        var supportsInvertIfNegative = ChartTypeSupport.SupportsInvertIfNegative(chartType);
        return format with
        {
            StrokeThickness = format.StrokeThickness is { } strokeThickness
                ? Math.Clamp(strokeThickness, 0.5, 10)
                : null,
            MarkerSize = supportsMarkers && format.MarkerSize is { } markerSize
                ? Math.Clamp(markerSize, 1, 30)
                : null,
            DashStyle = NativeJsonValueSanitizer.ValidNullableEnumOrNull(format.DashStyle),
            MarkerStyle = supportsMarkers ? NativeJsonValueSanitizer.ValidNullableEnumOrNull(format.MarkerStyle) : null,
            Smooth = supportsSmooth ? format.Smooth : null,
            MarkerBorderColor = supportsMarkers ? format.MarkerBorderColor : null,
            MarkerBorderThemeColor = supportsMarkers ? format.MarkerBorderThemeColor : null,
            MarkerBorderThickness = supportsMarkers && format.MarkerBorderThickness is { } markerBorderThickness
                ? Math.Clamp(markerBorderThickness, 0, 10)
                : null,
            InvertIfNegative = supportsInvertIfNegative ? format.InvertIfNegative : null,
            FillAlpha = format.FillAlpha is { } fillAlpha ? Math.Clamp(fillAlpha, 0, 1) : null,
            StrokeAlpha = format.StrokeAlpha is { } strokeAlpha ? Math.Clamp(strokeAlpha, 0, 1) : null
        };
    }

    private static ChartPointDataLabelFormat ClampPointDataLabelFormat(ChartPointDataLabelFormat format) =>
        format with
        {
            BorderThickness = format.BorderThickness is { } borderThickness
                ? Math.Clamp(borderThickness, 0, 10)
                : null,
            FontSize = format.FontSize is { } fontSize
                ? Math.Clamp(fontSize, 6, 72)
                : null,
            Position = NativeJsonValueSanitizer.ValidNullableEnumOrNull(format.Position)
        };

    private static ChartSeriesDataLabelFormat ClampSeriesDataLabelFormat(ChartSeriesDataLabelFormat format) =>
        format with
        {
            BorderThickness = format.BorderThickness is { } borderThickness
                ? Math.Clamp(borderThickness, 0, 10)
                : null,
            FontSize = format.FontSize is { } fontSize
                ? Math.Clamp(fontSize, 6, 72)
                : null,
            Position = NativeJsonValueSanitizer.ValidNullableEnumOrNull(format.Position)
        };

}
