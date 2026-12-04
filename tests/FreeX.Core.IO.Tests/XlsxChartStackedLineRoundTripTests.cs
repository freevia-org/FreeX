using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Stacked Line and 100% Stacked Line charts (and their 3-D Line counterparts) must keep their
/// <c>c:lineChart/c:grouping</c> through load and save. Before <see cref="ChartModel.LineGrouping"/>
/// existed the reader ignored the grouping and the writer hardcoded <c>grouping="standard"</c>, so
/// opening and saving an Excel workbook silently turned every stacked line chart into a plain one.
/// </summary>
public sealed class XlsxChartStackedLineRoundTripTests
{
    private static readonly XNamespace ChartNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    [Theory]
    [InlineData(ChartType.Line, ChartLineGrouping.Standard, "lineChart", "standard")]
    [InlineData(ChartType.Line, ChartLineGrouping.Stacked, "lineChart", "stacked")]
    [InlineData(ChartType.Line, ChartLineGrouping.PercentStacked, "lineChart", "percentStacked")]
    [InlineData(ChartType.ThreeDLine, ChartLineGrouping.Stacked, "line3DChart", "stacked")]
    [InlineData(ChartType.ThreeDLine, ChartLineGrouping.PercentStacked, "line3DChart", "percentStacked")]
    public void LineChart_Grouping_RoundTripsThroughSaveAndReload(
        ChartType type,
        ChartLineGrouping grouping,
        string plotElement,
        string expectedGrouping)
    {
        var workbook = CreateWorkbook(out var sheet);
        sheet.Charts.Add(new ChartModel
        {
            Type = type,
            LineGrouping = grouping,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 3)),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
        });

        var saved = SaveToBytes(workbook);

        var plot = LoadChartXml(saved).Descendants(ChartNs + plotElement).Should().ContainSingle().Subject;
        plot.Element(ChartNs + "grouping")!.Attribute("val")!.Value.Should().Be(expectedGrouping);

        var reloaded = LoadSingleChart(saved);
        reloaded.Type.Should().Be(type);
        reloaded.LineGrouping.Should().Be(grouping);

        // A second save of the reloaded workbook must still carry the grouping (open → save in FreeX).
        var resaved = SaveToBytes(new XlsxFileAdapter().Load(new MemoryStream(saved, writable: false)));
        LoadChartXml(resaved).Descendants(ChartNs + plotElement).Single()
            .Element(ChartNs + "grouping")!.Attribute("val")!.Value.Should().Be(expectedGrouping);
    }

    [Theory]
    [InlineData("lineChart", "standard", ChartType.Line, ChartLineGrouping.Standard)]
    [InlineData("lineChart", "stacked", ChartType.Line, ChartLineGrouping.Stacked)]
    [InlineData("lineChart", "percentStacked", ChartType.Line, ChartLineGrouping.PercentStacked)]
    [InlineData("line3DChart", "stacked", ChartType.ThreeDLine, ChartLineGrouping.Stacked)]
    [InlineData("line3DChart", "percentStacked", ChartType.ThreeDLine, ChartLineGrouping.PercentStacked)]
    public void TryReadSupportedChart_MapsRealExcelLineGrouping(
        string plotElement,
        string grouping,
        ChartType expectedType,
        ChartLineGrouping expectedGrouping)
    {
        // Mirrors the plot element Excel writes for the Line subtypes, so real files are covered and
        // not just this writer's own output.
        var sheetId = new SheetId(Guid.NewGuid());
        var chartXml = XDocument.Parse($$"""
            <c:chartSpace xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart">
              <c:chart>
                <c:plotArea>
                  <c:{{plotElement}}>
                    <c:grouping val="{{grouping}}"/>
                    <c:varyColors val="0"/>
                    <c:ser>
                      <c:idx val="0"/><c:order val="0"/>
                      <c:cat><c:strRef><c:f>Sheet1!$A$2:$A$4</c:f></c:strRef></c:cat>
                      <c:val><c:numRef><c:f>Sheet1!$B$2:$B$4</c:f></c:numRef></c:val>
                    </c:ser>
                    <c:ser>
                      <c:idx val="1"/><c:order val="1"/>
                      <c:cat><c:strRef><c:f>Sheet1!$A$2:$A$4</c:f></c:strRef></c:cat>
                      <c:val><c:numRef><c:f>Sheet1!$C$2:$C$4</c:f></c:numRef></c:val>
                    </c:ser>
                    <c:marker val="1"/>
                  </c:{{plotElement}}>
                </c:plotArea>
              </c:chart>
            </c:chartSpace>
            """);

        XlsxChartPartReader.TryReadSupportedChart(chartXml, sheetId, out var chart).Should().BeTrue();
        chart.Type.Should().Be(expectedType);
        chart.LineGrouping.Should().Be(expectedGrouping);
    }

    [Fact]
    public void StackedLine_RoundTripsThroughTheNativeJsonFile()
    {
        var workbook = CreateWorkbook(out var sheet);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Line,
            LineGrouping = ChartLineGrouping.PercentStacked,
            DataRange = GridRange.Parse("A1:C4", sheet.Id),
        });

        using var stream = new MemoryStream();
        var adapter = new NativeJsonAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var reloaded = adapter.Load(stream);

        ((ChartModel)reloaded.Sheets[0].Charts.Single()!).LineGrouping
            .Should().Be(ChartLineGrouping.PercentStacked, "a 100% stacked line chart must stay stacked after .fxl save/load");
    }

    private static Workbook CreateWorkbook(out Sheet sheet)
    {
        var workbook = new Workbook("StackedLineRoundTrip");
        sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Cat"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("North"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("South"));
        for (uint row = 2; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"C{row}"));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 10));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row * 5));
        }

        return workbook;
    }

    private static ChartModel LoadSingleChart(byte[] package)
    {
        using var stream = new MemoryStream(package, writable: false);
        return (ChartModel)new XlsxFileAdapter().Load(stream).GetSheetAt(0).Charts.Should().ContainSingle().Subject!;
    }

    private static byte[] SaveToBytes(Workbook workbook)
    {
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        return stream.ToArray();
    }

    private static XDocument LoadChartXml(byte[] package)
    {
        using var stream = new MemoryStream(package, writable: false);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
        var entry = archive.Entries.Single(e => e.FullName == "xl/charts/chart1.xml");
        using var entryStream = entry.Open();
        return XDocument.Load(entryStream);
    }
}
