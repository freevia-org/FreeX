using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Preserves a transposed chart as independently addressed series when its membership changes.</summary>
internal sealed class ChartRowSeriesReferenceConversion
{
    private readonly GridRange _range;
    private readonly bool _header;
    private readonly bool _categories;
    private readonly List<ChartSeriesColumnMapping> _columns;
    private readonly List<ChartSeriesVerbatimFormulas>? _formulas;
    private readonly List<ChartSeriesNameOverride> _names;
    private readonly List<ChartEmbeddedSeriesData>? _embedded;

    private ChartRowSeriesReferenceConversion(ChartModel chart)
    {
        _range = chart.DataRange;
        _header = chart.FirstRowIsHeader;
        _categories = chart.FirstColIsCategories;
        _columns = chart.SeriesColumnMappings;
        _formulas = chart.VerbatimSeriesFormulas;
        _names = chart.SeriesNameOverrides;
        _embedded = chart.EmbeddedSeriesData;
    }

    public static ChartRowSeriesReferenceConversion Convert(ChartModel chart, Sheet source, Sheet host)
    {
        var state = new ChartRowSeriesReferenceConversion(chart);
        var range = chart.DataRange;
        var prefix = $"'{source.Name.Replace("'", "''")}'!";
        static string Cell(uint col, uint row) => $"${CellAddress.NumberToColumnName(col)}${row}";
        var firstRow = range.Start.Row + (chart.FirstColIsCategories ? 1u : 0u);
        var firstCol = range.Start.Col + (chart.FirstRowIsHeader ? 1u : 0u);
        var category = chart.FirstColIsCategories
            ? prefix + Cell(firstCol, range.Start.Row) + ":" + Cell(range.End.Col, range.Start.Row) : null;
        var formulas = (chart.VerbatimSeriesFormulas ?? []).ToList();
        var names = chart.SeriesNameOverrides.ToList();
        var embedded = new List<ChartEmbeddedSeriesData>();
        for (var row = firstRow; row <= range.End.Row; row++)
        {
            var index = checked((int)(row - firstRow));
            var position = formulas.FindLastIndex(item => item.SeriesIndex == index);
            var values = prefix + Cell(firstCol, row) + ":" + Cell(range.End.Col, row);
            if (position < 0)
                formulas.Add(new(index, values, category, null));
            else
                formulas[position] = formulas[position] with
                {
                    ValFormula = formulas[position].ValFormula ?? values,
                    CatFormula = formulas[position].CatFormula ?? category
                };
            if (chart.FirstRowIsHeader && !names.Any(item => item.SeriesIndex == index))
                names.Add(new(index, prefix + Cell(range.Start.Col, row)));
            // The snapshot carries point counts for chart support checks and as a fallback
            // when a referenced cell cannot be resolved during rendering.
            var valuesCache = new List<double?>();
            var categoriesCache = new List<string>();
            for (var col = firstCol; col <= range.End.Col; col++)
            {
                var value = source.GetValue(new CellAddress(source.Id, row, col));
                valuesCache.Add(value is NumberValue number ? number.Value : null);
                if (chart.FirstColIsCategories)
                {
                    var categoryValue = source.GetValue(new CellAddress(source.Id, range.Start.Row, col));
                    categoriesCache.Add(categoryValue switch
                    {
                        TextValue text => text.Value,
                        NumberValue numeric => numeric.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        _ => ""
                    });
                }
                if (col == range.End.Col)
                    break;
            }
            embedded.Add(new(index, chart.FirstRowIsHeader ? ChartColumnSeriesReferenceConversion.HeaderText(source, row, range.Start.Col) : null, categoriesCache, valuesCache));
            if (row == range.End.Row)
                break;
        }
        chart.DataRange = new GridRange(new CellAddress(host.Id, 1, 1), new CellAddress(host.Id, 1, 1));
        chart.FirstRowIsHeader = true;
        chart.FirstColIsCategories = false;
        chart.SeriesColumnMappings = [];
        chart.VerbatimSeriesFormulas = formulas;
        chart.SeriesNameOverrides = names;
        chart.EmbeddedSeriesData = embedded;
        return state;
    }

    public void Restore(ChartModel chart)
    {
        chart.DataRange = _range;
        chart.FirstRowIsHeader = _header;
        chart.FirstColIsCategories = _categories;
        chart.SeriesColumnMappings = _columns;
        chart.VerbatimSeriesFormulas = _formulas;
        chart.SeriesNameOverrides = _names;
        chart.EmbeddedSeriesData = _embedded;
    }
}
