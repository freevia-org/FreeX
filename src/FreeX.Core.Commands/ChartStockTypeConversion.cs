using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Preserves independently addressed stock dimensions when changing chart family.</summary>
internal sealed class ChartStockTypeConversion
{
    private readonly ChartModel _before;

    private ChartStockTypeConversion(ChartModel chart) => _before = chart.ShallowClone();

    public static bool SupportsCategoryTarget(ChartType type) => type is
        ChartType.Column or ChartType.StackedColumn or ChartType.PercentStackedColumn or
        ChartType.Bar or ChartType.StackedBar or ChartType.PercentStackedBar or
        ChartType.Line or ChartType.ThreeDLine or ChartType.Area or ChartType.StackedArea or
        ChartType.PercentStackedArea or ChartType.ThreeDArea or ChartType.ThreeDColumn or
        ChartType.ThreeDBar or ChartType.Pie or ChartType.ThreeDPie or ChartType.Doughnut or
        ChartType.PieOfPie or ChartType.BarOfPie or ChartType.Radar or ChartType.Surface or ChartType.ThreeDSurface or
        ChartType.Scatter or ChartType.Bubble;

    public static ChartStockTypeConversion ToCategory(ChartModel chart, SheetId host,
        IReadOnlyList<ChartStockDataReference> references, ChartType target = ChartType.Line)
    {
        var state = new ChartStockTypeConversion(chart);
        var original = state._before;
        var priceMap = references.Select((reference, index) => (reference, index))
            .Where(item => item.reference.Dimension != StockChartDimension.Volume)
            .GroupBy(item => item.reference.SeriesIndex)
            .ToDictionary(group => group.Key, group => group.First().index);
        int Map(int index) => priceMap.GetValueOrDefault(index, -1);
        List<T> Remap<T>(IEnumerable<T> items, Func<T, int> index, Func<T, int, T> replace) =>
            items.Where(item => Map(index(item)) >= 0).Select(item => replace(item, Map(index(item)))).ToList();

        chart.SeriesFormats = Remap(original.SeriesFormats, x => x.SeriesIndex, (x, i) => x with { SeriesIndex = i });
        chart.PointFillColors = Remap(original.PointFillColors, x => x.SeriesIndex, (x, i) => x with { SeriesIndex = i });
        chart.PointMarkerFormats = Remap(original.PointMarkerFormats, x => x.SeriesIndex, (x, i) => x with { SeriesIndex = i });
        chart.SeriesDataLabelFormats = Remap(original.SeriesDataLabelFormats, x => x.SeriesIndex, (x, i) => x with { SeriesIndex = i });
        chart.PointDataLabelFormats = Remap(original.PointDataLabelFormats, x => x.SeriesIndex, (x, i) => x with { SeriesIndex = i });
        chart.RangeDataLabels = Remap(original.RangeDataLabels, x => x.SeriesIndex, (x, i) => x with { SeriesIndex = i });
        chart.SeriesRangeDataLabels = Remap(original.SeriesRangeDataLabels, x => x.SeriesIndex, (x, i) => x with { SeriesIndex = i });
        chart.MultiLevelCategoryXml = Remap(original.MultiLevelCategoryXml, x => x.SeriesIndex, (x, i) => x with { SeriesIndex = i });
        chart.ExplodedSlices = Remap(original.ExplodedSlices, x => x.SeriesIndex, (x, i) => x with { SeriesIndex = i });
        chart.AdditionalSeriesErrorBarsXml = Remap(original.AdditionalSeriesErrorBarsXml, x => x.SeriesIndex, (x, i) => x with { SeriesIndex = i });
        chart.AdditionalSeriesTrendlinesXml = Remap(original.AdditionalSeriesTrendlinesXml, x => x.SeriesIndex, (x, i) => x with { SeriesIndex = i });
        chart.SeriesTrendlines = Remap(original.SeriesTrendlines, x => x.SeriesIndex, (x, i) => x with { SeriesIndex = i });
        chart.SeriesErrorBars = Remap(original.SeriesErrorBars, x => x.SeriesIndex, (x, i) => x with { SeriesIndex = i });
        chart.SeriesBarShapes = original.SeriesBarShapes.Where(x => Map(x.Key) >= 0).ToDictionary(x => Map(x.Key), x => x.Value);
        chart.SecondaryAxisSeriesIndexes = original.SecondaryAxisSeriesIndexes.Select(Map).Where(i => i >= 0).ToList();
        chart.TrendlineSeriesIndex = Math.Max(0, Map(original.TrendlineSeriesIndex));
        chart.ErrorBarSeriesIndex = Math.Max(0, Map(original.ErrorBarSeriesIndex));
        chart.SeriesOrderOverrides = [];
        chart.SeriesPlotOrder = [];
        chart.LegendEntries = original.LegendEntries.Where(entry => entry.Index >= 0 && entry.Index < references.Count).ToList();
        chart.ComboLineSeriesIndexes = [];
        chart.ComboScatterSeriesIndexes = [];
        chart.ComboAreaSeriesIndexes = [];

        var cache = new List<ChartEmbeddedSeriesData>();
        var formulas = new List<ChartSeriesVerbatimFormulas>();
        var names = new List<ChartSeriesNameOverride>();
        var retained = new List<ChartStockDataReference>();
        foreach (var (reference, index) in references.Select((reference, index) => (reference, index)))
        {
            var volume = reference.Dimension == StockChartDimension.Volume;
            var old = volume ? original.EmbeddedSeriesData?.FirstOrDefault()
                : original.EmbeddedSeriesData?.FirstOrDefault(item => item.SeriesIndex == reference.SeriesIndex);
            var values = (volume ? old?.StockVolumeValues : old?.Values) ?? new double?[] { null };
            var name = reference.LiteralName ?? (volume ? old?.StockVolumeName : old?.SeriesName);
            cache.Add(new(index, name, old?.Categories ?? [], values, target == ChartType.Bubble ? values : null));
            formulas.Add(new(index, reference.ValuesFormula, reference.CategoryFormula, reference.NameFormula,
                BubbleSizeFormula: target == ChartType.Bubble ? reference.ValuesFormula : null,
                ValCacheXml: reference.ValuesCacheXml, CatCacheXml: reference.CategoryCacheXml));
            if (reference.NameFormula is { Length: > 0 } formula) names.Add(new(index, formula));
            retained.Add(reference with { SeriesIndex = index });
        }
        chart.DataRange = new GridRange(new CellAddress(host, 1, 1), new CellAddress(host, 1, 1));
        chart.FirstRowIsHeader = true;
        chart.FirstColIsCategories = false;
        chart.SeriesInRows = false;
        chart.SeriesColumnMappings = [];
        chart.VerbatimSeriesFormulas = formulas;
        chart.SeriesNameOverrides = names;
        chart.EmbeddedSeriesData = cache;
        // Keep dimension identities for switching back. Current formulas remain authoritative.
        chart.StockSubtype = ChartStockReferencePlanner.EffectiveSubtype(original);
        chart.StockDataReferences = retained;
        return state;
    }

