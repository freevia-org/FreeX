using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;

using FreeX.App.Presentation.Charts;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.App.UI;

public static partial class ChartRenderer
{
    private static void ApplyAxisBounds(PlotModel model, ChartModel chart, WorkbookTheme theme)
    {
        // Added before the axis bound pass below so autoscale (when no explicit Min/Max is set)
        // accounts for the whiskers' extent, same as any other plotted series.
        AddErrorBarsIfRequested(model, chart, theme);

        for (var index = 0; index < model.Axes.Count; index++)
        {
            var axis = model.Axes[index];
            if (axis is not LinearAxis linearAxis)
                continue;

            // R135-render-chart-secondary-axis-scale: the secondary value axis (added by
            // AddSecondaryAxisIfRequested, identified by Key == SecondaryYAxisKey) carries its OWN
            // Minimum/Maximum/unit/number-format/log-scale fields (ChartModel.SecondaryAxis*,
            // round-tripped by XlsxChartAxisReader.ApplySecondaryAxisProperties) that must not be
            // conflated with the primary Y axis's chart.YAxis* fields consulted below -- otherwise a
            // combo chart with a primary axis fixed 0-10 and a secondary axis fixed 0-1000 draws the
            // secondary series against the primary's 0-10 scale, misrepresenting the data.
            var isSecondaryAxis = linearAxis.Key == SecondaryYAxisKey;

            if (isSecondaryAxis ? ShouldUseSecondaryLogAxis(chart) : ShouldUseLogAxis(chart, linearAxis))
            {
                var logAxis = new LogarithmicAxis
                {
                    Position = linearAxis.Position,
                    Title = linearAxis.Title,
                    Key = linearAxis.Key,
                    Minimum = GetPositiveAxisValue(linearAxis.Minimum),
                    Maximum = GetPositiveAxisValue(linearAxis.Maximum),
                    MajorStep = GetPositiveAxisValue(linearAxis.MajorStep),
                    MinorStep = GetPositiveAxisValue(linearAxis.MinorStep),
                    LabelFormatter = linearAxis.LabelFormatter
                };
                model.Axes[index] = logAxis;
                axis = logAxis;
            }

            if (axis.Position is AxisPosition.Bottom or AxisPosition.Top)
            {
                // R131-render-chart-axis-crosses: XAxisCrosses/YAxisCrosses are parsed and
                // round-tripped (XlsxChartAxisReader/XlsxChartXmlWriter.Axes.cs) but were never
                // consulted here, so a "crosses at maximum" axis (Excel's Format Axis > Axis
                // crosses > Maximum category, e.g. a value axis moved to the top or a category
                // axis moved to the right) always drew at its default edge instead. Flipping the
                // physical Position to the opposite edge only for the explicit Maximum case keeps
                // every other chart (AutoZero is the default for the overwhelming majority, and
                // Minimum is already the default edge) rendering exactly as before.
                ApplyAxisCrossesPosition(axis, chart.XAxisCrosses);
                ApplyAxisTitleStyle(axis, chart, theme);
                ApplyAxisReverseOrder(axis, chart.XAxisReverseOrder);
                if (ChartTypeSupport.SupportsXAxisBounds(chart.Type))
                {
                    if (chart.XAxisMinimum is { } minimum)
                        axis.Minimum = ShouldUseLogAxis(chart, axis) ? Math.Max(double.Epsilon, minimum) : minimum;
                    if (chart.XAxisMaximum is { } maximum)
                        axis.Maximum = ShouldUseLogAxis(chart, axis) ? Math.Max(double.Epsilon, maximum) : maximum;
                    if (chart.XAxisMajorUnit is { } majorUnit)
                        axis.MajorStep = majorUnit;
                    if (chart.XAxisMinorUnit is { } minorUnit)
                        axis.MinorStep = minorUnit;
                }
                var xDisplayUnitDivisor = GetAxisDisplayUnitDivisor(chart.XAxisDisplayUnit, chart.XAxisCustomDisplayUnit);
                if (ChartTypeSupport.SupportsXAxisBounds(chart.Type) &&
                    HasExplicitAxisNumberFormat(chart.XAxisNumberFormat, chart.XAxisNumberFormatCode) &&
                    axis.LabelFormatter is null)
                    axis.LabelFormatter = value => FormatValueAxisLabel(
                        chart.XAxisNumberFormat,
                        chart.XAxisNumberFormatCode,
                        ChartRenderPolicyPlanner.ScalePercentStackedAxisLabelValue(chart, true, chart.XAxisNumberFormat, chart.XAxisNumberFormatCode, value));
                ApplyAxisDisplayUnit(axis, xDisplayUnitDivisor, chart.XAxisDisplayUnit, chart.XAxisCustomDisplayUnit);
                ApplyGridlineStyle(
                    axis,
                    chart.ShowXAxisMajorGridlines,
                    chart.ShowXAxisMinorGridlines,
                    chart.XAxisMajorGridlineColor,
                    chart.XAxisMinorGridlineColor,
                    chart.XAxisGridlineThickness);
                ApplyTickAndLabelStyle(axis, chart.XAxisMajorTickStyle, chart.XAxisMinorTickStyle, chart.ShowXAxisLabels);
                ApplyAxisLabelStyle(axis, chart.ResolveXAxisLabelTextColor(theme), chart.XAxisLabelFontSize, chart.XAxisLabelAngle);
                ApplyAxisLineStyle(axis, chart.XAxisLineColor, chart.XAxisLineThickness, IsCategoryAxis(chart, axis));
            }
            else if (axis.Position is AxisPosition.Left or AxisPosition.Right)
            {
                ApplyAxisCrossesPosition(axis, chart.YAxisCrosses);
                ApplyAxisTitleStyle(axis, chart, theme);
                ApplyAxisReverseOrder(axis, chart.YAxisReverseOrder);

                // R135-render-chart-secondary-axis-scale: route to the secondary axis's OWN
                // Minimum/Maximum/unit/number-format when this is the secondary axis (see the
                // isSecondaryAxis comment above) instead of always reading the primary Y axis's
                // chart.YAxis* fields, which -- before this fix -- this branch applied to every
                // Left/Right axis in the model unconditionally, including the secondary one.
                var boundsMinimum = isSecondaryAxis ? chart.SecondaryAxisMinimum : chart.YAxisMinimum;
                var boundsMaximum = isSecondaryAxis ? chart.SecondaryAxisMaximum : chart.YAxisMaximum;
                var boundsMajorUnit = isSecondaryAxis ? chart.SecondaryAxisMajorUnit : chart.YAxisMajorUnit;
                var boundsMinorUnit = isSecondaryAxis ? chart.SecondaryAxisMinorUnit : chart.YAxisMinorUnit;
                var boundsNumberFormat = isSecondaryAxis ? chart.SecondaryAxisNumberFormat : chart.YAxisNumberFormat;
                var boundsNumberFormatCode = isSecondaryAxis ? chart.SecondaryAxisNumberFormatCode : chart.YAxisNumberFormatCode;
                var boundsSupported = isSecondaryAxis
                    ? ChartTypeSupport.SupportsSecondaryAxis(chart.Type)
                    : ChartTypeSupport.SupportsYAxisBounds(chart.Type);
                var boundsUseLogAxis = isSecondaryAxis ? ShouldUseSecondaryLogAxis(chart) : ShouldUseLogAxis(chart, axis);

                if (boundsSupported)
                {
                    if (boundsMinimum is { } minimum)
                        axis.Minimum = boundsUseLogAxis ? Math.Max(double.Epsilon, minimum) : minimum;
                    if (boundsMaximum is { } maximum)
                        axis.Maximum = boundsUseLogAxis ? Math.Max(double.Epsilon, maximum) : maximum;
                    if (boundsMajorUnit is { } majorUnit)
                        axis.MajorStep = majorUnit;
                    if (boundsMinorUnit is { } minorUnit)
                        axis.MinorStep = minorUnit;
                }
                var yDisplayUnitDivisor = GetAxisDisplayUnitDivisor(chart.YAxisDisplayUnit, chart.YAxisCustomDisplayUnit);
                if (boundsSupported &&
                    HasExplicitAxisNumberFormat(boundsNumberFormat, boundsNumberFormatCode) &&
                    axis.LabelFormatter is null)
                    axis.LabelFormatter = value => FormatValueAxisLabel(
                        boundsNumberFormat,
                        boundsNumberFormatCode,
                        ChartRenderPolicyPlanner.ScalePercentStackedAxisLabelValue(chart, false, boundsNumberFormat, boundsNumberFormatCode, value));
                ApplyAxisDisplayUnit(axis, yDisplayUnitDivisor, chart.YAxisDisplayUnit, chart.YAxisCustomDisplayUnit);
                ApplyGridlineStyle(
                    axis,
                    chart.ShowYAxisMajorGridlines,
                    chart.ShowYAxisMinorGridlines,
                    chart.YAxisMajorGridlineColor,
                    chart.YAxisMinorGridlineColor,
                    chart.YAxisGridlineThickness);
                ApplyTickAndLabelStyle(axis, chart.YAxisMajorTickStyle, chart.YAxisMinorTickStyle, chart.ShowYAxisLabels);
                ApplyAxisLabelStyle(axis, chart.ResolveYAxisLabelTextColor(theme), chart.YAxisLabelFontSize, chart.YAxisLabelAngle);
                ApplyAxisLineStyle(axis, chart.YAxisLineColor, chart.YAxisLineThickness, IsCategoryAxis(chart, axis));
            }
        }

        // Excel's automatic value-axis scale (5% headroom, zero baseline only for a wide spread, 1/2/5 major
        // unit) and the category slots a trendline forecast appends: shared with the Avalonia layout engine
        // through ExcelAxisAutoScale so both hosts agree with Excel instead of with OxyPlot's own auto range.
        ApplyExcelAutoScale(model, chart);
        ExtendCategoryAxisForTrendlineForecast(model, chart);

        // R90-render-chart-axis-titles-5-2: runs after the loop above so it sees the final axis set
        // (a category axis is never log-converted, but the value axis in the same model may be).
        ApplyCategoryAxisSkip(model, chart);
    }

