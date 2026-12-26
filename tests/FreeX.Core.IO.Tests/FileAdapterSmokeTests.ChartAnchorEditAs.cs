using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public partial class FileAdapterSmokeTests
{
    private static readonly XNamespace EditAsSpreadsheetDrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";

    [Theory]
    [InlineData("oneCell", "OneCell")]
    [InlineData("absolute", "Absolute")]
    [InlineData("twoCell", "TwoCell")]
    public void XlsxAdapter_RoundTripsChartTwoCellAnchorEditAs(string sourceEditAs, string expectedEditAs)
    {
        AssertChartTwoCellAnchorEditAsRoundTrips(sourceEditAs, expectedEditAs, chartEx: false);
    }

    [Fact]
    public void XlsxAdapter_RoundTripsChartTwoCellAnchorWithoutEditAs()
    {
        AssertChartTwoCellAnchorEditAsRoundTrips(sourceEditAs: null, expectedEditAs: null, chartEx: false);
    }

    [Fact]
    public void XlsxAdapter_ResizedChartKeepsTwoCellAbsoluteEditAs()
    {
        AssertChartTwoCellAnchorEditAsRoundTrips("absolute", "Absolute", chartEx: false, resize: true);
    }

    [Fact]
    public void XlsxAdapter_RoundTripsChartExTwoCellAnchorEditAs()
    {
        AssertChartTwoCellAnchorEditAsRoundTrips("oneCell", "OneCell", chartEx: true);
    }

    [Fact]
    public void NativeJsonAdapter_RoundTripsChartTwoCellEditAs()
    {
        var workbook = new Workbook("ChartEditAs");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(1));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 2)),
            DrawingAnchorEditAs = ChartDrawingAnchorEditAs.OneCell
        });
        using var stream = new MemoryStream();

        var adapter = new NativeJsonAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);

        loaded.GetSheetAt(0).Charts.Should().ContainSingle().Which.DrawingAnchorEditAs
            .Should().Be(ChartDrawingAnchorEditAs.OneCell);
    }

    private static void AssertChartTwoCellAnchorEditAsRoundTrips(string? sourceEditAs, string? expectedEditAs, bool chartEx, bool resize = false)
    {
        var workbook = new Workbook("ChartEditAs");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("B"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(2));

        var adapter = new XlsxFileAdapter();
        var source = new MemoryStream();
        adapter.Save(workbook, source);
        source.Position = 0;
        AddMinimalColumnChartPackage(source, chartXml: chartEx ? MinimalChartExTreemapXml : null);
        using (var archive = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var drawingXml = LoadPackageXml(archive.GetEntry("xl/drawings/drawing1.xml")!);
            var anchor = drawingXml.Descendants(EditAsSpreadsheetDrawingNs + "twoCellAnchor").Should().ContainSingle().Subject;
            anchor.SetAttributeValue("editAs", sourceEditAs);
            ReplacePackageXml(archive, "xl/drawings/drawing1.xml", drawingXml);
        }

        source.Position = 0;
        var loaded = adapter.Load(source);
        var chart = loaded.GetSheetAt(0).Charts.Should().ContainSingle().Subject;
        chart.DrawingAnchorKind.Should().Be(ChartDrawingAnchorKind.TwoCell,
            "editAs describes behavior and must not be conflated with the physical anchor element");
        chart.DrawingAnchorEditAs?.ToString().Should().Be(expectedEditAs);
        var width = chart.Width;
        if (resize)
            chart.Width += 80;

        using var saved = new MemoryStream();
        adapter.Save(loaded, saved);
        saved.Position = 0;
        using var savedArchive = new ZipArchive(saved, ZipArchiveMode.Read);
        var savedDrawing = LoadPackageXml(savedArchive.GetEntry("xl/drawings/drawing1.xml")!);
        var savedAnchor = savedDrawing.Descendants(EditAsSpreadsheetDrawingNs + "twoCellAnchor").Should().ContainSingle().Subject;
        savedAnchor.Attribute("editAs")?.Value.Should().Be(sourceEditAs);
        if (resize)
        {
            saved.Position = 0;
            var reloaded = adapter.Load(saved).GetSheetAt(0).Charts.Should().ContainSingle().Subject;
            reloaded.DrawingAnchorEditAs.Should().Be(ChartDrawingAnchorEditAs.Absolute);
            reloaded.Width.Should().BeApproximately(width + 80, 1);
        }
    }
}
