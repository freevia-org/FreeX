using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public sealed class ChangePivotChartTypeCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly Guid _chartId;
    private readonly ChartType _chartType;
    private ChartType? _previousType;
    private bool? _previousFirstColIsCategories;

    public string Label => "Change PivotChart Type";

    public ChangePivotChartTypeCommand(SheetId sheetId, Guid chartId, ChartType chartType)
    {
        _sheetId = sheetId;
        _chartId = chartId;
        _chartType = Enum.IsDefined(chartType) ? chartType : ChartType.Column;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.UsePivotTableReports) is { } pivotProtectedOutcome)
            return pivotProtectedOutcome;

        if (!ChartCommandGuards.TryFindChart(sheet, _chartId, out var chart))
            return ChartCommandGuards.PivotChartNotFound();

        // R112-model-drawing-object-lock-1-1: layer in the per-chart Locked override so an
        // author-unlocked PivotChart's type stays editable even while the sheet blocks "Edit objects".
        if (ChartCommandGuards.RejectIfEditObjectsBlocked(sheet, chart) is { } protectedOutcome)
            return protectedOutcome;
        if (!chart.IsPivotChart || string.IsNullOrWhiteSpace(chart.PivotTableName))
            return ChartCommandGuards.SelectedChartIsNotPivotChart();
        if (ChartAuthoringPlanner.RejectIfUnsupported(_chartType) is { } unsupportedOutcome)
            return unsupportedOutcome;

        // r230: the pivot twin of the guard above, deriving the flag the same way Apply does.
        var pivotFirstColIsCategories = _chartType is not (ChartType.Scatter or ChartType.Bubble);
        if (chart.Type == _chartType && chart.FirstColIsCategories == pivotFirstColIsCategories)
            return new CommandOutcome(true, IsNoOp: true);

        _previousType = chart.Type;
        _previousFirstColIsCategories = chart.FirstColIsCategories;
        chart.Type = _chartType;
        chart.FirstColIsCategories = pivotFirstColIsCategories;
        return new CommandOutcome(true, AffectedCells: [chart.DataRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (_previousType is null || _previousFirstColIsCategories is null)
            return;

        if (!ChartCommandGuards.TryFindChart(ctx.GetSheet(_sheetId), _chartId, out var chart))
            return;

        chart.Type = _previousType.Value;
        chart.FirstColIsCategories = _previousFirstColIsCategories.Value;
        _previousType = null;
        _previousFirstColIsCategories = null;
    }
}

public sealed class SetChartStyleCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly Guid _chartId;
    private readonly int? _chartStyleId;
    private int? _previousChartStyleId;
    private bool _applied;

    public string Label => "Chart Style";

    public SetChartStyleCommand(SheetId sheetId, Guid chartId, int? chartStyleId)
    {
        _sheetId = sheetId;
        _chartId = chartId;
        _chartStyleId = NormalizeStyleId(chartStyleId);
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (!ChartCommandGuards.TryFindChart(sheet, _chartId, out var chart))
            return ChartCommandGuards.ChartNotFound();

        // R112-model-drawing-object-lock-1-1: layer in the per-chart Locked override so an
        // author-unlocked chart's style stays editable even while the sheet blocks "Edit objects".
        if (ChartCommandGuards.RejectIfEditObjectsBlocked(sheet, chart) is { } protectedOutcome)
            return protectedOutcome;

        // r210: an equal-value setter -- the gallery/toggle pre-populates the current value, so
        // re-confirming it pushed an undo entry that changed nothing, and that push clears redo.
        if (chart.ChartStyleId == _chartStyleId)
            return new CommandOutcome(true, IsNoOp: true);

        _previousChartStyleId = chart.ChartStyleId;
        chart.ChartStyleId = _chartStyleId;
        _applied = true;
        return new CommandOutcome(true, AffectedCells: [chart.DataRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied)
            return;

        if (!ChartCommandGuards.TryFindChart(ctx.GetSheet(_sheetId), _chartId, out var chart))
            return;

        chart.ChartStyleId = _previousChartStyleId;
        _previousChartStyleId = null;
        _applied = false;
    }

    private static int? NormalizeStyleId(int? chartStyleId)
    {
        if (chartStyleId is null)
            return null;

        return Math.Clamp(chartStyleId.Value, 1, 48);
    }
}