    /// <summary>
    /// The category axis of a line/area chart: points between tick marks (centered slots, Excel's default for
    /// line charts) or on the tick marks (area default, or an authored <c>crossBetween="midCat"</c>).
    /// </summary>
    private static LinearAxis CreateLineAreaCategoryAxis(ChartModel chart, IReadOnlyList<string> labels) =>
        ChartRenderPolicyPlanner.CategoryAxisIsBetweenTicks(chart)
            ? CreateCenteredIndexedCategoryAxis(AxisPosition.Bottom, chart.XAxisTitle, labels)
            : CreateZeroBasedIndexedCategoryAxis(AxisPosition.Bottom, chart.XAxisTitle, labels);

    /// <summary>
    /// Fills every still-automatic bound / major unit of the plain value axes with Excel's auto scale,
    /// computed from the extents of the series plotted on each axis (whisker and trendline series included,
    /// so error bars and forecasts widen the axis like Excel). Explicit chart bounds always win.
    /// </summary>
    private static void ApplyExcelAutoScale(PlotModel model, ChartModel chart)
    {
        foreach (var axis in model.Axes)
        {
            // Exact type: indexed category axes, date axes and log axes derive from LinearAxis/Axis and
            // keep their own scaling.
            if (axis.GetType() != typeof(LinearAxis))
                continue;

            var horizontal = axis.Position is AxisPosition.Bottom or AxisPosition.Top;
            var needsMin = double.IsNaN(axis.Minimum);
            var needsMax = double.IsNaN(axis.Maximum);
            var needsStep = double.IsNaN(axis.MajorStep);
            if (!needsMin && !needsMax && !needsStep)
                continue;

            var isFixedRange = !needsMin && !needsMax;
            double low;
            double high;
            if (isFixedRange)
            {
                (low, high) = (axis.Minimum, axis.Maximum);
            }
            else if (!TryGetAxisDataExtent(model, axis, horizontal, out low, out high))
            {
                continue;
            }

            if (isFixedRange)
            {
                if (needsStep && high > low)
                    axis.MajorStep = ExcelAxisAutoScale.ChooseMajorUnitForRange(low, high);
                continue;
            }

            var auto = ExcelAxisAutoScale.Compute(low, high);
            if (needsMin)
                axis.Minimum = auto.Minimum;
            if (needsMax)
                axis.Maximum = auto.Maximum;
            if (needsStep && needsMin && needsMax)
                axis.MajorStep = auto.MajorUnit;
        }
    }

