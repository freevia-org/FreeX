using System.IO.Compression;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed class TableCellPreferredWidthRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData("pct", "2500", TableCellWidthKind.Percent, 50)]
    [InlineData("pct", "33.3%", TableCellWidthKind.Percent, 33.3)]
    [InlineData("pct", "1665", TableCellWidthKind.Percent, 33.3)]
    [InlineData("dxa", "1440", TableCellWidthKind.Points, 72)]
    [InlineData(null, "1440", TableCellWidthKind.Points, 72)]
    [InlineData("auto", "0", TableCellWidthKind.Auto, 0)]
    [InlineData("nil", "0", TableCellWidthKind.Nil, 0)]
    public void ReadKeepsTheActualUnitInsteadOfInterpretingEveryValueAsTwips(string? type, string value,
        TableCellWidthKind expectedKind, double expectedValue)
    {
        var document = new TextDocument(); document.Blocks.Add(Table.Create(1, 1));
        var bytes = Write(document);
        using var package = new MemoryStream(); package.Write(bytes); package.Position = 0;
        using (var zip = new ZipArchive(package, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("word/document.xml")!;
            XDocument xml; using (var input = entry.Open()) xml = XDocument.Load(input);
            var cell = xml.Descendants(W + "tc").Single();
            var properties = cell.Element(W + "tcPr");
            if (properties is null) { properties = new XElement(W + "tcPr"); cell.AddFirst(properties); }
            var width = new XElement(W + "tcW", new XAttribute(W + "w", value));
            if (type is not null) width.SetAttributeValue(W + "type", type);
            properties.AddFirst(width); entry.Delete();
            using var output = zip.CreateEntry("word/document.xml").Open(); xml.Save(output);
        }
        package.Position = 0;
        var read = DocxReader.Read(package).Blocks.OfType<Table>().Single().Rows[0].Cells[0];
        read.PreferredWidth.Should().Be(new TableCellPreferredWidth(expectedKind, expectedValue));
        read.WidthPt.Should().Be(expectedKind == TableCellWidthKind.Points ? expectedValue : null);
    }

    [Theory]
    [InlineData(TableCellWidthKind.Points, 72, "dxa")]
    [InlineData(TableCellWidthKind.Percent, 33.3, "pct")]
    [InlineData(TableCellWidthKind.Auto, 0, "auto")]
    [InlineData(TableCellWidthKind.Nil, 0, "nil")]
    public void WriteReadKeepsTheUnitAndValue(TableCellWidthKind kind, double value, string xmlType)
    {
        var document = new TextDocument(); var table = Table.Create(1, 1); document.Blocks.Add(table);
        var expected = new TableCellPreferredWidth(kind, value); table.Rows[0].Cells[0].PreferredWidth = expected;
        var bytes = Write(document);
        using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        {
            using var xml = zip.GetEntry("word/document.xml")!.Open();
            var width = XDocument.Load(xml).Descendants(W + "tcW").Single();
            ((string?)width.Attribute(W + "type")).Should().Be(xmlType);
            if (kind == TableCellWidthKind.Percent) ((string?)width.Attribute(W + "w")).Should().Be("33.3%");
        }
        using var input = new MemoryStream(bytes);
        DocxReader.Read(input).Blocks.OfType<Table>().Single().Rows[0].Cells[0].PreferredWidth.Should().Be(expected);
        table.Rows[0].Cells[0].PreferredWidth.Should().Be(expected);
    }

    [Fact]
    public void MissingWidthStaysDistinctFromAnExplicitAutoAndNilAcrossMergedNestedCells()
    {
        var document = new TextDocument(); var table = Table.Create(1, 3); document.Blocks.Add(table);
        table.Rows[0].Cells[0].GridSpan = 2;
        table.Rows[0].Cells[1].PreferredWidth = new(TableCellWidthKind.Auto);
        table.Rows[0].Cells[2].PreferredWidth = new(TableCellWidthKind.Nil);
        var nested = Table.Create(1, 1); nested.Rows[0].Cells[0].PreferredWidth = new(TableCellWidthKind.Percent, 62.5);
        table.Rows[0].Cells[0].NestedTables.Add(nested); table.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(0);
        using var input = new MemoryStream(Write(document));
        var read = DocxReader.Read(input).Blocks.OfType<Table>().Single();
        read.Rows[0].Cells[0].PreferredWidth.Should().BeNull(); read.Rows[0].Cells[0].GridSpan.Should().Be(2);
        read.Rows[0].Cells[1].PreferredWidth.Should().Be(new TableCellPreferredWidth(TableCellWidthKind.Auto));
        read.Rows[0].Cells[2].PreferredWidth.Should().Be(new TableCellPreferredWidth(TableCellWidthKind.Nil));
        read.Rows[0].Cells[0].NestedTables.Single().Rows[0].Cells[0].PreferredWidth.Should().Be(new TableCellPreferredWidth(TableCellWidthKind.Percent, 62.5));
    }

    private static byte[] Write(TextDocument document)
    {
        using var output = new MemoryStream(); DocxWriter.Write(document, output); return output.ToArray();
    }
}
