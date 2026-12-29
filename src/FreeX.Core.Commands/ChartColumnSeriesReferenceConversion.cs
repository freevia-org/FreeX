using System.Globalization;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Stores a chart whose series run down columns as independently referenced series, each keeping
/// its index (so a combo chart's line and secondary-axis series stay what they were).
/// </summary>
internal sealed class ChartColumnSeriesReferenceConversion
{
    private readonly GridRange _range;
    private readonly bool _header, _categories;
    private readonly List<ChartSeriesColumnMapping> _columns;
    private readonly List<ChartSeriesVerbatimFormulas>? _formulas;
    private readonly List<ChartSeriesNameOverride> _names;
    private readonly List<ChartEmbeddedSeriesData>? _embedded;

    private ChartColumnSeriesReferenceConversion(ChartModel chart)
    {
        _range = chart.DataRange;
        _header = chart.FirstRowIsHeader;
        _categories = chart.FirstColIsCategories;
        _columns = chart.SeriesColumnMappings;
        _formulas = chart.VerbatimSeriesFormulas;
        _names = chart.SeriesNameOverrides;
        _embedded = chart.EmbeddedSeriesData;
    }

    public static ChartColumnSeriesReferenceConversion Convert(ChartModel chart, Sheet source, Sheet host)
    {
        var state = new ChartColumnSeriesReferenceConversion(chart);
        var range = chart.DataRange;
        var prefix = $"'{source.Name.Replace("'", "''")}'!";
        static string Cell(uint col, uint row) => $"${CellAddress.NumberToColumnName(col)}${row}";
        var firstRow = range.Start.Row + (chart.FirstRowIsHeader ? 1u : 0u);
        var hasCategoryColumn = chart.FirstColIsCategories && range.End.Col > range.Start.Col;
        var dataStart = hasCategoryColumn ? range.Start.Col + 1 : range.Start.Col;
        string Column(uint col) => firstRow == range.End.Row
            ? prefix + Cell(col, firstRow)
            : prefix + Cell(col, firstRow) + ":" + Cell(col, range.End.Row);
        var category = hasCategoryColumn && firstRow <= range.End.Row ? Column(range.Start.Col) : null;
        var categoriesCache = new List<string>();
        if (hasCategoryColumn)
        {
            for (var row = firstRow; row <= range.End.Row; row++)
            {
                categoriesCache.Add(source.GetValue(new CellAddress(source.Id, row, range.Start.Col)) switch
                {
                    TextValue text => text.Value,
                    NumberValue numeric => numeric.Value.ToString(CultureInfo.InvariantCulture),
                    _ => ""
                });
                if (row == range.End.Row)
                    break;
            }
        }

        var formulas = new List<ChartSeriesVerbatimFormulas>();
        var names = chart.SeriesNameOverrides.ToList();
        var embedded = new List<ChartEmbeddedSeriesData>();
        if (firstRow <= range.End.Row)
        {
            foreach (var series in ChartSeriesColumnPolicy.GetCurrentSeriesColumns(chart, dataStart, range.End.Col))
            {
                formulas.Add(new(series.SeriesIndex, Column(series.Column), category, null));
                if (chart.FirstRowIsHeader && !names.Any(item => item.SeriesIndex == series.SeriesIndex))
                    names.Add(new(series.SeriesIndex, prefix + Cell(series.Column, range.Start.Row)));
                var values = new List<double?>();
                for (var row = firstRow; row <= range.End.Row; row++)
                {
                    values.Add(source.GetValue(new CellAddress(source.Id, row, series.Column)) is NumberValue number ? number.Value : null);
                    if (row == range.End.Row)
                        break;
                }
                embedded.Add(new(series.SeriesIndex, chart.FirstRowIsHeader ? HeaderText(source, range.Start.Row, series.Column) : null, categoriesCache, values));
            }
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

    /// <summary>The name a header cell gives its series, kept as the name the chart last showed.</summary>
    internal static string? HeaderText(Sheet sheet, uint row, uint col) =>
        sheet.GetValue(new CellAddress(sheet.Id, row, col)) switch
        {
            TextValue text => text.Value,
            NumberValue number => number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => null,
        };
}
