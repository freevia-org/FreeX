using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxAuthoredCellGradientTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static CellGradientFill Linear() => new()
    {
        Degree = 37.5,
        Stops = [new(0, new(12, 34, 56)), new(0.35, new(78, 90, 123)), new(1, new(210, 45, 67))]
    };

    private static CellGradientFill Path() => new()
    {
        Type = CellGradientFillType.Path, Left = 0.1, Right = 0.3, Top = 0.2, Bottom = 0.4,
        Stops = [new(0, new(12, 34, 56)), new(1, new(20, 40, 60))]
    };

    private static CellStyle StyleAt(Workbook book, uint row, uint col)
    {
        var sheet = book.Sheets[0];
        var id = sheet.GetCell(row, col)?.StyleId ?? sheet.GetStyleOnly(row, col);
        id.Should().NotBeNull();
        return book.GetStyle(id!.Value);
    }

    private static XDocument ReadXml(Stream stream, string path)
    {
        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        using var entry = archive.GetEntry(path)!.Open();
        return XDocument.Load(entry);
    }

    [Fact]
    public void AuthoredGradientsKeepTheirOwnXfsAndLeaveMatchingSolidUntouched()
    {
        var book = new Workbook("Book");
        var sheet = book.AddSheet("Sheet1");
        var linear = Linear();
        var path = Path();
        var placeholder = XlsxClosedXmlCellMapper.ComputeGradientPlaceholderColor(linear);
        var linearId = book.RegisterStyle(new CellStyle { GradientFill = linear, Bold = true, NumberFormat = "0.00" });
        var pathId = book.RegisterStyle(new CellStyle { GradientFill = path, Italic = true });
        var solidId = book.RegisterStyle(new CellStyle
        {
            FillColor = placeholder, FillPatternStyle = CellFillPatternStyle.Solid, Bold = true, NumberFormat = "0.00"
        });
        foreach (var (col, style) in new[] { (1u, linearId), (2u, solidId), (3u, pathId) })
        {
            sheet.SetCell(new CellAddress(sheet.Id, 1, col), new NumberValue(42));
            sheet.GetCell(1, col)!.StyleId = style;
        }
        sheet.SetStyleOnly(5, 4, linearId);

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(book, stream);
        var styles = ReadXml(stream, "xl/styles.xml");
        var worksheet = ReadXml(stream, "xl/worksheets/sheet1.xml");
        var xfs = styles.Root!.Element(Ns + "cellXfs")!.Elements(Ns + "xf").ToArray();
        var fills = styles.Root.Element(Ns + "fills")!.Elements(Ns + "fill").ToArray();
        XElement FillAt(string address)
        {
            var cell = worksheet.Descendants(Ns + "c").Single(c => (string?)c.Attribute("r") == address);
            var xf = xfs[(int?)cell.Attribute("s") ?? 0];
            return fills[(int)xf.Attribute("fillId")!];
        }
        FillAt("A1").Element(Ns + "gradientFill")!.Elements(Ns + "stop").Should().HaveCount(3);
        FillAt("B1").Element(Ns + "patternFill").Should().NotBeNull();
        ((string?)FillAt("C1").Element(Ns + "gradientFill")!.Attribute("type")).Should().Be("path");
        FillAt("D5").Element(Ns + "gradientFill").Should().NotBeNull();

        stream.Position = 0;
        var reloaded = adapter.Load(stream);
        StyleAt(reloaded, 1, 1).GradientFill.Should().Be(linear);
        StyleAt(reloaded, 1, 1).Bold.Should().BeTrue();
        StyleAt(reloaded, 1, 2).GradientFill.Should().BeNull();
        StyleAt(reloaded, 1, 2).FillColor.Should().Be(placeholder);
        StyleAt(reloaded, 1, 3).GradientFill.Should().Be(path);
        StyleAt(reloaded, 1, 3).Italic.Should().BeTrue();
        StyleAt(reloaded, 5, 4).GradientFill.Should().Be(linear);
    }

    [Fact]
    public void RowAndColumnGradientDefaultsSurviveAndDoNotChangeAdjacentDefaults()
    {
        var book = new Workbook("Book");
        var sheet = book.AddSheet("Sheet1");
        var linear = Linear();
        var path = Path();
        var linearId = book.RegisterStyle(new CellStyle { GradientFill = linear });
        var pathId = book.RegisterStyle(new CellStyle { GradientFill = path });
        var solidId = book.RegisterStyle(new CellStyle { FillColor = new(12, 34, 56), FillPatternStyle = CellFillPatternStyle.Solid });
        sheet.RowStyles[3] = linearId;
        sheet.RowStyles[4] = solidId;
        sheet.ColumnStyles[2] = linearId;
        sheet.ColumnStyles[3] = pathId;
        sheet.ColumnStyles[4] = solidId;
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(book, stream);
        stream.Position = 0;
        var result = adapter.Load(stream);
        var loaded = result.Sheets[0];
        result.GetStyle(loaded.RowStyles[3]).GradientFill.Should().Be(linear);
        result.GetStyle(loaded.RowStyles[4]).GradientFill.Should().BeNull();
        result.GetStyle(loaded.ColumnStyles[2]).GradientFill.Should().Be(linear);
        result.GetStyle(loaded.ColumnStyles[3]).GradientFill.Should().Be(path);
        result.GetStyle(loaded.ColumnStyles[4]).GradientFill.Should().BeNull();
    }

    [Fact]
    public void FullRebuildRetainsSourceThemeColorAttributesOnGradientStops()
    {
        var book = new Workbook("Book");
        var sheet = book.AddSheet("Sheet1");
        sheet.SetStyleOnly(2, 2, book.RegisterStyle(new CellStyle { GradientFill = Linear() }));
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(book, stream);
        stream.Position = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var styles = XlsxPackageXmlEditor.LoadXml(archive.GetEntry("xl/styles.xml")!);
            var color = styles.Descendants(Ns + "gradientFill").Single().Elements(Ns + "stop").First().Element(Ns + "color")!;
            color.RemoveAttributes();
            color.SetAttributeValue("theme", "4");
            color.SetAttributeValue("tint", "0.25");
            XlsxPackageXmlEditor.ReplaceXml(archive, "xl/styles.xml", styles);
        }
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        loaded.Sheets[0].SetStyleOnly(10, 10, loaded.RegisterStyle(new CellStyle { Bold = true }));
        using var saved = new MemoryStream();
        adapter.Save(loaded, saved);
        var rewritten = ReadXml(saved, "xl/styles.xml");
        rewritten.Descendants(Ns + "gradientFill").Elements(Ns + "stop").Elements(Ns + "color")
            .Should().Contain(color => (string?)color.Attribute("theme") == "4" && (string?)color.Attribute("tint") == "0.25");
        saved.Position = 0;
        StyleAt(adapter.Load(saved), 2, 2).GradientFill.Should().NotBeNull();
    }
}
