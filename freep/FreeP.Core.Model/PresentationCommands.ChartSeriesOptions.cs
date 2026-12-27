namespace FreeP.Core.Model;

/// <summary>Atomically updates supported formatting options for one chart series.</summary>
public sealed class SetChartSeriesOptionsCommand : IPresentationCommand
{
    private readonly int _slideIndex;
    private readonly uint _shapeId;
    private readonly ChartSeriesOptions _newOptions;

    private bool? _oldSmoothLine;
    private bool _oldOnSecondaryAxis;
    private bool? _oldInvertIfNegative;
    private ChartType? _oldOverrideChartType;
    private List<ChartPlotGroup>? _oldPlotGroups;
    private int[]? _oldPlotGroupIndices;
    private ChartAxis? _oldSecondaryValueAxis;
    private ChartLineStyle? _oldLineStyle;
    private ChartMarkerStyle? _oldMarkerStyle;
    private ThemeAwareColor? _oldFillColor;
    private ShapeFill? _oldFill;
    private ChartDataLabels? _oldDataLabels;
    private ChartErrorBars? _oldErrorBars;
    private ChartErrorBars? _oldSecondaryErrorBars;
    private ChartTrendline? _oldTrendline;

    public SetChartSeriesOptionsCommand(int slideIndex, uint shapeId, ChartSeriesOptions options)
    {
        _slideIndex = slideIndex;
        _shapeId = shapeId;
        _newOptions = options ?? throw new ArgumentNullException(nameof(options));
    }

    public string Label => "Set Chart Series Options";

    public int EstimatedBytes => PresentationCommandSizeEstimator.Combine(new[]
    {
        PresentationCommandSizeEstimator.EstimateBytes(_newOptions.Fill),
        PresentationCommandSizeEstimator.EstimateBytes(_oldFill),
        PresentationCommandSizeEstimator.EstimateBytes(_oldMarkerStyle?.Fill),
    });

    // r202: mirrors the guard Apply opens with -- otherwise the bus pushes an undo entry for a
    // command that changed nothing, and that push clears the redo stack.
    public bool HasEffect(Presentation p) =>
        ChartHelper.FindFormattingEditable(p, _slideIndex, _shapeId) is { } chart
        && _newOptions.SeriesIndex >= 0 && _newOptions.SeriesIndex < chart.Series.Count;

