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
/// R45-meta-1: round 44 wired the per-data-point fill READ path (XlsxChartSeriesFormatReader
/// .ApplyPiePointFills, now called from the bar/line/scatter series loops too, see
/// XlsxChartPartReaderTests.DataPointFillNonPie.cs) but left the matching WRITE side pie-only —
/// BuildChartSeries (bar/column/line/area/radar/stock) and BuildScatterChartSeries never called
/// ToDataPointsXml, so a load-then-save of a real Excel file with a per-point "Format Data Point >
/// Fill" override on a bar/line/scatter series silently dropped the override. Fixed by calling
/// ToDataPointsXml from both builders (and BuildBubbleChartSeries) in the same idx/order/tx/spPr/
/// [marker]/dPt/dLbls/... sequence position the pie-family builder already used.
/// </summary>
public sealed class XlsxChartXmlWriterSeriesDataPointTests
{
    private static readonly XNamespace ChartNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Pie)]
    public void PointOutline_SurvivesXlsxAndNativeRoundTrips(ChartType type)
    {
        var workbook = new Workbook("Point outlines");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("B"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
        sheet.Charts.Add(new ChartModel
        {
            Type = type, DataRange = GridRange.Parse("A1:B3", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true,
            PointFillColors = [
                new ChartPointFillFormat(0, 0, StrokeColor: new CellColor(210, 30, 40), StrokeThickness: 2, StrokeAlpha: 0.4),
                new ChartPointFillFormat(0, 1, NoLine: true)]
        });
        var bytes = SaveToBytes(workbook);
        var point = LoadChartXml(bytes).Descendants(ChartNs + "dPt").First();
        var line = point.Element(ChartNs + "spPr")!.Element(DrawingNs + "ln")!;
        line.Attribute("w")!.Value.Should().Be("25400");
        line.Descendants(DrawingNs + "srgbClr").Single().Attribute("val")!.Value.Should().Be("D21E28");
        line.Descendants(DrawingNs + "alpha").Single().Attribute("val")!.Value.Should().Be("40000");
        using var stream = new MemoryStream(bytes, writable: false);
        var loaded = new XlsxFileAdapter().Load(stream);
        var formats = loaded.GetSheetAt(0).Charts.Single().PointFillColors;
        formats.Should().ContainSingle(p => p.PointIndex == 0).Which.Should().Be(
            new ChartPointFillFormat(0, 0, StrokeColor: new CellColor(210, 30, 40), StrokeThickness: 2, StrokeAlpha: 0.4));
        formats.Should().ContainSingle(p => p.PointIndex == 1).Which.NoLine.Should().BeTrue();
        using var native = new MemoryStream();
        new NativeJsonAdapter().Save(loaded, native);
        native.Position = 0;
        new NativeJsonAdapter().Load(native).GetSheetAt(0).Charts.Single().PointFillColors
            .Should().BeEquivalentTo(formats);
    }

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Line)]
    [InlineData(ChartType.ThreeDLine)]
    [InlineData(ChartType.Radar)]
    [InlineData(ChartType.Area)]
    public void Chart_PerPointFillColor_SurvivesSaveAndReload(ChartType type)
    {
        var workbook = new Workbook("BarPointFillsWriteBack");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Cat"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Val"));
        for (uint row = 2; row <= 5; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"C{row}"));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 10));
        }

        sheet.Charts.Add(new ChartModel
        {
            Type = type,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 2)),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
            // Mirrors Excel's "Format Data Point > Fill" override on a single column of a bar chart.
            PointFillColors = [new ChartPointFillFormat(0, 2, new CellColor(0xFF, 0x00, 0x00))],
        });

        var saved = SaveToBytes(workbook);
        var chartDoc = LoadChartXml(saved);

        var series = chartDoc.Descendants(ChartNs + "ser").Single();
        var dPt = series.Elements(ChartNs + "dPt").Should()
            .ContainSingle("the per-point fill override must be written as a <c:dPt> element").Subject;
        dPt.Element(ChartNs + "idx")!.Attribute("val")!.Value.Should().Be("2");
        dPt.Element(ChartNs + "spPr")!.Element(DrawingNs + "solidFill")!
            .Element(DrawingNs + "srgbClr")!.Attribute("val")!.Value.Should().Be("FF0000");

        using var stream = new MemoryStream(saved, writable: false);
        var reloaded = new XlsxFileAdapter().Load(stream).GetSheetAt(0).Charts.Should().ContainSingle().Subject;
        reloaded.PointFillColors.Should().ContainSingle(p => p.SeriesIndex == 0 && p.PointIndex == 2)
            .Which.FillColor.Should().Be(new CellColor(0xFF, 0x00, 0x00));
    }

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Pie)]
    public void PointFillOpacity_SurvivesXlsxAndNativeRoundTrips(ChartType type)
    {
        var workbook = new Workbook("Point opacity");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.Charts.Add(new ChartModel
        {
            Type = type,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 2)),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
            PointFillColors = [new ChartPointFillFormat(0, 0, new CellColor(200, 30, 40), FillAlpha: 0.4)],
        });

        var xlsx = SaveToBytes(workbook);
        var alpha = LoadChartXml(xlsx).Descendants(ChartNs + "dPt")
            .Descendants(DrawingNs + "alpha").Should().ContainSingle().Subject;
        alpha.Attribute("val")!.Value.Should().Be("40000");
        using var xlsxStream = new MemoryStream(xlsx, writable: false);
        var reloaded = new XlsxFileAdapter().Load(xlsxStream);
        reloaded.GetSheetAt(0).Charts.Single().PointFillColors.Single().FillAlpha.Should().Be(0.4);

        using var nativeStream = new MemoryStream();
        new NativeJsonAdapter().Save(reloaded, nativeStream);
        nativeStream.Position = 0;
        new NativeJsonAdapter().Load(nativeStream).GetSheetAt(0).Charts.Single()
            .PointFillColors.Single().FillAlpha.Should().Be(0.4);
    }

    [Fact]
    public void BarChart_NoPerPointOverride_EmitsNoDataPointElements()
    {
        // Sibling no-regression case: a series with no per-point override must not spuriously gain
        // a <c:dPt> element now that BuildChartSeries calls ToDataPointsXml.
        var workbook = new Workbook("BarNoPointFills");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Cat"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Val"));
        for (uint row = 2; row <= 5; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"C{row}"));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 10));
        }

        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 2)),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
        });

        var saved = SaveToBytes(workbook);
        var chartDoc = LoadChartXml(saved);
        var series = chartDoc.Descendants(ChartNs + "ser").Single();
        series.Elements(ChartNs + "dPt").Should().BeEmpty();

        using var stream = new MemoryStream(saved, writable: false);
        var reloaded = new XlsxFileAdapter().Load(stream).GetSheetAt(0).Charts.Should().ContainSingle().Subject;
        reloaded.PointFillColors.Should().BeEmpty();
    }

    [Fact]
    public void ScatterChart_PerPointFillColor_SurvivesSaveAndReload()
    {
        var workbook = new Workbook("ScatterPointFillsWriteBack");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("X"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Y"));
        for (uint row = 2; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 10));
        }

        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Scatter,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2)),
            FirstRowIsHeader = true,
            PointFillColors =
                [new ChartPointFillFormat(0, 1, null, new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent3))],
        });

        var saved = SaveToBytes(workbook);
        var chartDoc = LoadChartXml(saved);

        var series = chartDoc.Descendants(ChartNs + "ser").Single();
        var dPt = series.Elements(ChartNs + "dPt").Should().ContainSingle().Subject;
        dPt.Element(ChartNs + "idx")!.Attribute("val")!.Value.Should().Be("1");
        dPt.Element(ChartNs + "spPr")!.Element(DrawingNs + "solidFill")!
            .Element(DrawingNs + "schemeClr")!.Attribute("val")!.Value.Should().Be("accent3");

        using var stream = new MemoryStream(saved, writable: false);
        var reloaded = new XlsxFileAdapter().Load(stream).GetSheetAt(0).Charts.Should().ContainSingle().Subject;
        var point = reloaded.PointFillColors.Should()
            .ContainSingle(p => p.SeriesIndex == 0 && p.PointIndex == 1).Subject;
        point.FillThemeColor.Should().Be(new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent3));
        point.FillColor.Should().BeNull();
    }

    [Fact]
    public void ScatterChart_DenseDataPointOverrides_UseLastDuplicateFormats()
    {
        var workbook = new Workbook("DenseScatterPointFormats");
        var sheet = workbook.AddSheet("Data");
        for (uint column = 1; column <= 25; column++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, 1, column), new TextValue($"S{column}"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, column), new NumberValue(column));
            sheet.SetCell(new CellAddress(sheet.Id, 3, column), new NumberValue(column * 10));
        }

        var pointFills = new List<ChartPointFillFormat>();
        var pointMarkers = new List<ChartPointMarkerFormat>();
        for (var seriesIndex = 0; seriesIndex < 24; seriesIndex++)
        {
            pointFills.Add(new ChartPointFillFormat(seriesIndex, 1, new CellColor(0x00, 0x80, 0x00)));
            pointMarkers.Add(new ChartPointMarkerFormat(seriesIndex, 1, ChartMarkerStyle.Circle, MarkerSize: 5));
        }

        // The writer previously used LastOrDefault for both lists. Keep that precedence while
        // indexing every dense override once instead of rescanning both lists for every <c:dPt>.
        pointFills.Add(new ChartPointFillFormat(7, 1, new CellColor(0xFF, 0x00, 0x00)));
        pointMarkers.Add(new ChartPointMarkerFormat(7, 1, ChartMarkerStyle.Square, MarkerSize: 10));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Scatter,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 25)),
            FirstRowIsHeader = true,
            PointFillColors = pointFills,
            PointMarkerFormats = pointMarkers,
        });

        var chartDoc = LoadChartXml(SaveToBytes(workbook));
        var series = chartDoc.Descendants(ChartNs + "ser").ToArray();
        series.Should().HaveCount(24);
        series.Should().OnlyContain(item => item.Elements(ChartNs + "dPt").Count() == 1);

        var duplicateSeries = series.Single(item => item.Element(ChartNs + "idx")!.Attribute("val")!.Value == "7");
        var duplicatePoint = duplicateSeries.Element(ChartNs + "dPt")!;
        duplicatePoint.Element(ChartNs + "spPr")!.Element(DrawingNs + "solidFill")!
            .Element(DrawingNs + "srgbClr")!.Attribute("val")!.Value.Should().Be("FF0000");
        duplicatePoint.Element(ChartNs + "marker")!.Element(ChartNs + "symbol")!
            .Attribute("val")!.Value.Should().Be("square");
        duplicatePoint.Element(ChartNs + "marker")!.Element(ChartNs + "size")!
            .Attribute("val")!.Value.Should().Be("10");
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
