using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.IO;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class PictureConditionalDisplayRoundTripTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PictureConditionalDisplaySurvivesRoundTrip(bool xlsx)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var cell = new PictureCellSnapshot(0, 0, "42", IsNumericOrDate: true)
        {
            ConditionalIcon = new("3TrafficLights1", 2, 3, true),
            ConditionalDataBar = new(0, 0.6, new RgbColor(10, 20, 30), true, true, false,
                true, 0.5, new RgbColor(40, 50, 60), new RgbColor(1, 2, 3), new RgbColor(4, 5, 6), true)
        };
        sheet.Pictures.Add(new PictureModel
        {
            Kind = PictureKind.CellRangeSnapshot, Anchor = new(sheet.Id, 3, 3),
            Width = 100, Height = 40, SourceRowCount = 1, SourceColumnCount = 1, Cells = { cell }
        });
        IFileAdapter adapter = xlsx ? new XlsxFileAdapter() : new NativeJsonAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream).GetSheetAt(0).Pictures.Single().Cells.Single();
        loaded.IsNumericOrDate.Should().BeTrue();
        loaded.ConditionalIcon.Should().Be(cell.ConditionalIcon);
        loaded.ConditionalDataBar.Should().Be(cell.ConditionalDataBar);
    }
    [Theory]
    [InlineData("3TrafficLights1")]
    [InlineData("3Arrows")]
    [InlineData("3Stars")]
    [InlineData("5Quarters")]
    public void XlsxPictureSnapshotContainsVisibleConditionalGraphics(string style)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.Pictures.Add(new PictureModel
        {
            Kind = PictureKind.CellRangeSnapshot, Anchor = new(sheet.Id, 3, 3),
            Width = 160, Height = 40, SourceRowCount = 1, SourceColumnCount = 2,
            Cells =
            {
                new PictureCellSnapshot(0, 0, "50") {
                    ConditionalDataBar = new(0, 0.6, new RgbColor(20, 100, 200), true, true, true) },
                new PictureCellSnapshot(0, 1, "100") {
                    ConditionalIcon = new(style, 2, 3, false) }
            }
        });
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var entry = archive.Entries.Single(e => e.FullName.StartsWith("xl/drawings/drawing", StringComparison.Ordinal)
            && e.FullName.EndsWith(".xml", StringComparison.Ordinal));
        using var xml = entry.Open();
        var drawing = XDocument.Load(xml);
        XNamespace xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        var shapes = drawing.Descendants(xdr + "sp").ToArray();
        string? Name(XElement shape) => (string?)shape.Element(xdr + "nvSpPr")?.Element(xdr + "cNvPr")?.Attribute("name");
        var bar = shapes.Single(shape => Name(shape) == "Conditional data bar");
        bar.Descendants(a + "gradFill").Should().ContainSingle();
        shapes.Where(shape => Name(shape) == "Conditional icon").Should().NotBeEmpty();
        shapes.Where(shape => Name(shape) == "Display 0_0").Should().ContainSingle();
        shapes.Where(shape => Name(shape) == "Display 0_1").Should().BeEmpty();
        var ids = shapes.Select(shape => (string?)shape.Element(xdr + "nvSpPr")?.Element(xdr + "cNvPr")?.Attribute("id"));
        ids.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void MultiplePicturesAllocateUniqueDrawingIds()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        foreach (var column in new uint[] { 1, 3 })
        {
            var picture = new PictureModel
            {
                Kind = PictureKind.CellRangeSnapshot, Anchor = new(sheet.Id, 1, column),
                Width = 160, Height = 800, SourceRowCount = 40, SourceColumnCount = 1
            };
            for (uint row = 0; row < 40; row++)
                picture.Cells.Add(new PictureCellSnapshot(row, 0, "value") { ConditionalIcon = new("3Symbols", 2, 3, true) });
            sheet.Pictures.Add(picture);
        }
        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        using var xml = archive.GetEntry("xl/drawings/drawing1.xml")!.Open();
        var drawing = XDocument.Load(xml);
        XNamespace xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        var ids = drawing.Descendants(xdr + "cNvPr").Select(e => (string?)e.Attribute("id")).ToArray();
        ids.Length.Should().BeGreaterThan(200);
        ids.Should().OnlyHaveUniqueItems();
    }

}