    public void Apply(Presentation p)
    {
        var chart = ChartHelper.FindFormattingEditable(p, _slideIndex, _shapeId);
        if (chart is null || _newOptions.SeriesIndex < 0 || _newOptions.SeriesIndex >= chart.Series.Count)
            return;
        var series = chart.Series[_newOptions.SeriesIndex];

        _oldSmoothLine = series.SmoothLine;
        _oldOnSecondaryAxis = series.OnSecondaryAxis;
        _oldInvertIfNegative = series.InvertIfNegative;
        _oldOverrideChartType = series.OverrideChartType;
        _oldPlotGroups = null;
        _oldPlotGroupIndices = null;
        _oldSecondaryValueAxis = CloneAxis(chart.SecondaryValueAxis);
        _oldLineStyle = CloneLineStyle(series.LineStyle);
        _oldMarkerStyle = CloneMarkerStyle(series.MarkerStyle);
        _oldFillColor = series.FillColor;
        _oldFill = series.Fill;
        _oldDataLabels = CloneDataLabels(series.DataLabels);
        _oldErrorBars = CloneErrorBars(series.ErrorBars);
        _oldSecondaryErrorBars = CloneErrorBars(series.SecondaryErrorBars);
        _oldTrendline = CloneTrendline(series.Trendline);

        series.SmoothLine = _newOptions.SmoothLine;
        series.InvertIfNegative = _newOptions.InvertIfNegative;
        bool columnCombo = chart.ChartType is ChartType.ColumnClustered or ChartType.ColumnStacked or ChartType.ColumnStacked100 &&
            (_oldOverrideChartType is null or ChartType.Line or ChartType.LineMarkers) &&
            (_newOptions.OverrideChartType is null or ChartType.Line or ChartType.LineMarkers) &&
            (series.PlotGroupIndex == 0 || series.PlotGroupIndex <= chart.AdditionalPlotGroups.Count &&
                chart.AdditionalPlotGroups[series.PlotGroupIndex - 1].ChartType is ChartType.Line or ChartType.LineMarkers);
        if (columnCombo && (_oldOverrideChartType != _newOptions.OverrideChartType ||
            _oldOnSecondaryAxis != _newOptions.OnSecondaryAxis && _newOptions.OverrideChartType.HasValue))
        {
            _oldPlotGroups = chart.AdditionalPlotGroups.ToList();
            _oldPlotGroupIndices = chart.Series.Select(item => item.PlotGroupIndex).ToArray();
            AssignColumnComboGroup(chart, series, _newOptions.OverrideChartType, _newOptions.OnSecondaryAxis);
        }
        series.OnSecondaryAxis = columnCombo && _oldPlotGroups is not null
            ? _newOptions.OverrideChartType.HasValue && _newOptions.OnSecondaryAxis
            : _newOptions.OnSecondaryAxis || _newOptions.OverrideChartType.HasValue;
        series.OverrideChartType = _newOptions.OverrideChartType;
        if (chart.Series.Any(item => item.OnSecondaryAxis))
            chart.SecondaryValueAxis ??= new ChartAxis();
        else if (_oldSecondaryValueAxis is null)
            chart.SecondaryValueAxis = null;
        else
            chart.SecondaryValueAxis = CloneAxis(_oldSecondaryValueAxis);
        series.FillColor = _newOptions.FillColor;
        series.Fill = _newOptions.Fill;
        series.DataLabels = CloneDataLabels(_newOptions.DataLabels);
        series.ErrorBars = CloneErrorBars(_newOptions.ErrorBars);
        if (series.ErrorBars is null || series.SecondaryErrorBars?.Direction == series.ErrorBars.Direction)
            series.SecondaryErrorBars = null;
        series.Trendline = CloneTrendline(_newOptions.Trendline);

        if (_newOptions.LineColor is not null ||
            _newOptions.LineWidthPt.HasValue ||
            _newOptions.LineDash != OutlineDash.Solid ||
            _newOptions.NoLine ||
            series.LineStyle is not null)
        {
            var line = series.LineStyle ?? new ChartLineStyle();
            line.Color = _newOptions.LineColor;
            line.WidthPt = _newOptions.LineWidthPt;
            line.Dash = _newOptions.LineDash;
            line.NoFill = _newOptions.NoLine;
            series.LineStyle = line;
        }

        if (_newOptions.MarkerSizePt.HasValue || _newOptions.MarkerSymbol != ChartMarkerSymbol.Auto || series.MarkerStyle is not null)
        {
            var marker = series.MarkerStyle ?? new ChartMarkerStyle();
            marker.Symbol = _newOptions.MarkerSymbol;
            marker.SizePt = _newOptions.MarkerSizePt;
            series.MarkerStyle = marker;
        }

        ChartHelper.MarkWorkbookDirty(chart);
    }

    public void Revert(Presentation p)
    {
        var chart = ChartHelper.FindFormattingEditable(p, _slideIndex, _shapeId);
        if (chart is null || _newOptions.SeriesIndex < 0 || _newOptions.SeriesIndex >= chart.Series.Count)
            return;
        var series = chart.Series[_newOptions.SeriesIndex];

        series.SmoothLine = _oldSmoothLine;
        series.OnSecondaryAxis = _oldOnSecondaryAxis;
        series.InvertIfNegative = _oldInvertIfNegative;
        series.OverrideChartType = _oldOverrideChartType;
        if (_oldPlotGroups is not null && _oldPlotGroupIndices is not null)
        {
            chart.AdditionalPlotGroups.Clear();
            chart.AdditionalPlotGroups.AddRange(_oldPlotGroups);
            for (int i = 0; i < chart.Series.Count; i++)
                chart.Series[i].PlotGroupIndex = _oldPlotGroupIndices[i];
        }
        chart.SecondaryValueAxis = CloneAxis(_oldSecondaryValueAxis);
        series.LineStyle = CloneLineStyle(_oldLineStyle);
        series.MarkerStyle = CloneMarkerStyle(_oldMarkerStyle);
        series.FillColor = _oldFillColor;
        series.Fill = _oldFill;
        series.DataLabels = CloneDataLabels(_oldDataLabels);
        series.ErrorBars = CloneErrorBars(_oldErrorBars);
        series.SecondaryErrorBars = CloneErrorBars(_oldSecondaryErrorBars);
        series.Trendline = CloneTrendline(_oldTrendline);
        ChartHelper.MarkWorkbookDirty(chart);
    }