    public static ChartStockTypeConversion ToStock(ChartModel chart, Sheet source, Sheet host,
        StockChartSubtype? requestedSubtype = null)
    {
        var state = new ChartStockTypeConversion(chart);
        var previous = state._before;
        var snapshot = chart.EmbeddedSeriesData is { Count: > 0 } embedded &&
            (chart.DataRange.RowCount <= (chart.FirstRowIsHeader ? 1u : 0u) ||
             embedded.All(item => !string.IsNullOrWhiteSpace(chart.VerbatimSeriesFormulas?
                 .LastOrDefault(formula => formula.SeriesIndex == item.SeriesIndex)?.ValFormula)));
        if (chart.Type is ChartType.Scatter or ChartType.Bubble && !snapshot)
        {
            ChartXySeriesReferenceConversion.Convert(chart, source, host);
            snapshot = true;
        }
        else if (chart.SeriesInRows && !snapshot)
        {
            ChartRowSeriesReferenceConversion.Convert(chart, source, host);
            snapshot = true;
        }

        var range = chart.DataRange;
        var firstColumn = range.Start.Col + (chart.FirstColIsCategories ? 1u : 0u);
        var columns = snapshot ? [] : ChartSeriesColumnPolicy.GetCurrentSeriesColumns(chart, firstColumn, range.End.Col);
        var indexes = snapshot ? chart.EmbeddedSeriesData!.Select(item => item.SeriesIndex).Order().ToArray()
            : columns.Select(item => item.SeriesIndex).ToArray();
        var retained = previous.StockDataReferences.Count == indexes.Length &&
            ChartStockReferencePlanner.Dimensions(previous.StockSubtype).Count == indexes.Length &&
            previous.StockDataReferences.Select(item => item.SeriesIndex).SequenceEqual(indexes);
        var subtype = requestedSubtype ?? (retained ? previous.StockSubtype : indexes.Length switch
        {
            5 => StockChartSubtype.VolumeOpenHighLowClose,
            4 => StockChartSubtype.OpenHighLowClose,
            _ => StockChartSubtype.HighLowClose
        });
        var dimensions = ChartStockReferencePlanner.Dimensions(subtype);
        var prefix = $"'{source.Name.Replace("'", "''")}'!";
        static string Cell(uint col, uint row) => $"${CellAddress.NumberToColumnName(col)}${row}";
        var firstRow = range.Start.Row + (chart.FirstRowIsHeader ? 1u : 0u);
        var category = !snapshot && chart.FirstColIsCategories
            ? prefix + Cell(range.Start.Col, firstRow) + ":" + Cell(range.Start.Col, range.End.Row) : null;
        var references = new List<ChartStockDataReference>();
        var priceCache = new List<ChartEmbeddedSeriesData>();
        ChartEmbeddedSeriesData? volumeCache = null;
        for (var position = 0; position < indexes.Length; position++)
        {
            var index = indexes[position];
            var formula = chart.VerbatimSeriesFormulas?.LastOrDefault(item => item.SeriesIndex == index);
            var col = snapshot ? 0u : columns[position].Column;
            var values = formula?.ValFormula ?? (snapshot ? "" : prefix + Cell(col, firstRow) + ":" + Cell(col, range.End.Row));
            var name = chart.SeriesNameOverrides.LastOrDefault(item => item.SeriesIndex == index)?.Formula ?? formula?.TxFormula
                ?? (!snapshot && chart.FirstRowIsHeader ? prefix + Cell(col, range.Start.Row) : null);
            var cached = chart.EmbeddedSeriesData?.FirstOrDefault(item => item.SeriesIndex == index);
            var oldReference = retained ? previous.StockDataReferences[position] : null;
            var reference = new ChartStockDataReference(dimensions[position], index, values, name,
                formula?.CatFormula ?? category, oldReference is not null && oldReference.NameFormula == name ? oldReference.LiteralName : cached?.SeriesName,
                formula?.ValCacheXml, formula?.CatCacheXml);
            references.Add(reference);
            var data = cached ?? new ChartEmbeddedSeriesData(index, reference.LiteralName, [], [null]);
            if (dimensions[position] == StockChartDimension.Volume) volumeCache = data;
            else priceCache.Add(data);
        }
        if (volumeCache is not null && priceCache.Count > 0)
            priceCache[0] = priceCache[0] with { StockVolumeValues = volumeCache.Values, StockVolumeName = volumeCache.SeriesName };
        chart.DataRange = new GridRange(new CellAddress(host.Id, 1, 1), new CellAddress(host.Id, 1, 1));
        chart.FirstRowIsHeader = true;
        chart.FirstColIsCategories = false;
        chart.SeriesInRows = false;
        chart.SeriesColumnMappings = [];
        chart.StockSubtype = subtype;
        chart.StockDataReferences = references;
        chart.StockPriceSeriesIndexes = references.Where(x => x.Dimension != StockChartDimension.Volume)
            .Select(x => x.SeriesIndex).ToList();
        chart.StockVolumeNameFormula = references.FirstOrDefault(x => x.Dimension == StockChartDimension.Volume)?.NameFormula;
        if (!retained) chart.StockVolumeSeriesXml = null;
        chart.EmbeddedSeriesData = priceCache;
        return state;
    }

