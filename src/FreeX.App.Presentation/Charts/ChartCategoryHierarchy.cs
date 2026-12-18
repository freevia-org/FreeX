using System.Globalization;
using System.IO;
using System.Xml;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

public readonly record struct AxisGroupLabel(string Text, double Position, double OutwardOffset, double Extent, double Start, double End);

internal static class ChartCategoryHierarchy
{
    internal sealed record Point(int Index, string Text);
    internal sealed record Levels(IReadOnlyList<IReadOnlyList<Point>> Items);

    internal const string ChartNamespace = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    internal static XElement? ReadRoot(string rawXml)
    {
        if (string.IsNullOrWhiteSpace(rawXml) || rawXml.Length > 4_000_000)
            return null;
        using var reader = XmlReader.Create(new StringReader(rawXml), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 4_000_000
        });
        return XElement.Load(reader);
    }

    internal static Levels? Read(ChartModel chart)
    {
        foreach (var entry in chart.MultiLevelCategoryXml.OrderBy(item => item.SeriesIndex))
        {
            try
            {
                var root = ReadRoot(entry.RawXml);
                if (root is null)
                    continue;
                XNamespace ns = ChartNamespace;
                var cache = root.DescendantsAndSelf(ns + "multiLvlStrCache").FirstOrDefault();
                if (cache is null)
                    continue;
                var levels = cache.Elements(ns + "lvl").Select(level =>
                    (IReadOnlyList<Point>)level.Elements(ns + "pt")
                        .Select(point => int.TryParse(point.Attribute("idx")?.Value, NumberStyles.None,
                            CultureInfo.InvariantCulture, out var index) && index >= 0
                            ? new Point(index, point.Element(ns + "v")?.Value ?? "") : null)
                        .Where(point => point is not null).Select(point => point!)
                        .GroupBy(point => point.Index).Select(group => group.Last())
                        .OrderBy(point => point.Index).ToArray()).ToArray();
                if (levels.Length > 0 && levels[0].Count > 0)
                    return new Levels(levels);
            }
            catch (XmlException)
            {
                // A malformed preserved chart extension must not prevent ordinary chart rendering.
            }
        }
        return null;
    }

    internal static IReadOnlyList<AxisGroupLabel> LayoutGroups(
        ChartLayoutRequest request, Levels? levels, IReadOnlyList<AxisTick> ticks, AxisSide side, double angle, AxisScale scale)
    {
        if (levels is null || request.Chart.XAxisNoMultiLevelLabels || ticks.Count == 0)
            return [];
        var horizontal = side is AxisSide.Bottom or AxisSide.Top;
        var fontSize = ChartAxisLabelStyle.FontSize(request.Chart, horizontal);
        var radians = Math.Abs(angle) * Math.PI / 180;
        var leafExtent = ticks.Where(tick => tick.Label.Length > 0).Select(tick =>
        {
            var size = request.TextMeasurer.Measure(tick.Label, null, fontSize, false, false);
            return horizontal
                ? size.Width / 2 * Math.Abs(Math.Sin(radians)) + size.Height * Math.Abs(Math.Cos(radians))
                : size.Width * Math.Abs(Math.Cos(radians)) + size.Height / 2 * Math.Abs(Math.Sin(radians));
        }).DefaultIfEmpty(0).Max();
        var offset = ChartAxisLabelPlacement.CategoryGap(fontSize, request.Chart.XAxisLabelOffset) + leafExtent + 3;
        var result = new List<AxisGroupLabel>();
        var indexedTicks = ticks.Select((tick, i) => (
            Source: request.SourcePointIndexes is { } indexes && i < indexes.Count ? indexes[i] : i,
            tick.Position, TickIndex: i)).OrderBy(tick => tick.Source).ToArray();
        int LowerBound(int source)
        {
            var low = 0;
            var high = indexedTicks.Length;
            while (low < high)
            {
                var mid = low + (high - low) / 2;
                if (indexedTicks[mid].Source < source) low = mid + 1;
                else high = mid;
            }
            return low;
        }
        for (var level = 1; level < levels.Items.Count; level++)
        {
            var points = levels.Items[level];
            var row = new List<AxisGroupLabel>();
            var rowExtent = 0d;
            for (var p = 0; p < points.Count; p++)
            {
                var point = points[p];
                var end = p + 1 < points.Count ? points[p + 1].Index : int.MaxValue;
                if (point.Text.Length == 0)
                    continue;
                var first = LowerBound(point.Index);
                var after = LowerBound(end);
                if (first == after)
                    continue;
                var size = request.TextMeasurer.Measure(point.Text, null, fontSize, false, false);
                var extent = horizontal ? size.Height : size.Width;
                rowExtent = Math.Max(rowExtent, extent);
                var firstTick = indexedTicks[first].TickIndex;
                var lastTick = indexedTicks[after - 1].TickIndex;
                var bounds = ChartAxisLabelPlacement.CategoryBounds(ticks, Math.Min(firstTick, lastTick), Math.Max(firstTick, lastTick), scale);
                row.Add(new AxisGroupLabel(point.Text, (indexedTicks[first].Position + indexedTicks[after - 1].Position) / 2,
                    offset, extent, bounds.Start, bounds.End));
            }
            result.AddRange(row);
            if (row.Count > 0)
                offset += rowExtent + 3;
        }
        return result;
    }
}
