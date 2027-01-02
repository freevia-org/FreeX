using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;
using NPOI.POIFS.FileSystem;
using CellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Two kinds of chart that .xls saves used to leave out: a pie of pie or bar of pie whose second
/// plot holds points chosen one by one (a custom split), and a column chart with XY (scatter)
/// series. Both are written as Excel writes them; the record layouts follow .xls files Excel 365
/// saved. The XY series of a column chart also keep their own group in .xlsx saves, and in .xlsx
/// reads without a line group. So do the XY series of a line or area chart.
/// </summary>
public sealed class XyComboAndCustomSplitChartSaveTests
{
    private const ushort BofSid = 0x0809;
    private const ushort EofSid = 0x000A;
    private const ushort BopPopSid = 0x1061;
    private const ushort BopPopCustomSid = 0x1067;
    private const ushort SerToCrtSid = 0x1045;
    private const ushort ChartFormatSid = 0x1014;
    private const ushort ScatterSid = 0x101B;
    private const ushort SeriesListSid = 0x1016;
    private const ushort AxisParentSid = 0x1041;
    private const ushort CatSerRangeSid = 0x1020;
    private const ushort ValueRangeSid = 0x101F;

    [Theory]
    // Excel 365 writes 040002 for 3 points with the third in the second plot, and 070024 for 6
    // points with the second and fifth there: a bit for each point and one more, the first point
    // in the highest bit.
    [InlineData(3, new[] { 2 }, "040002")]
    [InlineData(6, new[] { 1, 4 }, "070024")]
    [InlineData(6, new[] { 3, 4, 5 }, "07000E")]
    public void ACustomSplitPieOfPie_IsWrittenWithItsSecondPlotPoints(int points, int[] second, string expected)
    {
        var workbook = Data(points, valueColumns: 1, out var sheet);
        var chart = Chart(sheet, ChartType.PieOfPie, points, valueColumns: 1);
        chart.OfPieSplitType = ChartOfPieSplitType.Custom;
        chart.OfPieCustomSplitPoints = [.. second];
        sheet.Charts.Add(chart);

        var (bytes, warnings) = Save(workbook);

        warnings.Should().BeEmpty();
        var stream = ChartStreams(Records(bytes)).Should().ContainSingle().Subject;
        // Split type 3, custom.
        BitConverter.ToUInt16(stream.Single(record => record.Sid == BopPopSid).Data, 2).Should().Be(3);
        var custom = stream.Single(record => record.Sid == BopPopCustomSid);
        Convert.ToHexString(custom.Data).Should().Be(expected);
        stream.IndexOf(custom).Should().Be(stream.FindIndex(record => record.Sid == BopPopSid) + 1);
    }

    [Fact]
    public void AColumnChartWithAnXySeriesOnTheSecondaryAxes_IsWrittenWithAnXyGroup()
    {
        var workbook = Data(points: 4, valueColumns: 3, out var sheet);
        var chart = Chart(sheet, ChartType.Column, points: 4, valueColumns: 3);
        chart.ComboScatterSeriesIndexes = [1];
        chart.ShowSecondaryAxis = true;
        chart.SecondaryAxisSeriesIndexes = [1];
        sheet.Charts.Add(chart);

        var (bytes, warnings) = Save(workbook);

        warnings.Should().BeEmpty();
        var stream = ChartStreams(Records(bytes)).Should().ContainSingle().Subject;
        // The column series first, then the XY one, each with its group.
        stream.Where(record => record.Sid == SerToCrtSid).Select(record => BitConverter.ToUInt16(record.Data))
            .Should().Equal(0, 0, 1);
        stream.Where(record => record.Sid == ChartFormatSid).Select(record => BitConverter.ToUInt16(record.Data, 18))
            .Should().Equal(0, 1);
        var scatter = stream.FindIndex(record => record.Sid == ScatterSid);
        scatter.Should().BePositive();
        // The XY group lists its series, zero-based; without the list Excel puts the series after
        // the first XY one in that group too.
        Convert.ToHexString(stream.Single(record => record.Sid == SeriesListSid).Data).Should().Be("01000200");
        // Its axes are both value axes.
        var secondary = stream.FindLastIndex(record => record.Sid == AxisParentSid);
        stream.Skip(secondary).TakeWhile(record => record.Sid != ChartFormatSid)
            .Select(record => record.Sid).Should().NotContain(CatSerRangeSid)
            .And.Subject.Count(sid => sid == ValueRangeSid).Should().Be(2);
    }

    [Fact]
    public void AColumnChartWithXySeries_KeepsThemInAnXyGroupThroughXlsx()
    {
        var workbook = Data(points: 4, valueColumns: 3, out var sheet);
        var chart = Chart(sheet, ChartType.Column, points: 4, valueColumns: 3);
        chart.ComboScatterSeriesIndexes = [1];
        sheet.Charts.Add(chart);

        var xml = XlsxChartXmlWriter.ToChartXml(chart, workbook, sheet);
        XNamespace c = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        var plotArea = xml.Descendants(c + "plotArea").Single();
        plotArea.Elements(c + "barChart").Elements(c + "ser").Should().HaveCount(2);
        var scatterSeries = plotArea.Elements(c + "scatterChart").Elements(c + "ser").Should().ContainSingle().Subject;
        scatterSeries.Element(c + "yVal")!.Descendants(c + "f").Single().Value.Should().Be("Data!$C$2:$C$5");
        scatterSeries.Element(c + "xVal")!.Descendants(c + "f").Single().Value.Should().Be("Data!$A$2:$A$5");

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        var reread = new XlsxFileAdapter().Load(new MemoryStream(saved.ToArray())).Sheets[0].Charts.Single();
        reread.Type.Should().Be(ChartType.Column);
        reread.ComboScatterSeriesIndexes.Should().Equal(1);
    }