    public void Restore(ChartModel chart)
    {
        chart.DataRange = _before.DataRange;
        chart.FirstRowIsHeader = _before.FirstRowIsHeader;
        chart.FirstColIsCategories = _before.FirstColIsCategories;
        chart.SeriesInRows = _before.SeriesInRows;
        chart.SeriesColumnMappings = _before.SeriesColumnMappings;
        chart.VerbatimSeriesFormulas = _before.VerbatimSeriesFormulas;
        chart.SeriesNameOverrides = _before.SeriesNameOverrides;
        chart.EmbeddedSeriesData = _before.EmbeddedSeriesData;
        chart.StockSubtype = _before.StockSubtype;
        chart.StockVolumeSeriesXml = _before.StockVolumeSeriesXml;
        chart.StockDataReferences = _before.StockDataReferences;
        chart.StockPriceSeriesIndexes = _before.StockPriceSeriesIndexes;
        chart.StockVolumeNameFormula = _before.StockVolumeNameFormula;
        chart.SeriesFormats = _before.SeriesFormats;
        chart.PointFillColors = _before.PointFillColors;
        chart.PointMarkerFormats = _before.PointMarkerFormats;
        chart.SeriesDataLabelFormats = _before.SeriesDataLabelFormats;
        chart.PointDataLabelFormats = _before.PointDataLabelFormats;
        chart.RangeDataLabels = _before.RangeDataLabels;
        chart.SeriesRangeDataLabels = _before.SeriesRangeDataLabels;
        chart.MultiLevelCategoryXml = _before.MultiLevelCategoryXml;
        chart.ExplodedSlices = _before.ExplodedSlices;
        chart.AdditionalSeriesErrorBarsXml = _before.AdditionalSeriesErrorBarsXml;
        chart.AdditionalSeriesTrendlinesXml = _before.AdditionalSeriesTrendlinesXml;
        chart.SeriesTrendlines = _before.SeriesTrendlines;
        chart.SeriesErrorBars = _before.SeriesErrorBars;
        chart.SeriesBarShapes = _before.SeriesBarShapes;
        chart.SecondaryAxisSeriesIndexes = _before.SecondaryAxisSeriesIndexes;
        chart.TrendlineSeriesIndex = _before.TrendlineSeriesIndex;
        chart.ErrorBarSeriesIndex = _before.ErrorBarSeriesIndex;
        chart.SeriesOrderOverrides = _before.SeriesOrderOverrides;
        chart.SeriesPlotOrder = _before.SeriesPlotOrder;
        chart.LegendEntries = _before.LegendEntries;
        chart.ComboLineSeriesIndexes = _before.ComboLineSeriesIndexes;
        chart.ComboScatterSeriesIndexes = _before.ComboScatterSeriesIndexes;
        chart.ComboAreaSeriesIndexes = _before.ComboAreaSeriesIndexes;
    }
}
