using System;
using System.Collections.Generic;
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
/// Excel's cylinder / cone / pyramid 3-D column and bar charts (<c>c:shape</c> on
/// <c>c:bar3DChart</c> and on its series) and the wireframe surface subtypes
/// (<c>c:wireframe</c>) must survive load and save. The writer used to hardcode
/// <c>shape="box"</c> and <c>wireframe="0"</c>, so these charts silently became plain 3-D
/// columns and filled surfaces.
/// </summary>
public sealed class XlsxChartShapeAndSurfaceRoundTripTests
{
    private static readonly XNamespace ChartNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";

    [Theory]
    [InlineData(ChartType.ThreeDColumn, ChartBarShape.Cylinder, "cylinder")]
    [InlineData(ChartType.ThreeDColumn, ChartBarShape.Cone, "cone")]
    [InlineData(ChartType.ThreeDColumn, ChartBarShape.ConeToMax, "coneToMax")]
    [InlineData(ChartType.ThreeDBar, ChartBarShape.Pyramid, "pyramid")]
    [InlineData(ChartType.ThreeDBar, ChartBarShape.PyramidToMax, "pyramidToMax")]
    [InlineData(ChartType.ThreeDColumn, ChartBarShape.Box, "box")]
    public void ChartShape_RoundTripsThroughSaveAndReload(ChartType type, ChartBarShape shape, string expected)
    {
        var workbook = CreateWorkbook(out var sheet);
        sheet.Charts.Add(Chart(sheet, type, c => c.BarShape = shape));

        var saved = SaveToBytes(workbook);

        var plot = LoadChartXml(saved).Descendants(ChartNs + "bar3DChart").Should().ContainSingle().Subject;
        plot.Element(ChartNs + "shape")!.Attribute("val")!.Value.Should().Be(expected);
        plot.Elements(ChartNs + "ser").Should().OnlyContain(s => s.Element(ChartNs + "shape") == null);

        var reloaded = LoadSingleChart(saved);
        reloaded.Type.Should().Be(type);
        reloaded.BarShape.Should().Be(shape);
        reloaded.SeriesBarShapes.Should().BeEmpty();

        var resaved = SaveToBytes(new XlsxFileAdapter().Load(new MemoryStream(saved, writable: false)));
        LoadChartXml(resaved).Descendants(ChartNs + "bar3DChart").Single()
            .Element(ChartNs + "shape")!.Attribute("val")!.Value.Should().Be(expected);
    }

    [Fact]
    public void SeriesShapes_RoundTrip_AfterTheValues_InSchemaOrder()
    {
        var workbook = CreateWorkbook(out var sheet);
        sheet.Charts.Add(Chart(sheet, ChartType.ThreeDColumn, c => c.SeriesBarShapes = new() { [1] = ChartBarShape.Cone }));

        var saved = SaveToBytes(workbook);

        var series = LoadChartXml(saved).Descendants(ChartNs + "bar3DChart").Single().Elements(ChartNs + "ser").ToList();
        series.Should().HaveCount(2);
        series[0].Element(ChartNs + "shape").Should().BeNull();
        var shape = series[1].Element(ChartNs + "shape")!;
        shape.Attribute("val")!.Value.Should().Be("cone");
        shape.ElementsBeforeSelf().Last().Name.Should().Be(ChartNs + "val", "CT_BarSer puts <c:shape> right after <c:val>");

        var reloaded = LoadSingleChart(saved);
        reloaded.BarShape.Should().Be(ChartBarShape.Box);
        reloaded.SeriesBarShapes.Should().Equal(new Dictionary<int, ChartBarShape> { [1] = ChartBarShape.Cone });
        reloaded.ResolveBarShape(0).Should().Be(ChartBarShape.Box);
        reloaded.ResolveBarShape(1).Should().Be(ChartBarShape.Cone);
    }

