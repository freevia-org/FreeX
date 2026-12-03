using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class CellBorderAbsenceRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData("top", "none", CellBorderAbsence.None)]
    [InlineData("bottom", "none", CellBorderAbsence.None)]
    [InlineData("left", "none", CellBorderAbsence.None)]
    [InlineData("right", "none", CellBorderAbsence.None)]
    [InlineData("top", "nil", CellBorderAbsence.Nil)]
    [InlineData("bottom", "nil", CellBorderAbsence.Nil)]
    [InlineData("left", "nil", CellBorderAbsence.Nil)]
    [InlineData("right", "nil", CellBorderAbsence.Nil)]
    [InlineData("top", null, CellBorderAbsence.Unspecified)]
    [InlineData("bottom", null, CellBorderAbsence.Unspecified)]
    [InlineData("left", null, CellBorderAbsence.Unspecified)]
    [InlineData("right", null, CellBorderAbsence.Unspecified)]
    public void ImportedEdgeRetainsLiteralTokenAcrossUnrelatedEditAndTwoSaves(
        string name, string? token, CellBorderAbsence expected)
    {
        using var source = new MemoryStream(ImportedFixture(name, token));
        var document = DocxReader.Read(source);
        var cell = document.Blocks.OfType<Table>().Single().Rows[0].Cells[0];
        Absence(cell.Borders!, name).Should().Be(expected);
        cell.Paragraphs[0].Runs.Add(new Run("edited"));
        var first = Write(document);
        var xml = DocumentXml(first);
        var borders = xml.Descendants(W + "tcBorders").Single();
        var writtenToken = borders.Element(W + name)?.Attribute(W + "val")?.Value;
        writtenToken.Should().Be(token);
        var controlName = name == "right" ? "top" : "right";
        borders.Element(W + controlName)!.Attribute(W + "val")!.Value.Should().Be("double");
        using var saved = new MemoryStream(first);
        var reopened = DocxReader.Read(saved);
        Absence(reopened.Blocks.OfType<Table>().Single().Rows[0].Cells[0].Borders!, name)
            .Should().Be(expected);
        var second = DocumentXml(Write(reopened));
        var secondToken = second.Descendants(W + "tcBorders").Single().Element(W + name)?.Attribute(W + "val")?.Value;
        secondToken.Should().Be(token);
    }

    [Fact]
    public void MixedAbsencesOmissionAndPositiveEdgeRemainIndependent()
    {
        var table = Table.Create(1, 2);
        table.Rows[0].Cells[0].Borders = new CellBorders
        {
            TopAbsence = CellBorderAbsence.None, LeftAbsence = CellBorderAbsence.Nil,
            Bottom = new CellBorderEdge(BorderLineStyle.Dashed, "#123456", 1.5),
        };
        var document = new TextDocument();
        document.Blocks.Add(table);
        var bytes = Write(document);
        var borders = DocumentXml(bytes).Descendants(W + "tcBorders").Single();
        borders.Elements().Select(edge => $"{edge.Name.LocalName}:{edge.Attribute(W + "val")?.Value}")
            .Should().Equal("top:none", "left:nil", "bottom:dashed");
        using var stream = new MemoryStream(bytes);
        var read = DocxReader.Read(stream).Blocks.OfType<Table>().Single();
        read.Rows[0].Cells[0].Borders.Should().Be(table.Rows[0].Cells[0].Borders);
        read.Rows[0].Cells[1].Borders.Should().BeNull();
    }

    [Fact]
    public void PositiveEdgeStillTakesPrecedenceWithoutMutatingSourceAbsence()
    {
        var table = Table.Create(1, 1);
        var borders = new CellBorders
        {
            Top = new CellBorderEdge(BorderLineStyle.Double, "#123456", 1.5),
            TopAbsence = CellBorderAbsence.None,
        };
        table.Rows[0].Cells[0].Borders = borders;
        var document = new TextDocument();
        document.Blocks.Add(table);
        var bytes = Write(document);
        var top = DocumentXml(bytes).Descendants(W + "tcBorders").Single().Element(W + "top")!;
        top.Attribute(W + "val")!.Value.Should().Be("double");
        top.Attribute(W + "sz")!.Value.Should().Be("12");
        borders.TopAbsence.Should().Be(CellBorderAbsence.None);
        using var stream = new MemoryStream(bytes);
        var read = DocxReader.Read(stream).Blocks.OfType<Table>().Single().Rows[0].Cells[0].Borders!;
        read.Top.Should().Be(borders.Top);
        read.TopAbsence.Should().Be(CellBorderAbsence.Unspecified);
    }

    [Fact]
    public void NestedCellAbsenceTokensSurviveThePublicDocxPath()
    {
        var table = Table.Create(1, 1);
        var nested = Table.Create(1, 1);
        nested.Rows[0].Cells[0].Borders = new CellBorders
        {
            BottomAbsence = CellBorderAbsence.None, RightAbsence = CellBorderAbsence.Nil,
        };
        table.Rows[0].Cells[0].NestedTables.Add(nested);
        var document = new TextDocument();
        document.Blocks.Add(table);
        using var stream = new MemoryStream(Write(document));
        var read = DocxReader.Read(stream).Blocks.OfType<Table>().Single();
        read.Rows[0].Cells[0].NestedTables.Single().Rows[0].Cells[0].Borders
            .Should().Be(nested.Rows[0].Cells[0].Borders);
    }

    private static CellBorderAbsence Absence(CellBorders borders, string name) => name switch
    {
        "top" => borders.TopAbsence, "bottom" => borders.BottomAbsence,
        "left" => borders.LeftAbsence, "right" => borders.RightAbsence,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    private static byte[] ImportedFixture(string name, string? token)
    {
        var document = new TextDocument();
        document.Blocks.Add(Table.Create(1, 1));
        using var stream = new MemoryStream();
        stream.Write(Write(document));
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("word/document.xml")!;
            XDocument xml;
            using (var input = entry.Open()) xml = XDocument.Load(input);
            var cell = xml.Descendants(W + "tc").Single();
            var properties = cell.Element(W + "tcPr");
            if (properties is null) { properties = new XElement(W + "tcPr"); cell.AddFirst(properties); }
            var borders = new XElement(W + "tcBorders");
            var controlName = name == "right" ? "top" : "right";
            var control = new XElement(W + controlName, new XAttribute(W + "val", "double"),
                new XAttribute(W + "sz", 12), new XAttribute(W + "color", "123456"));
            // CT_TcBorders uses top, left, bottom, right order, even in reader-input fixtures.
            if (name == "right") borders.Add(control);
            if (token is not null) borders.Add(new XElement(W + name, new XAttribute(W + "val", token)));
            if (name != "right") borders.Add(control);
            properties.Add(borders);
            entry.Delete();
            using var output = zip.CreateEntry("word/document.xml").Open();
            xml.Save(output);
        }
        return stream.ToArray();
    }

    private static byte[] Write(TextDocument document)
    {
        using var stream = new MemoryStream();
        DocxWriter.Write(document, stream);
        return stream.ToArray();
    }

    private static XDocument DocumentXml(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        using var entry = zip.GetEntry("word/document.xml")!.Open();
        return XDocument.Load(entry);
    }
}