    private static void AssignColumnComboGroup(ChartShape chart, ChartSeries series, ChartType? type, bool secondary)
    {
        int oldIndex = series.PlotGroupIndex;
        ChartPlotGroup? source = oldIndex > 0 ? chart.AdditionalPlotGroups[oldIndex - 1] : null;
        series.PlotGroupIndex = 0;
        if (oldIndex > 0 && !chart.Series.Any(item => item.PlotGroupIndex == oldIndex))
        {
            chart.AdditionalPlotGroups.RemoveAt(oldIndex - 1);
            foreach (var item in chart.Series)
                if (item.PlotGroupIndex > oldIndex) item.PlotGroupIndex--;
        }
        if (type is null) return;

        // Keep authored category and label metadata when splitting an existing group.
        var group = new ChartPlotGroup
        {
            ChartType = type.Value,
            XAxis = source?.XAxis ?? chart.CategoryAxis,
            YAxis = secondary == series.OnSecondaryAxis ? source?.YAxis : null,
            DataLabels = source?.DataLabels
        };
        if (source is not null)
        {
            group.Categories.AddRange(source.Categories);
            foreach (var (index, labels) in source.PointDataLabels)
                group.PointDataLabels[index] = labels;
        }
        chart.AdditionalPlotGroups.Add(group);
        series.PlotGroupIndex = chart.AdditionalPlotGroups.Count;
    }

    private static ChartLineStyle? CloneLineStyle(ChartLineStyle? source) => source is null
        ? null
        : new ChartLineStyle
        {
            Color = source.Color,
            WidthPt = source.WidthPt,
            Dash = source.Dash,
            NoFill = source.NoFill,
        };

    private static ChartMarkerStyle? CloneMarkerStyle(ChartMarkerStyle? source) => source is null
        ? null
        : new ChartMarkerStyle
        {
            Symbol = source.Symbol,
            SizePt = source.SizePt,
            FillColor = source.FillColor,
            Fill = source.Fill,
            StrokeColor = source.StrokeColor,
            StrokeWidthPt = source.StrokeWidthPt,
            NoFill = source.NoFill,
            NoStroke = source.NoStroke,
        };

    private static ChartDataLabels? CloneDataLabels(ChartDataLabels? source) => source is null
        ? null
        : new ChartDataLabels
        {
            Delete = source.Delete,
            ManualLayout = source.ManualLayout?.Clone(),
            ShowValue = source.ShowValue,
            ShowPercent = source.ShowPercent,
            ShowCategoryName = source.ShowCategoryName,
                ShowSeriesName = source.ShowSeriesName,
                ShowLegendKey = source.ShowLegendKey,
                ShowBubbleSize = source.ShowBubbleSize,
                ShowLeaderLines = source.ShowLeaderLines,
            Position = source.Position,
            NumberFormat = source.NumberFormat,
            Separator = source.Separator,
            TextStyle = source.TextStyle is null
                ? null
                : new ChartTextStyle
                {
                    IsImplicitDefault = source.TextStyle.IsImplicitDefault,
                    FontSizePt = source.TextStyle.FontSizePt,
                    Bold = source.TextStyle.Bold,
                    Italic = source.TextStyle.Italic,
                    Color = source.TextStyle.Color,
                    FontFamily = source.TextStyle.FontFamily,
                },
        };

    private static ChartErrorBars? CloneErrorBars(ChartErrorBars? source) => source?.Clone();

    private static ChartTrendline? CloneTrendline(ChartTrendline? source) => source is null
        ? null
        : new ChartTrendline
        {
            Type = source.Type,
            LineStyle = source.LineStyle?.Clone(),
            PolynomialOrder = source.PolynomialOrder,
            Intercept = source.Intercept,
            MovingAveragePeriod = source.MovingAveragePeriod,
            Forward = source.Forward,
            Backward = source.Backward,
            DisplayEquation = source.DisplayEquation,
            DisplayRSquared = source.DisplayRSquared,
        };

    private static ChartAxis? CloneAxis(ChartAxis? source) => source is null
        ? null
        : new ChartAxis
        {
            IsDateAxis = source.IsDateAxis,
            BaseTimeUnit = source.BaseTimeUnit,
            MajorTimeUnit = source.MajorTimeUnit,
            MinorTimeUnit = source.MinorTimeUnit,
            Title = source.Title,
            NumberFormatCode = source.NumberFormatCode,
            NumberFormatSourceLinked = source.NumberFormatSourceLinked,
            Min = source.Min,
            Max = source.Max,
            MajorUnit = source.MajorUnit,
            MinorUnit = source.MinorUnit,
            HasMajorGridlines = source.HasMajorGridlines,
            HasMinorGridlines = source.HasMinorGridlines,
            MajorTickMark = source.MajorTickMark,
            MinorTickMark = source.MinorTickMark,
            TickLabelPosition = source.TickLabelPosition,
            LabelOffsetPercent = source.LabelOffsetPercent,
            NoMultiLevelLabels = source.NoMultiLevelLabels,
            CrossBetween = source.CrossBetween,
            AutoCrossing = source.AutoCrossing,
            LabelAlignment = source.LabelAlignment,
            Crosses = source.Crosses,
            CrossesAt = source.CrossesAt,
            Delete = source.Delete,
        };
}