    private static bool TryGetAxisDataExtent(PlotModel model, Axis axis, bool horizontal, out double low, out double high)
    {
        var lo = double.PositiveInfinity;
        var hi = double.NegativeInfinity;

        var isOnlyAxisOfOrientation = model.Axes.Count(other =>
            (other.Position is AxisPosition.Bottom or AxisPosition.Top) == horizontal) == 1;
        var firstOfOrientation = model.Axes.First(other =>
            (other.Position is AxisPosition.Bottom or AxisPosition.Top) == horizontal);

        void Add(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return;
            lo = Math.Min(lo, value);
            hi = Math.Max(hi, value);
        }

        foreach (var series in model.Series)
        {
            if (series is not XYAxisSeries xy)
                continue;

            // OxyPlot plots a series with no axis key on the first axis of that orientation.
            var key = horizontal ? xy.XAxisKey : xy.YAxisKey;
            var plotsOnThisAxis = key is null
                ? ReferenceEquals(axis, firstOfOrientation)
                : axis.Key == key;
            if (!plotsOnThisAxis && !isOnlyAxisOfOrientation)
                continue;

            switch (series)
            {
                case RectangleBarSeries bars:
                    // The end of the bar farthest from zero is the plotted (or cumulative stacked) value.
                    foreach (var item in bars.Items)
                    {
                        if (horizontal)
                        {
                            Add(Math.Abs(item.X1) >= Math.Abs(item.X0) ? item.X1 : item.X0);
                        }
                        else
                        {
                            Add(Math.Abs(item.Y1) >= Math.Abs(item.Y0) ? item.Y1 : item.Y0);
                        }
                    }

                    break;
                case BarSeries bars:
                    if (horizontal)
                    {
                        foreach (var item in bars.Items)
                            Add(item.Value);
                    }

                    break;
                case HighLowSeries stock:
                    foreach (var item in stock.Items)
                    {
                        if (horizontal)
                        {
                            Add(item.X);
                        }
                        else
                        {
                            Add(item.High);
                            Add(item.Low);
                        }
                    }

                    break;
                case AreaSeries area:
                    foreach (var point in area.Points)
                        Add(horizontal ? point.X : point.Y);
                    break;
                case LineSeries line:
                    foreach (var point in line.Points)
                        Add(horizontal ? point.X : point.Y);
                    break;
                case ScatterSeries scatter:
                    foreach (var point in scatter.Points)
                        Add(horizontal ? point.X : point.Y);
                    break;
            }
        }

        low = lo;
        high = hi;
        return !double.IsInfinity(lo) && !double.IsInfinity(hi);
    }

