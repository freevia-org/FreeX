using FreeX.Core.Model;
using System.Xml.Linq;

namespace FreeX.Core.Commands;

/// <summary>Resolves the stock chart's fixed price and volume dimensions in plotting order.</summary>
public static class ChartStockReferencePlanner
{
    public static IReadOnlyList<StockChartDimension> Dimensions(StockChartSubtype subtype) => subtype switch
    {
        StockChartSubtype.VolumeOpenHighLowClose => [StockChartDimension.Volume, StockChartDimension.Open, StockChartDimension.High, StockChartDimension.Low, StockChartDimension.Close],
        StockChartSubtype.VolumeHighLowClose => [StockChartDimension.Volume, StockChartDimension.High, StockChartDimension.Low, StockChartDimension.Close],
        StockChartSubtype.OpenHighLowClose => [StockChartDimension.Open, StockChartDimension.High, StockChartDimension.Low, StockChartDimension.Close],
        _ => [StockChartDimension.High, StockChartDimension.Low, StockChartDimension.Close]
    };

    public static StockChartSubtype EffectiveSubtype(ChartModel chart)
    {
        if (chart.StockDataReferences.Count > 0) return chart.StockSubtype;
        var strips = chart.SeriesInRows ? chart.DataRange.RowCount : chart.DataRange.ColCount;
        var values = (long)strips - (chart.FirstColIsCategories ? 1 : 0);
        // Match the stock renderer's four-column Open/High/Low/Close inference.
        return chart.StockSubtype == StockChartSubtype.HighLowClose && values >= 4
            ? StockChartSubtype.OpenHighLowClose : chart.StockSubtype;
    }

    public static IReadOnlyList<ChartStockDataReference> GetReferences(Workbook workbook, ChartModel chart)
    {
        if (chart.StockDataReferences.Count > 0) return chart.StockDataReferences;
        var source = workbook.GetSheet(chart.DataRange.Start.Sheet);
        if (source is null) return [];
        var range = chart.DataRange;
        var rows = chart.SeriesInRows;
        var firstStrip = (rows ? range.Start.Row : range.Start.Col) + (chart.FirstColIsCategories ? 1u : 0u);
        var firstPoint = (rows ? range.Start.Col : range.Start.Row) + (chart.FirstRowIsHeader ? 1u : 0u);
        var lastPoint = rows ? range.End.Col : range.End.Row;
        var lastStrip = rows ? range.End.Row : range.End.Col;
        var prefix = $"'{source.Name.Replace("'", "''")}'!";
        static string Cell(uint col, uint row) => $"${CellAddress.NumberToColumnName(col)}${row}";
        string Strip(uint strip) => rows
            ? prefix + Cell(firstPoint, strip) + ":" + Cell(lastPoint, strip)
            : prefix + Cell(strip, firstPoint) + ":" + Cell(strip, lastPoint);
        string Header(uint strip) => rows ? prefix + Cell(range.Start.Col, strip) : prefix + Cell(strip, range.Start.Row);
        var category = chart.FirstColIsCategories ? Strip(rows ? range.Start.Row : range.Start.Col) : null;
        var dimensions = Dimensions(EffectiveSubtype(chart));
        if ((ulong)firstStrip + (uint)dimensions.Count - 1 > lastStrip) return [];
        var result = new List<ChartStockDataReference>();
        XElement? volumeXml = null;
        if (!string.IsNullOrWhiteSpace(chart.StockVolumeSeriesXml))
        {
            try { volumeXml = XElement.Parse(chart.StockVolumeSeriesXml); }
            catch (System.Xml.XmlException) { }
        }
        string? VolumeFormula(string container) => volumeXml?.Elements()
            .FirstOrDefault(element => element.Name.LocalName == container)?.Descendants()
            .FirstOrDefault(element => element.Name.LocalName == "f")?.Value;
        var pricePosition = 0;
        for (var i = 0; i < dimensions.Count; i++)
        {
            var dimension = dimensions[i];
            var index = dimension == StockChartDimension.Volume ? 0
                : pricePosition < chart.StockPriceSeriesIndexes.Count ? chart.StockPriceSeriesIndexes[pricePosition] : i;
            if (dimension != StockChartDimension.Volume) pricePosition++;
            var strip = firstStrip + (uint)i;
            var formula = chart.VerbatimSeriesFormulas?.LastOrDefault(item => item.SeriesIndex == index);
            var name = dimension == StockChartDimension.Volume ? chart.StockVolumeNameFormula
                : chart.SeriesNameOverrides.LastOrDefault(item => item.SeriesIndex == index)?.Formula ?? formula?.TxFormula;
            var isVolume = dimension == StockChartDimension.Volume;
            result.Add(new(dimension, index, isVolume ? VolumeFormula("val") ?? Strip(strip) : formula?.ValFormula ?? Strip(strip),
                name ?? (isVolume ? VolumeFormula("tx") : null) ?? (chart.FirstRowIsHeader ? Header(strip) : null),
                isVolume ? VolumeFormula("cat") ?? category : formula?.CatFormula ?? category));
        }
        return result;
    }
}
