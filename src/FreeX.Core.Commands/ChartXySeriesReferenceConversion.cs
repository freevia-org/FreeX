using System.Globalization;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Stores an XY chart as independently referenced series for editing.</summary>
internal sealed class ChartXySeriesReferenceConversion
{
    private readonly GridRange _range;
    private readonly bool _header, _categories, _rows;
    private readonly List<ChartSeriesColumnMapping> _columns;
    private readonly List<ChartSeriesVerbatimFormulas>? _formulas;
    private readonly List<ChartSeriesNameOverride> _names;
    private readonly List<ChartEmbeddedSeriesData>? _embedded;

    private ChartXySeriesReferenceConversion(ChartModel chart)
    {
        _range = chart.DataRange;
        _header = chart.FirstRowIsHeader;
        _categories = chart.FirstColIsCategories;
        _rows = chart.SeriesInRows;
        _columns = chart.SeriesColumnMappings;
        _formulas = chart.VerbatimSeriesFormulas;
        _names = chart.SeriesNameOverrides;
        _embedded = chart.EmbeddedSeriesData;
    }

    public static ChartXySeriesReferenceConversion Convert(ChartModel chart, Sheet source, Sheet host)
    {
        var state = new ChartXySeriesReferenceConversion(chart);
        var range = chart.DataRange;
        var rows = chart.SeriesInRows;
        var startStrip = rows ? range.Start.Row : range.Start.Col;
        var firstPoint = (rows ? range.Start.Col : range.Start.Row) + (chart.FirstRowIsHeader ? 1u : 0u);
        var lastPoint = rows ? range.End.Col : range.End.Row;
        var lastStrip = rows ? range.End.Row : range.End.Col;
        var prefix = $"'{source.Name.Replace("'", "''")}'!";
        static string Cell(uint col, uint row) => $"${CellAddress.NumberToColumnName(col)}${row}";
        CellAddress Address(uint strip, uint point) => rows
            ? new(source.Id, strip, point) : new(source.Id, point, strip);
        string Strip(uint strip)
        {
            var a = Address(strip, firstPoint);
            var b = Address(strip, lastPoint);
            return prefix + Cell(a.Col, a.Row) + ":" + Cell(b.Col, b.Row);
        }
        IReadOnlyList<double?> Read(uint strip)
        {
            var values = new List<double?>();
            for (var point = firstPoint; point <= lastPoint; point++)
            {
                values.Add(source.GetValue(Address(strip, point)) is NumberValue n ? n.Value : null);
                if (point == lastPoint) break;
            }
            return values;
        }
        var x = Read(startStrip).Select(value => value?.ToString("R", CultureInfo.InvariantCulture) ?? "").ToArray();
        var formulas = (chart.VerbatimSeriesFormulas ?? []).ToList();
        var names = chart.SeriesNameOverrides.ToList();
        var embedded = new List<ChartEmbeddedSeriesData>();
        var stride = chart.Type == ChartType.Bubble ? 2u : 1u;
        for (var strip = startStrip + 1; strip <= lastStrip && (ulong)strip + stride - 1 <= lastStrip; strip += stride)
        {
            var index = embedded.Count;
            var position = formulas.FindLastIndex(item => item.SeriesIndex == index);
            var previous = position < 0 ? new ChartSeriesVerbatimFormulas(index, null, null, null) : formulas[position];
            var formula = previous with
            {
                ValFormula = previous.ValFormula ?? Strip(strip),
                CatFormula = previous.CatFormula ?? Strip(startStrip),
                BubbleSizeFormula = previous.BubbleSizeFormula ?? (stride == 2 ? Strip(strip + 1) : null)
            };
            if (position < 0) formulas.Add(formula); else formulas[position] = formula;
            if (chart.FirstRowIsHeader && !names.Any(item => item.SeriesIndex == index))
            {
                var header = Address(strip, rows ? range.Start.Col : range.Start.Row);
                names.Add(new(index, prefix + Cell(header.Col, header.Row)));
            }
            var name = chart.FirstRowIsHeader && Address(strip, rows ? range.Start.Col : range.Start.Row) is var nameCell
                ? ChartColumnSeriesReferenceConversion.HeaderText(source, nameCell.Row, nameCell.Col)
                : null;
            embedded.Add(new(index, name, x, Read(strip), stride == 2 ? Read(strip + 1) : null));
            if ((ulong)strip + stride > uint.MaxValue) break;
        }
        chart.DataRange = new GridRange(new CellAddress(host.Id, 1, 1), new CellAddress(host.Id, 1, 1));
        chart.FirstRowIsHeader = true;
        chart.FirstColIsCategories = false;
        chart.SeriesInRows = false;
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
        chart.SeriesInRows = _rows;
        chart.SeriesColumnMappings = _columns;
        chart.VerbatimSeriesFormulas = _formulas;
        chart.SeriesNameOverrides = _names;
        chart.EmbeddedSeriesData = _embedded;
    }
}
