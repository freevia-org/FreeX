using System.Xml.Linq;
using Free.Shared.Drawing;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// What a chart series reference shows now, as the <c>c:numCache</c> or <c>c:strCache</c> element
/// that Excel saves beside it. A reference a delete turns into #REF! keeps showing these values.
/// </summary>
internal static class ChartSeriesCache
{
    private static readonly XNamespace ChartNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    /// <summary>
    /// The cache of a one-row or one-column <paramref name="range"/>: numbers when
    /// <paramref name="numeric"/> is true, text when false, and when null numbers only if every
    /// filled cell is a number (categories). Null for a block of more than one row and column.
    /// </summary>
    public static string? Of(Sheet sheet, GridRange range, bool? numeric)
    {
        if (range.Start.Row != range.End.Row && range.Start.Col != range.End.Col)
            return null;

        var down = range.Start.Col == range.End.Col;
        var count = checked((int)(down ? range.RowCount : range.ColCount));
        var values = new ScalarValue[count];
        for (var i = 0; i < count; i++)
        {
            values[i] = down
                ? sheet.GetValue(new CellAddress(sheet.Id, range.Start.Row + (uint)i, range.Start.Col))
                : sheet.GetValue(new CellAddress(sheet.Id, range.Start.Row, range.Start.Col + (uint)i));
        }

        var asNumbers = numeric ?? values.Any(value => value is not BlankValue) &&
            values.All(value => value is BlankValue or NumberValue or DateTimeValue or BoolValue);
        var points = new List<KeyValuePair<int, string>>(count);
        for (var i = 0; i < count; i++)
        {
            var text = asNumbers
                ? values[i] switch
                {
                    NumberValue number => DrawingMlChartCache.FormatNumber(number.Value),
                    DateTimeValue date => DrawingMlChartCache.FormatNumber(date.Value),
                    BoolValue boolean => boolean.Value ? "1" : "0",
                    _ => null,
                }
                : values[i] switch
                {
                    TextValue textValue => textValue.Value,
                    NumberValue number => DrawingMlChartCache.FormatNumber(number.Value),
                    DateTimeValue date => DrawingMlChartCache.FormatNumber(date.Value),
                    BoolValue boolean => boolean.Value ? "TRUE" : "FALSE",
                    _ => null,
                };
            if (text is not null)
                points.Add(new(i, text));
        }

        var cache = asNumbers
            ? DrawingMlChartCache.CreateNumericData(ChartNs, "numCache", "General", count, points)
            : DrawingMlChartCache.CreateStringData(ChartNs, "strCache", count, points);
        return cache.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>
    /// <paramref name="cacheXml"/> without the points a delete removed, when it holds one value per
    /// point of the series (<paramref name="points"/>.Total); otherwise unchanged.
    /// </summary>
    public static string? WithoutPoints(string? cacheXml, (int Start, int Count, int Total) points)
    {
        if (cacheXml is null)
            return null;

        XElement cache;
        try
        {
            cache = XElement.Parse(cacheXml);
        }
        catch (System.Xml.XmlException)
        {
            return cacheXml;
        }

        var ns = cache.Name.Namespace;
        var pointCount = cache.Element(ns + "ptCount");
        if (pointCount is null || (int?)pointCount.Attribute("val") != points.Total)
            return cacheXml;

        foreach (var point in cache.Elements(ns + "pt").ToList())
        {
            var index = (int?)point.Attribute("idx") ?? -1;
            if (index >= points.Start && index < points.Start + points.Count)
                point.Remove();
            else if (index >= points.Start + points.Count)
                point.SetAttributeValue("idx", index - points.Count);
        }

        pointCount.SetAttributeValue("val", points.Total - points.Count);
        return cache.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>A number cache of values a chart last drew; null when there are none.</summary>
    public static string? OfNumbers(IReadOnlyList<double?>? values) =>
        values is not { Count: > 0 }
            ? null
            : DrawingMlChartCache.CreateNumericData(ChartNs, "numCache", "General", values.Count,
                    values.Select((value, index) => (value, index))
                        .Where(item => item.value is not null)
                        .Select(item => new KeyValuePair<int, string>(item.index, DrawingMlChartCache.FormatNumber(item.value!.Value))))
                .ToString(SaveOptions.DisableFormatting);

    /// <summary>
    /// A cache of categories a chart last drew: numbers when every filled one is a number (an XY
    /// chart's X values), text otherwise; null when there are none.
    /// </summary>
    public static string? OfCategories(IReadOnlyList<string>? categories)
    {
        if (categories is not { Count: > 0 } || categories.All(text => text.Length == 0))
            return null;

        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        var numbers = categories
            .Select(text => double.TryParse(text, System.Globalization.NumberStyles.Float, invariant, out var number) ? number : (double?)null)
            .ToList();
        if (categories.Zip(numbers).All(pair => pair.First.Length == 0 || pair.Second is not null))
            return OfNumbers(numbers);

        return DrawingMlChartCache.CreateStringData(ChartNs, "strCache", categories.Count,
                categories.Select((text, index) => new KeyValuePair<int, string>(index, text)).Where(item => item.Value.Length > 0))
            .ToString(SaveOptions.DisableFormatting);
    }
}
