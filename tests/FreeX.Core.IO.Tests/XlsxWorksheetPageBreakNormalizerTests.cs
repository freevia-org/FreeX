using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class XlsxWorksheetPageBreakNormalizerTests
{
    private static readonly XNamespace WorksheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Theory]
    [InlineData("rowBreaks")]
    [InlineData("colBreaks")]
    public void NormalizeElement_CountsOnlyExplicitManualBreaks(string elementName)
    {
        var pageBreaks = new XElement(
            WorksheetNs + elementName,
            new XAttribute("count", "99"),
            new XAttribute("manualBreakCount", "99"),
            new XElement(WorksheetNs + "brk", new XAttribute("id", "2")),
            new XElement(WorksheetNs + "brk", new XAttribute("id", "3"), new XAttribute("man", "false")),
            new XElement(WorksheetNs + "brk", new XAttribute("id", "4"), new XAttribute("man", "0")),
            new XElement(WorksheetNs + "brk", new XAttribute("id", "5"), new XAttribute("man", "true")),
            new XElement(WorksheetNs + "brk", new XAttribute("id", "6"), new XAttribute("man", "1")),
            new XElement(WorksheetNs + "brk", new XAttribute("id", "invalid"), new XAttribute("man", "1")));

        XlsxWorksheetPageBreakNormalizer.NormalizeElement(pageBreaks).Should().BeTrue();

        pageBreaks.Attribute("count")!.Value.Should().Be("5");
        pageBreaks.Attribute("manualBreakCount")!.Value.Should().Be("2");
        XlsxWorksheetPageBreakNormalizer.NormalizeElement(pageBreaks).Should().BeFalse();
    }

    [Fact]
    public void Save_RecountsManualBreaksFromNativeFlags()
    {
        var workbook = new Workbook("PageBreakFlags");
        var sheet = workbook.AddSheet("Data");
        sheet.RowPageBreaks.UnionWith([3u, 5u, 7u]);
        sheet.RowPageBreaksMetadata = new WorksheetPageBreaksMetadataModel
        {
            NativeAttributes = new() { ["manualBreakCount"] = "3" },
            BreakNativeAttributes = new()
            {
                [3] = new() { ["man"] = "false" },
                [5] = new() { ["man"] = "0" },
                [7] = new() { ["man"] = "true" }
            }
        };

        using var stream = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, stream);
        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        using var worksheet = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var breaks = XDocument.Load(worksheet).Root!.Element(WorksheetNs + "rowBreaks")!;

        breaks.Attribute("count")!.Value.Should().Be("3");
        breaks.Attribute("manualBreakCount")!.Value.Should().Be("1");
        breaks.Elements(WorksheetNs + "brk").Select(brk => brk.Attribute("man")!.Value)
            .Should().Equal("false", "0", "true");
    }
}