    /// <summary>
    /// A trendline's Forward forecast appends category slots to the (indexed or labelled) category axis,
    /// like Excel: slots between tick marks need <c>ceil(forward - 0.5)</c>, points on tick marks
    /// <c>ceil(forward)</c>. Backward forecasts (limited to half a period) never add one.
    /// </summary>
    private static void ExtendCategoryAxisForTrendlineForecast(PlotModel model, ChartModel chart)
    {
        var forecastEnd = double.NegativeInfinity;
        foreach (var series in model.Series)
        {
            if (series is LineSeries line && ReferenceEquals(line.Tag, TrendlineSeriesTag))
            {
                foreach (var point in line.Points)
                {
                    if (!double.IsNaN(point.X))
                        forecastEnd = Math.Max(forecastEnd, chart.Type == ChartType.Bar ? point.Y : point.X);
                }
            }
        }

        if (double.IsInfinity(forecastEnd))
            return;

        foreach (var axis in model.Axes)
        {
            switch (axis)
            {
                case SkipAwareIndexedCategoryAxis indexed
                    when indexed.Position is AxisPosition.Bottom && !double.IsNaN(indexed.Maximum):
                {
                    var betweenTicks = indexed.Minimum < 0;
                    var wanted = betweenTicks
                        ? Math.Ceiling(forecastEnd + 0.5 - 1e-9) - 0.5
                        : Math.Ceiling(forecastEnd - 1e-9);
                    if (wanted > indexed.Maximum)
                        indexed.Maximum = wanted;
                    break;
                }

                case CategoryAxis category when category.Position is AxisPosition.Left && chart.Type == ChartType.Bar:
                {
                    var wanted = (int)Math.Ceiling(forecastEnd + 0.5 - 1e-9);
                    while (category.Labels.Count < wanted)
                        category.Labels.Add(string.Empty);
                    break;
                }
            }
        }
    }

    private static LinearAxis CreateCenteredIndexedCategoryAxis(
        AxisPosition position,
        string? title,
        IReadOnlyList<string> labels,
        int? effectiveCount = null)
    {
        var count = effectiveCount ?? labels.Count;
        return CreateIndexedCategoryAxis(position, title, labels, -0.5, Math.Max(0.5, count - 0.5));
    }

    private static LinearAxis CreateZeroBasedIndexedCategoryAxis(
        AxisPosition position,
        string? title,
        IReadOnlyList<string> labels) =>
        CreateIndexedCategoryAxis(position, title, labels, 0, Math.Max(1, labels.Count - 1));

    private static LinearAxis CreateIndexedCategoryAxis(
        AxisPosition position,
        string? title,
        IReadOnlyList<string> labels,
        double minimum,
        double maximum) =>
        new SkipAwareIndexedCategoryAxis
        {
            Position = position,
            Title = title,
            Minimum = minimum,
            Maximum = maximum,
            MajorStep = 1,
            MinorStep = 1,
            LabelFormatter = value => GetIndexedCategoryAxisLabel(labels, value)
        };

    private static CategoryAxis CreateCategoryAxis(
        AxisPosition position,
        string? title,
        IReadOnlyList<string> labels)
    {
        var axis = new SkipAwareCategoryAxis { Position = position, Title = title };
        axis.Labels.AddRange(labels);
        return axis;
    }

    private static string GetIndexedCategoryAxisLabel(IReadOnlyList<string> labels, double value)
    {
        var index = (int)Math.Round(value);
        return index >= 0 && index < labels.Count ? labels[index] : "";
    }