public sealed class ChangeChartTypeCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly Guid _chartId;
    private readonly ChartType _chartType;
    private readonly ChartLineGrouping? _lineGrouping;
    private readonly bool? _lineMarkers;
    private readonly StockChartSubtype? _stockSubtype;
    private ChartType? _previousType;
    private bool? _previousFirstColIsCategories;
    private bool? _previousShowSeriesLines;
    private ChartLineGrouping? _previousLineGrouping;
    private List<ChartSeriesFormat>? _previousSeriesFormats;
    private ChartStockTypeConversion? _stockConversion;

    public string Label => "Change Chart Type";

    /// <param name="lineGrouping">
    /// Excel's Line / Stacked Line / 100% Stacked Line subtype for a 2-D line target; null keeps the
    /// grouping of a chart that already is a line chart (see <see cref="ChartLineSubtypeApplier"/>).
    /// </param>
    /// <param name="lineMarkers">
    /// For a line target: true picks a "with Markers" subtype, false the plain one, null leaves the
    /// series markers as they are.
    /// </param>
    public ChangeChartTypeCommand(
        SheetId sheetId,
        Guid chartId,
        ChartType chartType,
        ChartLineGrouping? lineGrouping = null,
        bool? lineMarkers = null,
        StockChartSubtype? stockSubtype = null)
    {
        _sheetId = sheetId;
        _chartId = chartId;
        _chartType = Enum.IsDefined(chartType) ? chartType : ChartType.Column;
        _lineGrouping = lineGrouping;
        _stockSubtype = _chartType == ChartType.Stock && stockSubtype is { } subtype && Enum.IsDefined(subtype) ? subtype : null;
        _lineMarkers = _chartType is ChartType.Line or ChartType.ThreeDLine ? lineMarkers : null;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (!ChartCommandGuards.TryFindChart(sheet, _chartId, out var chart))
            return ChartCommandGuards.ChartNotFound();

        // R112-model-drawing-object-lock-1-1: layer in the per-chart Locked override so an
        // author-unlocked chart's type stays editable even while the sheet blocks "Edit objects".
        if (ChartCommandGuards.RejectIfEditObjectsBlocked(sheet, chart) is { } protectedOutcome)
            return protectedOutcome;
        if (chart.IsPivotChart)
            return ChartCommandGuards.SelectedChartIsPivotChart();
        if (ChartAuthoringPlanner.RejectIfUnsupported(_chartType) is { } unsupportedOutcome)
            return unsupportedOutcome;

        if (chart.Type == ChartType.Stock && _chartType == ChartType.Stock &&
            (_stockSubtype is null || _stockSubtype == ChartStockReferencePlanner.EffectiveSubtype(chart)))
            return new CommandOutcome(true, IsNoOp: true);

        var firstColIsCategories = _chartType is not (ChartType.Scatter or ChartType.Bubble);
        var toCategory = chart.Type == ChartType.Stock && ChartStockTypeConversion.SupportsCategoryTarget(_chartType);
        var changeStockSubtype = chart.Type == ChartType.Stock && _chartType == ChartType.Stock &&
            _stockSubtype is { } requested && requested != ChartStockReferencePlanner.EffectiveSubtype(chart);
        var stockReferences = toCategory || changeStockSubtype
            ? ChartStockReferencePlanner.GetReferences(ctx.Workbook, chart) : [];
        var toStock = _chartType == ChartType.Stock && ChartStockTypeConversion.SupportsCategoryTarget(chart.Type);
        if (changeStockSubtype && stockReferences.Count != ChartStockReferencePlanner.Dimensions(_stockSubtype!.Value).Count)
            return new CommandOutcome(false, "The selected stock subtype requires a matching number of data series.");
        if (toStock && _stockSubtype is { } selectedSubtype &&
            ChartTypeSupport.GetDataSeriesCount(chart) != ChartStockReferencePlanner.Dimensions(selectedSubtype).Count)
            return new CommandOutcome(false, "The selected stock subtype requires a matching number of data series.");
        if (toStock && ChartTypeSupport.GetDataSeriesCount(chart) is < 3 or > 5)
            return new CommandOutcome(false, "A stock chart requires three to five data series.");
        if (toStock && chart.EmbeddedSeriesData is { Count: > 0 } embedded &&
            chart.DataRange.RowCount <= (chart.FirstRowIsHeader ? 1u : 0u) &&
            embedded.Any(item => string.IsNullOrWhiteSpace(chart.VerbatimSeriesFormulas?
                .LastOrDefault(formula => formula.SeriesIndex == item.SeriesIndex)?.ValFormula)))
            return new CommandOutcome(false, "Stock chart source references are unavailable.");
        if (!toCategory && !toStock && !changeStockSubtype &&
            !HasUsableChartData(_chartType, chart.DataRange, chart.FirstRowIsHeader, firstColIsCategories, chart.SeriesInRows))
            return new CommandOutcome(false, "Chart data range is not valid for the selected chart type.");
        if ((toCategory || changeStockSubtype) && stockReferences.Count == 0)
            return new CommandOutcome(false, "Stock chart source references are unavailable.");

        // r230: the Change Chart Type gallery highlights the chart's current type, so clicking the
        // highlighted tile is an ordinary gesture. Two writes, two clauses -- and the second is not
        // decoration: FirstColIsCategories is derived from the requested type, so a chart whose flag
        // was set by hand can differ from what this type implies, and that is a real edit even
        // though the type matches.
        var lineGrouping = ChartLineSubtypeApplier.ResolveGrouping(_chartType, chart.Type, chart.LineGrouping, _lineGrouping);
        if (toCategory)
            _stockConversion = ChartStockTypeConversion.ToCategory(chart, sheet.Id, stockReferences, _chartType);
        else if (toStock)
            _stockConversion = ChartStockTypeConversion.ToStock(chart, ctx.GetSheet(chart.DataRange.Start.Sheet), sheet, _stockSubtype);
        else if (changeStockSubtype)
        {
            _stockConversion = ChartStockTypeConversion.ToCategory(chart, sheet.Id, stockReferences);
            ChartStockTypeConversion.ToStock(chart, sheet, sheet, _stockSubtype);
        }
        var seriesFormats = _lineMarkers is { } showMarkers
            ? ChartLineSubtypeApplier.WithSeriesMarkers(chart, showMarkers)
            : null;
        if (!changeStockSubtype && chart.Type == _chartType
            && chart.FirstColIsCategories == firstColIsCategories
            && chart.LineGrouping == lineGrouping
            && seriesFormats is null)
            return new CommandOutcome(true, IsNoOp: true);

        _previousType = chart.Type;
        _previousFirstColIsCategories = chart.FirstColIsCategories;
        _previousShowSeriesLines = chart.ShowSeriesLines;
        _previousLineGrouping = chart.LineGrouping;
        _previousSeriesFormats = seriesFormats is null ? null : chart.SeriesFormats;
        chart.LineGrouping = lineGrouping;
        if (seriesFormats is not null)
            chart.SeriesFormats = seriesFormats;
        // Excel draws the series lines joining the main pie to the secondary plot on a new Pie of Pie
        // / Bar of Pie, and the series lines of a stacked chart do not carry over to it.
        if (ChartTypeSupport.IsOfPie(_chartType) && !ChartTypeSupport.IsOfPie(chart.Type))
            chart.ShowSeriesLines = true;
        chart.Type = _chartType;
        chart.FirstColIsCategories = toStock || changeStockSubtype ? false : firstColIsCategories;
        return new CommandOutcome(true, AffectedCells: [chart.DataRange.Start]);
    }

    public void Revert(ICommandContext ctx)
    {
        if (_previousType is null || _previousFirstColIsCategories is null)
            return;

        if (!ChartCommandGuards.TryFindChart(ctx.GetSheet(_sheetId), _chartId, out var chart))
            return;

        chart.Type = _previousType.Value;
        chart.FirstColIsCategories = _previousFirstColIsCategories.Value;
        chart.ShowSeriesLines = _previousShowSeriesLines ?? chart.ShowSeriesLines;
        chart.LineGrouping = _previousLineGrouping ?? chart.LineGrouping;
        if (_previousSeriesFormats is not null)
            chart.SeriesFormats = _previousSeriesFormats;
        _stockConversion?.Restore(chart);
        _stockConversion = null;
        _previousType = null;
        _previousFirstColIsCategories = null;
        _previousShowSeriesLines = null;
        _previousLineGrouping = null;
        _previousSeriesFormats = null;
    }

    internal static bool HasUsableChartData(
        ChartType chartType,
        GridRange dataRange,
        bool firstRowIsHeader,
        bool firstColIsCategories,
        bool seriesInRows = false)
    {
        var candidate = new ChartModel
        {
            Type = chartType,
            DataRange = dataRange,
            FirstRowIsHeader = firstRowIsHeader,
            FirstColIsCategories = firstColIsCategories,
            SeriesInRows = seriesInRows
        };

        return ChartTypeSupport.GetDataSeriesCount(candidate) > 0
            && ChartTypeSupport.GetDataPointCount(candidate) > 0;
    }
}

