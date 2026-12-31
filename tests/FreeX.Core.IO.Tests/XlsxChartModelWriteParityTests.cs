using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Charts written from FreeX's model (a chart from another format, a .freex, or a changed chart)
/// against what Excel itself writes for the same chart: the chart XML below is shaped as Excel 365
/// saves it, read into the model, then saved by FreeX.
/// </summary>
public sealed class XlsxChartModelWriteParityTests
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    private const string Ns = "xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"";

    private static (Workbook Workbook, Sheet Sheet) DataWorkbook()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Month"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("North"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("South"));
        for (uint row = 2; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"M{row - 1}"));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 10));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row * 100));
        }
        return (workbook, sheet);
    }

    private static ChartModel Read(Sheet sheet, string plotArea, string title = "", string autoTitleDeleted = "0")
    {
        var xml = $"<c:chartSpace {Ns}><c:chart>{title}<c:autoTitleDeleted val=\"{autoTitleDeleted}\"/>" +
                  $"<c:plotArea><c:layout/>{plotArea}</c:plotArea><c:plotVisOnly val=\"1\"/></c:chart></c:chartSpace>";
        XlsxChartPartReader.TryReadSupportedChart(XDocument.Parse(xml), sheet.Id, null,
            new Dictionary<string, SheetId> { ["Data"] = sheet.Id }, out var chart).Should().BeTrue();
        return chart;
    }

    private static XElement SaveAndReadChartXml(Workbook workbook, Sheet sheet, ChartModel chart)
    {
        sheet.Charts.Add(chart);
        var bytes = XlsxPackageTestHelper.SaveToBytes(workbook);
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        using var stream = archive.GetEntry("xl/charts/chart1.xml")!.Open();
        return XDocument.Load(stream).Root!.Element(C + "chart")!;
    }

    private const string Axes =
        "<c:valAx><c:axId val=\"1\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"b\"/><c:crossAx val=\"2\"/></c:valAx>" +
        "<c:valAx><c:axId val=\"2\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"l\"/><c:crossAx val=\"1\"/></c:valAx>";

    private const string CategoryAxes =
        "<c:catAx><c:axId val=\"1\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"b\"/><c:crossAx val=\"2\"/></c:catAx>" +
        "<c:valAx><c:axId val=\"2\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"l\"/><c:crossAx val=\"1\"/></c:valAx>";

    [Fact]
    public void AScatterSeriesWithNoXValues_IsWrittenWithNone_NotTheCellsBesideTheData()
    {
        // Excel plots such a series against 1, 2, 3...; pointing it at A1:A2 plotted other data.
        var (workbook, sheet) = DataWorkbook();
        var chart = Read(sheet,
            "<c:scatterChart><c:scatterStyle val=\"lineMarker\"/>" +
            "<c:ser><c:idx val=\"0\"/><c:order val=\"0\"/><c:tx><c:strRef><c:f>Data!$B$1</c:f></c:strRef></c:tx>" +
            "<c:yVal><c:numRef><c:f>Data!$B$2:$B$4</c:f></c:numRef></c:yVal></c:ser>" +
            "<c:ser><c:idx val=\"1\"/><c:order val=\"1\"/><c:tx><c:strRef><c:f>Data!$C$1</c:f></c:strRef></c:tx>" +
            "<c:yVal><c:numRef><c:f>Data!$C$2:$C$4</c:f></c:numRef></c:yVal></c:ser>" +
            "<c:axId val=\"1\"/><c:axId val=\"2\"/></c:scatterChart>" + Axes);

        var saved = SaveAndReadChartXml(workbook, sheet, chart);

        var series = saved.Descendants(C + "ser").ToList();
        series.Should().HaveCount(2);
        series.Should().OnlyContain(ser => ser.Element(C + "xVal") == null);
        series.Select(ser => ser.Element(C + "yVal")!.Descendants(C + "f").Single().Value)
            .Should().Equal("Data!$B$2:$B$4", "Data!$C$2:$C$4");
    }

    [Fact]
    public void TypedInBubbleSizes_AreRead_AndWrittenBack()
    {
        var (workbook, sheet) = DataWorkbook();
        var chart = Read(sheet,
            "<c:bubbleChart><c:varyColors val=\"0\"/>" +
            "<c:ser><c:idx val=\"0\"/><c:order val=\"0\"/>" +
            "<c:yVal><c:numRef><c:f>Data!$B$2:$B$4</c:f></c:numRef></c:yVal>" +
            "<c:bubbleSize><c:numLit><c:formatCode>General</c:formatCode><c:ptCount val=\"3\"/>" +
            "<c:pt idx=\"0\"><c:v>1</c:v></c:pt><c:pt idx=\"1\"><c:v>2</c:v></c:pt><c:pt idx=\"2\"><c:v>3</c:v></c:pt></c:numLit></c:bubbleSize>" +
            "<c:bubble3D val=\"0\"/></c:ser><c:axId val=\"1\"/><c:axId val=\"2\"/></c:bubbleChart>" + Axes);

        chart.EmbeddedSeriesData![0].SizeValues.Should().Equal(1, 2, 3);
        var saved = SaveAndReadChartXml(workbook, sheet, chart);

        var series = saved.Descendants(C + "ser").Single();
        series.Element(C + "xVal").Should().BeNull();
        series.Element(C + "bubbleSize")!.Element(C + "numLit")!.Elements(C + "pt").Select(pt => pt.Element(C + "v")!.Value)
            .Should().Equal("1", "2", "3");
    }

    [Fact]
    public void ASeriesOfTypedInValues_IsWrittenBack()
    {
        var (workbook, sheet) = DataWorkbook();
        var chart = Read(sheet,
            "<c:barChart><c:barDir val=\"col\"/><c:grouping val=\"clustered\"/><c:varyColors val=\"0\"/>" +
            "<c:ser><c:idx val=\"0\"/><c:order val=\"0\"/><c:tx><c:strRef><c:f>Data!$B$1</c:f></c:strRef></c:tx>" +
            "<c:cat><c:strRef><c:f>Data!$A$2:$A$4</c:f></c:strRef></c:cat><c:val><c:numRef><c:f>Data!$B$2:$B$4</c:f></c:numRef></c:val></c:ser>" +
            "<c:ser><c:idx val=\"1\"/><c:order val=\"1\"/><c:tx><c:v>Typed</c:v></c:tx>" +
            "<c:val><c:numLit><c:formatCode>General</c:formatCode><c:ptCount val=\"3\"/>" +
            "<c:pt idx=\"0\"><c:v>7</c:v></c:pt><c:pt idx=\"1\"><c:v>8</c:v></c:pt><c:pt idx=\"2\"><c:v>9</c:v></c:pt></c:numLit></c:val></c:ser>" +
            "<c:gapWidth val=\"150\"/><c:axId val=\"1\"/><c:axId val=\"2\"/></c:barChart>" + CategoryAxes);

        var saved = SaveAndReadChartXml(workbook, sheet, chart);

        var series = saved.Descendants(C + "ser").ToList();
        series.Should().HaveCount(2);
        series[0].Element(C + "val")!.Descendants(C + "f").Single().Value.Should().Be("Data!$B$2:$B$4");
        series[1].Element(C + "tx")!.Element(C + "v")!.Value.Should().Be("Typed");
        series[1].Element(C + "val")!.Element(C + "numLit")!.Elements(C + "pt").Select(pt => pt.Element(C + "v")!.Value)
            .Should().Equal("7", "8", "9");
    }

    [Fact]
    public void AnAutomaticTitle_IsAnEmptyTitleElement_AndIsWrittenBack()
    {
        var (workbook, sheet) = DataWorkbook();
        const string pie = "<c:pieChart><c:varyColors val=\"1\"/><c:ser><c:idx val=\"0\"/><c:order val=\"0\"/>" +
                           "<c:tx><c:strRef><c:f>Data!$B$1</c:f></c:strRef></c:tx><c:cat><c:strRef><c:f>Data!$A$2:$A$4</c:f></c:strRef></c:cat>" +
                           "<c:val><c:numRef><c:f>Data!$B$2:$B$4</c:f></c:numRef></c:val></c:ser></c:pieChart>";
        var chart = Read(sheet, pie, title: "<c:title><c:overlay val=\"0\"/></c:title>");
        chart.AutoTitleKept.Should().BeTrue();
        chart.Title.Should().BeNull();

        var saved = SaveAndReadChartXml(workbook, sheet, chart);

        var title = saved.Element(C + "title");
        title.Should().NotBeNull("Excel shows the series name as the title only for a title element with no text");
        title!.Element(C + "tx").Should().BeNull();
        saved.Element(C + "autoTitleDeleted")!.Attribute("val")!.Value.Should().Be("0");
    }

    [Fact]
    public void AutoTitleDeletedZeroWithoutATitleElement_ShowsNoTitle()
    {
        // Excel writes autoTitleDeleted="0" on every chart; without a title element it shows none,
        // so FreeX must not draw "Chart Title" there.
        var (_, sheet) = DataWorkbook();
        var chart = Read(sheet,
            "<c:barChart><c:barDir val=\"col\"/><c:grouping val=\"clustered\"/><c:varyColors val=\"0\"/>" +
            "<c:ser><c:idx val=\"0\"/><c:order val=\"0\"/><c:val><c:numRef><c:f>Data!$B$2:$B$4</c:f></c:numRef></c:val></c:ser>" +
            "<c:ser><c:idx val=\"1\"/><c:order val=\"1\"/><c:val><c:numRef><c:f>Data!$C$2:$C$4</c:f></c:numRef></c:val></c:ser>" +
            "<c:axId val=\"1\"/><c:axId val=\"2\"/></c:barChart>" + CategoryAxes);

        chart.AutoTitleKept.Should().BeFalse();
        chart.AutoTitleDeleted.Should().BeFalse();
    }

    [Fact]
    public void ARadarSeriesWithoutMarkers_KeepsItsMarkerSymbolNone()
    {
        var (workbook, sheet) = DataWorkbook();
        var chart = Read(sheet,
            "<c:radarChart><c:radarStyle val=\"marker\"/><c:varyColors val=\"0\"/>" +
            "<c:ser><c:idx val=\"0\"/><c:order val=\"0\"/><c:marker><c:symbol val=\"none\"/></c:marker>" +
            "<c:cat><c:strRef><c:f>Data!$A$2:$A$4</c:f></c:strRef></c:cat><c:val><c:numRef><c:f>Data!$B$2:$B$4</c:f></c:numRef></c:val></c:ser>" +
            "<c:axId val=\"1\"/><c:axId val=\"2\"/></c:radarChart>" + CategoryAxes);

        var saved = SaveAndReadChartXml(workbook, sheet, chart);

        saved.Descendants(C + "ser").Single().Element(C + "marker")!.Element(C + "symbol")!.Attribute("val")!.Value
            .Should().Be("none");
    }

    [Fact]
    public void ARadarSeriesMarker_SurvivesTheNativeFormat()
    {
        var (workbook, sheet) = DataWorkbook();
        var chart = Read(sheet,
            "<c:radarChart><c:radarStyle val=\"marker\"/><c:varyColors val=\"0\"/>" +
            "<c:ser><c:idx val=\"0\"/><c:order val=\"0\"/><c:marker><c:symbol val=\"none\"/></c:marker>" +
            "<c:cat><c:strRef><c:f>Data!$A$2:$A$4</c:f></c:strRef></c:cat><c:val><c:numRef><c:f>Data!$B$2:$B$4</c:f></c:numRef></c:val></c:ser>" +
            "<c:axId val=\"1\"/><c:axId val=\"2\"/></c:radarChart>" + CategoryAxes);
        sheet.Charts.Add(chart);

        using var json = new MemoryStream();
        new NativeJsonAdapter().Save(workbook, json);
        var reloaded = new NativeJsonAdapter().Load(new MemoryStream(json.ToArray()));

        reloaded.Sheets[0].Charts.Single().SeriesFormats.Single(format => format.SeriesIndex == 0).MarkerStyle
            .Should().Be(ChartMarkerStyle.None);
    }

    [Fact]
    public void AScatterChartOfSmoothSeries_IsWrittenWithTheSmoothMarkerStyle()
    {
        var (workbook, sheet) = DataWorkbook();
        var chart = Read(sheet,
            "<c:scatterChart><c:scatterStyle val=\"smoothMarker\"/><c:varyColors val=\"0\"/>" +
            "<c:ser><c:idx val=\"0\"/><c:order val=\"0\"/><c:xVal><c:numRef><c:f>Data!$C$2:$C$4</c:f></c:numRef></c:xVal>" +
            "<c:yVal><c:numRef><c:f>Data!$B$2:$B$4</c:f></c:numRef></c:yVal><c:smooth val=\"1\"/></c:ser>" +
            "<c:axId val=\"1\"/><c:axId val=\"2\"/></c:scatterChart>" + Axes);

        var saved = SaveAndReadChartXml(workbook, sheet, chart);

        saved.Descendants(C + "scatterStyle").Single().Attribute("val")!.Value.Should().Be("smoothMarker");
    }
}
