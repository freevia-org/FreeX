using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public sealed partial class SetChartLayoutCommand
{
    private Chart3DViewModel? _previousThreeDView;
    private bool _previousThreeDViewCaptured;

    private static void ApplyManualLayouts(ChartModel chart, ChartLayoutOptions options)
    {
        var clear = options.ClearManualLayouts;
        if ((clear & ChartManualLayoutTargets.Title) != 0)
            chart.TitleLayout = null;
        if ((clear & ChartManualLayoutTargets.Legend) != 0)
            chart.LegendLayout = null;
        if ((clear & ChartManualLayoutTargets.PlotArea) != 0)
            chart.PlotAreaLayout = null;
        if ((clear & ChartManualLayoutTargets.XAxisTitle) != 0)
            chart.XAxisTitleLayout = null;
        if ((clear & ChartManualLayoutTargets.YAxisTitle) != 0)
            chart.YAxisTitleLayout = null;
        if ((clear & ChartManualLayoutTargets.SecondaryAxisTitle) != 0)
            chart.SecondaryAxisTitleLayout = null;

        if (options.TitleLayout is not null)
            chart.TitleLayout = options.TitleLayout;
        if (options.LegendLayout is not null)
            chart.LegendLayout = options.LegendLayout;
        if (options.PlotAreaLayout is not null)
            chart.PlotAreaLayout = options.PlotAreaLayout;
        if (options.XAxisTitleLayout is not null)
            chart.XAxisTitleLayout = options.XAxisTitleLayout;
        if (options.YAxisTitleLayout is not null)
            chart.YAxisTitleLayout = options.YAxisTitleLayout;
        if (options.SecondaryAxisTitleLayout is not null)
            chart.SecondaryAxisTitleLayout = options.SecondaryAxisTitleLayout;
    }

    private static void ApplyThreeDViewOptions(ChartModel chart, ChartLayoutOptions options)
    {
        if (chart.Type is ChartType.ThreeDColumn or ChartType.ThreeDBar or ChartType.ThreeDLine or ChartType.ThreeDArea)
        {
            if (options.ThreeDDepthPercent is null && options.ThreeDRotationX is null && options.ThreeDRotationY is null)
                return;
            var barView = chart.ThreeDView ?? new Chart3DViewModel
            {
                RotationX = 15,
                RotationY = 20,
                RightAngleAxes = chart.Type is ChartType.ThreeDColumn or ChartType.ThreeDBar,
            };
            if (options.ThreeDDepthPercent is { } depth) barView.DepthPercent = Math.Clamp(depth, 20, 2000);
            if (options.ThreeDRotationX is { } x) barView.RotationX = Math.Clamp(x, -90, 90);
            if (options.ThreeDRotationY is { } y) barView.RotationY = Math.Clamp(y, 0, chart.Type == ChartType.ThreeDBar ? 44 : 360);
            chart.ThreeDView = barView;
            return;
        }

        if (chart.Type == ChartType.ThreeDPie)
        {
            if (options.ThreeDRotationX is null && options.ThreeDRotationY is null)
                return;
            var pieView = chart.ThreeDView ?? new Chart3DViewModel();
            if (options.ThreeDRotationX is { } elevation)
                pieView.RotationX = Math.Clamp(elevation, -90, 90);
            if (options.ThreeDRotationY is { } rotation)
            {
                pieView.RotationY = Math.Clamp(rotation, 0, 360) % 360;
                chart.FirstSliceAngle = pieView.RotationY.Value;
            }
            chart.ThreeDView = pieView;
            return;
        }

        if (chart.Type != ChartType.ThreeDSurface ||
            (options.ThreeDRotationX is null && options.ThreeDHeightPercent is null &&
             options.ThreeDRotationY is null && options.ThreeDDepthPercent is null &&
             options.ThreeDRightAngleAxes is null && options.ThreeDPerspective is null))
            return;

        var view = chart.ThreeDView ?? new Chart3DViewModel();
        if (options.ThreeDRotationX is { } rotationX) view.RotationX = Math.Clamp(rotationX, -90, 90);
        if (options.ThreeDHeightPercent is { } heightPercent) view.HeightPercent = Math.Clamp(heightPercent, 5, 500);
        if (options.ThreeDRotationY is { } rotationY) view.RotationY = Math.Clamp(rotationY, 0, 360);
        if (options.ThreeDDepthPercent is { } depthPercent) view.DepthPercent = Math.Clamp(depthPercent, 20, 2000);
        if (options.ThreeDRightAngleAxes is { } rightAngleAxes) view.RightAngleAxes = rightAngleAxes;
        if (options.ThreeDPerspective is { } perspective) view.Perspective = Math.Clamp(perspective, 0, 240);
        chart.ThreeDView = view;
    }

    private static void ApplyOptions(ChartModel chart, ChartLayoutOptions options)
    {
        options.XAxisPosition?.Apply(chart, true);
        options.YAxisPosition?.Apply(chart, false);
        options.SecondaryAxisPosition?.Apply(chart, false, true);
        options.XAxisDisplayUnits?.Apply(chart, true);
        options.YAxisDisplayUnits?.Apply(chart, false);
        options.SecondaryAxisDisplayUnits?.Apply(chart, false, true);
        if (options.Title is not null && (options.Title != chart.Title || options.ReplaceLinkedTitle))
        {
            chart.Title = options.Title;
            chart.AutoTitleKept = false;
            chart.AutoTitleDeleted = string.IsNullOrWhiteSpace(options.Title);
            chart.TitleFormula = null;
            chart.TitleVerbatimXml = null;
        }
        if (options.TitleOverlay is { } titleOverlay)
            chart.TitleOverlay = titleOverlay;
        if (options.XAxisTitle is not null && (options.XAxisTitle != chart.XAxisTitle || options.ReplaceLinkedXAxisTitle))
        {
            chart.XAxisTitle = options.XAxisTitle;
            chart.XAxisTitleVerbatimXml = null;
        }
        if (options.YAxisTitle is not null && (options.YAxisTitle != chart.YAxisTitle || options.ReplaceLinkedYAxisTitle))
        {
            chart.YAxisTitle = options.YAxisTitle;
            chart.YAxisTitleVerbatimXml = null;
        }
        if (options.SecondaryAxisTitle is not null && options.SecondaryAxisTitle != chart.SecondaryAxisTitle)
        {
            chart.SecondaryAxisTitle = options.SecondaryAxisTitle;
            chart.SecondaryAxisTitleVerbatimXml = null;
        }
        if (options.SecondaryAxisTitleFontSize is { } secondaryTitleSize && double.IsFinite(secondaryTitleSize))
        {
            chart.SecondaryAxisTitleFontSize = Math.Clamp(secondaryTitleSize, 6, 72);
            chart.SecondaryAxisTitleVerbatimXml = UpdateAxisTitleFormatting(
                chart.SecondaryAxisTitleVerbatimXml, size: chart.SecondaryAxisTitleFontSize.Value);
        }
        if (options.ClearSecondaryAxisLabelFontSize) chart.SecondaryAxisLabelFontSize = null;
        if (options.ClearSecondaryAxisLineThickness) chart.SecondaryAxisLineThickness = null;
        if (options.ClearSecondaryAxisLabelTextColor)
        {
            chart.SecondaryAxisLabelTextColor = null;
            chart.SecondaryAxisLabelTextThemeColor = null;
        }
        if (options.SecondaryAxisLabelTextColor is not null)
        {
            chart.SecondaryAxisLabelTextColor = options.SecondaryAxisLabelTextColor;
            chart.SecondaryAxisLabelTextThemeColor = null;
        }
        if (options.SecondaryAxisLabelTextThemeColor is not null)
        {
            chart.SecondaryAxisLabelTextThemeColor = options.SecondaryAxisLabelTextThemeColor;
            chart.SecondaryAxisLabelTextColor = null;
        }
        if (options.SecondaryAxisLabelFontSize is { } secondaryLabelSize && double.IsFinite(secondaryLabelSize))
            chart.SecondaryAxisLabelFontSize = Math.Clamp(secondaryLabelSize, 6, 72);
        if (options.SecondaryAxisLabelAngle is { } secondaryLabelAngle && double.IsFinite(secondaryLabelAngle))
            chart.SecondaryAxisLabelAngle = Math.Clamp(secondaryLabelAngle, -90, 90);
        if (options.SecondaryAxisMajorTickStyle is { } secondaryMajorTick)
            chart.SecondaryAxisMajorTickStyle = ValidEnumOrDefault(secondaryMajorTick, ChartAxisTickStyle.Outside);
        if (options.SecondaryAxisMinorTickStyle is { } secondaryMinorTick)
            chart.SecondaryAxisMinorTickStyle = ValidEnumOrDefault(secondaryMinorTick, ChartAxisTickStyle.None);
        if (options.ClearXAxisMinorUnit) chart.XAxisMinorUnit = null;
        if (options.ClearYAxisMinorUnit) chart.YAxisMinorUnit = null;
        if (options.ClearSecondaryAxisMinorUnit) chart.SecondaryAxisMinorUnit = null;
        if (options.XAxisTickLabelPosition is { } xLabelPosition)
            chart.XAxisTickLabelPosition = ValidEnumOrDefault(xLabelPosition, ChartAxisTickLabelPosition.NextTo);
        if (options.YAxisTickLabelPosition is { } yLabelPosition)
            chart.YAxisTickLabelPosition = ValidEnumOrDefault(yLabelPosition, ChartAxisTickLabelPosition.NextTo);
        if (options.ClearXAxisLineColor) chart.XAxisLineColor = null;
        if (options.ClearYAxisLineColor) chart.YAxisLineColor = null;
        if (options.ClearSecondaryAxisLineColor) chart.SecondaryAxisLineColor = null;
        if (options.SecondaryAxisLineSuppressed is { } secondaryaxisSuppressed)
            chart.SecondaryAxisLineSuppressed = secondaryaxisSuppressed;
        else if (options.SecondaryAxisLineColor is not null || options.ClearSecondaryAxisLineColor)
            chart.SecondaryAxisLineSuppressed = false;
        if (options.SecondaryAxisLineColor is not null) chart.SecondaryAxisLineColor = options.SecondaryAxisLineColor;
        if (options.SecondaryAxisLineThickness is { } secondaryLineWidth)
            chart.SecondaryAxisLineThickness = ClampFinite(secondaryLineWidth, 0.5, 10);
        if (options.SecondaryAxisShowLabels is { } secondaryShowLabels)
            chart.SecondaryAxisShowLabels = secondaryShowLabels;
        if (options.SecondaryAxisTickLabelPosition is { } secondaryLabelPosition)
            chart.SecondaryAxisTickLabelPosition = ValidEnumOrDefault(secondaryLabelPosition, ChartAxisTickLabelPosition.NextTo);
        ApplyManualLayouts(chart, options);
        ApplyThreeDViewOptions(chart, options);
        if (options.LegendEntries is not null)
            chart.LegendEntries = options.LegendEntries.ToList();
        if (options.ClearChartTitleTextColor)
        {
            chart.ChartTitleTextColor = null;
            chart.ChartTitleTextThemeColor = null;
            chart.TitleVerbatimXml = UpdateAxisTitleFormatting(chart.TitleVerbatimXml, clearColor: true);
        }
        if (options.ChartTitleBold is { } titleBold)
        {
            chart.ChartTitleBold = titleBold;
            chart.TitleVerbatimXml = UpdateAxisTitleFormatting(chart.TitleVerbatimXml, bold: titleBold);
        }
        if (options.ChartTitleTextColor is not null || options.ChartTitleTextThemeColor is not null)
        {
            chart.ChartTitleTextThemeColor = options.ChartTitleTextThemeColor;
            chart.ChartTitleTextColor = options.ChartTitleTextThemeColor is null ? options.ChartTitleTextColor : null;
            chart.TitleVerbatimXml = UpdateAxisTitleFormatting(chart.TitleVerbatimXml,
                color: chart.ChartTitleTextColor, theme: chart.ChartTitleTextThemeColor);
        }
        if (options.ChartTitleFontSize is { } titleSize)
        {
            chart.ChartTitleFontSize = ClampFinite(titleSize, 6, 72);
            chart.TitleVerbatimXml = UpdateAxisTitleFormatting(chart.TitleVerbatimXml, size: chart.ChartTitleFontSize);
        }
        if (options.AxisTitleTextColor is not null || options.AxisTitleTextThemeColor is not null)
        {
            chart.AxisTitleTextThemeColor = options.AxisTitleTextThemeColor;
            chart.AxisTitleTextColor = options.AxisTitleTextThemeColor is null ? options.AxisTitleTextColor : null;
            chart.XAxisTitleTextColor = chart.YAxisTitleTextColor = chart.SecondaryAxisTitleTextColor = null;
            chart.XAxisTitleTextThemeColor = chart.YAxisTitleTextThemeColor = chart.SecondaryAxisTitleTextThemeColor = null;
            chart.XAxisTitleVerbatimXml = UpdateAxisTitleFormatting(chart.XAxisTitleVerbatimXml,
                color: chart.AxisTitleTextColor, theme: chart.AxisTitleTextThemeColor);
            chart.YAxisTitleVerbatimXml = UpdateAxisTitleFormatting(chart.YAxisTitleVerbatimXml,
                color: chart.AxisTitleTextColor, theme: chart.AxisTitleTextThemeColor);
            chart.SecondaryAxisTitleVerbatimXml = UpdateAxisTitleFormatting(chart.SecondaryAxisTitleVerbatimXml,
                color: chart.AxisTitleTextColor, theme: chart.AxisTitleTextThemeColor);
        }
        if (options.AxisTitleFontSize is { } axisSize && double.IsFinite(axisSize))
        {
            chart.AxisTitleFontSize = ClampFinite(axisSize, 6, 72);
            chart.XAxisTitleFontSize = chart.YAxisTitleFontSize = chart.SecondaryAxisTitleFontSize = null;
            chart.XAxisTitleVerbatimXml = UpdateAxisTitleFormatting(chart.XAxisTitleVerbatimXml, size: chart.AxisTitleFontSize);
            chart.YAxisTitleVerbatimXml = UpdateAxisTitleFormatting(chart.YAxisTitleVerbatimXml, size: chart.AxisTitleFontSize);
            chart.SecondaryAxisTitleVerbatimXml = UpdateAxisTitleFormatting(chart.SecondaryAxisTitleVerbatimXml, size: chart.AxisTitleFontSize);
        }
        if (options.AxisTitleFormatEdit is { } axisTitle)
        {
            var size = axisTitle.FontSize is { } requestedSize && double.IsFinite(requestedSize)
                ? ClampFinite(requestedSize, 6, 72) : (double?)null;
            var color = axisTitle.TextColor;
            if (axisTitle.UseSecondaryAxis)
            {
                if (size is not null) chart.SecondaryAxisTitleFontSize = size;
                if (axisTitle.EditColor)
                {
                    chart.SecondaryAxisTitleTextColor = color;
                    chart.SecondaryAxisTitleTextThemeColor = null;
                }
                chart.SecondaryAxisTitleVerbatimXml = UpdateAxisTitleFormatting(chart.SecondaryAxisTitleVerbatimXml,
                    size: size, color: axisTitle.EditColor ? color : null, clearColor: axisTitle.EditColor && color is null);
            }
            else if (axisTitle.UseXAxis)
            {
                if (size is not null) chart.XAxisTitleFontSize = size;
                if (axisTitle.EditColor)
                {
                    chart.XAxisTitleTextColor = color;
                    chart.XAxisTitleTextThemeColor = null;
                }
                chart.XAxisTitleVerbatimXml = UpdateAxisTitleFormatting(chart.XAxisTitleVerbatimXml,
                    size: size, color: axisTitle.EditColor ? color : null, clearColor: axisTitle.EditColor && color is null);
            }
            else
            {
                if (size is not null) chart.YAxisTitleFontSize = size;
                if (axisTitle.EditColor)
                {
                    chart.YAxisTitleTextColor = color;
                    chart.YAxisTitleTextThemeColor = null;
                }
                chart.YAxisTitleVerbatimXml = UpdateAxisTitleFormatting(chart.YAxisTitleVerbatimXml,
                    size: size, color: axisTitle.EditColor ? color : null, clearColor: axisTitle.EditColor && color is null);
            }
        }
        if (options.ChartAreaFillColor is not null)
        {
            chart.ChartAreaFillColor = options.ChartAreaFillColor;
            chart.ChartAreaFillThemeColor = null;
        }
        if (options.PlotAreaFillColor is not null)
        {
            chart.PlotAreaFillColor = options.PlotAreaFillColor;
            chart.PlotAreaFillThemeColor = null;
        }
        if (options.PlotAreaBorderColor is not null)
        {
            chart.PlotAreaBorderColor = options.PlotAreaBorderColor;
            chart.PlotAreaBorderThemeColor = null;
        }
        if (options.PlotAreaBorderThickness is not null)
            chart.PlotAreaBorderThickness = ClampFinite(options.PlotAreaBorderThickness.Value, 0, 10);
        if (options.ClearLegendTextColor)
        {
            chart.LegendTextColor = null;
            chart.LegendTextThemeColor = null;
        }
        if (options.ClearLegendFillColor)
        {
            chart.LegendFillColor = null;
            chart.LegendFillThemeColor = null;
        }
        if (options.ClearLegendBorderColor)
        {
            chart.LegendBorderColor = null;
            chart.LegendBorderThemeColor = null;
        }
        if (options.LegendTextColor is not null)
        {
            chart.LegendTextColor = options.LegendTextColor;
            chart.LegendTextThemeColor = null;
        }
        if (options.LegendFillColor is not null)
        {
            chart.LegendFillColor = options.LegendFillColor;
            chart.LegendFillThemeColor = null;
        }
        if (options.LegendBorderColor is not null)
        {
            chart.LegendBorderColor = options.LegendBorderColor;
            chart.LegendBorderThemeColor = null;
        }
        if (options.LegendBorderThickness is not null)
            chart.LegendBorderThickness = ClampFinite(options.LegendBorderThickness.Value, 0, 10);
        if (options.LegendFontSize is not null)
            chart.LegendFontSize = ClampFinite(options.LegendFontSize.Value, 6, 72);
        if (options.ClearLegendFontFamily)
            chart.LegendFontFamily = null;
        else if (options.LegendFontFamily is { } legendFontFamily)
            chart.LegendFontFamily = legendFontFamily;
        if (options.LegendBold is { } legendBold)
            chart.LegendBold = legendBold;
        if (options.LegendItalic is { } legendItalic)
            chart.LegendItalic = legendItalic;
        if (options.DoughnutHoleSize is not null)
            chart.DoughnutHoleSize = ClampFinite(options.DoughnutHoleSize.Value, 0.1, 0.9);
        if (options.FirstSliceAngle is not null)
        {
            chart.FirstSliceAngle = NormalizeAngle(options.FirstSliceAngle.Value);
            if (chart.Type == ChartType.ThreeDPie)
            {
                var view = chart.ThreeDView ?? new Chart3DViewModel();
                view.RotationY = (int)Math.Round(chart.FirstSliceAngle) % 360;
                chart.ThreeDView = view;
            }
        }
        if (options.ExplodedSliceIndex is not null || options.ExplodedSliceDistance is not null)
        {
            var previousExplodedSliceIndex = chart.ExplodedSliceIndex;
            var previousExplodedSliceDistance = chart.ExplodedSliceDistance;
            if (options.ExplodedSliceIndex is not null)
            {
                var requestedIndex = options.ExplodedSliceIndex.Value;
                var dataPointCount = ChartTypeSupport.GetDataPointCount(chart);
                chart.ExplodedSliceIndex = requestedIndex >= 0 && requestedIndex < dataPointCount
                    ? requestedIndex
                    : -1;
            }
            if (options.ExplodedSliceDistance is not null)
                chart.ExplodedSliceDistance = ClampFinite(options.ExplodedSliceDistance.Value, 0, 0.5);

            // The UI only ever edits the single-slice scalar explosion representation. Rebuild
            // ExplodedSlices to match so the writer (which treats ExplodedSlices as authoritative
            // whenever it's non-empty) emits this edit instead of re-emitting a stale per-point
            // collection loaded from a previously-saved multi-slice-exploded pie. But only do this
            // when the scalar explosion actually changed vs. what's already encoded: the pie/
            // doughnut format dialog always echoes the (unedited) scalar back through Plan(), so an
            // unrelated edit (e.g. FirstSliceAngle/DoughnutHoleSize only) must not clobber a
            // multi-slice-exploded pie down to a single slice.
            var explosionChanged = chart.ExplodedSliceIndex != previousExplodedSliceIndex
                || chart.ExplodedSliceDistance != previousExplodedSliceDistance;
            if (explosionChanged)
            {
                chart.ExplodedSlices = chart.ExplodedSliceIndex >= 0 && chart.ExplodedSliceDistance > 0
                    ? [new ChartPointExplosion(0, chart.ExplodedSliceIndex, chart.ExplodedSliceDistance)]
                    : [];
            }
        }
        if (options.ClearXAxisBounds)
            ClearXAxisBounds(chart);
        if (options.ClearYAxisBounds)
            ClearYAxisBounds(chart);
        if (options.ClearSecondaryAxisBounds)
            ClearSecondaryAxisBounds(chart);
        if (options.XAxisMinimum is not null)
            chart.XAxisMinimum = FiniteOrNull(options.XAxisMinimum.Value);
        if (options.XAxisMaximum is not null)
            chart.XAxisMaximum = FiniteOrNull(options.XAxisMaximum.Value);
        if (options.XAxisMajorUnit is not null)
            chart.XAxisMajorUnit = PositiveFiniteOrMin(options.XAxisMajorUnit.Value, double.Epsilon);
        if (options.XAxisMinorUnit is not null)
            chart.XAxisMinorUnit = PositiveFiniteOrMin(options.XAxisMinorUnit.Value, double.Epsilon);
        if (options.XAxisLogScale is not null)
            chart.XAxisLogScale = options.XAxisLogScale.Value;
        if (options.XAxisNumberFormat is not null)
        {
            var format = ValidEnumOrDefault(options.XAxisNumberFormat.Value, ChartDataLabelNumberFormat.General);
            if (chart.XAxisNumberFormat != format)
            {
                chart.XAxisNumberFormatCode = null;
                chart.XAxisNumberFormatSourceLinked = false;
            }
            chart.XAxisNumberFormat = format;
        }
        if (options.ShowXAxisMajorGridlines is not null)
            chart.ShowXAxisMajorGridlines = options.ShowXAxisMajorGridlines.Value;
        if (options.ShowXAxisMinorGridlines is not null)
            chart.ShowXAxisMinorGridlines = options.ShowXAxisMinorGridlines.Value;
        if (options.XAxisIsDateAxis is not null)
            chart.XAxisIsDateAxis = options.XAxisIsDateAxis.Value;
        if (options.XAxisMajorGridlineColor is not null)
            chart.XAxisMajorGridlineColor = options.XAxisMajorGridlineColor;
        if (options.XAxisMinorGridlineColor is not null)
            chart.XAxisMinorGridlineColor = options.XAxisMinorGridlineColor;
        if (options.XAxisGridlineColors is { } xGridlines)
        {
            chart.XAxisMajorGridlineColor = xGridlines.Major;
            chart.XAxisMinorGridlineColor = xGridlines.Minor;
        }
        if (options.XAxisGridlineThickness is not null)
            chart.XAxisGridlineThickness = ClampFinite(options.XAxisGridlineThickness.Value, 0.25, 10);
        if (options.XAxisMajorTickStyle is not null)
            chart.XAxisMajorTickStyle = ValidEnumOrDefault(options.XAxisMajorTickStyle.Value, ChartAxisTickStyle.Outside);
        if (options.XAxisMinorTickStyle is not null)
            chart.XAxisMinorTickStyle = ValidEnumOrDefault(options.XAxisMinorTickStyle.Value, ChartAxisTickStyle.None);
        if (options.ShowXAxisLabels is not null)
            chart.ShowXAxisLabels = options.ShowXAxisLabels.Value;
        if (options.ClearXAxisLabelTextColor)
        {
            chart.XAxisLabelTextColor = null;
            chart.XAxisLabelTextThemeColor = null;
        }
        if (options.XAxisLabelTextColor is not null)
        {
            chart.XAxisLabelTextColor = options.XAxisLabelTextColor;
            chart.XAxisLabelTextThemeColor = null;
        }
        if (options.XAxisLabelTextThemeColor is not null)
        {
            chart.XAxisLabelTextThemeColor = options.XAxisLabelTextThemeColor;
            chart.XAxisLabelTextColor = null;
        }
        if (options.XAxisLabelFontSize is not null)
            chart.XAxisLabelFontSize = ClampFinite(options.XAxisLabelFontSize.Value, 6, 72);
        if (options.XAxisLabelAngle is not null)
            chart.XAxisLabelAngle = ClampFinite(options.XAxisLabelAngle.Value, -90, 90);
        if (options.XAxisLabelSkip is not null)
            chart.XAxisLabelSkip = Math.Max(0, options.XAxisLabelSkip.Value);
        if (options.XAxisTickMarkSkip is not null)
            chart.XAxisTickMarkSkip = Math.Max(0, options.XAxisTickMarkSkip.Value);
        if (options.XAxisLabelAlignment is { } alignment && Enum.IsDefined(alignment))
            chart.XAxisLabelAlignment = alignment;
        if (options.XAxisLabelOffset is not null)
            chart.XAxisLabelOffset = Math.Clamp(options.XAxisLabelOffset.Value, 0, 1000);
        if (options.XAxisLineSuppressed is { } xaxisSuppressed)
            chart.XAxisLineSuppressed = xaxisSuppressed;
        else if (options.XAxisLineColor is not null || options.ClearXAxisLineColor)
            chart.XAxisLineSuppressed = false;
        if (options.XAxisLineColor is not null)
            chart.XAxisLineColor = options.XAxisLineColor;
        if (options.XAxisLineThickness is not null)
            chart.XAxisLineThickness = ClampFinite(options.XAxisLineThickness.Value, 0.5, 10);
        if (options.YAxisMinimum is not null)
            chart.YAxisMinimum = FiniteOrNull(options.YAxisMinimum.Value);
        if (options.YAxisMaximum is not null)
            chart.YAxisMaximum = FiniteOrNull(options.YAxisMaximum.Value);
        if (options.YAxisMajorUnit is not null)
            chart.YAxisMajorUnit = PositiveFiniteOrMin(options.YAxisMajorUnit.Value, double.Epsilon);
        if (options.YAxisMinorUnit is not null)
            chart.YAxisMinorUnit = PositiveFiniteOrMin(options.YAxisMinorUnit.Value, double.Epsilon);
        if (options.YAxisLogScale is not null)
            chart.YAxisLogScale = options.YAxisLogScale.Value;
        if (options.YAxisNumberFormat is not null)
        {
            var format = ValidEnumOrDefault(options.YAxisNumberFormat.Value, ChartDataLabelNumberFormat.General);
            if (chart.YAxisNumberFormat != format)
            {
                chart.YAxisNumberFormatCode = null;
                chart.YAxisNumberFormatSourceLinked = false;
            }
            chart.YAxisNumberFormat = format;
        }
        if (options.ShowYAxisMajorGridlines is not null)
            chart.ShowYAxisMajorGridlines = options.ShowYAxisMajorGridlines.Value;
        if (options.ShowYAxisMinorGridlines is not null)
            chart.ShowYAxisMinorGridlines = options.ShowYAxisMinorGridlines.Value;
        if (options.YAxisMajorGridlineColor is not null)
            chart.YAxisMajorGridlineColor = options.YAxisMajorGridlineColor;
        if (options.YAxisMinorGridlineColor is not null)
            chart.YAxisMinorGridlineColor = options.YAxisMinorGridlineColor;
        if (options.YAxisGridlineColors is { } yGridlines)
        {
            chart.YAxisMajorGridlineColor = yGridlines.Major;
            chart.YAxisMinorGridlineColor = yGridlines.Minor;
        }
        if (options.YAxisGridlineThickness is not null)
            chart.YAxisGridlineThickness = ClampFinite(options.YAxisGridlineThickness.Value, 0.25, 10);
        if (options.YAxisMajorTickStyle is not null)
            chart.YAxisMajorTickStyle = ValidEnumOrDefault(options.YAxisMajorTickStyle.Value, ChartAxisTickStyle.Outside);
        if (options.YAxisMinorTickStyle is not null)
            chart.YAxisMinorTickStyle = ValidEnumOrDefault(options.YAxisMinorTickStyle.Value, ChartAxisTickStyle.None);
        if (options.ShowYAxisLabels is not null)
            chart.ShowYAxisLabels = options.ShowYAxisLabels.Value;
        if (options.ClearYAxisLabelTextColor)
        {
            chart.YAxisLabelTextColor = null;
            chart.YAxisLabelTextThemeColor = null;
        }
        if (options.YAxisLabelTextColor is not null)
        {
            chart.YAxisLabelTextColor = options.YAxisLabelTextColor;
            chart.YAxisLabelTextThemeColor = null;
        }
        if (options.YAxisLabelTextThemeColor is not null)
        {
            chart.YAxisLabelTextThemeColor = options.YAxisLabelTextThemeColor;
            chart.YAxisLabelTextColor = null;
        }
        if (options.YAxisLabelFontSize is not null)
            chart.YAxisLabelFontSize = ClampFinite(options.YAxisLabelFontSize.Value, 6, 72);
        if (options.YAxisLabelAngle is not null)
            chart.YAxisLabelAngle = ClampFinite(options.YAxisLabelAngle.Value, -90, 90);
        if (options.YAxisLineSuppressed is { } yaxisSuppressed)
            chart.YAxisLineSuppressed = yaxisSuppressed;
        else if (options.YAxisLineColor is not null || options.ClearYAxisLineColor)
            chart.YAxisLineSuppressed = false;
        if (options.YAxisLineColor is not null)
            chart.YAxisLineColor = options.YAxisLineColor;
        if (options.YAxisLineThickness is not null)
            chart.YAxisLineThickness = ClampFinite(options.YAxisLineThickness.Value, 0.5, 10);
        if (options.SecondaryAxisMinimum is not null)
            chart.SecondaryAxisMinimum = FiniteOrNull(options.SecondaryAxisMinimum.Value);
        if (options.SecondaryAxisMaximum is not null)
            chart.SecondaryAxisMaximum = FiniteOrNull(options.SecondaryAxisMaximum.Value);
        if (options.SecondaryAxisMajorUnit is not null)
            chart.SecondaryAxisMajorUnit = PositiveFiniteOrMin(options.SecondaryAxisMajorUnit.Value, double.Epsilon);
        if (options.SecondaryAxisMinorUnit is not null)
            chart.SecondaryAxisMinorUnit = PositiveFiniteOrMin(options.SecondaryAxisMinorUnit.Value, double.Epsilon);
        if (options.SecondaryAxisLogScale is not null)
            chart.SecondaryAxisLogScale = options.SecondaryAxisLogScale.Value;
        if (options.SecondaryAxisNumberFormat is not null)
        {
            var format = ValidEnumOrDefault(options.SecondaryAxisNumberFormat.Value, ChartDataLabelNumberFormat.General);
            if (chart.SecondaryAxisNumberFormat != format)
            {
                chart.SecondaryAxisNumberFormatCode = null;
                chart.SecondaryAxisNumberFormatSourceLinked = false;
            }
            chart.SecondaryAxisNumberFormat = format;
        }
        if (options.AxisFormatEdit is { } axisFormat)
        {
            if (axisFormat.UseSecondaryAxis)
            {
                chart.SecondaryAxisNumberFormatCode = axisFormat.Code;
                chart.SecondaryAxisNumberFormatSourceLinked = axisFormat.SourceLinked;
            }
            else if (axisFormat.UseXAxis)
            {
                chart.XAxisNumberFormatCode = axisFormat.Code;
                chart.XAxisNumberFormatSourceLinked = axisFormat.SourceLinked;
            }
            else
            {
                chart.YAxisNumberFormatCode = axisFormat.Code;
                chart.YAxisNumberFormatSourceLinked = axisFormat.SourceLinked;
            }
        }
        if (options.LegendPosition is not null)
        {
            chart.LegendPosition = ValidEnumOrDefault(options.LegendPosition.Value, ChartLegendPosition.Right);
            // io-chart-legend-6-3 (round 67): mark this as a genuine user choice (including an
            // explicit "None"/remove-legend pick through the same Legend Position control) so the
            // writer's ToEffectiveLegendPosition (XlsxChartXmlWriter.Format.cs) never mistakes it
            // for an untouched chart left at the ChartLegendPosition.Right C# default and silently
            // rewrites it to Excel's classic-stacked-chart "bottom" default on save.
            chart.LegendPositionExplicit = true;
        }
        if (options.LegendOverlay is not null)
            chart.LegendOverlay = options.LegendOverlay.Value;
        if (options.ShowLegend is not null)
            chart.ShowLegend = options.ShowLegend.Value;
        if (options.ShowDataLabels is not null)
            chart.ShowDataLabels = options.ShowDataLabels.Value;
        if (options.DataLabelPosition is not null)
            chart.DataLabelPosition = ValidEnumOrDefault(options.DataLabelPosition.Value, ChartDataLabelPosition.BestFit);
        if (options.ShowDataLabelValue is not null)
            chart.ShowDataLabelValue = options.ShowDataLabelValue.Value;
        if (options.ShowDataLabelLegendKey is not null)
            chart.ShowDataLabelLegendKey = options.ShowDataLabelLegendKey.Value;
        if (options.ShowDataLabelBubbleSize is not null)
            chart.ShowDataLabelBubbleSize = options.ShowDataLabelBubbleSize.Value;
        if (options.ShowDataLabelCategoryName is not null)
            chart.ShowDataLabelCategoryName = options.ShowDataLabelCategoryName.Value;
        if (options.ShowDataLabelSeriesName is not null)
            chart.ShowDataLabelSeriesName = options.ShowDataLabelSeriesName.Value;
        if (options.ShowDataLabelPercentage is not null)
            chart.ShowDataLabelPercentage = options.ShowDataLabelPercentage.Value;
        if (options.DataLabelSeparator is not null)
            chart.DataLabelSeparator = ValidEnumOrDefault(options.DataLabelSeparator.Value, ChartDataLabelSeparator.Comma);
        if (options.DataLabelNumberFormat is not null)
        {
            var format = ValidEnumOrDefault(options.DataLabelNumberFormat.Value, ChartDataLabelNumberFormat.General);
            if (chart.DataLabelNumberFormat != format)
            {
                chart.DataLabelNumberFormatCode = null;
                chart.DataLabelNumberFormatSourceLinked = false;
            }
            chart.DataLabelNumberFormat = format;
        }
        if (options.DataLabelFormatEdit is { } labelFormat)
        {
            chart.DataLabelNumberFormatCode = labelFormat.Code;
            chart.DataLabelNumberFormatSourceLinked = labelFormat.SourceLinked;
        }
        if (options.ShowDataLabelCallouts is not null)
            chart.ShowDataLabelCallouts = options.ShowDataLabelCallouts.Value;
        if (options.DataLabelFillColor is not null)
        {
            chart.DataLabelFillColor = options.DataLabelFillColor;
            chart.DataLabelFillThemeColor = null;
        }
        if (options.DataLabelBorderColor is not null)
        {
            chart.DataLabelBorderColor = options.DataLabelBorderColor;
            chart.DataLabelBorderThemeColor = null;
        }
        if (options.DataLabelTextColor is not null)
        {
            chart.DataLabelTextColor = options.DataLabelTextColor;
            chart.DataLabelTextThemeColor = null;
        }
        if (options.DataLabelBorderThickness is not null)
            chart.DataLabelBorderThickness = ClampFinite(options.DataLabelBorderThickness.Value, 0, 10);
        if (options.DataLabelFontSize is not null)
            chart.DataLabelFontSize = ClampFinite(options.DataLabelFontSize.Value, 6, 72);
        if (options.DataLabelAngle is not null)
            chart.DataLabelAngle = ClampFinite(options.DataLabelAngle.Value, -90, 90);
        if (options.DataLabelLeaderLineColor is not null)
        {
            chart.DataLabelLeaderLineColor = options.DataLabelLeaderLineColor;
            chart.DataLabelLeaderLineThemeColor = null;
        }
        if (options.DataLabelLeaderLineThickness is not null)
            chart.DataLabelLeaderLineThickness = ClampFinite(options.DataLabelLeaderLineThickness.Value, 0.5, 10);
        if (options.DataLabelLeaderLineDashStyle is not null)
            chart.DataLabelLeaderLineDashStyle = ValidEnumOrDefault(options.DataLabelLeaderLineDashStyle.Value, ChartLineDashStyle.Solid);
        ApplyTrendlineOptions(chart, options);
        ApplyErrorBarOptions(chart, options);
        if (options.DropLineColor is not null)
        {
            chart.DropLineColor = options.DropLineColor;
            chart.DropLineThemeColor = null;
        }
        if (options.DropLineThemeColor is not null)
        {
            chart.DropLineThemeColor = options.DropLineThemeColor;
            chart.DropLineColor = null;
        }
        if (options.DropLineThickness is not null)
            chart.DropLineThickness = ClampFinite(options.DropLineThickness.Value, 0.5, 10);
        if (options.DropLineDashStyle is not null)
            chart.DropLineDashStyle = ValidEnumOrDefault(options.DropLineDashStyle.Value, ChartLineDashStyle.Solid);
        if (options.HighLowLineColor is not null)
        {
            chart.HighLowLineColor = options.HighLowLineColor;
            chart.HighLowLineThemeColor = null;
        }
        if (options.HighLowLineThemeColor is not null)
        {
            chart.HighLowLineThemeColor = options.HighLowLineThemeColor;
            chart.HighLowLineColor = null;
        }
        if (options.HighLowLineThickness is not null)
            chart.HighLowLineThickness = ClampFinite(options.HighLowLineThickness.Value, 0.5, 10);
        if (options.HighLowLineDashStyle is not null)
            chart.HighLowLineDashStyle = ValidEnumOrDefault(options.HighLowLineDashStyle.Value, ChartLineDashStyle.Solid);
        if (options.UpDownBarGapWidth is not null)
            chart.UpDownBarGapWidth = Math.Clamp(options.UpDownBarGapWidth.Value, 0, 500);
        if (options.UpBarFillColor is not null)
        {
            chart.UpBarFillColor = options.UpBarFillColor;
            chart.UpBarFillThemeColor = null;
        }
        if (options.UpBarFillThemeColor is not null)
        {
            chart.UpBarFillThemeColor = options.UpBarFillThemeColor;
            chart.UpBarFillColor = null;
        }
        if (options.UpBarBorderColor is not null)
        {
            chart.UpBarBorderColor = options.UpBarBorderColor;
            chart.UpBarBorderThemeColor = null;
        }
        if (options.UpBarBorderThemeColor is not null)
        {
            chart.UpBarBorderThemeColor = options.UpBarBorderThemeColor;
            chart.UpBarBorderColor = null;
        }
        if (options.UpBarBorderThickness is not null)
            chart.UpBarBorderThickness = ClampFinite(options.UpBarBorderThickness.Value, 0, 10);
        if (options.DownBarFillColor is not null)
        {
            chart.DownBarFillColor = options.DownBarFillColor;
            chart.DownBarFillThemeColor = null;
        }
        if (options.DownBarFillThemeColor is not null)
        {
            chart.DownBarFillThemeColor = options.DownBarFillThemeColor;
            chart.DownBarFillColor = null;
        }
        if (options.DownBarBorderColor is not null)
        {
            chart.DownBarBorderColor = options.DownBarBorderColor;
            chart.DownBarBorderThemeColor = null;
        }
        if (options.DownBarBorderThemeColor is not null)
        {
            chart.DownBarBorderThemeColor = options.DownBarBorderThemeColor;
            chart.DownBarBorderColor = null;
        }
        if (options.DownBarBorderThickness is not null)
            chart.DownBarBorderThickness = ClampFinite(options.DownBarBorderThickness.Value, 0, 10);
        if (options.ShowSecondaryAxis is not null)
            chart.ShowSecondaryAxis = options.ShowSecondaryAxis.Value;
        if (options.SecondaryAxisSeriesIndexes is not null)
        {
            var seriesCount = ChartTypeSupport.GetDataSeriesCount(chart);
            chart.SecondaryAxisSeriesIndexes = options.SecondaryAxisSeriesIndexes.Where(index => index >= 0 && index < seriesCount).Distinct().Order().ToList();
        }
        if (options.ComboLineSeriesIndexes is not null)
        {
            var seriesCount = ChartTypeSupport.GetDataSeriesCount(chart);
            chart.ComboLineSeriesIndexes = options.ComboLineSeriesIndexes.Where(index => index >= 0 && index < seriesCount).Distinct().Order().ToList();
        }
        if (options.ComboScatterSeriesIndexes is not null || options.ComboAreaSeriesIndexes is not null)
        {
            var seriesCount = ChartTypeSupport.GetDataSeriesCount(chart);
            if (options.ComboScatterSeriesIndexes is { } scatter)
                chart.ComboScatterSeriesIndexes = scatter.Where(index => index >= 0 && index < seriesCount).Distinct().Order().ToList();
            if (options.ComboAreaSeriesIndexes is { } area)
                chart.ComboAreaSeriesIndexes = area.Where(index => index >= 0 && index < seriesCount).Distinct().Order().ToList();
        }
        if (options.SeriesFormats is not null)
        {
            var seriesCount = ChartTypeSupport.GetDataSeriesCount(chart);
            chart.SeriesFormats = options.SeriesFormats
                .Where(format => format.SeriesIndex >= 0 && format.SeriesIndex < seriesCount)
                .GroupBy(format => format.SeriesIndex)
                .Select(group => ClampSeriesFormat(chart.Type, group.Last()))
                .Where(ChartFormatPresence.HasSeriesFormatting)
                .OrderBy(format => format.SeriesIndex)
                .ToList();
        }
        if (options.SurfaceBandFormats is not null)
        {
            chart.SurfaceBandFormats = options.SurfaceBandFormats
                .Where(band => band.Index is >= 0 and < 48 && band.Format is not null)
                .GroupBy(band => band.Index)
                .Select(group => group.Last())
                .Select(band => new ChartSurfaceBandFormatModel(band.Index, ClampSurfaceFormat(band.Format)))
                .Where(band => HasSurfaceFormat(band.Format))
                .OrderBy(band => band.Index)
                .ToList();
        }
        if (options.SeriesDataLabelFormats is not null)
        {
            var seriesCount = ChartTypeSupport.GetDataSeriesCount(chart);
            chart.SeriesDataLabelFormats = options.SeriesDataLabelFormats
                .Where(format => format.SeriesIndex >= 0 && format.SeriesIndex < seriesCount)
                .GroupBy(format => format.SeriesIndex)
                .Select(group => ClampSeriesDataLabelFormat(group.Last()))
                .Where(format => ChartFormatPresence.HasSeriesDataLabelFormatting(format))
                .OrderBy(format => format.SeriesIndex)
                .ToList();
        }
        if (options.PointDataLabelFormats is not null)
        {
            var seriesCount = ChartTypeSupport.GetDataSeriesCount(chart);
            var pointCount = ChartTypeSupport.GetDataPointCount(chart);
            chart.PointDataLabelFormats = options.PointDataLabelFormats
                .Where(format => format.SeriesIndex >= 0
                    && format.SeriesIndex < seriesCount
                    && format.PointIndex >= 0
                    && format.PointIndex < pointCount)
                .GroupBy(format => (format.SeriesIndex, format.PointIndex))
                .Select(group => ClampPointDataLabelFormat(group.Last()))
                .Where(format => ChartFormatPresence.HasPointDataLabelFormatting(format, includeLayoutAndCustomText: true))
                .OrderBy(format => format.SeriesIndex)
                .ThenBy(format => format.PointIndex)
                .ToList();
        }
        if (options.UseComboLineForSecondarySeries is not null)
            chart.UseComboLineForSecondarySeries = options.UseComboLineForSecondarySeries.Value;
        if (options.BarGapWidth is not null && ChartTypeSupport.SupportsBarGapWidth(chart.Type))
            chart.BarGapWidth = Math.Clamp(options.BarGapWidth.Value, 0, 500);
        if (options.BarOverlap is not null && ChartTypeSupport.SupportsBarGapWidth(chart.Type))
            chart.BarOverlap = Math.Clamp(options.BarOverlap.Value, -100, 100);
        if (options.BubbleScale is not null && chart.Type == ChartType.Bubble)
            chart.BubbleScale = Math.Clamp(options.BubbleScale.Value, 1, 300);
        if (options.ShowNegativeBubbles is not null && chart.Type == ChartType.Bubble)
            chart.ShowNegativeBubbles = options.ShowNegativeBubbles.Value;
        if (options.BubbleSizeRepresents is not null && chart.Type == ChartType.Bubble)
            chart.BubbleSizeRepresents = ValidEnumOrDefault(options.BubbleSizeRepresents.Value, ChartBubbleSizeRepresents.Area);
        EnforceAxisTitleSupport(chart);
        EnforceAxisBoundsSupport(chart);
        EnforceAxisVisualSupport(chart);
        EnforcePieAndDoughnutSupport(chart);
        EnforcePercentageDataLabelSupport(chart);
        EnforceTrendlineSupport(chart);
        EnforceSecondaryAxisSupport(chart);
        EnforceComboLineOverlaySupport(chart);
    }

    // ---- Trendlines / error bars -------------------------------------------------------------------
    // Excel keeps these per series. The chart-wide members stay the "every series" form (legacy files and
    // commands) and double as the template new per-series entries start from; per-series entries, once
    // present, are authoritative (ChartSeriesAdornmentExtensions.ResolveTrendline / ResolveErrorBars).

    private static void ApplyTrendlineOptions(ChartModel chart, ChartLayoutOptions options)
    {
        if (options.AdditionalSeriesTrendlinesXml is not null)
            chart.AdditionalSeriesTrendlinesXml = options.AdditionalSeriesTrendlinesXml.ToList();
        if (options.SeriesTrendlines is not null)
        {
            chart.SeriesTrendlines = options.SeriesTrendlines
                .Where(t => t.SeriesIndex >= 0)
                .GroupBy(t => t.SeriesIndex)
                .Select(g => g.Last())
                .OrderBy(t => t.SeriesIndex)
                .ToList();
        }

        if (options.TrendlineTargetSeriesIndex is { } target && target >= 0)
        {
            ApplyTargetedTrendline(chart, options, target);
            return;
        }

        if (options.ShowLinearTrendline == false)
            chart.AdditionalSeriesTrendlinesXml = [];

        // Chart-wide edit: the legacy "every series" meaning. With per-series entries present it edits
        // every entry (and clears them all when hidden), so old commands keep working on new charts.
        var hadEntries = chart.SeriesTrendlines.Count > 0;
        if (options.ShowLinearTrendline is not null)
            chart.ShowLinearTrendline = options.ShowLinearTrendline.Value;
        ApplyTrendlineFields(chart, options);

        if (!hadEntries)
            return;

        if (options.ShowLinearTrendline == false)
        {
            chart.SeriesTrendlines = [];
            return;
        }

        chart.SeriesTrendlines = chart.SeriesTrendlines
            .Select(entry =>
            {
                var scratch = chart.ShallowClone();
                entry.ApplyTo(scratch);
                ApplyTrendlineFields(scratch, options);
                return ChartSeriesTrendline.FromChart(scratch, entry.SeriesIndex) with { PreservedXml = entry.PreservedXml };
            })
            .ToList();
    }

    private static void ApplyTargetedTrendline(ChartModel chart, ChartLayoutOptions options, int target)
    {
        var entries = chart.MaterializeTrendlines();
        var existing = entries.FindIndex(t => t.SeriesIndex == target);

        if (options.ShowLinearTrendline == false)
        {
            if (existing >= 0)
                entries.RemoveAt(existing);
            chart.AdditionalSeriesTrendlinesXml = chart.AdditionalSeriesTrendlinesXml
                .Where(entry => entry.SeriesIndex != target).ToList();
        }
        else if (existing >= 0 || options.ShowLinearTrendline == true)
        {
            var scratch = chart.ShallowClone();
            if (existing >= 0)
                entries[existing].ApplyTo(scratch);
            ApplyTrendlineFields(scratch, options);
            var updated = ChartSeriesTrendline.FromChart(scratch, target) with
            {
                PreservedXml = existing >= 0 ? entries[existing].PreservedXml : null
            };
            if (existing >= 0)
                entries[existing] = updated;
            else
                entries.Add(updated);
        }

        chart.SeriesTrendlines = entries.OrderBy(t => t.SeriesIndex).ToList();
        chart.ShowLinearTrendline = chart.SeriesTrendlines.Count > 0;
    }

    private static void ApplyTrendlineFields(ChartModel target, ChartLayoutOptions options)
    {
        if (options.TrendlineDetails is { } details)
        {
            target.TrendlineName = details.Name;
            target.TrendlineForward = details.Forward is { } forward && double.IsFinite(forward) && forward >= 0 ? forward : null;
            target.TrendlineBackward = details.Backward is { } backward && double.IsFinite(backward) && backward >= 0 ? backward : null;
            target.TrendlineIntercept = details.Intercept is { } intercept && double.IsFinite(intercept) ? intercept : null;
            if (details.LabelFormat is { } format)
            {
                target.TrendlineLabelNumberFormatCode = format.Code;
                target.TrendlineLabelNumberFormatSourceLinked = format.SourceLinked;
            }
        }
        if (options.TrendlineType is not null)
            target.TrendlineType = ValidEnumOrDefault(options.TrendlineType.Value, ChartTrendlineType.Linear);
        if (options.TrendlinePeriod is not null)
            target.TrendlinePeriod = Math.Max(2, options.TrendlinePeriod.Value);
        if (options.TrendlineOrder is not null)
            target.TrendlineOrder = Math.Clamp(options.TrendlineOrder.Value, 2, 6);
        if (options.ShowTrendlineEquation is not null)
            target.ShowTrendlineEquation = options.ShowTrendlineEquation.Value;
        if (options.ShowTrendlineRSquared is not null)
            target.ShowTrendlineRSquared = options.ShowTrendlineRSquared.Value;
        if (options.ClearTrendlineColor || options.TrendlineColor is not null)
        {
            target.TrendlineColor = options.ClearTrendlineColor ? null : options.TrendlineColor;
            target.TrendlineThemeColor = null;
        }
        if (options.TrendlineThickness is not null)
            target.TrendlineThickness = ClampFinite(options.TrendlineThickness.Value, 0.5, 10);
        if (options.TrendlineDashStyle is not null)
            target.TrendlineDashStyle = ValidEnumOrDefault(options.TrendlineDashStyle.Value, ChartLineDashStyle.Dash);
    }

    private static void ApplyErrorBarOptions(ChartModel chart, ChartLayoutOptions options)
    {
        if (options.AdditionalSeriesErrorBarsXml is not null)
            chart.AdditionalSeriesErrorBarsXml = options.AdditionalSeriesErrorBarsXml.ToList();

        if (options.SeriesErrorBars is not null)
        {
            chart.SeriesErrorBars = options.SeriesErrorBars
                .Where(t => t.SeriesIndex >= 0)
                .GroupBy(t => (t.SeriesIndex, t.AxisDirection))
                .Select(g => g.Last())
                .OrderBy(t => t.SeriesIndex)
                .ToList();
        }

        if (options.ErrorBarTargetSeriesIndex is { } target && target >= 0)
        {
            ApplyTargetedErrorBars(chart, options, target);
            return;
        }

        var hadEntries = chart.SeriesErrorBars.Count > 0;
        if (options.ShowErrorBars is not null)
            chart.ShowErrorBars = options.ShowErrorBars.Value;
        ApplyErrorBarFields(chart, options);

        if (!hadEntries)
            return;

        if (options.ShowErrorBars == false)
        {
            chart.SeriesErrorBars = [];
            chart.AdditionalSeriesErrorBarsXml = [];
            return;
        }

        chart.SeriesErrorBars = chart.SeriesErrorBars
            .Select(entry =>
            {
                var scratch = chart.ShallowClone();
                entry.ApplyTo(scratch);
                ApplyErrorBarFields(scratch, options);
                return ChartSeriesErrorBars.FromChart(scratch, entry.SeriesIndex) with { PreservedXml = entry.PreservedXml };
            })
            .ToList();
    }

    private static void ApplyTargetedErrorBars(ChartModel chart, ChartLayoutOptions options, int target)
    {
        var entries = chart.MaterializeErrorBars();
        var existing = entries.FindIndex(t => t.SeriesIndex == target);

        if (options.ShowErrorBars == false)
        {
            entries.RemoveAll(entry => entry.SeriesIndex == target);
            chart.AdditionalSeriesErrorBarsXml = chart.AdditionalSeriesErrorBarsXml
                .Where(entry => entry.SeriesIndex != target).ToList();
        }
        else if (existing >= 0 || options.ShowErrorBars == true)
        {
            var scratch = chart.ShallowClone();
            if (existing >= 0)
                entries[existing].ApplyTo(scratch);
            ApplyErrorBarFields(scratch, options);
            var updated = ChartSeriesErrorBars.FromChart(scratch, target) with
            {
                PreservedXml = existing >= 0 ? entries[existing].PreservedXml : null
            };
            if (existing >= 0)
                entries[existing] = updated;
            else
                entries.Add(updated);
        }

        chart.SeriesErrorBars = entries.OrderBy(t => t.SeriesIndex).ToList();
        chart.ShowErrorBars = chart.SeriesErrorBars.Count > 0;
    }

    private static void ApplyErrorBarFields(ChartModel target, ChartLayoutOptions options)
    {
        if (options.ErrorBarRanges is { } ranges)
        {
            target.ErrorBarPlusRangeFormula = ranges.PlusFormula;
            target.ErrorBarMinusRangeFormula = ranges.MinusFormula;
            target.ErrorBarPlusRangeCacheXml = ranges.PlusCacheXml;
            target.ErrorBarMinusRangeCacheXml = ranges.MinusCacheXml;
        }
        if (options.ErrorBarKind is not null)
            target.ErrorBarKind = ValidEnumOrDefault(options.ErrorBarKind.Value, ChartErrorBarKind.StandardError);
        if (options.ErrorBarDirection is not null)
            target.ErrorBarDirection = ValidEnumOrDefault(options.ErrorBarDirection.Value, ChartErrorBarDirection.Both);
        if (options.ErrorBarValue is not null)
            target.ErrorBarValue = ClampFinite(options.ErrorBarValue.Value, 0, 1000);
        if (options.ErrorBarEndCaps is not null)
            target.ErrorBarEndCaps = options.ErrorBarEndCaps.Value;
        if (options.ErrorBarColor is not null)
        {
            target.ErrorBarColor = options.ErrorBarColor;
            target.ErrorBarThemeColor = null;
        }
        if (options.ErrorBarThemeColor is not null)
        {
            target.ErrorBarThemeColor = options.ErrorBarThemeColor;
            target.ErrorBarColor = null;
        }
        if (options.ErrorBarThickness is not null)
            target.ErrorBarThickness = ClampFinite(options.ErrorBarThickness.Value, 0.5, 10);
        if (options.ErrorBarDashStyle is not null)
            target.ErrorBarDashStyle = ValidEnumOrDefault(options.ErrorBarDashStyle.Value, ChartLineDashStyle.Solid);
    }

}