    [Theory]
    [InlineData(ChartType.Line, "lineChart", new[] { 0, 2 })]
    [InlineData(ChartType.Area, "areaChart", new[] { 2 })]
    public void ALineOrAreaChartWithXySeries_KeepsThemInAnXyGroupThroughXlsx(ChartType type, string baseGroup, int[] scatter)
    {
        // Before, a line chart with XY series read back as an XY chart of the XY series alone, and
        // an area chart lost its XY series' type.
        var workbook = Data(points: 4, valueColumns: 4, out var sheet);
        var chart = Chart(sheet, type, points: 4, valueColumns: 4);
        chart.ComboScatterSeriesIndexes = [.. scatter];
        sheet.Charts.Add(chart);

        var xml = XlsxChartXmlWriter.ToChartXml(chart, workbook, sheet);
        XNamespace c = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        var plotArea = xml.Descendants(c + "plotArea").Single();
        plotArea.Elements(c + baseGroup).Elements(c + "ser").Should().HaveCount(4 - scatter.Length);
        plotArea.Elements(c + "scatterChart").Elements(c + "ser").Should().HaveCount(scatter.Length);

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        var reread = new XlsxFileAdapter().Load(new MemoryStream(saved.ToArray())).Sheets[0].Charts.Single();
        reread.Type.Should().Be(type);
        reread.ComboScatterSeriesIndexes.Should().Equal(scatter);
        // The whole range, not just the XY series' columns.
        (reread.DataRange!.RowCount, reread.DataRange.ColCount).Should().Be((5u, 5u));
    }

    [Theory]
    [InlineData(ChartType.Line)]
    [InlineData(ChartType.Area)]
    public void ALineOrAreaChartWithAnXySeries_IsWrittenWithAnXyGroup(ChartType type)
    {
        var workbook = Data(points: 4, valueColumns: 3, out var sheet);
        var chart = Chart(sheet, type, points: 4, valueColumns: 3);
        chart.ComboScatterSeriesIndexes = [1];
        sheet.Charts.Add(chart);

        var (bytes, warnings) = Save(workbook);

        warnings.Should().BeEmpty();
        var stream = ChartStreams(Records(bytes)).Should().ContainSingle().Subject;
        stream.Where(record => record.Sid == SerToCrtSid).Select(record => BitConverter.ToUInt16(record.Data))
            .Should().Equal(0, 0, 1);
        stream.Count(record => record.Sid == ScatterSid).Should().Be(1);
    }

    private static Workbook Data(int points, int valueColumns, out Sheet sheet)
    {
        var workbook = new Workbook("Charts");
        sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new Cell { Value = new TextValue("Item") });
        for (var column = 0; column < valueColumns; column++)
            sheet.SetCell(new CellAddress(sheet.Id, 1, (uint)column + 2), new Cell { Value = new TextValue($"S{column + 1}") });
        for (var row = 0; row < points; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)row + 2, 1), new Cell { Value = new TextValue($"P{row + 1}") });
            for (var column = 0; column < valueColumns; column++)
                sheet.SetCell(new CellAddress(sheet.Id, (uint)row + 2, (uint)column + 2),
                    new Cell { Value = new NumberValue(10 * (row + 1) + column) });
        }

        return workbook;
    }

    private static ChartModel Chart(Sheet sheet, ChartType type, int points, int valueColumns) => new()
    {
        Name = "Chart",
        Type = type,
        Title = "Chart",
        DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, (uint)points + 1, (uint)valueColumns + 1)),
        Left = 200,
        Top = 50,
        Width = 400,
        Height = 300,
    };

    private static (byte[] Bytes, IReadOnlyList<string> Warnings) Save(Workbook workbook)
    {
        using var output = new MemoryStream();
        var result = new LegacyXlsFileAdapter().SaveWithWarnings(workbook, output);
        return (output.ToArray(), result.Warnings);
    }

    private sealed record RawRecord(ushort Sid, byte[] Data);

    private static List<RawRecord> Records(byte[] file)
    {
        var fileSystem = new POIFSFileSystem(new MemoryStream(file));
        using var input = fileSystem.CreateDocumentInputStream("Workbook");
        using var buffer = new MemoryStream();
        input.CopyTo(buffer);
        var stream = buffer.ToArray();
        var records = new List<RawRecord>();
        for (var position = 0; position + 4 <= stream.Length;)
        {
            var sid = BitConverter.ToUInt16(stream, position);
            int length = BitConverter.ToUInt16(stream, position + 2);
            records.Add(new RawRecord(sid, stream[(position + 4)..(position + 4 + length)]));
            position += 4 + length;
        }

        return records;
    }

    private static List<List<RawRecord>> ChartStreams(List<RawRecord> records)
    {
        var charts = new List<List<RawRecord>>();
        for (var index = 0; index < records.Count; index++)
        {
            if (records[index].Sid != BofSid || BitConverter.ToUInt16(records[index].Data, 2) != 0x20)
                continue;
            var chart = new List<RawRecord>();
            var depth = 0;
            for (; index < records.Count; index++)
            {
                chart.Add(records[index]);
                if (records[index].Sid == BofSid)
                    depth++;
                else if (records[index].Sid == EofSid && --depth == 0)
                    break;
            }

            charts.Add(chart);
        }

        return charts;
    }
}
