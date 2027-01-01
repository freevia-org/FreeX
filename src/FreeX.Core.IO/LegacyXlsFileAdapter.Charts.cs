using System.Globalization;
using System.Xml.Linq;
using FreeX.Core.Model;
using NPOI.HSSF.Model;
using NPOI.HSSF.Record;
using NPOI.HSSF.Record.Chart;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula.PTG;

namespace FreeX.Core.IO;

// Reads the charts embedded on an .xls sheet. Each chart's BIFF records are turned into the
// DrawingML an .xlsx chart part holds, and that is read by the same reader the .xlsx load uses, so
// a chart from an .xls comes into the model as the same chart from an .xlsx would. Only what
// decides how the chart is drawn from the cells is carried over: its kind, its series and their
// ranges, its titles, its axes' scale and gridlines and its legend. The file's own chart is what
// an .xls save keeps (the sheet's drawing is written back as the file had it).
public sealed partial class LegacyXlsFileAdapter
{
    private static readonly XNamespace ChartMl = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace DrawingMl = "http://schemas.openxmlformats.org/drawingml/2006/main";

    /// <summary>One chart's substream, set aside from the sheet's records, and its OBJ id.</summary>
    internal sealed record EmbeddedChartStream(int ObjectId, IReadOnlyList<RecordBase> Records);

    private sealed class ChartNode(RecordBase record)
    {
        public RecordBase Record { get; } = record;
        public List<ChartNode> Children { get; } = [];

        public IEnumerable<ChartNode> Descendants()
        {
            foreach (var child in Children)
            {
                yield return child;
                foreach (var nested in child.Descendants())
                    yield return nested;
            }
        }
    }

    private static Dictionary<Sheet, int> LoadEmbeddedCharts(
        HSSFWorkbook sourceWorkbook,
        Workbook workbook,
        IReadOnlyList<(Sheet Sheet, HSSFSheet Source, IReadOnlyList<EmbeddedChartStream> Charts)> pending,
        List<string> warnings)
    {
        var named = new Dictionary<Sheet, int>();
        var sheetNameResolver = new Dictionary<string, SheetId>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in workbook.Sheets)
            sheetNameResolver.TryAdd(sheet.Name, sheet.Id);