    /// <summary>
    /// Whether a value axis has an explicit (non-default) number format to apply -- either the raw
    /// OOXML format code (<paramref name="formatCode"/>, e.g. <c>"#,##0"</c> or a custom currency/date
    /// code) or the coarse <paramref name="format"/> enum bucket. Gates the WPF <c>LabelFormatter</c>
    /// override the same way <see cref="FormatValueAxisLabel"/> reads it, so the two never disagree
    /// about whether an axis "has formatting".
    /// </summary>
    private static bool HasExplicitAxisNumberFormat(ChartDataLabelNumberFormat format, string? formatCode) =>
        format != ChartDataLabelNumberFormat.General || HasUsableNumberFormatCode(formatCode);

    private static bool HasUsableNumberFormatCode(string? formatCode) =>
        !string.IsNullOrWhiteSpace(formatCode) && !formatCode.Equals("General", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// R135-render-chart-axis-numfmt-parity: the WPF value-axis <c>LabelFormatter</c> previously only
    /// ever consulted the coarse <see cref="ChartDataLabelNumberFormat"/> enum bucket
    /// (<see cref="ChartDataLabelTextPlanner.FormatAxisValue"/>, a 4-way switch recognizing only
    /// General/Number/Currency/Percent) and never looked at the raw OOXML format code stored
    /// side-by-side on the model (<c>XAxisNumberFormatCode</c>/<c>YAxisNumberFormatCode</c>, populated
    /// from <c>&lt;c:numFmt formatCode="..."/&gt;</c> by <see cref="FreeX.Core.IO.XlsxChartAxisReader.FromXlsxNumberFormatCode"/>,
    /// which itself only maps 3 exact literal codes to a non-General bucket and collapses every other
    /// real-world code -- thousands separators, custom currency/accounting codes, date codes, extra
    /// decimal places -- to General). So a value axis formatted in Excel as e.g. "#,##0" or "0.0%" or a
    /// custom currency code rendered with plain "0.###" ticks (or, when the enum itself also landed on
    /// General, OxyPlot's own unrelated default) instead of the format the workbook actually specifies.
    /// The portable/Avalonia layout (<c>ChartLayoutEngine.BuildValueAxisLayout</c>) already prefers the
    /// raw code through the shared <see cref="NumberFormatter"/> (the same engine that formats cell
    /// values) and only falls back to the enum bucket when no raw code is present; this routes the WPF
    /// renderer through the identical precedence so both shells render the exact same tick text for the
    /// exact same chart.
    /// </summary>
    private static string FormatValueAxisLabel(ChartDataLabelNumberFormat format, string? formatCode, double value) =>
        HasUsableNumberFormatCode(formatCode)
            ? NumberFormatter.Format(new NumberValue(value), formatCode!)
            : ChartDataLabelTextPlanner.FormatAxisValue(format, value);

    /// <summary>
    /// R131-render-chart-date-category-axis: when the category axis is marked as a date axis
    /// (<see cref="ChartModel.XAxisIsDateAxis"/>, OOXML's <c>&lt;c:dateAx&gt;</c>) and every category
    /// label parses as a date, builds a real <see cref="DateTimeAxis"/> plus one X position per
    /// category proportional to its actual date (the same day-based scale <see cref="DateTimeAxis.ToDouble"/>
    /// uses, mirroring the existing Stock-chart date axis in <c>ChartRenderer.Stock.cs</c>'s
    /// GetStockXValues) instead of the plain 0,1,2… index Column/Area/Line charts used unconditionally
    /// before this fix -- so unevenly spaced dates (e.g. Jan 1, Jan 2, Jan 10) plot with proportional
    /// gaps instead of collapsing to equal intervals. Returns false -- and leaves both out parameters
    /// at their default -- whenever the chart isn't marked as a date axis, has no categories, or any
    /// single category fails to parse as a date, so callers fall back to exactly the previous
    /// evenly-spaced indexed category axis; this also means a plain (non-date) text category axis is
    /// completely unaffected by this method ever being called.
    /// </summary>
    private static bool TryBuildDateCategoryAxis(
        ChartModel chart,
        IReadOnlyList<string> categories,
        out DateTimeAxis? dateAxis,
        out double[] positions)
    {
        dateAxis = null;
        if (!ChartRenderPolicyPlanner.TryResolveDateCategoryPositions(
                chart,
                categories,
                out positions,
                out var minValue,
                out var maxValue))
        {
            return false;
        }

        dateAxis = new DateTimeAxis
        {
            Position = AxisPosition.Bottom,
            Title = chart.XAxisTitle,
            StringFormat = "d",
            IntervalType = DateTimeIntervalType.Days,
            Minimum = minValue - 0.5,
            Maximum = maxValue + 0.5
        };
        return true;
    }

    /// <summary>
    /// R131-render-chart-axis-crosses: applies Excel's Format Axis &gt; Axis crosses &gt; Maximum
    /// category (<see cref="ChartAxisCrosses.Maximum"/>, OOXML's <c>&lt;c:crosses val="max"/&gt;</c>,
    /// round-tripped via <see cref="ChartModel.XAxisCrosses"/>/<see cref="ChartModel.YAxisCrosses"/>)
    /// to where the axis line and its labels are actually drawn -- flipping the physical
    /// <see cref="Axis.Position"/> to the opposite edge (Bottom&lt;-&gt;Top, Left&lt;-&gt;Right) of
    /// this axis's plot-area side. Every other value is a deliberate no-op: <see cref="ChartAxisCrosses.Minimum"/>
    /// already matches the default edge every axis already renders at, and <see cref="ChartAxisCrosses.AutoZero"/>
    /// -- the <see cref="ChartModel"/> default for the overwhelming majority of charts that never
    /// touch this setting -- deliberately keeps the pre-existing edge rendering rather than attempting
    /// a true zero-crossing repositioning, so this fix cannot regress any chart that didn't explicitly
    /// opt into "crosses at maximum". <see cref="ChartAxisCrosses.Custom"/> (crosses at a specific
    /// authored value) is also left as a no-op for the same reason -- it has no single edge to flip to.
    /// </summary>
    private static void ApplyAxisCrossesPosition(Axis axis, ChartAxisCrosses crosses)
    {
        var side = axis.Position switch
        {
            AxisPosition.Bottom => AxisSide.Bottom,
            AxisPosition.Top => AxisSide.Top,
            AxisPosition.Left => AxisSide.Left,
            AxisPosition.Right => AxisSide.Right,
            _ => (AxisSide?)null,
        };
        if (side is not { } currentSide)
            return;

        axis.Position = ChartRenderPolicyPlanner.ResolveAxisSide(currentSide, crosses) switch
        {
            AxisSide.Bottom => AxisPosition.Bottom,
            AxisSide.Top => AxisPosition.Top,
            AxisSide.Left => AxisPosition.Left,
            AxisSide.Right => AxisPosition.Right,
            _ => axis.Position,
        };
    }

    private static void ApplyAreaStyle(PlotModel model, ChartModel chart, WorkbookTheme theme)
    {
        // R44-meta-1: "No Fill"/"No Line" are explicit user choices distinct from "nothing set" --
        // force the OxyPlot model to render transparent instead of leaving its own opaque default.
        if (chart.IsChartAreaFillSuppressed)
            model.Background = OxyColors.Transparent;
        else if (chart.ChartAreaRawFillXml is { Length: > 0 } chartAreaRawFill &&
            ChartSeriesFillPlanner.Plan(chartAreaRawFill, theme) is not null)
            model.Background = OxyColors.Transparent;
        else if (chart.ResolveChartAreaFillColor(theme) is { } chartFill)
            model.Background = OxyColor.FromRgb(chartFill.R, chartFill.G, chartFill.B);

        if (chart.IsPlotAreaFillSuppressed)
            model.PlotAreaBackground = OxyColors.Transparent;
        else if (chart.PlotAreaRawFillXml is { Length: > 0 } plotAreaRawFill &&
            TryCreatePlotAreaFillAnnotation(model, plotAreaRawFill, theme))
            model.PlotAreaBackground = OxyColors.Transparent;
        else if (chart.ResolvePlotAreaFillColor(theme) is { } plotFill)
            model.PlotAreaBackground = OxyColor.FromRgb(plotFill.R, plotFill.G, plotFill.B);

        if (chart.IsPlotAreaLineSuppressed)
        {
            model.PlotAreaBorderColor = OxyColors.Transparent;
            model.PlotAreaBorderThickness = new OxyThickness(0);
        }
        else
        {
            if (chart.ResolvePlotAreaBorderColor(theme) is { } plotBorder)
                model.PlotAreaBorderColor = OxyColor.FromRgb(plotBorder.R, plotBorder.G, plotBorder.B);
            model.PlotAreaBorderThickness = new OxyThickness(chart.PlotAreaBorderThickness);
        }

        if (chart.ResolveChartDefaultTextColor(theme) is { } defaultText)
            model.TextColor = OxyColor.FromRgb(defaultText.R, defaultText.G, defaultText.B);
    }

    private static void ApplyTitleStyle(PlotModel model, ChartModel chart, WorkbookTheme theme)
    {
        model.TitleFontSize = chart.ChartTitleFontSize;
        model.TitleFontWeight = chart.ChartTitleBold == false ? OxyPlot.FontWeights.Normal : OxyPlot.FontWeights.Bold;
        if (chart.ResolveChartTitleTextColor(theme) is { } titleColor)
            model.TitleColor = OxyColor.FromRgb(titleColor.R, titleColor.G, titleColor.B);
    }

    private static void ApplyAxisTitleStyle(Axis axis, ChartModel chart, WorkbookTheme theme)
    {
        axis.TitleFontSize = chart.AxisTitleFontSize;
        if (chart.ResolveAxisTitleTextColor(theme) is { } titleColor)
            axis.TitleColor = OxyColor.FromRgb(titleColor.R, titleColor.G, titleColor.B);
    }

    private static void ApplyGridlineStyle(
        Axis axis,
        bool showMajor,
        bool showMinor,
        CellColor? majorColor,
        CellColor? minorColor,
        double thickness)
    {
        axis.MajorGridlineStyle = showMajor ? LineStyle.Solid : LineStyle.None;
        axis.MajorGridlineColor = ToOxyColor(majorColor) ?? OxyColor.FromRgb(220, 220, 220);
        axis.MajorGridlineThickness = thickness;
        axis.MinorGridlineStyle = showMinor ? LineStyle.Dot : LineStyle.None;
        axis.MinorGridlineColor = ToOxyColor(minorColor) ?? OxyColor.FromRgb(235, 235, 235);
        axis.MinorGridlineThickness = Math.Max(0.25, thickness * 0.75);
    }

    private static void ApplyTickAndLabelStyle(
        Axis axis,
        ChartAxisTickStyle majorTickStyle,
        ChartAxisTickStyle minorTickStyle,
        bool showLabels)
    {
        axis.TickStyle = ToOxyTickStyle(majorTickStyle);
        axis.MajorTickSize = GetTickSize(majorTickStyle);
        axis.MinorTickSize = GetTickSize(minorTickStyle);
        if (!showLabels)
            axis.TextColor = OxyColors.Transparent;
    }

    private static void ApplyAxisLabelStyle(Axis axis, CellColor? textColor, double fontSize, double angle)
    {
        axis.FontSize = fontSize;
        axis.Angle = angle;
        if (textColor is { } color && axis.TextColor != OxyColors.Transparent)
            axis.TextColor = OxyColor.FromRgb(color.R, color.G, color.B);
    }

    /// <summary>
    /// Excel's default axis lines: the category axis gets a light grey line (D9D9D9, 0.75 pt) and the value axis
    /// none at all, so a chart whose axis line was never formatted shows no dark value-axis rule. An authored
    /// colour (Format Axis > Line) always draws the line, on either kind of axis.
    /// </summary>
    private static void ApplyAxisLineStyle(Axis axis, CellColor? color, double thickness, bool isCategoryAxis)
    {
        if (color is null && !isCategoryAxis)
        {
            axis.AxislineStyle = LineStyle.None;
            return;
        }

        axis.AxislineStyle = LineStyle.Solid;
        axis.AxislineThickness = thickness;
        axis.AxislineColor = color is { } lineColor
            ? OxyColor.FromRgb(lineColor.R, lineColor.G, lineColor.B)
            : ExcelDefaultAxisLineColor;
    }

    private static readonly OxyColor ExcelDefaultAxisLineColor = OxyColor.FromRgb(0xD9, 0xD9, 0xD9);

    /// <summary>
    /// True when <paramref name="axis"/> is the category axis of the chart: the bottom axis of a column/line/area
    /// style chart, the left axis of a bar chart. XY charts (scatter, bubble) have two value axes and no category axis.
    /// </summary>
    private static bool IsCategoryAxis(ChartModel chart, Axis axis)
    {
        if (chart.Type is ChartType.Scatter or ChartType.Bubble || axis.Key == SecondaryYAxisKey)
            return false;

        var barFamily = chart.Type is ChartType.Bar or ChartType.StackedBar or ChartType.PercentStackedBar or ChartType.ThreeDBar;
        return axis.Position is AxisPosition.Bottom or AxisPosition.Top ? !barFamily : barFamily;
    }

    private static double GetTickSize(ChartAxisTickStyle tickStyle) =>
        tickStyle switch
        {
            ChartAxisTickStyle.None => 0,
            ChartAxisTickStyle.Inside => 4,
            ChartAxisTickStyle.Cross => 8,
            _ => 6
        };

    private static TickStyle ToOxyTickStyle(ChartAxisTickStyle tickStyle) =>
        tickStyle switch
        {
            ChartAxisTickStyle.None => TickStyle.None,
            ChartAxisTickStyle.Inside => TickStyle.Inside,
            ChartAxisTickStyle.Cross => TickStyle.Crossing,
            _ => TickStyle.Outside
        };

    /// <summary>
    /// Applies Excel's "Values in reverse order" axis option (<see cref="ChartModel.XAxisReverseOrder"/>/
    /// <see cref="ChartModel.YAxisReverseOrder"/>, OOXML scaling <c>orientation="maxMin"</c>) to the
    /// actual plotted geometry by swapping <see cref="Axis.StartPosition"/>/<see cref="Axis.EndPosition"/>
    /// (OxyPlot's own reversed-axis mechanism — <c>0</c> is bottom/left, <c>1</c> is top/right, so
    /// swapping them flips every series/gridline/tick drawn against this axis). Previously only the
    /// printed axis *label text* was repositioned to fake a reversal (<c>PrintChartTextOverlayPlanner</c>),
    /// which left the plotted bars/lines pointing the un-reversed way under reversed labels; driving the
    /// axis itself keeps the interactive chart, the print label overlay, and the underlying series all
    /// consistent.
    /// </summary>
    private static void ApplyAxisReverseOrder(Axis axis, bool reverseOrder)
    {
        if (!reverseOrder)
            return;

        (axis.StartPosition, axis.EndPosition) = (1, 0);
    }

    private static bool ShouldUseLogAxis(ChartModel chart, Axis axis) =>
        axis.Position is AxisPosition.Bottom or AxisPosition.Top
            ? chart.XAxisLogScale && ChartTypeSupport.SupportsXAxisLogScale(chart.Type)
            : chart.YAxisLogScale && ChartTypeSupport.SupportsYAxisLogScale(chart.Type);

    /// <summary>
    /// R135-render-chart-secondary-axis-scale: the secondary value axis's OWN log-scale flag
    /// (<see cref="ChartModel.SecondaryAxisLogScale"/>, round-tripped separately from the primary
    /// Y axis's <see cref="ChartModel.YAxisLogScale"/> by <c>XlsxChartAxisReader.ApplySecondaryAxisProperties</c>)
    /// -- previously <see cref="ShouldUseLogAxis"/> was applied to every Left/Right axis including
    /// the secondary one, so a combo chart with only its PRIMARY axis set to log scale silently
    /// log-converted the secondary axis too (and vice versa, a log-scale secondary axis stayed
    /// linear unless the primary also asked for log scale).
    /// </summary>
    private static bool ShouldUseSecondaryLogAxis(ChartModel chart) =>
        chart.SecondaryAxisLogScale == true && ChartTypeSupport.SupportsSecondaryAxis(chart.Type);

    private static double GetPositiveAxisValue(double value) =>
        double.IsNaN(value) || value <= 0 ? double.NaN : value;

    /// <summary>
    /// Resolves Excel's Format Axis &gt; Display Units (<c>&lt;c:dispUnits&gt;</c>, round-tripped via
    /// <see cref="ChartModel.XAxisDisplayUnit"/>/<see cref="ChartModel.YAxisDisplayUnit"/> and their
    /// custom-unit overrides) to the numeric divisor Excel scales tick labels by. A custom unit
    /// (<c>&lt;c:custUnit&gt;</c>) always wins when present and positive-finite, matching the writer's
    /// own precedence (XlsxChartXmlWriter.Axes.cs ToAxisDisplayUnitXml). Returns null when no display
    /// unit is set, so callers can distinguish "no scaling" from "scale by 1".
    /// </summary>
    private static double? GetAxisDisplayUnitDivisor(ChartAxisDisplayUnit? unit, double? customUnit)
        => ChartRenderPolicyPlanner.ResolveAxisDisplayUnitDivisor(unit, customUnit);

    /// <summary>
    /// Applies Excel's axis Display Unit to <paramref name="axis"/>: tick labels are divided by
    /// <paramref name="divisor"/> (so an axis maximum of 3,000,000 with unit=Millions reads "3"), and
    /// the axis title gains a "(Millions)"-style suffix so the scale is still communicated even though
    /// the raw values are no longer shown (Excel draws this as a separate rotated display-units label;
    /// appending it to the axis title is the closest single-line equivalent this renderer already has
    /// a slot for). No-ops when no display unit is set, so unaffected charts render unchanged.
    /// </summary>
    private static void ApplyAxisDisplayUnit(Axis axis, double? divisor, ChartAxisDisplayUnit? unit, double? customUnit)
    {
        if (divisor is not { } scale || scale <= 0 || !double.IsFinite(scale))
            return;

        var innerFormatter = axis.LabelFormatter;
        axis.LabelFormatter = value =>
        {
            var scaled = value / scale;
            return innerFormatter is not null
                ? innerFormatter(scaled)
                : scaled.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        };

        var unitLabel = GetAxisDisplayUnitLabel(unit, customUnit);
        if (string.IsNullOrEmpty(unitLabel))
            return;

        axis.Title = string.IsNullOrEmpty(axis.Title) ? unitLabel : $"{axis.Title} ({unitLabel})";
    }

    private static string GetAxisDisplayUnitLabel(ChartAxisDisplayUnit? unit, double? customUnit)
        => ChartRenderPolicyPlanner.ResolveAxisDisplayUnitLabel(unit, customUnit);
}
