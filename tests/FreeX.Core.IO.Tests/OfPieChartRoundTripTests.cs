using System.IO.Compression;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>Pie of Pie / Bar of Pie (<c>&lt;c:ofPieChart&gt;</c>) read and write.</summary>
public sealed class OfPieChartRoundTripTests
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    private const string ExcelPieOfPieXml = """
        <c:chartSpace xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                      xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
          <c:chart>
            <c:plotArea>
              <c:ofPieChart>
                <c:ofPieType val="{0}"/>
                <c:varyColors val="1"/>
                <c:ser>
                  <c:idx val="0"/>
                  <c:order val="0"/>
                  <c:tx><c:strRef><c:f>Sheet1!$B$1</c:f></c:strRef></c:tx>
                  <c:dPt>
                    <c:idx val="5"/>
                    <c:bubble3D val="0"/>
                    <c:spPr><a:solidFill><a:srgbClr val="FF0000"/></a:solidFill></c:spPr>
                  </c:dPt>
                  <c:cat><c:strRef><c:f>Sheet1!$A$2:$A$6</c:f></c:strRef></c:cat>
                  <c:val><c:numRef><c:f>Sheet1!$B$2:$B$6</c:f></c:numRef></c:val>
                </c:ser>
                <c:dLbls><c:showLegendKey val="0"/><c:showVal val="0"/><c:showCatName val="0"/><c:showSerName val="0"/><c:showPercent val="0"/><c:showBubbleSize val="0"/><c:showLeaderLines val="1"/></c:dLbls>
                <c:gapWidth val="120"/>
                {1}
                <c:secondPieSize val="60"/>
                <c:serLines>
                  <c:spPr><a:ln w="9525"><a:solidFill><a:srgbClr val="00B050"/></a:solidFill></a:ln></c:spPr>
                </c:serLines>
              </c:ofPieChart>
            </c:plotArea>
          </c:chart>
        </c:chartSpace>
        """;

    [Theory]
    [InlineData("pie", ChartType.PieOfPie)]
    [InlineData("bar", ChartType.BarOfPie)]
    public void TryReadSupportedChart_ReadsOfPieChartTypeAndOptions(string ofPieType, ChartType expectedType)
    {
        var sheetId = new SheetId(Guid.NewGuid());
        var xml = XDocument.Parse(ExcelPieOfPieXml
            .Replace("{0}", ofPieType)
            .Replace("{1}", """<c:splitType val="val"/><c:splitPos val="12.5"/>"""));

        XlsxChartPartReader.TryReadSupportedChart(xml, sheetId, out var chart).Should().BeTrue();

        chart.Type.Should().Be(expectedType);
        chart.OfPieSplitType.Should().Be(ChartOfPieSplitType.Value);
        chart.OfPieSplitPosition.Should().Be(12.5);
        chart.OfPieGapWidth.Should().Be(120);
        chart.OfPieSecondPlotSize.Should().Be(60);
        chart.ShowSeriesLines.Should().BeTrue();
        chart.SeriesLineColor.Should().Be(new CellColor(0x00, 0xB0, 0x50));
        chart.FirstColIsCategories.Should().BeTrue();
        chart.FirstRowIsHeader.Should().BeTrue();
        chart.DataRange.Should().Be(new GridRange(new CellAddress(sheetId, 1, 1), new CellAddress(sheetId, 6, 2)));
        chart.PointFillColors.Should().ContainSingle(p => p.PointIndex == 5)
            .Which.FillColor.Should().Be(new CellColor(0xFF, 0, 0));
    }

    [Fact]
    public void TryReadSupportedChart_ReadsCustomSplitPoints()
    {
        var sheetId = new SheetId(Guid.NewGuid());
        var xml = XDocument.Parse(ExcelPieOfPieXml
            .Replace("{0}", "pie")
            .Replace("{1}", """<c:splitType val="cust"/><c:custSplit><c:secondPiePt val="3"/><c:secondPiePt val="1"/></c:custSplit>"""));

        XlsxChartPartReader.TryReadSupportedChart(xml, sheetId, out var chart).Should().BeTrue();

        chart.OfPieSplitType.Should().Be(ChartOfPieSplitType.Custom);
        chart.OfPieCustomSplitPoints.Should().Equal(1, 3);
    }

    [Fact]
    public void TryReadSupportedChart_DefaultsToAutoSplitWhenSplitTypeIsAbsent()
    {
        var sheetId = new SheetId(Guid.NewGuid());
        var xml = XDocument.Parse(ExcelPieOfPieXml.Replace("{0}", "pie").Replace("{1}", ""));

        XlsxChartPartReader.TryReadSupportedChart(xml, sheetId, out var chart).Should().BeTrue();

        chart.OfPieSplitType.Should().Be(ChartOfPieSplitType.Auto);
        chart.OfPieSplitPosition.Should().BeNull();
    }

    [Theory]
    [InlineData(ChartType.PieOfPie, "pie")]
    [InlineData(ChartType.BarOfPie, "bar")]
    public void XlsxAdapter_Save_WritesSchemaOrderedOfPieChartAndReloadsIt(ChartType chartType, string expectedOfPieType)
    {
        var workbook = new Workbook("OfPieSave");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Region"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        string[] regions = ["North", "South", "East", "West", "Central"];
        for (var i = 0; i < regions.Length; i++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(i + 2), 1), new TextValue(regions[i]));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(i + 2), 2), new NumberValue(10 * (i + 1)));
        }

        sheet.Charts.Add(new ChartModel
        {
            Type = chartType,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 6, 2)),
            Width = 400,
            Height = 260,
            ShowDataLabels = true,
            ShowSeriesLines = true,
            OfPieSplitType = ChartOfPieSplitType.Custom,
            OfPieCustomSplitPoints = [4, 0],
            OfPieSecondPlotSize = 90,
            OfPieGapWidth = 200,
        });

        var saved = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, saved);
        saved.Position = 0;

        using (var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var stream = archive.GetEntry("xl/charts/chart1.xml")!.Open();
            var chartXml = XDocument.Load(stream);
            var ofPie = chartXml.Descendants(C + "ofPieChart").Should().ContainSingle().Subject;
            chartXml.Descendants(C + "catAx").Should().BeEmpty();
            chartXml.Descendants(C + "valAx").Should().BeEmpty();
            ofPie.Elements().Select(e => e.Name.LocalName).Where(name => name != "ser").Should().Equal(
                "ofPieType", "dLbls", "gapWidth", "splitType", "custSplit", "secondPieSize", "serLines");
            ofPie.Element(C + "ofPieType")!.Attribute("val")!.Value.Should().Be(expectedOfPieType);
            ofPie.Element(C + "splitType")!.Attribute("val")!.Value.Should().Be("cust");
            ofPie.Element(C + "custSplit")!.Elements(C + "secondPiePt").Select(e => e.Attribute("val")!.Value).Should().Equal("0", "4");
            ofPie.Element(C + "secondPieSize")!.Attribute("val")!.Value.Should().Be("90");
            ofPie.Element(C + "gapWidth")!.Attribute("val")!.Value.Should().Be("200");
            ofPie.Elements(C + "ser").Should().ContainSingle();
        }

        saved.Position = 0;
        var loaded = adapter.Load(saved);
        var loadedChart = loaded.GetSheetAt(0).Charts.Should().ContainSingle().Subject;
        loadedChart.Type.Should().Be(chartType);
        loadedChart.OfPieSplitType.Should().Be(ChartOfPieSplitType.Custom);
        loadedChart.OfPieCustomSplitPoints.Should().Equal(0, 4);
        loadedChart.OfPieSecondPlotSize.Should().Be(90);
        loadedChart.OfPieGapWidth.Should().Be(200);
        loadedChart.ShowSeriesLines.Should().BeTrue();
    }

    [Theory]
    [InlineData(ChartType.PieOfPie, ChartOfPieSplitType.Custom)]
    [InlineData(ChartType.BarOfPie, ChartOfPieSplitType.Percent)]
    [InlineData(ChartType.BarOfPie, ChartOfPieSplitType.Auto)]
    public void XlsxAdapter_Save_WritesSchemaValidOfPieChart(ChartType chartType, ChartOfPieSplitType splitType)
    {
        var workbook = new Workbook("OfPieSchema");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint r = 1; r <= 6; r++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, r, 1), new TextValue($"C{r}"));
            sheet.SetCell(new CellAddress(sheet.Id, r, 2), new NumberValue(r * 3));
        }

        sheet.Charts.Add(new ChartModel
        {
            Type = chartType,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 6, 2)),
            VaryColorsByPoint = true,
            ShowDataLabels = true,
            ShowDataLabelPercentage = true,
            DataLabelPosition = ChartDataLabelPosition.BestFit,
            ShowSeriesLines = true,
            SeriesLineColor = new CellColor(0x40, 0x40, 0x40),
            OfPieSplitType = splitType,
            OfPieSplitPosition = 10,
            OfPieCustomSplitPoints = [1, 3],
            PointFillColors = [new ChartPointFillFormat(0, 6, FillColor: new CellColor(0x12, 0x34, 0x56))],
        });

        var package = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, package);
        package.Position = 0;
        using var document = SpreadsheetDocument.Open(package, false);
        var schemaErrors = new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(document)
            .Where(error => error.ErrorType == ValidationErrorType.Schema)
            .Select(error => $"{error.Description} @ {error.Path?.XPath}")
            .ToList();
        schemaErrors.Should().BeEmpty();
    }

    [Fact]
    public void XlsxAdapter_Save_WritesSplitPositionForPositionSplit()
    {
        var workbook = new Workbook("OfPiePositionSave");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint r = 1; r <= 5; r++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, r, 1), new TextValue($"C{r}"));
            sheet.SetCell(new CellAddress(sheet.Id, r, 2), new NumberValue(r));
        }

        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.PieOfPie,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 2)),
            OfPieSplitType = ChartOfPieSplitType.Position,
            OfPieSplitPosition = 2,
        });

        var saved = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, saved);
        saved.Position = 0;
        using (var archive = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var stream = archive.GetEntry("xl/charts/chart1.xml")!.Open();
            var ofPie = XDocument.Load(stream).Descendants(C + "ofPieChart").Single();
            ofPie.Element(C + "splitType")!.Attribute("val")!.Value.Should().Be("pos");
            ofPie.Element(C + "splitPos")!.Attribute("val")!.Value.Should().Be("2");
            ofPie.Element(C + "serLines").Should().BeNull("series lines are off on this chart");
        }

        saved.Position = 0;
        var loadedChart = adapter.Load(saved).GetSheetAt(0).Charts.Single();
        loadedChart.OfPieSplitType.Should().Be(ChartOfPieSplitType.Position);
        loadedChart.OfPieSplitPosition.Should().Be(2);
        loadedChart.ShowSeriesLines.Should().BeFalse();
    }

    [Fact]
    public void NativeJson_RoundTripsOfPieOptions()
    {
        var workbook = new Workbook("OfPieNative");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint r = 1; r <= 4; r++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, r, 1), new TextValue($"C{r}"));
            sheet.SetCell(new CellAddress(sheet.Id, r, 2), new NumberValue(r));
        }

        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.BarOfPie,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2)),
            OfPieSplitType = ChartOfPieSplitType.Percent,
            OfPieSplitPosition = 15,
            OfPieSecondPlotSize = 120,
            OfPieGapWidth = 50,
            ShowSeriesLines = true,
        });

        var adapter = new NativeJsonAdapter();
        var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loadedChart = adapter.Load(stream).GetSheetAt(0).Charts.Single();

        loadedChart.Type.Should().Be(ChartType.BarOfPie);
        loadedChart.OfPieSplitType.Should().Be(ChartOfPieSplitType.Percent);
        loadedChart.OfPieSplitPosition.Should().Be(15);
        loadedChart.OfPieSecondPlotSize.Should().Be(120);
        loadedChart.OfPieGapWidth.Should().Be(50);
        loadedChart.ShowSeriesLines.Should().BeTrue();
    }
}