    [Fact]
    public void TryReadSupportedChart_ReadsExcelCylinderColumn_WithPerSeriesShapes()
    {
        // Excel 2010 writes the shape on every series of a "Clustered Cylinder" chart and on the plot.
        var chartXml = XDocument.Parse("""
            <c:chartSpace xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart">
              <c:chart>
                <c:view3D><c:rotX val="15"/><c:rotY val="20"/><c:rAngAx val="1"/></c:view3D>
                <c:plotArea>
                  <c:bar3DChart>
                    <c:barDir val="col"/>
                    <c:grouping val="clustered"/>
                    <c:varyColors val="0"/>
                    <c:ser>
                      <c:idx val="0"/><c:order val="0"/>
                      <c:cat><c:strRef><c:f>Sheet1!$A$2:$A$4</c:f></c:strRef></c:cat>
                      <c:val><c:numRef><c:f>Sheet1!$B$2:$B$4</c:f></c:numRef></c:val>
                      <c:shape val="cylinder"/>
                    </c:ser>
                    <c:ser>
                      <c:idx val="1"/><c:order val="1"/>
                      <c:cat><c:strRef><c:f>Sheet1!$A$2:$A$4</c:f></c:strRef></c:cat>
                      <c:val><c:numRef><c:f>Sheet1!$C$2:$C$4</c:f></c:numRef></c:val>
                      <c:shape val="pyramid"/>
                    </c:ser>
                    <c:gapWidth val="150"/>
                    <c:shape val="cylinder"/>
                    <c:axId val="1"/><c:axId val="2"/><c:axId val="0"/>
                  </c:bar3DChart>
                </c:plotArea>
              </c:chart>
            </c:chartSpace>
            """);

        XlsxChartPartReader.TryReadSupportedChart(chartXml, new SheetId(Guid.NewGuid()), out var chart).Should().BeTrue();

        chart.Type.Should().Be(ChartType.ThreeDColumn);
        chart.BarShape.Should().Be(ChartBarShape.Cylinder);
        chart.ResolveBarShape(0).Should().Be(ChartBarShape.Cylinder);
        chart.ResolveBarShape(1).Should().Be(ChartBarShape.Pyramid);
    }

    [Theory]
    [InlineData(ChartType.Surface, false, "surfaceChart")]
    [InlineData(ChartType.Surface, true, "surfaceChart")]
    [InlineData(ChartType.ThreeDSurface, false, "surface3DChart")]
    [InlineData(ChartType.ThreeDSurface, true, "surface3DChart")]
    public void SurfaceWireframe_RoundTripsThroughSaveAndReload(ChartType type, bool wireframe, string plotElement)
    {
        var workbook = CreateWorkbook(out var sheet);
        sheet.Charts.Add(Chart(sheet, type, c => c.SurfaceWireframe = wireframe));

        var saved = SaveToBytes(workbook);

        var plot = LoadChartXml(saved).Descendants(ChartNs + plotElement).Should().ContainSingle().Subject;
        var wireframeElement = plot.Elements().First();
        wireframeElement.Name.Should().Be(ChartNs + "wireframe", "CT_SurfaceChart starts with <c:wireframe>");
        wireframeElement.Attribute("val")!.Value.Should().Be(wireframe ? "1" : "0");

        var reloaded = LoadSingleChart(saved);
        reloaded.Type.Should().Be(type);
        reloaded.SurfaceWireframe.Should().Be(wireframe);
    }

    [Theory]
    [InlineData(ChartType.Surface, "surfaceChart")]
    [InlineData(ChartType.ThreeDSurface, "surface3DChart")]
    public void SurfaceBandFormats_RoundTripThroughXlsxAndNativeJson(ChartType chartType, string elementName)
    {
        var workbook = CreateWorkbook(out var sheet);
        var chart = Chart(sheet, chartType, c =>
        {
            c.SurfaceBandFormats =
            [
                new ChartSurfaceBandFormatModel(0, new ChartSurfaceFormatModel
                {
                    FillColor = new CellColor(12, 34, 56),
                    BorderColor = new CellColor(90, 80, 70),
                    BorderThickness = 1.5
                }),
                new ChartSurfaceBandFormatModel(2, new ChartSurfaceFormatModel
                {
                    FillThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent4)
                }),
                new ChartSurfaceBandFormatModel(4, new ChartSurfaceFormatModel
                {
                    NoFill = true
                })
            ];
        });
        sheet.Charts.Add(chart);

