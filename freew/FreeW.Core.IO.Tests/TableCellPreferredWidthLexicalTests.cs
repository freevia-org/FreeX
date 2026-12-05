using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed class TableCellPreferredWidthLexicalTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    // Word CT_TblWidth interpretation: a percentage suffix overrides the type attribute.
    // https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oi29500/d9b4a6f6-8b07-43c5-87f2-34c1238911a4
    [Theory]
    [InlineData("pct")]
    [InlineData("dxa")]
    [InlineData("auto")]
    [InlineData("nil")]
    [InlineData(null)]
    public void PercentageLiteralTakesPrecedenceOverTheDeclaredUnit(string? type)
    {
        var cell = ReadCell(type, "33.3%");
        cell.PreferredWidth.Should().Be(new TableCellPreferredWidth(TableCellWidthKind.Percent, 33.3));
        cell.WidthPt.Should().BeNull("percentages require a table base before they can become points");
    }

    [Theory]
    [InlineData("dxa", "38.1mm", 108)]
    [InlineData("dxa", "3.81cm", 108)]
    [InlineData("dxa", "1.5in", 108)]
    [InlineData("dxa", "108pt", 108)]
    [InlineData("dxa", "9pc", 108)]
    [InlineData("dxa", "9pi", 108)]
    [InlineData(null, "38.1mm", 108)]
    [InlineData(null, "3.81cm", 108)]
    [InlineData(null, "1.5in", 108)]
    [InlineData(null, "108pt", 108)]
    [InlineData(null, "9pc", 108)]
    [InlineData(null, "9pi", 108)]
    public void UniversalMeasurementSuffixIsConvertedToPoints(string? type, string lexical, double points)
    {
        var cell = ReadCell(type, lexical);
        cell.PreferredWidth.Should().NotBeNull();
        cell.PreferredWidth!.Value.Kind.Should().Be(TableCellWidthKind.Points);
        cell.WidthPt.Should().NotBeNull();
        cell.WidthPt!.Value.Should().BeApproximately(points, 1e-10);
    }

    [Theory]
    [InlineData("pct", "2500", TableCellWidthKind.Percent, 50)]
    [InlineData("dxa", "1440", TableCellWidthKind.Points, 72)]
    [InlineData(null, "1440", TableCellWidthKind.Points, 72)]
    [InlineData("dxa", "0", TableCellWidthKind.Points, 0)]
    [InlineData("auto", "0", TableCellWidthKind.Auto, 0)]
    [InlineData("nil", "0", TableCellWidthKind.Nil, 0)]
    [InlineData("pct", "0%", TableCellWidthKind.Percent, 0)]
    public void OrdinaryWidthTokensKeepTheirExistingMeaning(string? type, string lexical, TableCellWidthKind kind, double value)
        => ReadCell(type, lexical).PreferredWidth.Should().Be(new TableCellPreferredWidth(kind, value));

    // The Open XML SDK's CT_TblWidth percentage validator uses -?[0-9]+(\.[0-9]+)?%:
    // https://github.com/dotnet/Open-XML-SDK/blob/main/data/schemas/schemas_openxmlformats_org_wordprocessingml_2006_main.json
    [Theory]
    [InlineData(0)]
    [InlineData(33.3)]
    [InlineData(1e-5)]
    [InlineData(1e20)]
    [InlineData(1e-100)]
    [InlineData(double.Epsilon)]
    [InlineData(double.MaxValue)]
    public void WrittenPercentageUsesSchemaDecimalLexicalFormAndRoundTripsExactly(double value)
    {
        var document = new TextDocument(); var table = Table.Create(1, 1); document.Blocks.Add(table);
        var expected = new TableCellPreferredWidth(TableCellWidthKind.Percent, value);
        table.Rows[0].Cells[0].PreferredWidth = expected;
        using var output = new MemoryStream(); DocxWriter.Write(document, output);
        output.Position = 0;
        using (var zip = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var input = zip.GetEntry("word/document.xml")!.Open();
            var width = XDocument.Load(input).Descendants(W + "tcW").Single();
            var lexical = (string)width.Attribute(W + "w")!;
            ((string?)width.Attribute(W + "type")).Should().Be("pct");
            lexical.Should().MatchRegex(@"\A[0-9]+(\.[0-9]+)?%\z", "ST_Percentage excludes exponent notation");
            double.Parse(lexical[..^1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture).Should().Be(value);
        }
        output.Position = 0;
        DocxReader.Read(output).Blocks.OfType<Table>().Single().Rows[0].Cells[0].PreferredWidth.Should().Be(expected);
        table.Rows[0].Cells[0].PreferredWidth.Should().Be(expected);
    }

    private static TableCell ReadCell(string? type, string lexical)
    {
        var width = new XElement(W + "tcW", new XAttribute(W + "w", lexical));
        if (type is not null) width.Add(new XAttribute(W + "type", type));
        var xml = new XDocument(new XElement(W + "document", new XElement(W + "body",
            new XElement(W + "tbl", new XElement(W + "tblPr"), new XElement(W + "tblGrid", new XElement(W + "gridCol", new XAttribute(W + "w", "2160"))),
                new XElement(W + "tr", new XElement(W + "tc", new XElement(W + "tcPr", width), new XElement(W + "p")))))));
        using var package = new MemoryStream();
        using (var zip = new ZipArchive(package, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var output = zip.CreateEntry("word/document.xml").Open(); xml.Save(output);
        }
        package.Position = 0;
        return DocxReader.Read(package).Blocks.OfType<Table>().Single().Rows[0].Cells[0];
    }
}
