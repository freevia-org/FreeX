using System.Globalization;
using System.Xml.Linq;
using NPOI.HSSF.Model;
using NPOI.HSSF.UserModel;
using NPOI.SS.Formula;
using NPOI.SS.Formula.PTG;

namespace FreeX.Core.IO;

/// <summary>
/// Writes a chart as the BIFF8 chart substream an embedded chart has in an .xls: the records Excel
/// 97-2003 reads, built from the DrawingML the .xlsx writer makes of the chart, so both formats
/// write the same series, titles and axes. Only the records Excel needs to draw the chart are
/// written; Excel lays it out and gives it its automatic formatting, as for a chart it makes. A
/// chart this writer cannot write as Excel would show it (more than two chart groups, a combination
/// with a scatter or 3-D group, a Pie of Pie split by custom points) gives null, and the save names it.
/// </summary>
internal static class LegacyXlsChartWriter
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    private const ushort Bof = 0x0809, Eof = 0x000A, Header = 0x0014, Footer = 0x0015, HCenter = 0x0083,
        VCenter = 0x0084, Units = 0x1001, ChartRecord = 0x1002, Begin = 0x1033, End = 0x1034, Scl = 0x00A0,
        PlotGrowth = 0x1064, Frame = 0x1032, LineFormat = 0x1007, AreaFormat = 0x100A, Series = 0x1003,
        Brai = 0x1051, SeriesText = 0x100D, DataFormat = 0x1006, MarkerFormat = 0x1009, SerToCrt = 0x1045,
        ShtProps = 0x1044, AxesUsed = 0x1046, AxisParent = 0x1041, Pos = 0x104F, Axis = 0x101D,
        CatSerRange = 0x1020, ValueRange = 0x101F, Tick = 0x101E, AxisLineFormat = 0x1021, PlotArea = 0x1035,
        ChartFormat = 0x1014, Bar = 0x1017, Line = 0x1018, Pie = 0x1019, Area = 0x101A, Scatter = 0x101B,
        Radar = 0x103E, RadarArea = 0x1040, Legend = 0x1015, Text = 0x1025, ObjectLink = 0x1027,
        SiIndex = 0x1065, Number = 0x0203, Label = 0x0204, PrintSize = 0x0033, SerFmt = 0x105D, Chart3DBarShape = 0x105F, PieFormat = 0x100B, AxcExt = 0x1062, Dimensions = 0x0200,
        Chart3d = 0x103A, CrtLink = 0x1022, SeriesList = 0x1016, Surface = 0x103F, BopPop = 0x1061, BopPopCustom = 0x1067, CrtLine = 0x101C, DropBar = 0x103D;

    /// <summary>The records of the chart's substream, BOF to EOF, or null when it cannot be written.</summary>
    public static List<(ushort Sid, byte[] Data)>? TryBuild(
        XDocument chartXml, HSSFWorkbook workbook, int hostSheetIndex, double widthPixels, double heightPixels,
        Func<string, string>? toBiffFormula = null)
    {
        try
        {
            return Build(chartXml, workbook, hostSheetIndex, widthPixels, heightPixels, toBiffFormula);
        }
        catch (Exception exception) when (exception is FormulaParseException or ArgumentException or
                                              InvalidOperationException or FormatException or NotSupportedException or
                                              NotImplementedException
                                              // NPOI's link table throws this for a workbook it has no link for.
                                              or NPOI.Util.RuntimeException)
        {
            return null;
        }
    }

    private sealed record PlotGroup(XElement Element, string Kind);

    private sealed record SeriesData(
        Ptg[]? NameFormula, string? NameText, Ptg[]? ValueFormula, IReadOnlyList<object?>? ValueLiteral,
        Ptg[]? CategoryFormula, IReadOnlyList<object?>? CategoryLiteral, bool CategoriesAreText,
        Ptg[]? SizeFormula, IReadOnlyList<object?>? SizeLiteral, int ValueCount, int CategoryCount, int SizeCount,
        bool NoLine, bool NoMarker, bool Smooth);

    private static List<(ushort Sid, byte[] Data)>? Build(
        XDocument chartXml, HSSFWorkbook workbook, int hostSheetIndex, double widthPixels, double heightPixels,
        Func<string, string>? toBiffFormula)
    {
        var chartSpace = chartXml.Root;
        var chart = chartSpace?.Element(C + "chart");
        var plotArea = chart?.Element(C + "plotArea");
        if (chart is null || plotArea is null)
            return null;

        var groups = plotArea.Elements()
            .Where(element => element.Name.Namespace == C && element.Name.LocalName.EndsWith("Chart", StringComparison.Ordinal))
            .Select(element => new PlotGroup(element, element.Name.LocalName))
            .ToList();
        if (groups.Count is 0 or > 2 || groups.Any(group => !IsWritableKind(group.Kind)))
            return null;
        // A combination chart: a 2-D column, bar, line, area or XY (scatter) group with another, on
        // the same axes or on a secondary pair; a volume stock chart is a column group with a stock
        // group.
        if (groups.Count == 2 && groups.Any(group => group.Kind is not ("barChart" or "lineChart" or "areaChart" or "stockChart" or "scatterChart")))
            return null;

        var firstKind = BaseKind(groups[0].Kind);
        var hasAxes = firstKind is not ("pieChart" or "doughnutChart");
        var threeD = groups[0].Kind is "bar3DChart" or "line3DChart" or "pie3DChart" or "area3DChart" or
            "surfaceChart" or "surface3DChart";

        // Each group's axes, by the ids it names; groups on the same axes share an axis parent.
        var axesById = plotArea.Elements()
            .Where(element => element.Name == C + "catAx" || element.Name == C + "valAx" ||
                              element.Name == C + "dateAx" || element.Name == C + "serAx")
            .GroupBy(element => element.Element(C + "axId")?.Attribute("val")?.Value ?? "")
            .ToDictionary(group => group.Key, group => group.First());
        var parents = new List<AxisGroup>();
        foreach (var group in groups)
        {
            var ids = group.Element.Elements(C + "axId").Select(id => id.Attribute("val")?.Value ?? "").ToList();
            var axes = new List<XElement>();
            if (hasAxes)
            {
                foreach (var id in ids)
                {
                    // A 3-D chart without a series axis names it as 0.
                    if (id == "0" && !axesById.ContainsKey(id))
                        continue;
                    if (!axesById.TryGetValue(id, out var axis))
                        return null;
                    axes.Add(axis);
                }
                if (axes.Count(axis => axis.Name != C + "serAx") != 2 || axes.Count(axis => axis.Name == C + "serAx") > 1)
                    return null;
            }
            var key = string.Join(",", ids.Order(StringComparer.Ordinal));
            var parent = parents.FirstOrDefault(item => item.Key == key);
            if (parent is null)
                parents.Add(parent = new AxisGroup(key, axes, []));
            parent.Groups.Add(group);
        }

        // A volume stock chart has its prices on a second pair of axes, as Excel writes it: on the
        // volume's axes Excel would draw the first price series as a column.
        if (parents.Count == 1 && groups.Count == 2 && groups[0].Kind == "barChart" && groups[1].Kind == "stockChart")
        {
            var secondary = parents[0].Axes.Where(axis => axis.Name != C + "serAx").Select(axis => new XElement(axis)).ToList();
            foreach (var axis in secondary)
            {
                if (axis.Name == C + "valAx")
                    axis.Element(C + "axPos")?.SetAttributeValue("val", "r");
                else
                    axis.SetElementValue(C + "delete", null);
            }
            foreach (var axis in secondary.Where(axis => axis.Name != C + "valAx"))
                axis.AddFirst(new XElement(C + "delete", new XAttribute("val", "1")));
            parents[0].Groups.Remove(groups[1]);
            parents.Add(new AxisGroup("stock", secondary, [groups[1]]));
        }

        var series = new List<(SeriesData Data, string Kind, int ChartGroup)>();
        var chartGroupIndex = 0;
        foreach (var group in parents.SelectMany(parent => parent.Groups))
        {
            var kind = BaseKind(group.Kind);
            foreach (var ser in group.Element.Elements(C + "ser").OrderBy(ser => IntValue(ser.Element(C + "order"), 0)))
            {
                if (ReadSeries(ser, kind, workbook, hostSheetIndex, toBiffFormula) is not { } data)
                    return null;
                series.Add((data, kind, chartGroupIndex));
            }
            chartGroupIndex++;
        }

        if (series.Count == 0 || series.Count > 255)
            return null;

        var records = new List<(ushort, byte[])>();
        void Add(ushort sid, byte[] data) => records.Add((sid, data));

        Add(Bof, [0x00, 0x06, 0x20, 0x00, 0x5A, 0x4F, 0xCD, 0x07, 0xC1, 0x00, 0x02, 0x00, 0x06, 0x08, 0x00, 0x00]);
        Add(Header, []);
        Add(Footer, []);
        Add(HCenter, [0, 0]);
        Add(VCenter, [0, 0]);
        Add(PrintSize, [3, 0]);
        Add(Units, [0, 0]);
        Add(ChartRecord, Bytes(w =>
        {
            w.Write(0);
            w.Write(0);
            w.Write(FixedPoint(widthPixels * 0.75));
            w.Write(FixedPoint(heightPixels * 0.75));
        }));
        Add(Begin, []);
        Add(Scl, [1, 0, 1, 0]);
        Add(PlotGrowth, [0, 0, 1, 0, 0, 0, 1, 0]);
        AddFrame(records, border: false, chartArea: true);

        var xyCombination = groups.Count == 2 && groups.Any(group => group.Kind == "scatterChart");
        for (var index = 0; index < series.Count; index++)
            AddSeries(records, series[index].Data, index, series[index].Kind, series[index].ChartGroup, xyCombination);

        var plotVisibleOnly = BoolValue(chart.Element(C + "plotVisOnly"), true);
        var blanks = chart.Element(C + "dispBlanksAs")?.Attribute("val")?.Value switch
        {
            "zero" => (byte)1,
            "span" => (byte)2,
            _ => (byte)0
        };
        Add(ShtProps, [(byte)(0x18 | (plotVisibleOnly ? 0x02 : 0)), 0, blanks, 0]);
        Add(AxesUsed, [(byte)parents.Count, 0]);
        chartGroupIndex = 0;
        for (var parentIndex = 0; parentIndex < parents.Count; parentIndex++)
        {
            var parent = parents[parentIndex];
            // Where the plot sits, in 1/4000 of the chart: a 3-D plot takes more of it, as Excel
            // lays out one it makes.
            var (left, top, width, height) = threeD ? (0x5A, 0x84, 0xC93, 0xE8F) : (0x02C5, 0x0371, 0x0C57, 0x061D);
            Add(AxisParent, Bytes(w =>
            {
                w.Write((ushort)parentIndex);
                w.Write(left);
                w.Write(top);
                w.Write(width);
                w.Write(height);
            }));
            Add(Begin, []);
            Add(Pos, parentIndex != 0 ? [2, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]
                : threeD ? [2, 0, 2, 0, 0x5B, 0, 0, 0, 0x83, 0, 0, 0, 0x94, 0x0C, 0, 0, 0x90, 0x0E, 0, 0]
                : [2, 0, 2, 0, 0x8F, 0x01, 0, 0, 0x9F, 0x02, 0, 0, 0x8D, 0x0D, 0, 0, 0x1E, 0x09, 0, 0]);
            if (hasAxes)
            {
                var planeAxes = parent.Axes.Where(axis => axis.Name != C + "serAx").ToList();
                var categoryAxis = planeAxes.FirstOrDefault(axis => axis.Name != C + "valAx") ?? planeAxes[0];
                var valueAxis = planeAxes.First(axis => axis != categoryAxis);
                // An XY group's axes are both value axes, also for an XY group on the secondary axes
                // of a combination chart.
                if (parent.Groups.All(group => group.Kind is "scatterChart" or "bubbleChart"))
                {
                    // Both are value axes; the one at the bottom (or the first) is X.
                    categoryAxis = planeAxes.FirstOrDefault(axis => axis.Element(C + "axPos")?.Attribute("val")?.Value is "b" or "t") ?? planeAxes[0];
                    valueAxis = planeAxes.First(axis => axis != categoryAxis);
                    AddValueAxis(records, categoryAxis, axisType: 0);
                }
                else
                {
                    AddCategoryAxis(records, categoryAxis, valueAxis, threeD);
                }

                AddValueAxis(records, valueAxis, axisType: 1, threeD);
                if (parent.Axes.FirstOrDefault(axis => axis.Name == C + "serAx") is { } seriesAxis)
                    AddSeriesAxis(records, seriesAxis);
                if (parentIndex == 0)
                {
                    AddText(records, AxisTitle(valueAxis), link: 2, vertical: IsVerticalTitle(valueAxis, firstKind));
                    AddText(records, AxisTitle(categoryAxis), link: 3, vertical: IsVerticalTitle(categoryAxis, firstKind));
                    // A 3-D chart has walls and a floor where a 2-D chart has its plot area.
                    if (!threeD)
                    {
                        Add(PlotArea, []);
                        AddFrame(records, border: true, chartArea: false);
                    }
                }
            }

            foreach (var group in parent.Groups)
            {
                var kind = BaseKind(group.Kind);
                var groupSeries = series.Where(item => item.ChartGroup == chartGroupIndex).ToList();
                var currentGroup = chartGroupIndex;
                Add(ChartFormat, Bytes(w =>
                {
                    w.Write(new byte[16]);
                    var varied = kind is "pieChart" or "doughnutChart" ? BoolValue(group.Element.Element(C + "varyColors"), true)
                        : BoolValue(group.Element.Element(C + "varyColors"), false) && series.Count == 1;
                    w.Write((ushort)(varied ? 1 : 0));
                    w.Write((ushort)currentGroup);
                }));
                Add(Begin, []);
                AddChartGroup(records, group.Element, group.Kind, chart.Element(C + "view3D"),
                    groupSeries.Count > 0 ? groupSeries[0].Data.ValueCount : 0);
                // Excel lists every series of a volume stock chart on its price group; without the
                // list it draws the first price series as a column.
                if (group.Kind == "stockChart" && groups.Count == 2)
                    Add(SeriesList, Bytes(w =>
                    {
                        w.Write((ushort)series.Count);
                        for (var item = 1; item <= series.Count; item++)
                            w.Write((ushort)item);
                    }));
                if (group.Kind == "scatterChart" && groups.Count == 2)
                    Add(SeriesList, Bytes(w =>
                    {
                        var members = series.Select((item, position) => (item, position))
                            .Where(pair => pair.item.ChartGroup == currentGroup).Select(pair => pair.position + 1).ToList();
                        w.Write((ushort)members.Count);
                        foreach (var member in members)
                            w.Write((ushort)(member - 1));
                    }));
                if (chartGroupIndex == 0 && chart.Element(C + "legend") is { } legend)
                    AddLegend(records, legend, widthPixels * 0.75, heightPixels * 0.75);
                AddGroupLines(records, group.Element);
                if (group.Kind == "stockChart")
                    AddStockGroupFormat(records);
                else if (groupSeries.Any(item => item.Data.Smooth))
                    AddSmoothedGroupFormat(records);
                Add(End, []);
                chartGroupIndex++;
            }
            Add(End, []);
        }

        AddText(records, ChartTitle(chart), link: 1, vertical: false);
        // Excel shows a one-series chart's series name as its title unless that title was deleted.
        if (chart.Element(C + "title") is null && BoolValue(chart.Element(C + "autoTitleDeleted"), false) && series.Count == 1)
            AddDeletedTitle(records);
        Add(End, []);
        AddSeriesData(records, series.Select(item => item.Data).ToList());
        Add(Eof, []);
        return records;
    }

    private sealed record AxisGroup(string Key, List<XElement> Axes, List<PlotGroup> Groups);

    private static bool IsWritableKind(string kind) =>
        kind is "barChart" or "bar3DChart" or "lineChart" or "line3DChart" or "pieChart" or "pie3DChart" or
            "doughnutChart" or "areaChart" or "area3DChart" or "scatterChart" or "radarChart" or "bubbleChart" or
            "surfaceChart" or "surface3DChart" or "stockChart" or "ofPieChart";

    // The 2-D kind whose series and chart-group records a 3-D, stock or of-pie group shares.
    private static string BaseKind(string kind) => kind switch
    {
        "bar3DChart" => "barChart",
        "line3DChart" or "stockChart" => "lineChart",
        "pie3DChart" or "ofPieChart" => "pieChart",
        "area3DChart" => "areaChart",
        "surface3DChart" => "surfaceChart",
        _ => kind
    };

    private static SeriesData? ReadSeries(
        XElement ser, string kind, HSSFWorkbook workbook, int hostSheetIndex, Func<string, string>? toBiffFormula)
    {
        // A series in another workbook is written as [1]Data!$A$1:$A$2; toBiffFormula gives NPOI
        // the name it knows that workbook by.
        Ptg[]? Parse(string? formula) =>
            string.IsNullOrWhiteSpace(formula) ? null
                : HSSFFormulaParser.Parse(toBiffFormula?.Invoke(formula) ?? formula, workbook, FormulaType.NamedRange, hostSheetIndex);

        var tx = ser.Element(C + "tx");
        var nameFormula = Parse(tx?.Element(C + "strRef")?.Element(C + "f")?.Value);
        var nameText = nameFormula is null ? tx?.Element(C + "v")?.Value : null;

        var scatter = kind is "scatterChart" or "bubbleChart";
        var values = ser.Element(C + (scatter ? "yVal" : "val"));
        var categories = ser.Element(C + (scatter ? "xVal" : "cat"));
        var sizes = kind == "bubbleChart" ? ser.Element(C + "bubbleSize") : null;
        if (values is null)
            return null;

        var (valueFormula, valueLiteral, valueCount, _) = ReadData(values, Parse);
        if (valueFormula is null && valueLiteral is null)
            return null;
        var (categoryFormula, categoryLiteral, categoryCount, categoriesAreText) = categories is null
            ? (null, null, 0, false)
            : ReadData(categories, Parse);
        var (sizeFormula, sizeLiteral, sizeCount, _) = sizes is null ? (null, null, 0, false) : ReadData(sizes, Parse);
        if (sizes is not null && sizeFormula is null && sizeLiteral is null)
            return null;

        var noLine = ser.Element(C + "spPr")?.Element(A + "ln")?.Element(A + "noFill") is not null &&
                     kind is "lineChart" or "scatterChart" or "radarChart";
        var noMarker = ser.Element(C + "marker")?.Element(C + "symbol")?.Attribute("val")?.Value == "none" &&
                       kind is "lineChart" or "scatterChart" or "radarChart";
        var smooth = BoolValue(ser.Element(C + "smooth"), false) && kind is "lineChart" or "scatterChart";
        return new SeriesData(nameFormula, nameText, valueFormula, valueLiteral, categoryFormula, categoryLiteral,
            categoriesAreText, sizeFormula, sizeLiteral, valueCount, categoryCount, sizeCount, noLine, noMarker, smooth);
    }

    private static (Ptg[]? Formula, IReadOnlyList<object?>? Literal, int Count, bool IsText) ReadData(
        XElement container, Func<string?, Ptg[]?> parse)
    {
        var reference = container.Elements().FirstOrDefault(element => element.Name == C + "numRef" ||
                                                                       element.Name == C + "strRef" ||
                                                                       element.Name == C + "multiLvlStrRef");
        if (reference is not null)
        {
            var formula = parse(reference.Element(C + "f")?.Value);
            if (formula is null)
                return (null, null, 0, false);
            var cache = reference.Elements().FirstOrDefault(element => element.Name.LocalName.EndsWith("Cache", StringComparison.Ordinal));
            var count = IntValue(cache?.Element(C + "ptCount"), CountCells(formula));
            return (formula, null, count, reference.Name != C + "numRef");
        }

        var literal = container.Elements().FirstOrDefault(element => element.Name == C + "numLit" || element.Name == C + "strLit");
        if (literal is null)
            return (null, null, 0, false);
        var isText = literal.Name == C + "strLit";
        var pointCount = IntValue(literal.Element(C + "ptCount"), 0);
        var points = new object?[pointCount];
        foreach (var point in literal.Elements(C + "pt"))
        {
            var index = IntValue(point.Attribute("idx"), -1);
            if (index < 0 || index >= pointCount)
                continue;
            var text = point.Element(C + "v")?.Value;
            points[index] = isText
                ? text
                : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;
        }
        return (null, points, pointCount, isText);
    }

    private static int CountCells(Ptg[] formula) =>
        formula.Sum(ptg => ptg switch
        {
            AreaPtgBase area => (area.LastRow - area.FirstRow + 1) * (area.LastColumn - area.FirstColumn + 1),
            RefPtgBase => 1,
            _ => 0
        });

    private static void AddSeries(
        List<(ushort Sid, byte[] Data)> records, SeriesData series, int index, string kind, int chartGroup, bool xyCombination)
    {
        var scatter = kind is "scatterChart" or "bubbleChart";
        records.Add((Series, Bytes(w =>
        {
            w.Write((ushort)(scatter || !series.CategoriesAreText ? 1 : 3));
            w.Write((ushort)1);
            w.Write((ushort)Math.Min(series.CategoryCount, ushort.MaxValue));
            w.Write((ushort)Math.Min(series.ValueCount, ushort.MaxValue));
            w.Write((ushort)1);
            w.Write((ushort)Math.Min(series.SizeCount, ushort.MaxValue));
        })));
        records.Add((Begin, []));
        records.Add((Brai, BraiData(0, series.NameFormula)));
        if (series.NameFormula is null && !string.IsNullOrEmpty(series.NameText))
            records.Add((SeriesText, SeriesTextData(series.NameText)));
        records.Add((Brai, BraiData(1, series.ValueFormula)));
        records.Add((Brai, BraiData(2, series.CategoryFormula)));
        records.Add((Brai, BraiData(3, series.SizeFormula)));
        if (series.NoLine || series.NoMarker || series.Smooth)
        {
            records.Add((DataFormat, Bytes(w =>
            {
                w.Write((ushort)0xFFFF);
                w.Write((ushort)index);
                w.Write((ushort)index);
                w.Write((ushort)0);
            })));
            records.Add((Begin, []));
            records.Add((LineFormat, series.NoLine
                ? [0, 0, 0, 0, 5, 0, 0xFF, 0xFF, 0x08, 0x00, 0x4D, 0x00]
                : [0, 0, 0, 0, 0, 0, 0, 0, 0x09, 0x00, 0x4D, 0x00]));
            records.Add((AreaFormat, [0xFF, 0xFF, 0xFF, 0, 0, 0, 0, 0, 1, 0, 1, 0, 0x4E, 0x00, 0x4D, 0x00]));
            if (series.Smooth)
                records.Add((SerFmt, [1, 0]));
            records.Add((MarkerFormat, series.NoMarker
                ? [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x4D, 0x00, 0x4D, 0x00, 0x3C, 0, 0, 0]
                : [0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 1, 0, 0x4D, 0x00, 0x4D, 0x00, 0x3C, 0, 0, 0]));
            records.Add((End, []));
        }

        records.Add((SerToCrt, BitConverter.GetBytes((ushort)chartGroup)));
        records.Add((End, []));
    }

    // BRAI: the series' name (0), values (1), categories (2) or bubble sizes (3), as a reference,
    // or as text or values the substream holds (no formula).
    private static byte[] BraiData(byte id, Ptg[]? formula)
    {
        var size = formula is null ? 0 : Ptg.GetEncodedSize(formula);
        var data = new byte[8 + size];
        data[0] = id;
        data[1] = (byte)(formula is null ? 1 : 2);
        BitConverter.TryWriteBytes(data.AsSpan(6, 2), (ushort)size);
        if (formula is not null)
            Ptg.SerializePtgs(formula, data, 8);
        return data;
    }

    private static byte[] SeriesTextData(string text)
    {
        text = text.Length > 255 ? text[..255] : text;
        return Bytes(w =>
        {
            w.Write((ushort)0);
            w.Write((byte)text.Length);
            w.Write((byte)1);
            foreach (var character in text)
                w.Write((ushort)character);
        });
    }

    private static void AddFrame(List<(ushort Sid, byte[] Data)> records, bool border, bool chartArea)
    {
        records.Add((Frame, [0, 0, (byte)(chartArea ? 2 : 3), 0]));
        records.Add((Begin, []));
        records.Add((LineFormat, border || chartArea
            ? [0x80, 0x80, 0x80, 0, 0, 0, 0, 0, 0x09, 0x00, 0x17, 0x00]
            : [0, 0, 0, 0, 5, 0, 0xFF, 0xFF, 0x08, 0x00, 0x4D, 0x00]));
        records.Add((AreaFormat, chartArea
            ? [0xFF, 0xFF, 0xFF, 0, 0, 0, 0, 0, 1, 0, 1, 0, 0x09, 0x00, 0x4D, 0x00]
            : [0xFF, 0xFF, 0xFF, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x4E, 0x00, 0x4D, 0x00]));
        records.Add((End, []));
    }

    private static void AddCategoryAxis(List<(ushort Sid, byte[] Data)> records, XElement axis, XElement valueAxis, bool threeD = false)
    {
        records.Add((Axis, new byte[18]));
        records.Add((Begin, []));
        var between = valueAxis.Element(C + "crossBetween")?.Attribute("val")?.Value != "midCat";
        var reversed = axis.Element(C + "scaling")?.Element(C + "orientation")?.Attribute("val")?.Value == "maxMin";
        records.Add((CatSerRange, Bytes(w =>
        {
            w.Write((ushort)1);
            w.Write((ushort)1);
            w.Write((ushort)1);
            w.Write((ushort)((between ? 1 : 0) | (reversed ? 4 : 0)));
        })));
        records.Add((AxcExt, [0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0xEF, 0]));
        records.Add((Tick, TickData(axis)));
        AddAxisLines(records, axis);
        if (threeD)
            AddWall(records, border: false);
        records.Add((End, []));
    }

    private static void AddValueAxis(List<(ushort Sid, byte[] Data)> records, XElement axis, ushort axisType, bool threeD = false)
    {
        records.Add((Axis, Bytes(w =>
        {
            w.Write(axisType);
            w.Write(new byte[16]);
        })));
        records.Add((Begin, []));
        var scaling = axis.Element(C + "scaling");
        var min = DoubleValue(scaling?.Element(C + "min"));
        var max = DoubleValue(scaling?.Element(C + "max"));
        var major = DoubleValue(axis.Element(C + "majorUnit"));
        var minor = DoubleValue(axis.Element(C + "minorUnit"));
        var log = scaling?.Element(C + "logBase") is not null;
        // A logarithmic axis keeps its bounds and unit as powers of ten.
        if (log)
        {
            min = min is > 0 ? Math.Log10(min.Value) : null;
            max = max is > 0 ? Math.Log10(max.Value) : null;
            major = major is > 0 ? Math.Log10(major.Value) : null;
            minor = minor is > 0 ? Math.Log10(minor.Value) : null;
        }
        var reversed = scaling?.Element(C + "orientation")?.Attribute("val")?.Value == "maxMin";
        records.Add((ValueRange, Bytes(w =>
        {
            w.Write(min ?? 0);
            w.Write(max ?? 0);
            w.Write(major ?? 0);
            w.Write(minor ?? 0);
            w.Write(0d);
            var flags = (min is null ? 0x01 : 0) | (max is null ? 0x02 : 0) | (major is null ? 0x04 : 0) |
                        (minor is null ? 0x08 : 0) | 0x10 | (log ? 0x20 : 0) | (reversed ? 0x40 : 0) | 0x100;
            w.Write((ushort)flags);
        })));
        records.Add((Tick, TickData(axis)));
        AddAxisLines(records, axis);
        if (threeD)
            AddWall(records, border: true);
        records.Add((End, []));
    }

    private static void AddAxisLines(List<(ushort Sid, byte[] Data)> records, XElement axis)
    {
        records.Add((AxisLineFormat, [0, 0]));
        records.Add((LineFormat, [0x80, 0x80, 0x80, 0, 0, 0, 0, 0, 0x09, 0x00, 0x17, 0x00]));
        if (axis.Element(C + "majorGridlines") is not null)
        {
            records.Add((AxisLineFormat, [1, 0]));
            records.Add((LineFormat, [0x80, 0x80, 0x80, 0, 0, 0, 0, 0, 0x09, 0x00, 0x17, 0x00]));
        }
        if (axis.Element(C + "minorGridlines") is not null)
        {
            records.Add((AxisLineFormat, [2, 0]));
            records.Add((LineFormat, [0xC0, 0xC0, 0xC0, 0, 0, 0, 0, 0, 0x09, 0x00, 0x16, 0x00]));
        }
    }

    private static byte[] TickData(XElement axis)
    {
        static byte Mark(string? value) => value switch
        {
            "none" => 0,
            "in" => 1,
            "cross" => 3,
            _ => 2
        };

        var deleted = BoolValue(axis.Element(C + "delete"), false);
        var labels = axis.Element(C + "tickLblPos")?.Attribute("val")?.Value switch
        {
            "none" => (byte)0,
            "low" => (byte)1,
            "high" => (byte)2,
            _ => (byte)3
        };
        return Bytes(w =>
        {
            w.Write(deleted ? (byte)0 : Mark(axis.Element(C + "majorTickMark")?.Attribute("val")?.Value));
            w.Write(deleted ? (byte)0 : axis.Element(C + "minorTickMark")?.Attribute("val")?.Value is { } minor ? Mark(minor) : (byte)0);
            w.Write(deleted ? (byte)0 : labels);
            w.Write((byte)1);
            w.Write(0);
            w.Write(new byte[16]);
            w.Write((ushort)0x0023);
            w.Write((ushort)0x0008);
            w.Write((ushort)0);
        });
    }

    private static void AddChartGroup(
        List<(ushort Sid, byte[] Data)> records, XElement group, string groupKind, XElement? view3D, int pointCount)
    {
        var kind = BaseKind(groupKind);
        var grouping = group.Element(C + "grouping")?.Attribute("val")?.Value;
        var stacked = grouping is "stacked" or "percentStacked";
        var percent = grouping == "percentStacked";
        switch (kind)
        {
            case "barChart":
            {
                var horizontal = group.Element(C + "barDir")?.Attribute("val")?.Value == "bar";
                var gap = IntValue(group.Element(C + "gapWidth"), 150);
                var overlap = IntValue(group.Element(C + "overlap"), stacked ? 100 : 0);
                records.Add((Bar, Bytes(w =>
                {
                    w.Write((short)-overlap);
                    w.Write((ushort)gap);
                    w.Write((ushort)((horizontal ? 1 : 0) | (stacked ? 2 : 0) | (percent ? 4 : 0)));
                })));
                break;
            }
            case "lineChart":
                records.Add((Line, [(byte)((stacked ? 1 : 0) | (percent ? 2 : 0)), 0]));
                break;
            case "areaChart":
                records.Add((Area, [(byte)((stacked ? 1 : 0) | (percent ? 2 : 0)), 0]));
                break;
            case "pieChart":
            case "doughnutChart":
            {
                var start = IntValue(group.Element(C + "firstSliceAng"), 0);
                var hole = kind == "doughnutChart" ? IntValue(group.Element(C + "holeSize"), 50) : 0;
                records.Add((Pie, Bytes(w =>
                {
                    w.Write((ushort)start);
                    w.Write((ushort)hole);
                    w.Write((ushort)0);
                })));
                break;
            }
            case "scatterChart":
            case "bubbleChart":
            {
                var bubble = kind == "bubbleChart";
                var scale = IntValue(group.Element(C + "bubbleScale"), 100);
                var sizeIsWidth = group.Element(C + "sizeRepresents")?.Attribute("val")?.Value == "w";
                var negative = BoolValue(group.Element(C + "showNegBubbles"), false);
                records.Add((Scatter, Bytes(w =>
                {
                    w.Write((ushort)(bubble ? scale : 100));
                    w.Write((ushort)(sizeIsWidth ? 2 : 1));
                    w.Write((ushort)((bubble ? 1 : 0) | (negative ? 2 : 0)));
                })));
                break;
            }
            case "radarChart":
            {
                var filled = group.Element(C + "radarStyle")?.Attribute("val")?.Value == "filled";
                records.Add((filled ? RadarArea : Radar, [1, 0, 0, 0]));
                break;
            }
            case "surfaceChart":
            {
                var wireframe = BoolValue(group.Element(C + "wireframe"), false);
                // Filled and shaded, as Excel writes a surface it makes; a wireframe is neither.
                records.Add((Surface, [(byte)(wireframe ? 0 : 3), 0]));
                break;
            }
        }

        if (groupKind == "ofPieChart")
        {
            records.Add((BopPop, OfPieData(group)));
            if (group.Element(C + "splitType")?.Attribute("val")?.Value == "cust")
                records.Add((BopPopCustom, OfPieCustomSplit(group, pointCount)));
        }
        if (groupKind is "bar3DChart" or "line3DChart" or "pie3DChart" or "area3DChart" or "surfaceChart" or "surface3DChart")
            records.Add((Chart3d, Chart3dData(group, groupKind, view3D)));
    }

    // CHART3D: the view of a 3-D chart, from the chart's view3D and the group's gap depth.
    private static byte[] Chart3dData(XElement group, string groupKind, XElement? view3D)
    {
        var pie = groupKind == "pie3DChart";
        var contour = groupKind == "surfaceChart";
        var rotation = IntValue(view3D?.Element(C + "rotY"), contour ? 0 : pie ? 0 : 20);
        var elevation = IntValue(view3D?.Element(C + "rotX"), contour ? 90 : 15);
        var perspective = IntValue(view3D?.Element(C + "perspective"), contour ? 0 : 30);
        var depth = IntValue(view3D?.Element(C + "depthPercent"), 100);
        var height = view3D?.Element(C + "hPercent") is { } heightElement ? IntValue(heightElement, 100) : (int?)null;
        var rightAngles = BoolValue(view3D?.Element(C + "rAngAx"), contour);
        var clustered = groupKind == "bar3DChart" &&
                        group.Element(C + "grouping")?.Attribute("val")?.Value is not "standard";
        var gap = IntValue(group.Element(C + "gapDepth"), 150);
        var flags = pie ? 0
            : (rightAngles ? 0 : 0x01) | (clustered ? 0x02 : 0) | (height is null ? 0x04 : 0) | 0x10;
        return Bytes(w =>
        {
            w.Write((short)rotation);
            w.Write((short)elevation);
            w.Write((short)Math.Clamp(perspective, 0, 100));
            w.Write((short)Math.Clamp(height ?? 100, 5, 500));
            w.Write((short)Math.Clamp(depth, 1, 2000));
            w.Write((short)Math.Clamp(gap, 0, 500));
            w.Write((ushort)flags);
        });
    }

    // BOPPOP: a Pie of Pie or Bar of Pie, and how its points are split into the second plot.
    private static byte[] OfPieData(XElement group)
    {
        var bar = group.Element(C + "ofPieType")?.Attribute("val")?.Value == "bar";
        var splitType = group.Element(C + "splitType")?.Attribute("val")?.Value;
        var splitValue = DoubleValue(group.Element(C + "splitPos")) ?? 0;
        var split = splitType switch
        {
            "val" => (ushort)1,
            "percent" => (ushort)2,
            "cust" => (ushort)3,
            _ => (ushort)0
        };
        return Bytes(w =>
        {
            w.Write((byte)(bar ? 2 : 1));
            w.Write((byte)(splitType is null or "auto" ? 1 : 0));
            w.Write(split);
            w.Write((short)(split == 0 && splitType == "pos" ? Math.Clamp((int)splitValue, 0, 32000) : 0));
            w.Write((short)(split == 2 ? Math.Clamp((int)splitValue, 0, 100) : 0));
            w.Write((short)Math.Clamp(IntValue(group.Element(C + "secondPieSize"), 75), 5, 200));
            w.Write((short)Math.Clamp(IntValue(group.Element(C + "gapWidth"), 150), 0, 500));
            w.Write(split == 1 ? splitValue : 0d);
            w.Write((ushort)0);
        });
    }

    // BOPPOPCUSTOM: the points a custom split puts in the second plot. As Excel writes it, the
    // field has a bit for each point and one more, with the first point in its highest bit, and
    // is stored high byte first.
    private static byte[] OfPieCustomSplit(XElement group, int pointCount)
    {
        var second = group.Element(C + "custSplit")?.Elements(C + "secondPiePt")
            .Select(point => IntValue(point, -1))
            .Where(index => index >= 0 && index < pointCount)
            .ToHashSet() ?? [];
        var bits = Math.Clamp(pointCount + 1, 1, 32000);
        var field = new byte[(bits + 7) / 8];
        foreach (var index in second)
        {
            var bit = bits - 1 - index;
            field[field.Length - 1 - bit / 8] |= (byte)(1 << (bit % 8));
        }
        return Bytes(w =>
        {
            w.Write((ushort)bits);
            w.Write(field);
        });
    }

    // DROPBAR pairs for up/down bars, then CRTLINE for drop lines (0), high-low lines (1) and
    // series lines (2), in the order a chart group holds them.
    private static void AddGroupLines(List<(ushort Sid, byte[] Data)> records, XElement group)
    {
        if (group.Element(C + "upDownBars") is { } upDown)
        {
            var gap = (ushort)Math.Clamp(IntValue(upDown.Element(C + "gapWidth"), 150), 0, 500);
            foreach (var up in new[] { true, false })
            {
                records.Add((DropBar, BitConverter.GetBytes(gap)));
                records.Add((Begin, []));
                records.Add((LineFormat, [0, 0, 0, 0, 0, 0, 0, 0, 0x09, 0x00, 0x08, 0x00]));
                records.Add((AreaFormat, up
                    ? [0xFF, 0xFF, 0xFF, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0x09, 0x00, 0x08, 0x00]
                    : [0, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0, 1, 0, 0, 0, 0x08, 0x00, 0x09, 0x00]));
                records.Add((End, []));
            }
        }
        foreach (var (name, id) in new[] { ("dropLines", (byte)0), ("hiLowLines", (byte)1), ("serLines", (byte)2) })
        {
            if (group.Element(C + name) is null)
                continue;
            records.Add((CrtLine, [id, 0]));
            records.Add((LineFormat, [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x08, 0x00]));
        }
        // A line group is a stock chart in BIFF only with high-low lines or up/down bars, so a
        // stock chart without either gets high-low lines that are not drawn.
        if (group.Name == C + "stockChart" && group.Element(C + "hiLowLines") is null && group.Element(C + "upDownBars") is null)
        {
            records.Add((CrtLine, [1, 0]));
            records.Add((LineFormat, [0, 0, 0, 0, 5, 0, 0xFF, 0xFF, 0x08, 0x00, 0x4D, 0x00]));
        }
    }

    // A stock chart's default series format, as Excel writes it: no lines and no markers, which
    // with the high-low lines is what makes Excel read the line group as a stock chart.
    private static void AddStockGroupFormat(List<(ushort Sid, byte[] Data)> records)
    {
        records.Add((DataFormat, [0, 0, 0, 0, 0xFD, 0xFF, 0, 0]));
        records.Add((Begin, []));
        records.Add((Chart3DBarShape, [0, 0]));
        records.Add((LineFormat, [0, 0, 0, 0, 5, 0, 0xFF, 0xFF, 0x08, 0x00, 0x4D, 0x00]));
        records.Add((AreaFormat, [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0x4D, 0x00, 0x4D, 0x00]));
        records.Add((PieFormat, [0, 0]));
        records.Add((MarkerFormat, [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x4D, 0x00, 0x4D, 0x00, 0x3C, 0, 0, 0]));
        records.Add((End, []));
    }

    // The floor (on the category axis) or the walls (on the value axis) of a 3-D chart, white as
    // Excel makes them; without them Excel draws them black.
    private static void AddWall(List<(ushort Sid, byte[] Data)> records, bool border)
    {
        records.Add((AxisLineFormat, [3, 0]));
        records.Add((LineFormat, border
            ? [0x80, 0x80, 0x80, 0, 0, 0, 0, 0, 0, 0, 0x17, 0x00]
            : [0, 0, 0, 0, 5, 0, 0xFF, 0xFF, 0x08, 0x00, 0x4D, 0x00]));
        records.Add((AreaFormat, [0xFF, 0xFF, 0xFF, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x4E, 0x00, 0x4D, 0x00]));
    }

    // The series (depth) axis of a 3-D chart.
    private static void AddSeriesAxis(List<(ushort Sid, byte[] Data)> records, XElement axis)
    {
        records.Add((Axis, Bytes(w =>
        {
            w.Write((ushort)2);
            w.Write(new byte[16]);
        })));
        records.Add((Begin, []));
        records.Add((CatSerRange, [0, 0, 2, 0, 1, 0, 0, 0]));
        records.Add((Tick, TickData(axis)));
        AddAxisLines(records, axis);
        records.Add((End, []));
    }

    private static void AddLegend(List<(ushort Sid, byte[] Data)> records, XElement legend, double widthPt, double heightPt)
    {
        var position = legend.Element(C + "legendPos")?.Attribute("val")?.Value ?? "r";
        var (type, vertical) = position switch
        {
            "b" => ((byte)0, false),
            "tr" => ((byte)1, true),
            "t" => ((byte)2, false),
            "l" => ((byte)4, true),
            _ => ((byte)3, true)
        };
        // Where Excel puts a docked legend, in 1/4000 of the chart's width and height.
        var (x, y, dx, dy) = type switch
        {
            0 => (1039, 3513, 1913, 417),
            1 => (3291, 46, 660, 1252),
            2 => (1039, 46, 1913, 417),
            4 => (33, 1357, 660, 1252),
            _ => (3291, 1357, 660, 1252)
        };
        var widthPoints = (int)Math.Round(dx * widthPt / 4000);
        var heightPoints = (int)Math.Round(dy * heightPt / 4000);
        records.Add((Legend, Bytes(w =>
        {
            w.Write(x);
            w.Write(y);
            w.Write(dx);
            w.Write(dy);
            // As Excel 2007 and later write it: placed by the layout record below, not docked here.
            w.Write((byte)7);
            w.Write((byte)1);
            w.Write((ushort)(0x02 | (vertical ? 0x10 : 0)));
        })));
        records.Add((Begin, []));
        records.Add((Pos, Bytes(w =>
        {
            w.Write((ushort)5);
            w.Write((ushort)1);
            w.Write(x);
            w.Write(y);
            w.Write(widthPoints);
            w.Write(heightPoints);
        })));
        // The legend's text: automatic, from the series.
        records.Add((Text, [2, 2, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            0xB1, 0x00, 0x08, 0x00, 0x00, 0x00, 0x00, 0x00]));
        records.Add((Begin, []));
        records.Add((Pos, [2, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]));
        records.Add((Brai, BraiData(0, null)));
        records.Add((End, []));
        records.Add((End, []));
    }

    private sealed record TitleText(string? Text, Ptg[]? Formula);

    private static TitleText? ChartTitle(XElement chart)
    {
        if (chart.Element(C + "title") is not { } title)
            return null;
        return TitleOf(title);
    }

    private static TitleText? AxisTitle(XElement axis) =>
        axis.Element(C + "title") is { } title && !BoolValue(axis.Element(C + "delete"), false) ? TitleOf(title) : null;

    private static TitleText? TitleOf(XElement title)
    {
        var tx = title.Element(C + "tx");
        if (tx?.Element(C + "rich") is { } rich)
        {
            var paragraphs = rich.Elements(A + "p")
                .Select(paragraph => string.Concat(paragraph.Descendants(A + "t").Select(text => text.Value)));
            var text = string.Join("\n", paragraphs);
            return text.Length == 0 ? null : new TitleText(text, null);
        }

        // A title linked to a cell keeps its text here; the link itself is not written yet.
        if (tx?.Element(C + "strRef") is { } reference)
        {
            var cached = reference.Element(C + "strCache")?.Elements(C + "pt").FirstOrDefault()?.Element(C + "v")?.Value;
            return string.IsNullOrEmpty(cached) ? null : new TitleText(cached, null);
        }

        return null;
    }

    private static bool IsVerticalTitle(XElement axis, string kind) =>
        axis.Element(C + "axPos")?.Attribute("val")?.Value is "l" or "r";

    // TEXT for a title: the chart's (link 1), the value axis' (2) or the category axis' (3).
    private static void AddText(List<(ushort Sid, byte[] Data)> records, TitleText? title, ushort link, bool vertical)
    {
        if (title?.Text is not { Length: > 0 } text)
            return;
        records.Add((Text, Bytes(w =>
        {
            w.Write((byte)2);
            w.Write((byte)2);
            w.Write((ushort)1);
            w.Write(0);
            w.Write(0x07FD);
            w.Write(0x0C3A);
            w.Write(0x01E7);
            w.Write(0x01A1);
            w.Write((ushort)(vertical ? 0x0200 : 0));
            w.Write((ushort)0x0008);
            w.Write((ushort)0x000A);
            w.Write((ushort)(vertical ? 90 : 0));
        })));
        records.Add((Begin, []));
        records.Add((Pos, [2, 0, 2, 0, 0xC7, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0, 0x3B, 0, 0, 0, 0x24, 0, 0, 0]));
        records.Add((Brai, BraiData(0, null)));
        records.Add((SeriesText, SeriesTextData(text)));
        records.Add((ObjectLink, Bytes(w =>
        {
            w.Write(link);
            w.Write((ushort)0);
            w.Write((ushort)0);
        })));
        records.Add((End, []));
    }

    // Excel draws a scatter or line group's lines smoothed from the group's own series format.
    private static void AddSmoothedGroupFormat(List<(ushort Sid, byte[] Data)> records)
    {
        records.Add((DataFormat, [0, 0, 0xFD, 0xFF, 0, 0, 0, 0]));
        records.Add((Begin, []));
        records.Add((Chart3DBarShape, [0, 0]));
        records.Add((LineFormat, [0, 0, 0, 0, 5, 0, 0xFF, 0xFF, 0x09, 0x00, 0x4D, 0x00]));
        records.Add((AreaFormat, [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0x4D, 0x00, 0x4D, 0x00]));
        records.Add((PieFormat, [0, 0]));
        records.Add((SerFmt, [1, 0]));
        records.Add((MarkerFormat, [0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 1, 0, 0x4D, 0x00, 0x4D, 0x00, 0x64, 0, 0, 0]));
        records.Add((End, []));
    }

    private static void AddDeletedTitle(List<(ushort Sid, byte[] Data)> records)
    {
        records.Add((Text, [2, 2, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            0x70, 0x00, 0x08, 0x00, 0x0A, 0x00, 0x00, 0x00]));
        records.Add((Begin, []));
        records.Add((Pos, [2, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]));
        records.Add((Brai, BraiData(0, null)));
        records.Add((ObjectLink, [1, 0, 0, 0, 0, 0]));
        records.Add((End, []));
    }

    // The substream ends with the series' data: DIMENSIONS, then an SIINDEX for each kind of data
    // (categories 2, values 1, bubble sizes 3), each followed by the values typed into the chart, one
    // NUMBER or LABEL a point, its row the point and its column the series. Values from cells are
    // not held: Excel reads them from the cells.
    private static void AddSeriesData(List<(ushort Sid, byte[] Data)> records, List<SeriesData> series)
    {
        var points = series.Max(data => Math.Max(data.ValueCount, Math.Max(data.CategoryCount, data.SizeCount)));
        records.Add((Dimensions, Bytes(w =>
        {
            w.Write(0);
            w.Write(points);
            w.Write((ushort)0);
            w.Write((ushort)series.Count);
            w.Write((ushort)0);
        })));

        void AddIndex(ushort kind, Func<SeriesData, IReadOnlyList<object?>?> select)
        {
            records.Add((SiIndex, BitConverter.GetBytes(kind)));
            for (var column = 0; column < series.Count; column++)
            {
                if (select(series[column]) is not { } points)
                    continue;
                for (var row = 0; row < points.Count; row++)
                {
                    switch (points[row])
                    {
                        case double number:
                            records.Add((Number, Bytes(w =>
                            {
                                w.Write((ushort)row);
                                w.Write((ushort)column);
                                w.Write((ushort)0);
                                w.Write(number);
                            })));
                            break;
                        case string text:
                            var clipped = text.Length > 255 ? text[..255] : text;
                            records.Add((Label, Bytes(w =>
                            {
                                w.Write((ushort)row);
                                w.Write((ushort)column);
                                w.Write((ushort)0);
                                w.Write((ushort)clipped.Length);
                                w.Write((byte)1);
                                foreach (var character in clipped)
                                    w.Write((ushort)character);
                            })));
                            break;
                    }
                }
            }
        }

        AddIndex(2, data => data.CategoryLiteral);
        AddIndex(1, data => data.ValueLiteral);
        AddIndex(3, data => data.SizeLiteral);
    }

    private static int FixedPoint(double points) =>
        (int)Math.Round(Math.Clamp(points, 0, short.MaxValue) * 65536);

    private static byte[] Bytes(Action<BinaryWriter> write)
    {
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(buffer))
            write(writer);
        return buffer.ToArray();
    }

    private static int IntValue(XElement? element, int fallback) =>
        IntValue(element?.Attribute("val"), fallback);

    private static int IntValue(XAttribute? attribute, int fallback) =>
        attribute is not null && int.TryParse(attribute.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;

    private static double? DoubleValue(XElement? element) =>
        element?.Attribute("val")?.Value is { } text &&
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    private static bool BoolValue(XElement? element, bool fallback) =>
        element?.Attribute("val")?.Value switch
        {
            null => element is null ? fallback : true,
            "1" or "true" => true,
            _ => false
        };
}