        foreach (var (sheet, source, charts) in pending)
        {
            if (charts.Count == 0)
                continue;

            var shapes = new Dictionary<int, HSSFShape>();
            try
            {
                if (source.DrawingPatriarch is HSSFPatriarch patriarch)
                {
                    foreach (var shape in patriarch.Children)
                    {
                        if (shape is HSSFSimpleShape simple &&
                            TryGetObjRecord(simple)?.SubRecords.OfType<CommonObjectDataSubRecord>().FirstOrDefault() is
                                { ObjectType: CommonObjectType.Chart } common)
                        {
                            shapes.TryAdd(common.ObjectId, shape);
                        }
                    }
                }
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // The sheet's drawing could not be read: LoadDrawingObjects names that already.
                continue;
            }

            var unread = new List<string>();
            foreach (var stream in charts)
            {
                shapes.TryGetValue(stream.ObjectId, out var shape);
                var name = shape is null ? null : FirstNonBlank(shape.Name, shape.ShapeName);
                var label = string.IsNullOrWhiteSpace(name) ? "a chart" : $"chart '{name}'";
                if (shape?.Anchor is not HSSFClientAnchor anchor || anchor.Row1 < 0 || anchor.Col1 < 0)
                {
                    unread.Add(label + " (it is in a group or has no place on the sheet)");
                    continue;
                }

                try
                {
                    var xml = BuildChartXml(sourceWorkbook, stream.Records, out var kind);
                    if (xml is null ||
                        !XlsxChartPartReader.TryReadSupportedChart(xml, sheet.Id, sheet.GetUsedRange(), sheetNameResolver, out var chart))
                    {
                        unread.Add(label + (kind is null ? "" : $" ({kind})"));
                        continue;
                    }

                    chart.Name = name;
                    PlaceChart(chart, sheet, anchor);
                    sheet.Charts.Add(chart);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    unread.Add(label);
                }
            }

            if (unread.Count > 0)
            {
                named[sheet] = unread.Count;
                var shown = unread.Count <= 10 ? unread : [.. unread.Take(10), $"{unread.Count - 10} more"];
                warnings.Add($"[drawings]: On sheet '{sheet.Name}', FreeX cannot show {string.Join("; ", shown)} yet. " +
                             (unread.Count == 1 ? "It is" : "They are") + " kept when the workbook is saved as .xls, " +
                             "and left out when it is saved in another format.");
            }
        }
        return named;
    }

    internal static bool IsHssfChartSheet(NPOI.SS.UserModel.ISheet sheet) =>
        sheet is HSSFSheet { Sheet.Records: [BOFRecord { Type: BOFRecordType.Chart }, ..] };

    private static void LoadChartSheets(
        HSSFWorkbook sourceWorkbook,
        Workbook workbook,
        IReadOnlyList<(Sheet Sheet, HSSFSheet Source)> chartSheets,
        List<string> warnings)
    {
        var sheetNameResolver = new Dictionary<string, SheetId>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in workbook.Sheets)
            sheetNameResolver.TryAdd(sheet.Name, sheet.Id);

        foreach (var (sheet, source) in chartSheets)
        {
            string? kind = null;
            try
            {
                var records = source.Sheet.Records.Cast<RecordBase>().ToList();
                var xml = BuildChartXml(sourceWorkbook, records, out kind);
                if (xml is not null &&
                    XlsxChartPartReader.TryReadSupportedChart(xml, sheet.Id, fallbackDataRange: null, sheetNameResolver, out var chart))
                {
                    // The chart fills the sheet: its size is the CHART record's, in points.
                    var size = records.OfType<ChartRecord>().FirstOrDefault();
                    chart.DrawingAnchorKind = ChartDrawingAnchorKind.Absolute;
                    chart.Left = 0;
                    chart.Top = 0;
                    if (size is { Width: > 0, Height: > 0 })
                    {
                        chart.Width = size.Width / 65536.0 * 96 / 72;
                        chart.Height = size.Height / 65536.0 * 96 / 72;
                    }
                    sheet.Charts.Add(chart);
                    continue;
                }
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // Named below, like a chart of a kind FreeX does not draw.
            }
            warnings.Add($"[drawings]: FreeX cannot show the chart on chart sheet '{sheet.Name}'" +
                         (kind is null ? "" : $" ({kind})") + " yet. It is kept when the workbook is saved " +
                         "as .xls, and left out when it is saved in another format.");
        }
    }

    private static void PlaceChart(ChartModel chart, Sheet sheet, HSSFClientAnchor anchor)
    {
        var fromColumn = ToModelIndex(Math.Min(anchor.Col1, anchor.Col2));
        var fromRow = ToModelIndex(Math.Min(anchor.Row1, anchor.Row2));
        var bounds = HssfAnchorBounds(anchor);
        chart.DrawingAnchorKind = ChartDrawingAnchorKind.TwoCell;
        chart.Left = WorksheetMetricSpanCalculator.SumColumnPixels(sheet, 1, fromColumn - 1) +
                     HssfColumnOffsetToPixels(sheet, fromColumn, bounds.FromDx);
        chart.Top = WorksheetMetricSpanCalculator.SumRowPixels(sheet, 1, fromRow - 1) +
                    HssfRowOffsetToPixels(sheet, fromRow, bounds.FromDy);
        var (width, height) = GetHssfAnchorSize(sheet, anchor);
        if (width > 0)
            chart.Width = width;
        if (height > 0)
            chart.Height = height;
    }

    private static ChartNode ChartTree(IReadOnlyList<RecordBase> records)
    {
        var root = new ChartNode(new BOFRecord());
        var stack = new Stack<ChartNode>();
        stack.Push(root);
        ChartNode? last = null;
        // Skip the substream's own BOF and EOF.
        for (var index = 1; index < records.Count - 1; index++)
        {
            var record = records[index];
            if (record is BeginRecord)
            {
                if (last is not null)
                    stack.Push(last);
                continue;
            }
            if (record is EndRecord)
            {
                if (stack.Count > 1)
                    stack.Pop();
                last = null;
                continue;
            }
            var node = new ChartNode(record);
            stack.Peek().Children.Add(node);
            last = node;
        }
        return root;
    }

    private static byte[] RecordData(RecordBase record)
    {
        var bytes = new byte[record.RecordSize];
        record.Serialize(0, bytes);
        return bytes.Length > 4 ? bytes[4..] : [];
    }

    private static short RecordSid(RecordBase record) => record is Record withSid ? withSid.Sid : (short)0;

    private const short LineSid = 0x1018;
    private const short ScatterSid = 0x101B;
    private const short RadarSid = 0x103E;
    private const short RadarAreaSid = 0x1040;
    private const short SurfSid = 0x103F;
    private const short BopPopSid = 0x1061;
    private const short ChartFormatSid = 0x1014;
    private const short CrtLineSid = 0x101C;
    private const short DropBarSid = 0x103D;
    private const short SerParentSid = 0x104A;
    private const short SerFmtSid = 0x105D;

    /// <summary>
    /// The DrawingML chart part for one chart substream, or null when its kind is one FreeX does not
    /// draw; <paramref name="kind"/> then names it.
    /// </summary>
    private static XDocument? BuildChartXml(HSSFWorkbook workbook, IReadOnlyList<RecordBase> records, out string? kind)
    {
        kind = null;
        var tree = ChartTree(records);
        var chartNode = tree.Children.FirstOrDefault(node => node.Record is ChartRecord);
        if (chartNode is null)
            return null;

        var caches = ReadChartCaches(records);
        var series = chartNode.Children
            .Where(node => node.Record is SeriesRecord)
            .Select((node, index) => (Node: node, Index: index))
            .Where(item => !item.Node.Children.Any(child => RecordSid(child.Record) == SerParentSid))
            .ToList();

        var axisParents = chartNode.Children.Where(node => node.Record is AxisParentRecord).ToList();
        var groups = new List<(ChartNode Format, int AxisGroup)>();
        foreach (var parent in axisParents)
        {
            var axisGroup = ((AxisParentRecord)parent.Record).AxisType;
            foreach (var format in parent.Children.Where(node => RecordSid(node.Record) == ChartFormatSid))
                groups.Add((format, axisGroup));
        }
        if (groups.Count == 0)
            return null;

        var plotArea = new XElement(ChartMl + "plotArea", new XElement(ChartMl + "layout"));
        XElement? view3D = null;
        var usesSecondary = false;
        var hasCategoryAxes = false;
        var isScatter = false;
        var pieLike = false;
        foreach (var (format, axisGroup) in groups)
        {
            var formatData = RecordData(format.Record);
            var groupIndex = formatData.Length >= 20 ? BitConverter.ToInt16(formatData, 18) : 0;
            var varied = formatData.Length >= 18 && (formatData[16] & 0x01) != 0;
            var groupSeries = series
                .Where(item => SeriesGroupIndex(item.Node) == groupIndex)
                .ToList();
            var typeNode = format.Children.FirstOrDefault();
            if (typeNode is null)
                return null;
            var chart3D = format.Children.Select(node => node.Record).OfType<Chart3dRecord>().FirstOrDefault();
            if (chart3D is not null)
                view3D ??= View3D(chart3D);

            var axisIds = axisGroup == 0 ? (Cat: 1, Val: 2, Ser: 3) : (Cat: 4, Val: 5, Ser: 6);
            usesSecondary |= axisGroup != 0;
            XElement group;
            string? seriesKind = null;
            switch (typeNode.Record)
            {
                case BarRecord bar:
                {
                    var grouping = bar.IsDisplayAsPercentage ? "percentStacked"
                        : bar.IsStacked ? "stacked"
                        : chart3D is not null && !chart3D.IsCluster ? "standard" : "clustered";
                    group = new XElement(ChartMl + (chart3D is null ? "barChart" : "bar3DChart"),
                        Val("barDir", bar.IsHorizontal ? "bar" : "col"),
                        Val("grouping", grouping),
                        Val("varyColors", varied ? "1" : "0"));
                    seriesKind = "bar";
                    AddSeries(group, workbook, groupSeries, caches, seriesKind);
                    group.Add(Val("gapWidth", bar.CategorySpace.ToString(CultureInfo.InvariantCulture)));
                    if (chart3D is null && bar.BarSpace != 0)
                        group.Add(Val("overlap", Math.Clamp(-(int)bar.BarSpace, -100, 100).ToString(CultureInfo.InvariantCulture)));
                    else if (chart3D is not null)
                        group.Add(Val("shape", "box"));
                    if (chart3D is null && HasSeriesLines(format))
                        group.Add(new XElement(ChartMl + "serLines"));
                    hasCategoryAxes = true;
                    break;
                }
                case { } line when RecordSid(line) == LineSid:
                {
                    var flags = RecordData(line) is { Length: >= 2 } data ? data[0] : 0;
                    var hiLow = format.Children.Any(node => RecordSid(node.Record) == CrtLineSid && RecordData(node.Record) is { Length: >= 2 } crt && crt[0] == 1);
                    var upDown = format.Children.Any(node => RecordSid(node.Record) == DropBarSid);
                    if ((hiLow || upDown) && chart3D is null)
                    {
                        group = new XElement(ChartMl + "stockChart");
                        AddSeries(group, workbook, groupSeries, caches, "line");
                        if (hiLow)
                            group.Add(new XElement(ChartMl + "hiLowLines"));
                        if (upDown)
                            group.Add(new XElement(ChartMl + "upDownBars", Val("gapWidth", "150")));
                    }
                    else
                    {
                        group = new XElement(ChartMl + (chart3D is null ? "lineChart" : "line3DChart"),
                            Val("grouping", (flags & 0x02) != 0 ? "percentStacked" : (flags & 0x01) != 0 ? "stacked" : "standard"),
                            Val("varyColors", varied ? "1" : "0"));
                        AddSeries(group, workbook, groupSeries, caches, "line");
                        if (chart3D is null)
                            group.Add(Val("marker", "1"));
                    }
                    hasCategoryAxes = true;
                    break;
                }
                case AreaRecord area:
                    group = new XElement(ChartMl + (chart3D is null ? "areaChart" : "area3DChart"),
                        Val("grouping", area.IsDisplayAsPercentage ? "percentStacked" : area.IsStacked ? "stacked" : "standard"),
                        Val("varyColors", varied ? "1" : "0"));
                    AddSeries(group, workbook, groupSeries, caches, "area");
                    hasCategoryAxes = true;
                    break;
                case var pieOrOfPie when pieOrOfPie is PieRecord || RecordSid(pieOrOfPie) == BopPopSid:
                    pieLike = true;
                    var pie = pieOrOfPie as PieRecord ?? format.Children.Select(node => node.Record).OfType<PieRecord>().FirstOrDefault();
                    var ofPie = RecordSid(pieOrOfPie) == BopPopSid
                        ? typeNode
                        : format.Children.FirstOrDefault(node => RecordSid(node.Record) == BopPopSid);
                    if (ofPie is not null)
                    {
                        var data = RecordData(ofPie.Record);
                        group = new XElement(ChartMl + "ofPieChart",
                            Val("ofPieType", data.Length > 0 && data[0] == 2 ? "bar" : "pie"),
                            Val("varyColors", varied ? "1" : "0"));
                        AddSeries(group, workbook, groupSeries, caches, "pie");
                        if (data.Length >= 14)
                        {
                            group.Add(Val("gapWidth", BitConverter.ToInt16(data, 10).ToString(CultureInfo.InvariantCulture)));
                            var split = BitConverter.ToInt16(data, 2);
                            var autoSplit = data[1] != 0;
                            group.Add(Val("splitType", autoSplit ? "auto" : split switch { 1 => "val", 2 => "percent", 3 => "cust", _ => "pos" }));
                            if (!autoSplit && split == 0)
                                group.Add(Val("splitPos", BitConverter.ToInt16(data, 4).ToString(CultureInfo.InvariantCulture)));
                            group.Add(Val("secondPieSize", BitConverter.ToInt16(data, 8).ToString(CultureInfo.InvariantCulture)));
                        }
                        if (HasSeriesLines(format))
                            group.Add(new XElement(ChartMl + "serLines"));
                    }
                    else if (pie is { Dount: > 0 })
                    {
                        group = new XElement(ChartMl + "doughnutChart", Val("varyColors", varied ? "1" : "0"));
                        AddSeries(group, workbook, groupSeries, caches, "pie");
                        group.Add(Val("firstSliceAng", pie.Start.ToString(CultureInfo.InvariantCulture)),
                            Val("holeSize", Math.Clamp(pie.Dount, 10, 90).ToString(CultureInfo.InvariantCulture)));
                    }
                    else
                    {
                        group = new XElement(ChartMl + (chart3D is null ? "pieChart" : "pie3DChart"), Val("varyColors", varied ? "1" : "0"));
                        AddSeries(group, workbook, groupSeries, caches, "pie");
                        if (chart3D is null)
                            group.Add(Val("firstSliceAng", (pie?.Start ?? 0).ToString(CultureInfo.InvariantCulture)));
                    }
                    break;
                case { } scatter when RecordSid(scatter) == ScatterSid:
                {
                    var data = RecordData(scatter);
                    var bubbles = data.Length >= 6 && (data[4] & 0x01) != 0;
                    isScatter = true;
                    if (bubbles)
                    {
                        group = new XElement(ChartMl + "bubbleChart", Val("varyColors", varied ? "1" : "0"));
                        AddSeries(group, workbook, groupSeries, caches, "bubble");
                        group.Add(Val("bubbleScale", BitConverter.ToInt16(data, 0).ToString(CultureInfo.InvariantCulture)),
                            Val("showNegBubbles", (data[4] & 0x02) != 0 ? "1" : "0"),
                            Val("sizeRepresents", BitConverter.ToInt16(data, 2) == 2 ? "w" : "area"));
                    }
                    else
                    {
                        group = new XElement(ChartMl + "scatterChart", Val("scatterStyle", "lineMarker"), Val("varyColors", varied ? "1" : "0"));
                        AddSeries(group, workbook, groupSeries, caches, "scatter");
                    }
                    break;
                }
                case { } radar when RecordSid(radar) is RadarSid or RadarAreaSid:
                    group = new XElement(ChartMl + "radarChart",
                        Val("radarStyle", RecordSid(radar) == RadarAreaSid ? "filled" : "marker"),
                        Val("varyColors", varied ? "1" : "0"));
                    AddSeries(group, workbook, groupSeries, caches, "radar");
                    hasCategoryAxes = true;
                    break;
                case { } surface when RecordSid(surface) == SurfSid:
                {
                    var data = RecordData(surface);
                    group = new XElement(ChartMl + (chart3D is null ? "surfaceChart" : "surface3DChart"),
                        Val("wireframe", data.Length >= 2 && (data[0] & 0x01) == 0 ? "1" : "0"));
                    AddSeries(group, workbook, groupSeries, caches, "surface");
                    hasCategoryAxes = true;
                    break;
                }
                default:
                    kind = "of a kind FreeX does not draw";
                    return null;
            }

            if (!pieLike)
            {
                group.Add(Val("axId", (isScatter ? axisIds.Cat : axisIds.Cat).ToString(CultureInfo.InvariantCulture)),
                    Val("axId", axisIds.Val.ToString(CultureInfo.InvariantCulture)));
                if (group.Name.LocalName is "bar3DChart" or "line3DChart" or "area3DChart" or "surface3DChart" or "surfaceChart")
                    group.Add(Val("axId", axisIds.Ser.ToString(CultureInfo.InvariantCulture)));
            }
            plotArea.Add(group);
        }

        if (!pieLike)
        {
            foreach (var parent in axisParents)
                AddAxes(plotArea, workbook, parent, ((AxisParentRecord)parent.Record).AxisType, isScatter, groups, hasCategoryAxes);
        }
        // A chart whose plot area has no PlotArea record (a pie, a 3-D chart) draws it with neither
        // fill nor border.
        if (!axisParents.Any(parent => parent.Children.Any(node => node.Record is PlotAreaRecord)))
        {
            plotArea.Add(new XElement(ChartMl + "spPr",
                new XElement(DrawingMl + "noFill"),
                new XElement(DrawingMl + "ln", new XElement(DrawingMl + "noFill"))));
        }

        var chartElement = new XElement(ChartMl + "chart");
        // A title block with no text of its own is Excel's automatic title (the series name).
        var hasTitle = TextBlockLinkedTo(chartNode, 1, direct: true) is not null;
        var title = TextLinkedTo(workbook, chartNode, 1);
        if (title is not null)
            chartElement.Add(new XElement(ChartMl + "title", title, Val("overlay", "0")));
        else if (hasTitle)
            chartElement.Add(new XElement(ChartMl + "title", Val("overlay", "0")));
        chartElement.Add(Val("autoTitleDeleted", !hasTitle && series.Count == 1 ? "1" : "0"));
        if (view3D is not null)
            chartElement.Add(view3D);
        chartElement.Add(plotArea);
        var legend = groups.SelectMany(group => group.Format.Children).FirstOrDefault(node => node.Record is LegendRecord);
        if (legend is not null)
            chartElement.Add(new XElement(ChartMl + "legend", Val("legendPos", LegendPosition(legend)), Val("overlay", "0")));
        var properties = chartNode.Children.Select(node => node.Record).OfType<ShtPropsRecord>().FirstOrDefault();
        chartElement.Add(Val("plotVisOnly", properties is null || properties.IsPlotVisibleOnly ? "1" : "0"));
        if (properties is not null)
            chartElement.Add(Val("dispBlanksAs", properties.Blank switch { 1 => "zero", 2 => "span", _ => "gap" }));

        _ = usesSecondary;
        AddReferenceCaches(workbook, chartElement);
        return new XDocument(new XElement(ChartMl + "chartSpace",
            new XAttribute(XNamespace.Xmlns + "c", ChartMl.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", DrawingMl.NamespaceName),
            chartElement));
    }

    private static XElement Val(string name, string value) => new(ChartMl + name, new XAttribute("val", value));

    // Each reference gets the values its cells hold, as Excel's own chart parts carry them: the
    // chart reader falls back on them where a reference cannot be followed (such as an XY series
    // with no X values).
    private static void AddReferenceCaches(HSSFWorkbook workbook, XElement chart)
    {
        foreach (var reference in chart.Descendants().Where(element =>
                     element.Name == ChartMl + "numRef" || element.Name == ChartMl + "strRef").ToList())
        {
            if (reference.Element(ChartMl + "f")?.Value is not { Length: > 0 } formula ||
                reference.Element(ChartMl + (reference.Name.LocalName == "numRef" ? "numCache" : "strCache")) is not null)
            {
                continue;
            }
            var values = ReferenceValues(workbook, formula);
            if (values is null)
                continue;
            var numeric = reference.Name.LocalName == "numRef";
            var cache = new XElement(ChartMl + (numeric ? "numCache" : "strCache"));
            if (numeric)
                cache.Add(new XElement(ChartMl + "formatCode", "General"));
            cache.Add(Val("ptCount", values.Count.ToString(CultureInfo.InvariantCulture)));
            for (var index = 0; index < values.Count; index++)
            {
                var value = values[index];
                if (value is null || (numeric && value.Value.Number is null))
                    continue;
                cache.Add(new XElement(ChartMl + "pt", new XAttribute("idx", index.ToString(CultureInfo.InvariantCulture)),
                    new XElement(ChartMl + "v", numeric ? Number(value.Value.Number!.Value) : value.Value.Text)));
            }
            reference.Add(cache);
        }
    }

    private static List<(double? Number, string Text)?>? ReferenceValues(HSSFWorkbook workbook, string formula)
    {
        try
        {
            var area = new NPOI.SS.Util.AreaReference(formula, NPOI.SS.SpreadsheetVersion.EXCEL97);
            var first = area.FirstCell;
            var last = area.LastCell;
            if (first.SheetName is not { } sheetName || workbook.GetSheet(sheetName) is not { } sheet)
                return null;
            var count = (last.Row - first.Row + 1) * (last.Col - first.Col + 1);
            if (count is <= 0 or > 4096)
                return null;
            var values = new List<(double? Number, string Text)?>(count);
            for (var row = first.Row; row <= last.Row; row++)
            {
                for (var column = first.Col; column <= last.Col; column++)
                    values.Add(CachedCellValue(sheet.GetRow(row)?.GetCell(column)));
            }
            return values;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Not a plain range (a name, a union, another workbook): the chart reader follows it
            // without values, as before.
            return null;
        }
    }

    private static (double? Number, string Text)? CachedCellValue(NPOI.SS.UserModel.ICell? cell)
    {
        if (cell is null)
            return null;
        var type = cell.CellType == NPOI.SS.UserModel.CellType.Formula ? cell.CachedFormulaResultType : cell.CellType;
        return type switch
        {
            NPOI.SS.UserModel.CellType.Numeric => (cell.NumericCellValue, Number(cell.NumericCellValue)),
            NPOI.SS.UserModel.CellType.String => (null, cell.StringCellValue),
            NPOI.SS.UserModel.CellType.Boolean => (null, cell.BooleanCellValue ? "TRUE" : "FALSE"),
            _ => null
        };
    }

    // Series lines are a CrtLine record of kind 2 in the chart group.
    private static bool HasSeriesLines(ChartNode format) =>
        format.Children.Any(node => RecordSid(node.Record) == CrtLineSid && RecordData(node.Record) is { Length: >= 2 } data && data[0] == 2);

    private static int SeriesGroupIndex(ChartNode series) =>
        series.Children.Select(node => node.Record).OfType<SerToCrtRecord>().FirstOrDefault()?.ChartGroupIndex ?? 0;

    // A pie has no axes: its view is only turned and tilted. Perspective counts only where it is on.
    private static XElement View3D(Chart3dRecord chart3D) =>
        new(ChartMl + "view3D",
            Val("rotX", Math.Clamp(chart3D.Elev, -90, 90).ToString(CultureInfo.InvariantCulture)),
            Val("rotY", Math.Clamp(chart3D.Rotation, 0, 360).ToString(CultureInfo.InvariantCulture)),
            chart3D.IsNotPieChart ? Val("depthPercent", Math.Clamp(chart3D.Depth, 20, 2000).ToString(CultureInfo.InvariantCulture)) : null,
            Val("rAngAx", chart3D.IsNotPieChart && !chart3D.IsPerspective ? "1" : "0"),
            !chart3D.IsNotPieChart ? Val("perspective", "0")
                : chart3D.IsPerspective && chart3D.Dist != 30 ? Val("perspective", Math.Clamp(chart3D.Dist, 0, 240).ToString(CultureInfo.InvariantCulture))
                : null);

    private static string LegendPosition(ChartNode legend)
    {
        var layout = legend.Children.Select(node => node.Record).OfType<CrtLayout12Record>().FirstOrDefault();
        var position = layout is not null ? layout.AutoLayoutType switch
            {
                0 => 0,
                1 => 1,
                2 => 2,
                4 => 4,
                _ => 3
            }
            : ((LegendRecord)legend.Record).Type;
        return position switch
        {
            0 => "b",
            1 => "tr",
            2 => "t",
            4 => "l",
            _ => "r"
        };
    }

    // The cached points of literal series data, by (series, kind of data, point): kind 1 values,
    // 2 categories, 3 bubble sizes (the SIIndex records that follow the chart).
    private static Dictionary<(int Series, int Kind), SortedDictionary<int, string>> ReadChartCaches(IReadOnlyList<RecordBase> records)
    {
        var caches = new Dictionary<(int, int), SortedDictionary<int, string>>();
        var kind = 0;
        foreach (var record in records)
        {
            switch (record)
            {
                case SeriesIndexRecord index:
                    kind = index.Index;
                    break;
                case NumberRecord number when kind > 0:
                    Point(number.Column, number.Row, number.Value.ToString("R", CultureInfo.InvariantCulture));
                    break;
                case LabelRecord label when kind > 0:
                    Point(label.Column, label.Row, label.Value);
                    break;
            }
        }
        return caches;

        void Point(int series, int point, string value)
        {
            if (!caches.TryGetValue((series, kind), out var points))
                caches[(series, kind)] = points = [];
            points[point] = value;
        }
    }

    private static void AddSeries(
        XElement group,
        HSSFWorkbook workbook,
        IReadOnlyList<(ChartNode Node, int Index)> series,
        Dictionary<(int Series, int Kind), SortedDictionary<int, string>> caches,
        string kind)
    {
        foreach (var (node, index) in series)
        {
            var record = (SeriesRecord)node.Record;
            var links = node.Children.Select(child => child.Record).OfType<LinkedDataRecord>().ToList();
            var format = node.Children.FirstOrDefault(child => child.Record is DataFormatRecord { PointNumber: -1 });
            var order = format?.Record is DataFormatRecord dataFormat ? dataFormat.SeriesNumber : index;
            var element = new XElement(ChartMl + "ser",
                Val("idx", index.ToString(CultureInfo.InvariantCulture)),
                Val("order", order.ToString(CultureInfo.InvariantCulture)));

            var nameLink = links.FirstOrDefault(link => link.LinkType == 0);
            var nameFormula = Formula(workbook, nameLink);
            var nameText = node.Children.Select(child => child.Record).OfType<SeriesTextRecord>().FirstOrDefault()?.Text;
            if (nameFormula is not null)
                element.Add(new XElement(ChartMl + "tx", new XElement(ChartMl + "strRef", new XElement(ChartMl + "f", nameFormula))));
            else if (!string.IsNullOrEmpty(nameText))
                element.Add(new XElement(ChartMl + "tx", new XElement(ChartMl + "v", nameText)));

            if (format is not null && SeriesShapeProperties(format, kind) is { } shapeProperties)
                element.Add(shapeProperties);
            if (kind is "bar" or "bubble")
                element.Add(Val("invertIfNegative", "0"));
            if (kind is "line" or "scatter" or "radar" && format is not null && NoMarkers(format))
                element.Add(new XElement(ChartMl + "marker", Val("symbol", "none")));

            if (format is not null && SeriesDataLabels(format) is { } labels)
                element.Add(labels);

            var categoryName = kind is "scatter" or "bubble" ? "xVal" : "cat";
            var valueName = kind is "scatter" or "bubble" ? "yVal" : "val";
            if (DataSource(workbook, links.FirstOrDefault(link => link.LinkType == 2), caches, index, 2, record.CategoryDataType != 1) is { } categories)
                element.Add(new XElement(ChartMl + categoryName, categories));
            if (DataSource(workbook, links.FirstOrDefault(link => link.LinkType == 1), caches, index, 1, text: false) is { } values)
                element.Add(new XElement(ChartMl + valueName, values));
            if (kind == "bubble" &&
                DataSource(workbook, links.FirstOrDefault(link => link.LinkType == 3), caches, index, 3, text: false) is { } sizes)
            {
                element.Add(new XElement(ChartMl + "bubbleSize", sizes));
            }
            if (kind is "line" or "scatter")
                element.Add(Val("smooth", format is not null && Smoothed(format) ? "1" : "0"));
            group.Add(element);
        }
        group.Add(new XElement(ChartMl + "dLbls",
            Val("showLegendKey", "0"), Val("showVal", "0"), Val("showCatName", "0"), Val("showSerName", "0"),
            Val("showPercent", "0"), Val("showBubbleSize", "0"),
            kind == "pie" ? Val("showLeaderLines", "1") : null));
    }

    private static string? Formula(HSSFWorkbook workbook, LinkedDataRecord? link)
    {
        if (link is not { ReferenceType: 2 } || link.FormulaOfLink is not { Length: > 0 } ptgs)
            return null;
        var formula = HSSFFormulaParser.ToFormulaString(workbook, ptgs);
        return string.IsNullOrWhiteSpace(formula) ? null : DeletedSheetReference.Replace(formula, "#REF!");
    }

    // A series whose sheet was deleted reads #REF!$B$2:$B$4 from an .xls file. Excel writes it as a
    // bare #REF! in an .xlsx chart, and the chart reader would otherwise take the cells as the
    // chart's own sheet's.
    private static readonly System.Text.RegularExpressions.Regex DeletedSheetReference = new(
        @"(?<![\w'!])#REF!(?:\$?[A-Za-z]{1,3}\$?[0-9]+(?::\$?[A-Za-z]{1,3}\$?[0-9]+)?|\$?[A-Za-z]{1,3}:\$?[A-Za-z]{1,3}|\$?[0-9]+:\$?[0-9]+)(?![A-Za-z0-9_.(])",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static XElement? DataSource(
        HSSFWorkbook workbook,
        LinkedDataRecord? link,
        Dictionary<(int Series, int Kind), SortedDictionary<int, string>> caches,
        int series,
        int kind,
        bool text)
    {
        if (link is null)
            return null;
        if (Formula(workbook, link) is { } formula)
        {
            var reference = new XElement(ChartMl + (text ? "strRef" : "numRef"), new XElement(ChartMl + "f", formula));
            // A series whose sheet was deleted keeps the values it last plotted, as Excel shows it.
            if (formula == "#REF!" && caches.TryGetValue((series, kind), out var plotted) && plotted.Count > 0)
            {
                var cache = new XElement(ChartMl + (text ? "strCache" : "numCache"));
                if (!text)
                    cache.Add(new XElement(ChartMl + "formatCode", "General"));
                cache.Add(Val("ptCount", (plotted.Keys.Max() + 1).ToString(CultureInfo.InvariantCulture)));
                foreach (var (point, value) in plotted)
                {
                    cache.Add(new XElement(ChartMl + "pt", new XAttribute("idx", point.ToString(CultureInfo.InvariantCulture)),
                        new XElement(ChartMl + "v", value)));
                }
                reference.Add(cache);
            }
            return reference;
        }
        if (link.ReferenceType != 1 || !caches.TryGetValue((series, kind), out var points) || points.Count == 0)
            return null;
        var literal = new XElement(ChartMl + (text ? "strLit" : "numLit"),
            Val("ptCount", (points.Keys.Max() + 1).ToString(CultureInfo.InvariantCulture)));
        foreach (var (point, value) in points)
        {
            literal.Add(new XElement(ChartMl + "pt", new XAttribute("idx", point.ToString(CultureInfo.InvariantCulture)),
                new XElement(ChartMl + "v", value)));
        }
        return literal;
    }

    private const short AttachedLabelSid = 0x100C;

    // A series' data labels (the AttachedLabel record of its format): which parts each label shows.
    private static XElement? SeriesDataLabels(ChartNode format)
    {
        var label = format.Children.FirstOrDefault(node => RecordSid(node.Record) == AttachedLabelSid);
        if (label is null || RecordData(label.Record) is not { Length: >= 2 } data)
            return null;
        var flags = BitConverter.ToUInt16(data, 0);
        if ((flags & 0x77) == 0)
            return null;
        return new XElement(ChartMl + "dLbls",
            Val("showLegendKey", "0"),
            Val("showVal", (flags & 0x01) != 0 ? "1" : "0"),
            Val("showCatName", (flags & 0x10) != 0 || (flags & 0x04) != 0 ? "1" : "0"),
            Val("showSerName", (flags & 0x40) != 0 ? "1" : "0"),
            Val("showPercent", (flags & 0x02) != 0 || (flags & 0x04) != 0 ? "1" : "0"),
            Val("showBubbleSize", (flags & 0x20) != 0 ? "1" : "0"));
    }

    private static bool NoMarkers(ChartNode format) =>
        format.Children.Select(node => node.Record).OfType<MarkerFormatRecord>().FirstOrDefault() is { Auto: false, DataMarkerType: 0 };

    private static bool Smoothed(ChartNode format) =>
        format.Children.FirstOrDefault(node => RecordSid(node.Record) == SerFmtSid) is { } serFmt &&
        RecordData(serFmt.Record) is { Length: >= 2 } data && (data[0] & 0x01) != 0;

    // Only a series drawn without a line (an XY chart of markers only) needs saying: colours are
    // left to the chart's defaults.
    private static XElement? SeriesShapeProperties(ChartNode format, string kind)
    {
        if (kind is not ("scatter" or "line" or "radar"))
            return null;
        var line = format.Children.Select(node => node.Record).OfType<LineFormatRecord>().FirstOrDefault();
        return line is { IsAuto: false, LinePattern: 5 }
            ? new XElement(ChartMl + "spPr", new XElement(DrawingMl + "ln", new XElement(DrawingMl + "noFill")))
            : null;
    }

    // The text of the Text block linked to an object: 1 the chart title, 2 the value axis, 3 the
    // category axis, 7 the series axis. A title linked to a cell is kept as its formula.
    private static ChartNode? TextBlockLinkedTo(ChartNode scope, int objectKind, bool direct = true) =>
        (direct ? scope.Children : scope.Descendants()).FirstOrDefault(node =>
            node.Record is TextRecord &&
            node.Children.Select(child => child.Record).OfType<ObjectLinkRecord>().FirstOrDefault() is { } link &&
            link.AnchorId == objectKind);

    private static XElement? TextLinkedTo(HSSFWorkbook workbook, ChartNode scope, int objectKind, bool direct = true)
    {
        foreach (var node in TextBlockLinkedTo(scope, objectKind, direct) is { } block ? [block] : Array.Empty<ChartNode>())
        {
            var formula = Formula(workbook, node.Children.Select(child => child.Record).OfType<LinkedDataRecord>().FirstOrDefault());
            var text = node.Children.Select(child => child.Record).OfType<SeriesTextRecord>().FirstOrDefault()?.Text;
            if (formula is not null)
            {
                var reference = new XElement(ChartMl + "strRef", new XElement(ChartMl + "f", formula));
                if (!string.IsNullOrEmpty(text))
                {
                    reference.Add(new XElement(ChartMl + "strCache", Val("ptCount", "1"),
                        new XElement(ChartMl + "pt", new XAttribute("idx", "0"), new XElement(ChartMl + "v", text))));
                }
                return new XElement(ChartMl + "tx", reference);
            }
            if (string.IsNullOrEmpty(text))
                return null;
            return new XElement(ChartMl + "tx", new XElement(ChartMl + "rich",
                new XElement(DrawingMl + "bodyPr"),
                new XElement(DrawingMl + "p", new XElement(DrawingMl + "r", new XElement(DrawingMl + "t", text)))));
        }
        return null;
    }

    private static void AddAxes(
        XElement plotArea,
        HSSFWorkbook workbook,
        ChartNode parent,
        int axisGroup,
        bool isScatter,
        IReadOnlyList<(ChartNode Format, int AxisGroup)> groups,
        bool hasCategoryAxes)
    {
        _ = groups;
        _ = hasCategoryAxes;
        var ids = axisGroup == 0 ? (Cat: 1, Val: 2, Ser: 3) : (Cat: 4, Val: 5, Ser: 6);
        var horizontalBars = parent.Descendants().Select(node => node.Record).OfType<BarRecord>().Any(bar => bar.IsHorizontal);
        var valueAxisReversed = parent.Children
            .Where(node => node.Record is AxisRecord { AxisType: 1 })
            .SelectMany(node => node.Children)
            .Select(node => node.Record)
            .OfType<ValueRangeRecord>()
            .Any(range => range.IsValuesInReverse);
        var categoryAxisRange = parent.Children
            .Where(node => node.Record is AxisRecord { AxisType: 0 })
            .SelectMany(node => node.Children)
            .Select(node => node.Record)
            .OfType<CatSerRangeRecord>()
            .FirstOrDefault();
        foreach (var axis in parent.Children.Where(node => node.Record is AxisRecord))
        {
            var type = ((AxisRecord)axis.Record).AxisType;
            var (name, id, crossId, position) = type switch
            {
                0 => (isScatter ? "valAx" : "catAx", ids.Cat, ids.Val, horizontalBars ? "l" : "b"),
                1 => ("valAx", ids.Val, ids.Cat, horizontalBars ? "b" : axisGroup == 0 ? "l" : "r"),
                _ => ("serAx", ids.Ser, ids.Val, "b")
            };
            // The category axis sits where the value axis starts: across when that runs backwards.
            if (type == 0 && (axisGroup != 0 || valueAxisReversed))
                position = horizontalBars ? "r" : "t";

            var scaling = new XElement(ChartMl + "scaling");
            var range = axis.Children.Select(node => node.Record).OfType<ValueRangeRecord>().FirstOrDefault();
            var categoryRange = axis.Children.Select(node => node.Record).OfType<CatSerRangeRecord>().FirstOrDefault();
            if (range is { IsLogarithmicScale: true })
                scaling.Add(Val("logBase", "10"));
            scaling.Add(Val("orientation", range?.IsValuesInReverse == true || categoryRange?.IsReverse == true ? "maxMin" : "minMax"));
            if (range is not null)
            {
                if (!range.IsAutomaticMaximum)
                    scaling.Add(Val("max", Number(range.IsLogarithmicScale ? Math.Pow(10, range.MaximumAxisValue) : range.MaximumAxisValue)));
                if (!range.IsAutomaticMinimum)
                    scaling.Add(Val("min", Number(range.IsLogarithmicScale ? Math.Pow(10, range.MinimumAxisValue) : range.MinimumAxisValue)));
            }

            var element = new XElement(ChartMl + name,
                Val("axId", id.ToString(CultureInfo.InvariantCulture)),
                scaling,
                Val("delete", axisGroup != 0 && type == 0 ? "1" : "0"),
                Val("axPos", position));
            foreach (var (kind, gridline) in new[] { (1, "majorGridlines"), (2, "minorGridlines") })
            {
                if (HasAxisLine(axis, kind))
                    element.Add(new XElement(ChartMl + gridline));
            }
            var titleKind = type switch { 0 => 3, 1 => 2, _ => 7 };
            if (TextLinkedTo(workbook, parent, titleKind) is { } title)
                element.Add(new XElement(ChartMl + "title", title, Val("overlay", "0")));
            // An axis with its own number format has an IFmt record; one without follows its cells.
            var numberFormat = axis.Children.FirstOrDefault(node => RecordSid(node.Record) == IFmtSid) is { } ifmt &&
                               RecordData(ifmt.Record) is { Length: >= 2 } ifmtData
                ? BitConverter.ToInt16(ifmtData, 0)
                : (short?)null;
            // A 100% stacked chart's value axis shows percentages unless it has a format of its own.
            var percentAxis = type == 1 && parent.Descendants().Any(node =>
                node.Record is BarRecord { IsDisplayAsPercentage: true } or AreaRecord { IsDisplayAsPercentage: true } ||
                (RecordSid(node.Record) == LineSid && RecordData(node.Record) is { Length: >= 1 } lineFlags && (lineFlags[0] & 0x02) != 0));
            element.Add(new XElement(ChartMl + "numFmt",
                new XAttribute("formatCode", numberFormat is null ? percentAxis ? "0%" : "General" : AxisNumberFormat(workbook, numberFormat.Value)),
                new XAttribute("sourceLinked", numberFormat is null ? "1" : "0")));
            // Tick marks and where the labels sit (the Tick record: major, minor, label position).
            var tick = axis.Children.FirstOrDefault(node => node.Record is TickRecord) is { } tickNode
                ? RecordData(tickNode.Record)
                : [];
            string TickMark(int value) => value switch { 0 => "none", 1 => "in", 3 => "cross", _ => "out" };
            element.Add(Val("majorTickMark", TickMark(tick.Length > 0 ? tick[0] : 2)),
                Val("minorTickMark", tick.Length > 1 ? TickMark(tick[1]) : "none"),
                Val("tickLblPos", (tick.Length > 2 ? tick[2] : 3) switch { 0 => "none", 1 => "low", 2 => "high", _ => "nextTo" }));
            element.Add(Val("crossAx", crossId.ToString(CultureInfo.InvariantCulture)));
            if (axisGroup != 0 && type == 1)
                element.Add(Val("crosses", "max"));
            if (name == "valAx")
            {
                element.Add(Val("crossBetween", isScatter || categoryAxisRange?.IsBetween == false ? "midCat" : "between"));
                if (range is not null && !range.IsAutomaticMajor)
                    element.Add(Val("majorUnit", Number(range.MajorIncrement)));
                if (range is not null && !range.IsAutomaticMinor)
                    element.Add(Val("minorUnit", Number(range.MinorIncrement)));
            }
            plotArea.Add(element);
        }
    }

    private const short IFmtSid = 0x104E;

    private static string AxisNumberFormat(HSSFWorkbook workbook, short formatIndex)
    {
        var code = workbook.CreateDataFormat().GetFormat(formatIndex);
        return string.IsNullOrEmpty(code) ? "General" : code;
    }

    private static bool HasAxisLine(ChartNode axis, int kind)
    {
        var children = axis.Children;
        for (var index = 0; index < children.Count; index++)
        {
            if (children[index].Record is AxisLineFormatRecord format && format.AxisType == kind)
                return index + 1 < children.Count && children[index + 1].Record is LineFormatRecord line && line.LinePattern != 5;
        }
        return false;
    }

    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
