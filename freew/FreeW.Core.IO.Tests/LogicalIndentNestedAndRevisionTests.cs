using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class LogicalIndentNestedAndRevisionTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace OfficeR = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AltChunkKeepsLogicalDefaultsWhenAStyleOrLaterDirectOffDeterminesDirection(bool directOff)
    {
        var nested = Nested(); nested.DefaultParagraph = Logical(18, 36);
        nested.Styles.Add("NestedRtl", new DocumentStyle { Id = "NestedRtl", Name = "Nested logical direction",
            Paragraph = ParagraphFormatting.Default with { Rtl = true, RtlIsSet = true }, Run = new RunFormatting { Bold = true } });
        var paragraph = new Paragraph("NESTED") { StyleId = "NestedRtl",
            Formatting = directOff ? ParagraphFormatting.Default with { Rtl = false, RtlIsSet = true } : ParagraphFormatting.Default };
        nested.Blocks.Add(paragraph); var raw = paragraph.Formatting; var defaults = nested.DefaultParagraph;
        var imported = Materialize(nested); var actual = imported.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "NESTED");
        AssertIndent(imported, actual, !directOff, directOff ? 18 : 36, directOff ? 36 : 18);
        AssertRunContext(nested, paragraph, imported, actual);
        var reopened = Read(Write(imported)); var reopenedParagraph = reopened.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "NESTED");
        AssertIndent(reopened, reopenedParagraph, !directOff, directOff ? 18 : 36, directOff ? 36 : 18);
        // Changing the actual paragraph direction must still reproject its authored style axes.
        actual.Formatting = actual.Formatting with { Rtl = directOff, RtlIsSet = true };
        AssertIndent(imported, actual, directOff, directOff ? 36 : 18, directOff ? 18 : 36);
        paragraph.Formatting.Should().BeSameAs(raw); nested.DefaultParagraph.Should().BeSameAs(defaults);
        nested.Styles["NestedRtl"].Paragraph.Rtl.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AltChunkKeepsPartialLogicalStyleAxesSeparateFromInheritedDefaults(bool directOff)
    {
        var nested = Nested(); nested.DefaultParagraph = Logical(18, 36);
        nested.Styles.Add("NestedBase", new DocumentStyle { Id = "NestedBase", Name = "Nested logical base",
            Paragraph = ParagraphFormatting.Default with { Rtl = true, RtlIsSet = true }, Run = new RunFormatting { Italic = true } });
        var child = Logical(7, null);
        nested.Styles.Add("NestedChild", new DocumentStyle { Id = "NestedChild", Name = "Nested partial logical child", BasedOnStyleId = "NestedBase", Paragraph = child });
        var paragraph = new Paragraph("PARTIAL") { StyleId = "NestedChild",
            Formatting = directOff ? ParagraphFormatting.Default with { RtlIsSet = true } : ParagraphFormatting.Default };
        nested.Blocks.Add(paragraph); var imported = Materialize(nested);
        var actual = imported.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "PARTIAL");
        AssertIndent(imported, actual, !directOff, directOff ? 7 : 36, directOff ? 36 : 7);
        AssertRunContext(nested, paragraph, imported, actual);
        var reopened = Read(Write(imported));
        AssertIndent(reopened, reopened.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "PARTIAL"), !directOff, directOff ? 7 : 36, directOff ? 36 : 7);
        nested.Styles["NestedChild"].Paragraph.Should().BeSameAs(child); child.LogicalIndents!.EndPt.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AltChunkRetainsHigherLayerPhysicalOverridesWithoutTurningThemIntoLogicalAxes(bool directOff)
    {
        var nested = Nested(); nested.DefaultParagraph = Logical(18, 36);
        nested.Styles.Add("NestedBase", new DocumentStyle { Id = "NestedBase", Name = "Nested physical base",
            Paragraph = ParagraphFormatting.Default with { Rtl = true, RtlIsSet = true } });
        var physical = ParagraphFormatting.Default with { IndentLeftPt = 9, IndentLeftIsSet = true };
        nested.Styles.Add("NestedPhysical", new DocumentStyle { Id = "NestedPhysical", Name = "Nested physical child", BasedOnStyleId = "NestedBase", Paragraph = physical });
        var paragraph = new Paragraph("PHYSICAL") { StyleId = "NestedPhysical",
            Formatting = directOff ? ParagraphFormatting.Default with { RtlIsSet = true } : ParagraphFormatting.Default };
        nested.Blocks.Add(paragraph); var imported = Materialize(nested);
        var actual = imported.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "PHYSICAL");
        AssertIndent(imported, actual, !directOff, 9, directOff ? 36 : 18);
        actual.Formatting = actual.Formatting with { Rtl = directOff, RtlIsSet = true };
        AssertIndent(imported, actual, directOff, 9, directOff ? 18 : 36);
        var reopened = Read(Write(imported));
        AssertIndent(reopened, reopened.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "PHYSICAL"), directOff, 9, directOff ? 18 : 36);
        nested.Styles["NestedPhysical"].Paragraph.Should().BeSameAs(physical); physical.LogicalIndents.Should().BeNull();
    }

    [Fact]
    public void AltChunkWithoutAParagraphStyleStillKeepsItsOwnLogicalDefaultScope()
    {
        var nested = Nested(); nested.DefaultParagraph = Logical(18, 36) with { Rtl = true, RtlIsSet = true };
        nested.Blocks.Add(new Paragraph("DEFAULT_SCOPE")); var imported = Materialize(nested);
        var paragraph = imported.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "DEFAULT_SCOPE");
        AssertIndent(imported, paragraph, true, 36, 18);
        var reopened = Read(Write(imported));
        AssertIndent(reopened, reopened.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "DEFAULT_SCOPE"), true, 36, 18);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void TrackedPreviousPropertiesUseTheirOwnInheritedOrExplicitDirection(bool previousOff, bool currentOff)
    {
        var document = new TextDocument();
        document.Styles.Add("Rtl", new DocumentStyle { Id = "Rtl", Name = "Revision direction",
            Paragraph = ParagraphFormatting.Default with { Rtl = true, RtlIsSet = true } });
        var previous = Logical(18, 36) with { IndentLeftPt = 42, Rtl = false, RtlIsSet = previousOff };
        var current = previous with { Rtl = !currentOff, RtlIsSet = true, SpaceAfterPt = 0, SpaceAfterIsSet = true };
        var revision = new ParagraphFormatRevision(previous, "test-editor", null);
        var paragraph = new Paragraph("REVISION") { StyleId = "Rtl", Formatting = current, ParagraphFormatRevision = revision };
        document.Blocks.Add(paragraph); var bytes = Write(document);
        using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        using (var input = zip.GetEntry("word/document.xml")!.Open())
        {
            var pPr = XDocument.Load(input).Descendants(W + "pPrChange").Single().Element(W + "pPr")!;
            var indent = pPr.Element(W + "ind")!;
            ((string?)indent.Attribute(W + "start")).Should().Be(previousOff ? "840" : "360");
            ((string?)indent.Attribute(W + "end")).Should().Be(previousOff ? "720" : "840");
            if (previousOff) ((string?)pPr.Element(W + "bidi")!.Attribute(W + "val")).Should().Be("0");
            else pPr.Element(W + "bidi").Should().BeNull("an inherited on direction must not become an authored token");
        }
        var reopened = Read(bytes); var actual = reopened.Blocks.OfType<Paragraph>().Single();
        var prior = actual.ParagraphFormatRevision!.PreviousParagraphFormatting;
        var priorParagraph = new Paragraph { StyleId = actual.StyleId, Formatting = prior };
        AssertIndent(reopened, priorParagraph, !previousOff, 42, previousOff ? 36 : 18);
        paragraph.Formatting.Should().BeSameAs(current); paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
        revision.PreviousParagraphFormatting.Should().BeSameAs(previous);
    }

    private static TextDocument Nested() => new()
    { DefaultRun = new RunFormatting { FontFamily = "Nested family", FontSizePt = 14, ColorHex = "#205080" } };
    private static ParagraphFormatting Logical(double? start, double? end) => ParagraphFormatting.Default with
    {
        LogicalIndents = new(start, end), IndentLeftPt = start ?? 0, IndentRightPt = end ?? 0,
        IndentLeftIsSet = start.HasValue, IndentRightIsSet = end.HasValue,
    };
    private static void AssertIndent(TextDocument document, Paragraph paragraph, bool rtl, double left, double right)
    {
        var effective = ParagraphStyleCascade.Resolve(document, paragraph);
        effective.Rtl.Should().Be(rtl); effective.IndentLeftPt.Should().Be(left); effective.IndentRightPt.Should().Be(right);
    }
    private static void AssertRunContext(TextDocument source, Paragraph sourceParagraph, TextDocument target, Paragraph targetParagraph)
    {
        var expected = RunStyleCascade.Resolve(source, sourceParagraph, sourceParagraph.Runs.Single());
        var actual = RunStyleCascade.Resolve(target, targetParagraph, targetParagraph.Runs.Single());
        actual.FontFamily.Should().Be(expected.FontFamily); actual.FontSizePt.Should().Be(expected.FontSizePt);
        actual.Bold.Should().Be(expected.Bold); actual.Italic.Should().Be(expected.Italic);
    }
    private static byte[] Write(TextDocument document)
    { using var stream = new MemoryStream(); DocxWriter.Write(document, stream); return stream.ToArray(); }
    private static TextDocument Read(byte[] bytes)
    { using var stream = new MemoryStream(bytes); return DocxReader.Read(stream); }
    private static TextDocument Materialize(TextDocument nested)
    {
        var host = new TextDocument
        {
            DefaultParagraph = ParagraphFormatting.Default with { IndentLeftPt = 99, IndentRightPt = 77, IndentLeftIsSet = true, IndentRightIsSet = true },
            DefaultRun = new RunFormatting { FontFamily = "Host family", FontSizePt = 9 },
        };
        host.Blocks.Add(new Paragraph("HOST"));
        using var stream = new MemoryStream(); stream.Write(Write(host)); stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var body = ReadXml(zip, "word/document.xml");
            var root = body.Root!.Element(W + "body")!;
            var chunk = new XElement(W + "altChunk", new XAttribute(OfficeR + "id", "rIdLogicalChunk"));
            if (root.Element(W + "sectPr") is { } section) section.AddBeforeSelf(chunk); else root.Add(chunk);
            ReplaceXml(zip, "word/document.xml", body);
            var rels = ReadXml(zip, "word/_rels/document.xml.rels");
            rels.Root!.Add(new XElement(R + "Relationship", new XAttribute("Id", "rIdLogicalChunk"),
                new XAttribute("Type", Ooxml.AltChunkRelType), new XAttribute("Target", "logical.docx")));
            ReplaceXml(zip, "word/_rels/document.xml.rels", rels);
            var types = ReadXml(zip, "[Content_Types].xml");
            types.Root!.Add(new XElement(Ct + "Override", new XAttribute("PartName", "/word/logical.docx"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml")));
            ReplaceXml(zip, "[Content_Types].xml", types);
            using var chunkStream = zip.CreateEntry("word/logical.docx").Open(); chunkStream.Write(Write(nested));
        }
        return Read(stream.ToArray());
    }
    private static XDocument ReadXml(ZipArchive zip, string name)
    { using var input = zip.GetEntry(name)!.Open(); return XDocument.Load(input); }
    private static void ReplaceXml(ZipArchive zip, string name, XDocument xml)
    { zip.GetEntry(name)!.Delete(); using var output = zip.CreateEntry(name).Open(); xml.Save(output); }
}