        var saved = SaveToBytes(workbook);
        var plot = LoadChartXml(saved).Descendants(ChartNs + elementName).Should().ContainSingle().Subject;
        var bandFormats = plot.Element(ChartNs + "bandFmts")!.Elements(ChartNs + "bandFmt").ToList();
        bandFormats.Select(element => (string?)element.Element(ChartNs + "idx")?.Attribute("val"))
            .Should().Equal("0", "2", "4");
        bandFormats[0].Descendants(DrawingNs + "srgbClr").Select(element => (string?)element.Attribute("val"))
            .Should().Contain("0C2238").And.Contain("5A5046");
        bandFormats[1].Descendants(DrawingNs + "schemeClr").Select(element => (string?)element.Attribute("val"))
            .Should().Contain("accent4");
        bandFormats[2].Element(ChartNs + "spPr")!.Element(DrawingNs + "noFill").Should().NotBeNull();

        var xlsxReloaded = LoadSingleChart(saved);
        xlsxReloaded.SurfaceBandFormats.Should().BeEquivalentTo(chart.SurfaceBandFormats);
        xlsxReloaded.SurfaceBandFormats.Single(band => band.Index == 4).Format.NoFill.Should().BeTrue();

        using var nativeStream = new MemoryStream();
        var nativeAdapter = new NativeJsonAdapter();
        nativeAdapter.Save(workbook, nativeStream);
        nativeStream.Position = 0;
        var nativeReloaded = nativeAdapter.Load(nativeStream).Sheets[0].Charts.Cast<ChartModel>().Single();
        nativeReloaded.SurfaceBandFormats.Should().BeEquivalentTo(chart.SurfaceBandFormats);
    }

    [Fact]
    public void ThreeDSurface_DefaultSurfaceScaffoldingDoesNotBecomeExplicitFormatButExplicitNoFillDoes()
    {
        var workbook = CreateWorkbook(out var sheet);
        var chart = Chart(sheet, ChartType.ThreeDSurface, c =>
        {
            c.FloorFormat = new ChartSurfaceFormatModel { NoFill = true };
        });
        sheet.Charts.Add(chart);

        var saved = SaveToBytes(workbook);
        var reloaded = LoadSingleChart(saved);

        reloaded.FloorFormat.Should().NotBeNull();
        reloaded.FloorFormat!.NoFill.Should().BeTrue();
        reloaded.SideWallFormat.Should().BeNull();
        reloaded.BackWallFormat.Should().BeNull();
    }

    [Fact]
    public void ShapesAndWireframe_RoundTripThroughTheNativeJsonFile()
    {
        var workbook = CreateWorkbook(out var sheet);
        sheet.Charts.Add(Chart(sheet, ChartType.ThreeDBar, c =>
        {
            c.BarShape = ChartBarShape.Cylinder;
            c.SeriesBarShapes = new() { [1] = ChartBarShape.PyramidToMax };
        }));
        sheet.Charts.Add(Chart(sheet, ChartType.ThreeDSurface, c => c.SurfaceWireframe = true));

        using var stream = new MemoryStream();
        var adapter = new NativeJsonAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var charts = adapter.Load(stream).Sheets[0].Charts.Cast<ChartModel>().ToList();

        charts[0].BarShape.Should().Be(ChartBarShape.Cylinder);
        charts[0].SeriesBarShapes.Should().Equal(new Dictionary<int, ChartBarShape> { [1] = ChartBarShape.PyramidToMax });
        charts[1].SurfaceWireframe.Should().BeTrue();
    }

    private static ChartModel Chart(Sheet sheet, ChartType type, Action<ChartModel> configure)
    {
        var chart = new ChartModel
        {
            Type = type,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 3)),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
        };
        configure(chart);
        return chart;
    }

    private static Workbook CreateWorkbook(out Sheet sheet)
    {
        var workbook = new Workbook("ShapeRoundTrip");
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
