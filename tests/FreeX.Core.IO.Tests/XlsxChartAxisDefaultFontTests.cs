using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxChartAxisDefaultFontTests
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    [Fact]
    public void ReadAndWrite_InheritsChartSpaceSizeButPreservesExplicitElevenPointAxis()
    {
        var workbook = new Workbook("Chart fonts");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(1));
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            ChartDefaultFontSize = 18,
            XAxisLabelFontSize = 11,
            YAxisLabelFontSize = 18,
            DataRange = GridRange.Parse("A1:B2", sheet.Id)
        };

        sheet.Charts.Add(chart);
        using var source = Save(workbook);
        var xml = ReadChart(source);
        var plot = xml.Descendants(C + "plotArea").Single();
        var x = plot.Elements(C + "catAx").Single();
        var y = plot.Elements(C + "valAx").Single();
        x.Element(C + "txPr")!.Descendants(A + "defRPr").Single().Attribute("sz")!.Value.Should().Be("1100");
        y.Element(C + "txPr")!.Remove(); // No axis override in the source file.

        ReplaceChart(source, xml);
        source.Position = 0;
        var loadedWorkbook = new XlsxFileAdapter().Load(source);
        var loaded = loadedWorkbook.GetSheetAt(0).Charts.Single();
        loaded.ChartDefaultFontSize.Should().Be(18);
        loaded.XAxisLabelFontSize.Should().Be(11);
        loaded.YAxisLabelFontSize.Should().Be(18);
        loaded.XAxisLabelFontSizeOverride.Should().Be(11);
        loaded.YAxisLabelFontSizeOverride.Should().BeNull();
        loaded.ChartDefaultFontSize = 24;
        loaded.XAxisLabelFontSize.Should().Be(11);
        loaded.YAxisLabelFontSize.Should().Be(24);

        using var roundTrip = Save(loadedWorkbook);
        var savedPlot = ReadChart(roundTrip).Descendants(C + "plotArea").Single();
        savedPlot.Elements(C + "catAx").Single().Element(C + "txPr")!
            .Descendants(A + "defRPr").Single().Attribute("sz")!.Value.Should().Be("1100");
        savedPlot.Elements(C + "valAx").Single().Element(C + "txPr").Should().BeNull();
        roundTrip.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(roundTrip).GetSheetAt(0).Charts.Single();
        reloaded.XAxisLabelFontSize.Should().Be(11);
        reloaded.YAxisLabelFontSize.Should().Be(24);
        reloaded.ChartDefaultFontSize = 30;
        reloaded.XAxisLabelFontSize.Should().Be(11);
        reloaded.YAxisLabelFontSize.Should().Be(30);
    }

    [Fact]
    public void NativeAndXlsxRoundTrips_PreserveExplicitSizeEqualToChartDefault()
    {
        var workbook = new Workbook("Chart fonts");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(1));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column,
            ChartDefaultFontSize = 18,
            XAxisLabelFontSize = 18,
            DataRange = GridRange.Parse("A1:B2", sheet.Id)
        });

        using var native = new MemoryStream();
        var adapter = new NativeJsonAdapter();
        adapter.Save(workbook, native);
        native.Position = 0;
        var nativeWorkbook = adapter.Load(native);
        var nativeChart = nativeWorkbook.GetSheetAt(0).Charts.Single();
        nativeChart.XAxisLabelFontSizeOverride.Should().Be(18);
        nativeChart.YAxisLabelFontSizeOverride.Should().BeNull();

        using var xlsx = Save(nativeWorkbook);
        var plot = ReadChart(xlsx).Descendants(C + "plotArea").Single();
        plot.Elements(C + "catAx").Single().Element(C + "txPr")!
            .Descendants(A + "defRPr").Single().Attribute("sz")!.Value.Should().Be("1800");
        plot.Elements(C + "valAx").Single().Element(C + "txPr").Should().BeNull();
        xlsx.Position = 0;
        var chart = new XlsxFileAdapter().Load(xlsx).GetSheetAt(0).Charts.Single();
        chart.ChartDefaultFontSize = 22;
        chart.XAxisLabelFontSize.Should().Be(18);
        chart.YAxisLabelFontSize.Should().Be(22);
    }

    [Theory]
    [InlineData(ChartType.Column, false, true)]
    [InlineData(ChartType.Bar, true, false)]
    [InlineData(ChartType.Radar, false, false)]
    [InlineData(ChartType.Pie, false, false)]
    public void NativeSanitization_ClearsOnlyUnsupportedBoundsAndAxisFormatting(
        ChartType type, bool supportsXBounds, bool supportsYBounds)
    {
        var workbook = new Workbook("Axis bounds");
        var sheet = workbook.AddSheet("Data");
        sheet.Charts.Add(new ChartModel
        {
            Type = type,
            DataRange = GridRange.Parse("A1:B3", sheet.Id),
            ChartDefaultFontSize = 18,
            XAxisMinimum = 1,
            YAxisMinimum = 2,
            XAxisLabelFontSize = 11,
            YAxisLabelFontSize = 12
        });
        var adapter = new NativeJsonAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var chart = adapter.Load(stream).GetSheetAt(0).Charts.Single();
        chart.XAxisMinimum.Should().Be(supportsXBounds ? 1 : (double?)null);
        chart.YAxisMinimum.Should().Be(supportsYBounds ? 2 : (double?)null);
        chart.XAxisLabelFontSizeOverride.Should().Be(type == ChartType.Pie ? null : 11);
        chart.YAxisLabelFontSizeOverride.Should().Be(type == ChartType.Pie ? null : 12);
    }

    [Fact]
    public void MissingChartSpaceSize_LeavesAxisDefaultsUnchanged()
    {
        var xml = XDocument.Parse("""
            <c:chartSpace xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart">
              <c:chart><c:plotArea>
                <c:barChart><c:barDir val="col"/><c:ser><c:idx val="0"/><c:order val="0"/>
                  <c:cat><c:strRef><c:f>Sheet1!$A$2</c:f></c:strRef></c:cat>
                  <c:val><c:numRef><c:f>Sheet1!$B$2</c:f></c:numRef></c:val>
                </c:ser></c:barChart>
                <c:catAx><c:axId val="1"/></c:catAx><c:valAx><c:axId val="2"/></c:valAx>
              </c:plotArea></c:chart>
            </c:chartSpace>
            """);
        XlsxChartPartReader.TryReadSupportedChart(xml, new SheetId(Guid.NewGuid()), out var chart).Should().BeTrue();
        chart.XAxisLabelFontSize.Should().Be(11);
        chart.YAxisLabelFontSize.Should().Be(11);
    }

    private static MemoryStream Save(Workbook workbook)
    {
        var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        return stream;
    }

    private static XDocument ReadChart(MemoryStream stream)
    {
        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        using var entry = archive.GetEntry("xl/charts/chart1.xml")!.Open();
        return XDocument.Load(entry);
    }

    private static void ReplaceChart(MemoryStream stream, XDocument xml)
    {
        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true);
        archive.GetEntry("xl/charts/chart1.xml")!.Delete();
        using var entry = archive.CreateEntry("xl/charts/chart1.xml").Open();
        xml.Save(entry);
    }
}