public sealed class ChangeChartSourceCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly Guid _chartId;
    private readonly GridRange _dataRange;
    private readonly bool? _firstRowIsHeader;
    private readonly bool? _firstColIsCategories;
    private readonly bool? _seriesInRows;
    private GridRange? _previousDataRange;
    private bool? _previousFirstRowIsHeader;
    private bool? _previousFirstColIsCategories;
    private bool? _previousSeriesInRows;
    private List<ChartSeriesColumnMapping>? _previousSeriesColumnMappings;
    private List<ChartSeriesVerbatimFormulas>? _previousVerbatimSeriesFormulas;
    private List<ChartEmbeddedSeriesData>? _previousEmbeddedSeriesData;
    private string? _previousStockVolumeSeriesXml;
    private List<int>? _previousStockPriceSeriesIndexes;
    private string? _previousStockVolumeNameFormula;
    private List<ChartStockDataReference>? _previousStockDataReferences;
    private List<ChartSeriesOrderOverride>? _previousSeriesOrderOverrides;
    private List<ChartSeriesRawXmlEntry>? _previousMultiLevelCategoryXml;
    private List<ChartPointMarkerFormat>? _previousPointMarkerFormats;
    private List<ChartPointExplosion>? _previousExplodedSlices;
    private List<ChartRangeDataLabel>? _previousRangeDataLabels;
    private List<ChartSeriesRangeDataLabels>? _previousSeriesRangeDataLabels;
    private List<int>? _previousSecondaryAxisSeriesIndexes;
    private List<int>? _previousComboLineSeriesIndexes;
    private List<int>? _previousComboScatterSeriesIndexes;
    private List<int>? _previousComboAreaSeriesIndexes;
    private int? _previousTrendlineSeriesIndex;
    private int? _previousErrorBarSeriesIndex;
    private bool? _previousShowLinearTrendline;
    private bool? _previousShowErrorBars;
    private List<ChartSeriesFormat>? _previousSeriesFormats;
    private List<ChartPointFillFormat>? _previousPointFillColors;
    private List<ChartSeriesDataLabelFormat>? _previousSeriesDataLabelFormats;
    private List<ChartPointDataLabelFormat>? _previousPointDataLabelFormats;
    private List<ChartSeriesRawXmlEntry>? _previousAdditionalSeriesErrorBarsXml;
    private List<ChartSeriesRawXmlEntry>? _previousAdditionalSeriesTrendlinesXml;
    private List<ChartSeriesTrendline>? _previousSeriesTrendlines;
    private List<ChartSeriesErrorBars>? _previousSeriesErrorBars;
    private List<int>? _previousSeriesPlotOrder;
    private List<ChartLegendEntryModel>? _previousLegendEntries;
    private List<ChartSeriesNameOverride>? _previousSeriesNameOverrides;
    private bool _clearedMappingsForSourceChange;

    public string Label => "Select Chart Data";

    public ChangeChartSourceCommand(
        SheetId sheetId,
        Guid chartId,
        GridRange dataRange,
        bool? firstRowIsHeader = null,
        bool? firstColIsCategories = null,
        bool? seriesInRows = null)
    {
        _sheetId = sheetId;
        _chartId = chartId;
        _dataRange = dataRange;
        _firstRowIsHeader = firstRowIsHeader;
        _firstColIsCategories = firstColIsCategories;
        _seriesInRows = seriesInRows;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (!ChartCommandGuards.TryFindChart(sheet, _chartId, out var chart))
            return ChartCommandGuards.ChartNotFound();

        // R112-model-drawing-object-lock-1-1: layer in the per-chart Locked override so an
        // author-unlocked chart's data source stays editable even while the sheet blocks
        // "Edit objects".
        if (ChartCommandGuards.RejectIfEditObjectsBlocked(sheet, chart) is { } protectedOutcome)
            return protectedOutcome;
        if (chart.IsPivotChart)
            return ChartCommandGuards.SelectedChartIsPivotChart();
        // The chart stays on its owning sheet while its data can reside on another
        // worksheet in the same workbook, as with charts moved to a dashboard.
        if (_dataRange.Start.Sheet != _dataRange.End.Sheet ||
            ctx.Workbook.GetSheet(_dataRange.Start.Sheet) is null)
            return CommandGuards.RejectSourceSheetNotFound();

        var nextFirstRowIsHeader = _firstRowIsHeader ?? chart.FirstRowIsHeader;
        var nextFirstColIsCategories = _firstColIsCategories ?? chart.FirstColIsCategories;
        var nextSeriesInRows = _seriesInRows ?? chart.SeriesInRows;
        if (!ChangeChartTypeCommand.HasUsableChartData(
                chart.Type,
                _dataRange,
                nextFirstRowIsHeader,
                nextFirstColIsCategories,
                nextSeriesInRows))
            return new CommandOutcome(false, "Chart data range must include at least one data series and one data point.");

        // r230: four clauses because Apply makes exactly four writes -- DataRange and the three
        // flags. The long clear block below is already gated on the range or orientation having
        // changed, so when all four match it is skipped and every remaining line is a
        // self-assignment. Select Data pre-fills the current range and the current header/category
        // checkboxes, so pressing OK unchanged lands here.
        if (_dataRange == chart.DataRange
            && nextFirstRowIsHeader == chart.FirstRowIsHeader
            && nextFirstColIsCategories == chart.FirstColIsCategories
            && nextSeriesInRows == chart.SeriesInRows)
        {
            return new CommandOutcome(true, IsNoOp: true);
        }

        _previousDataRange = chart.DataRange;
        _previousFirstRowIsHeader = chart.FirstRowIsHeader;
        _previousFirstColIsCategories = chart.FirstColIsCategories;
        _previousSeriesInRows = chart.SeriesInRows;
        // Extending only the point dimension leaves every existing series in the same
        // worksheet row/column and at the same ordinal. Keep its formatting and chart
        // membership when adding more points. Imported explicit sources still need the
        // normal reset because their formulas/caches describe the old range.
        var extendsPointsOnly = IsPointRangeExtension(chart, _dataRange, nextFirstRowIsHeader,
            nextFirstColIsCategories, nextSeriesInRows);
        if ((nextSeriesInRows != chart.SeriesInRows || _dataRange != chart.DataRange) && !extendsPointsOnly)
        {
            // Column-based series mappings and per-series verbatim formulas describe the OLD
            // source (either the old orientation or the old DataRange); keeping them would
            // mis-index series (renderer) or override the newly selected range's formulas (XLSX
            // writer: XlsxChartXmlWriter.Series.cs prefers verbatim?.ValFormula over the
            // range-computed formula), silently reverting a plain "Select Data" range edit on
            // reload. Clear on ANY data-range or orientation change, not just orientation flips.
            // Per-series/per-point overrides (plot order, marker formatting, multi-level category
            // XML) are keyed by SeriesIndex too, so they must be cleared for the same reason -
            // otherwise they silently mis-apply to whichever unrelated series now sits at that
            // index after the re-index. The same applies to pie-slice explosions, "value from
            // cells" range data labels, secondary-axis/combo-line/combo-scatter series-index
            // lists, the scalar trendline/error-bar series indexes, and per-series/per-point
            // formatting (fill/line/marker colors, data-label formats, and the verbatim
            // extra-errBars/trendline XML passthroughs) -- all keyed by SeriesIndex too. The same
            // applies to per-series custom "Series name" cell-reference overrides captured from a
            // <c:tx> formula (R103-io-chart-series-tx-1): the writer's ResolveSeriesTitleXml always
            // prefers a SeriesNameOverrides entry for the current SeriesIndex over the recomputed
            // header title, so a stale entry would silently attach the wrong custom name to
            // whichever series now sits at that index.
            _previousSeriesColumnMappings = chart.SeriesColumnMappings;
            _previousVerbatimSeriesFormulas = chart.VerbatimSeriesFormulas;
            _previousEmbeddedSeriesData = chart.EmbeddedSeriesData;
            _previousStockVolumeSeriesXml = chart.StockVolumeSeriesXml;
            _previousStockPriceSeriesIndexes = chart.StockPriceSeriesIndexes;
            _previousStockVolumeNameFormula = chart.StockVolumeNameFormula;
            _previousStockDataReferences = chart.StockDataReferences;
            _previousSeriesOrderOverrides = chart.SeriesOrderOverrides;
            _previousMultiLevelCategoryXml = chart.MultiLevelCategoryXml;
            _previousPointMarkerFormats = chart.PointMarkerFormats;
            _previousExplodedSlices = chart.ExplodedSlices;
            _previousRangeDataLabels = chart.RangeDataLabels;
            _previousSeriesRangeDataLabels = chart.SeriesRangeDataLabels;
            _previousSecondaryAxisSeriesIndexes = chart.SecondaryAxisSeriesIndexes;
            _previousComboLineSeriesIndexes = chart.ComboLineSeriesIndexes;
            _previousComboScatterSeriesIndexes = chart.ComboScatterSeriesIndexes;
            _previousComboAreaSeriesIndexes = chart.ComboAreaSeriesIndexes;
            _previousTrendlineSeriesIndex = chart.TrendlineSeriesIndex;
            _previousErrorBarSeriesIndex = chart.ErrorBarSeriesIndex;
            _previousShowLinearTrendline = chart.ShowLinearTrendline;
            _previousShowErrorBars = chart.ShowErrorBars;
            _previousSeriesFormats = chart.SeriesFormats;
            _previousPointFillColors = chart.PointFillColors;
            _previousSeriesDataLabelFormats = chart.SeriesDataLabelFormats;
            _previousPointDataLabelFormats = chart.PointDataLabelFormats;
            _previousAdditionalSeriesErrorBarsXml = chart.AdditionalSeriesErrorBarsXml;
            _previousAdditionalSeriesTrendlinesXml = chart.AdditionalSeriesTrendlinesXml;
            _previousSeriesTrendlines = chart.SeriesTrendlines;
            _previousSeriesErrorBars = chart.SeriesErrorBars;
            _previousSeriesPlotOrder = chart.SeriesPlotOrder;
            _previousLegendEntries = chart.LegendEntries;
            _previousSeriesNameOverrides = chart.SeriesNameOverrides;
            _clearedMappingsForSourceChange = true;
            chart.SeriesColumnMappings = [];
            chart.VerbatimSeriesFormulas = null;
            chart.EmbeddedSeriesData = null;
            chart.StockVolumeSeriesXml = null;
            chart.StockPriceSeriesIndexes = [];
            chart.StockVolumeNameFormula = null;
            chart.StockDataReferences = [];
            chart.SeriesOrderOverrides = [];
            chart.MultiLevelCategoryXml = [];
            chart.PointMarkerFormats = [];
            chart.ExplodedSlices = [];
            chart.RangeDataLabels = [];
            chart.SeriesRangeDataLabels = [];
            chart.SecondaryAxisSeriesIndexes = [];
            chart.ComboLineSeriesIndexes = [];
            chart.ComboScatterSeriesIndexes = [];
            chart.ComboAreaSeriesIndexes = [];
            chart.TrendlineSeriesIndex = 0;
            chart.ErrorBarSeriesIndex = 0;
            chart.ShowLinearTrendline = false;
            chart.ShowErrorBars = false;
            chart.SeriesFormats = [];
            chart.PointFillColors = [];
            chart.SeriesDataLabelFormats = [];
            chart.PointDataLabelFormats = [];
            chart.AdditionalSeriesErrorBarsXml = [];
            chart.AdditionalSeriesTrendlinesXml = [];
            chart.SeriesTrendlines = [];
            chart.SeriesErrorBars = [];
            chart.SeriesPlotOrder = [];
            chart.LegendEntries = [];
            chart.SeriesNameOverrides = [];
        }

        chart.DataRange = _dataRange;
        chart.FirstRowIsHeader = nextFirstRowIsHeader;
        chart.FirstColIsCategories = nextFirstColIsCategories;
        chart.SeriesInRows = nextSeriesInRows;
        // A cross-sheet source is read-only for this command. Reporting its first
        // cell as edited would navigate the view to the data sheet on undo/redo.
        return new CommandOutcome(true, AffectedCells: _dataRange.Start.Sheet == _sheetId ? [_dataRange.Start] : []);
    }

    private static bool IsPointRangeExtension(ChartModel chart, GridRange range,
        bool firstRowIsHeader, bool firstColIsCategories, bool seriesInRows)
    {
        if (chart.Type is not (ChartType.Column or ChartType.Bar or ChartType.Line or ChartType.Area) ||
            firstRowIsHeader != chart.FirstRowIsHeader || firstColIsCategories != chart.FirstColIsCategories ||
            seriesInRows != chart.SeriesInRows || range.Start != chart.DataRange.Start ||
            chart.SeriesColumnMappings.Count != 0 || chart.VerbatimSeriesFormulas is not null ||
            chart.EmbeddedSeriesData is not null || chart.MultiLevelCategoryXml.Count != 0 ||
            chart.SeriesRangeDataLabels.Count != 0 || chart.RangeDataLabels.Count != 0)
            return false;

        return seriesInRows
            ? range.End.Row == chart.DataRange.End.Row && range.End.Col > chart.DataRange.End.Col
            : range.End.Col == chart.DataRange.End.Col && range.End.Row > chart.DataRange.End.Row;
    }

    public void Revert(ICommandContext ctx)
    {
        if (_previousDataRange is null || _previousFirstRowIsHeader is null || _previousFirstColIsCategories is null)
            return;

        if (!ChartCommandGuards.TryFindChart(ctx.GetSheet(_sheetId), _chartId, out var chart))
            return;

        chart.DataRange = _previousDataRange.Value;
        chart.FirstRowIsHeader = _previousFirstRowIsHeader.Value;
        chart.FirstColIsCategories = _previousFirstColIsCategories.Value;
        chart.SeriesInRows = _previousSeriesInRows ?? chart.SeriesInRows;
        if (_clearedMappingsForSourceChange)
        {
            chart.SeriesColumnMappings = _previousSeriesColumnMappings ?? [];
            chart.VerbatimSeriesFormulas = _previousVerbatimSeriesFormulas;
            chart.EmbeddedSeriesData = _previousEmbeddedSeriesData;
            chart.StockVolumeSeriesXml = _previousStockVolumeSeriesXml;
            chart.StockPriceSeriesIndexes = _previousStockPriceSeriesIndexes ?? [];
            chart.StockVolumeNameFormula = _previousStockVolumeNameFormula;
            chart.StockDataReferences = _previousStockDataReferences ?? [];
            chart.SeriesOrderOverrides = _previousSeriesOrderOverrides ?? [];
            chart.MultiLevelCategoryXml = _previousMultiLevelCategoryXml ?? [];
            chart.PointMarkerFormats = _previousPointMarkerFormats ?? [];
            chart.ExplodedSlices = _previousExplodedSlices ?? [];
            chart.RangeDataLabels = _previousRangeDataLabels ?? [];
            chart.SeriesRangeDataLabels = _previousSeriesRangeDataLabels ?? [];
            chart.SecondaryAxisSeriesIndexes = _previousSecondaryAxisSeriesIndexes ?? [];
            chart.ComboLineSeriesIndexes = _previousComboLineSeriesIndexes ?? [];
            chart.ComboScatterSeriesIndexes = _previousComboScatterSeriesIndexes ?? [];
            chart.ComboAreaSeriesIndexes = _previousComboAreaSeriesIndexes ?? [];
            chart.TrendlineSeriesIndex = _previousTrendlineSeriesIndex ?? 0;
            chart.ErrorBarSeriesIndex = _previousErrorBarSeriesIndex ?? 0;
            chart.ShowLinearTrendline = _previousShowLinearTrendline ?? false;
            chart.ShowErrorBars = _previousShowErrorBars ?? false;
            chart.SeriesFormats = _previousSeriesFormats ?? [];
            chart.PointFillColors = _previousPointFillColors ?? [];
            chart.SeriesDataLabelFormats = _previousSeriesDataLabelFormats ?? [];
            chart.PointDataLabelFormats = _previousPointDataLabelFormats ?? [];
            chart.AdditionalSeriesErrorBarsXml = _previousAdditionalSeriesErrorBarsXml ?? [];
            chart.AdditionalSeriesTrendlinesXml = _previousAdditionalSeriesTrendlinesXml ?? [];
            chart.SeriesTrendlines = _previousSeriesTrendlines ?? [];
            chart.SeriesErrorBars = _previousSeriesErrorBars ?? [];
            chart.SeriesPlotOrder = _previousSeriesPlotOrder ?? [];
            chart.LegendEntries = _previousLegendEntries ?? [];
            chart.SeriesNameOverrides = _previousSeriesNameOverrides ?? [];
        }

        _previousDataRange = null;
        _previousFirstRowIsHeader = null;
        _previousFirstColIsCategories = null;
        _previousSeriesInRows = null;
        _previousSeriesColumnMappings = null;
        _previousVerbatimSeriesFormulas = null;
        _previousEmbeddedSeriesData = null;
        _previousStockVolumeSeriesXml = null;
        _previousStockPriceSeriesIndexes = null;
        _previousStockVolumeNameFormula = null;
        _previousStockDataReferences = null;
        _previousSeriesOrderOverrides = null;
        _previousMultiLevelCategoryXml = null;
        _previousPointMarkerFormats = null;
        _previousExplodedSlices = null;
        _previousRangeDataLabels = null;
        _previousSeriesRangeDataLabels = null;
        _previousSecondaryAxisSeriesIndexes = null;
        _previousComboLineSeriesIndexes = null;
        _previousComboScatterSeriesIndexes = null;
        _previousComboAreaSeriesIndexes = null;
        _previousTrendlineSeriesIndex = null;
        _previousErrorBarSeriesIndex = null;
        _previousShowLinearTrendline = null;
        _previousShowErrorBars = null;
        _previousSeriesFormats = null;
        _previousPointFillColors = null;
        _previousSeriesDataLabelFormats = null;
        _previousPointDataLabelFormats = null;
        _previousAdditionalSeriesErrorBarsXml = null;
        _previousAdditionalSeriesTrendlinesXml = null;
        _previousSeriesTrendlines = null;
        _previousSeriesErrorBars = null;
        _previousSeriesPlotOrder = null;
        _previousLegendEntries = null;
        _previousSeriesNameOverrides = null;
        _clearedMappingsForSourceChange = false;
    }
}

