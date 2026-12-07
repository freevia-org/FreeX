using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class TrackedParagraphStyleMetadataTests
{
    private static readonly XNamespace W = Ooxml.W;
    private static readonly XNamespace OfficeR = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PriorLogicalIndentDirectionUsesPriorStyleRatherThanCurrentStyle(bool previousRtl)
    {
        var document = new TextDocument();
        document.Styles.Add("Prior", new DocumentStyle { Id = "Prior", Name = "Prior direction",
            Paragraph = ParagraphFormatting.Default with { Rtl = previousRtl, RtlIsSet = true } });
        document.Styles.Add("Current", new DocumentStyle { Id = "Current", Name = "Current direction",
            Paragraph = ParagraphFormatting.Default with { Rtl = !previousRtl, RtlIsSet = true } });
        var previous = ParagraphFormatting.Default with { LogicalIndents = new(18, 36), IndentLeftPt = 42,
            IndentRightPt = 36, IndentLeftIsSet = true, IndentRightIsSet = true };
        var revision = new ParagraphFormatRevision(previous, "Fixture reviewer", "2026-01-01T00:00:00Z")
            { PreviousStyle = new("Prior") };
        var paragraph = new Paragraph("Direction") { StyleId = "Current", Formatting = previous,
            ParagraphFormatRevision = revision }; document.Blocks.Add(paragraph);
        var bytes = Write(document); var pPr = Xml(bytes).Descendants(W + "p").Single().Element(W + "pPr")!;
        var prior = pPr.Element(W + "pPrChange")!.Element(W + "pPr")!;
        ((string?)prior.Element(W + "pStyle")!.Attribute(W + "val")).Should().Be("Prior");
        ((string?)pPr.Element(W + "pStyle")!.Attribute(W + "val")).Should().Be("Current");
        ((string?)prior.Element(W + "ind")!.Attribute(W + "start")).Should().Be(previousRtl ? "360" : "840");
        ((string?)prior.Element(W + "ind")!.Attribute(W + "end")).Should().Be(previousRtl ? "840" : "720");
        ((string?)pPr.Element(W + "ind")!.Attribute(W + "start")).Should().Be(previousRtl ? "840" : "360");
        prior.Element(W + "bidi").Should().BeNull(); pPr.Elements().Last().Name.Should().Be(W + "pPrChange");
        var reopened = Read(bytes); var actual = reopened.Blocks.OfType<Paragraph>().Single();
        actual.ParagraphFormatRevision!.PreviousStyle!.StyleId.Should().Be("Prior");
        TrackChanges.RejectAll(reopened); actual.StyleId.Should().Be("Prior");
        var effective = ParagraphStyleCascade.Resolve(reopened, actual);
        effective.Rtl.Should().Be(previousRtl); effective.IndentLeftPt.Should().Be(42);
        effective.IndentRightPt.Should().Be(previousRtl ? 18 : 36);
        paragraph.StyleId.Should().Be("Current"); paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
    }

    [Theory]
    [InlineData("absent", null)]
    [InlineData("missing-val", null)]
    [InlineData("empty", "")]
    [InlineData("whitespace", " ")]
    [InlineData("explicit", "Normal")]
    public void PresentPreviousPropertiesUseTheExistingDirectChildValueConvention(string mode, string? expected)
    {
        var bytes = IndependentInput(mode, false); var document = Read(bytes);
        var paragraph = document.Blocks.OfType<Paragraph>().Single();
        paragraph.StyleId.Should().Be("Heading1"); paragraph.ParagraphFormatRevision.Should().NotBeNull();
        paragraph.ParagraphFormatRevision!.PreviousStyle.Should().NotBeNull();
        paragraph.ParagraphFormatRevision.PreviousStyle!.StyleId.Should().Be(expected);
        var savedPrior = Xml(Write(document)).Descendants(W + "pPrChange").Single().Element(W + "pPr")!;
        ((string?)savedPrior.Element(W + "pStyle")?.Attribute(W + "val")).Should().Be(string.IsNullOrEmpty(expected) ? null : expected);
        TrackChanges.RejectAll(document); paragraph.StyleId.Should().Be(expected);
        paragraph.Runs.Single().Text.Should().Be("Metadata");
    }

    [Fact]
    public void MissingNestedPreviousPropertiesRemainLegacyUnknown()
    {
        var document = Read(IndependentInput("missing-properties", false));
        var paragraph = document.Blocks.OfType<Paragraph>().Single();
        paragraph.ParagraphFormatRevision.Should().NotBeNull();
        paragraph.ParagraphFormatRevision!.PreviousStyle.Should().BeNull();
        paragraph.ParagraphFormatRevision.PreviousParagraphFormatting.Should().Be(ParagraphFormatting.Default);
        TrackChanges.RejectAll(document); paragraph.StyleId.Should().Be("Heading1");
        paragraph.ParagraphFormatRevision.Should().BeNull();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void NestedWordImportRemapsExplicitPriorStyleAndPreservesCapturedAbsence(bool table, bool absent)
    {
        var nestedBytes = IndependentInput(absent ? "absent" : "explicit", table);
        var host = new TextDocument(); host.Blocks.Add(new Paragraph("Host"));
        host.Styles.Add("Normal", new DocumentStyle { Id = "Normal", Name = "Host prior", Run = new RunFormatting { Bold = true } });
        var document = Materialize(host, nestedBytes);
        document.Blocks.Should().NotContain(block => block is AltChunkBlock);
        var paragraph = table ? document.Blocks.OfType<Table>().Single().Rows.Single().Cells.Single().Paragraphs.Single()
            : document.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "Metadata");
        var prior = paragraph.ParagraphFormatRevision; prior.Should().NotBeNull(); prior!.PreviousStyle.Should().NotBeNull();
        var importedPrior = prior.PreviousStyle!.StyleId;
        if (absent) importedPrior.Should().BeNull("captured absence is not replaced by an imported or host default style");
        else
        {
            importedPrior.Should().NotBeNull(); importedPrior.Should().NotBe("Normal");
            document.Styles[importedPrior!].Name.Should().Be("Nested prior");
            document.Styles["Normal"].Name.Should().Be("Host prior");
        }
        var current = paragraph.StyleId; current.Should().NotBeNull();
        var saved = Write(document); var reopened = Read(saved);
        var reopenedParagraph = table ? reopened.Blocks.OfType<Table>().Single().Rows.Single().Cells.Single().Paragraphs.Single()
            : reopened.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "Metadata");
        reopenedParagraph.ParagraphFormatRevision!.PreviousStyle!.StyleId.Should().Be(importedPrior);
        TrackChanges.RejectAll(reopened); reopenedParagraph.StyleId.Should().Be(importedPrior);
        paragraph.StyleId.Should().Be(current); paragraph.ParagraphFormatRevision.Should().BeSameAs(prior);
    }

    private static byte[] IndependentInput(string mode, bool table)
    {
        var document = new TextDocument();
        document.Styles.Add("Normal", new DocumentStyle { Id = "Normal", Name = "Nested prior", Run = new RunFormatting { Italic = true } });
        var paragraph = new Paragraph("Metadata") { StyleId = "Heading1" };
        if (table)
        {
            var model = Table.Create(1, 1); model.Rows[0].Cells[0].Paragraphs.Clear();
            model.Rows[0].Cells[0].Paragraphs.Add(paragraph); document.Blocks.Add(model);
        }
        else document.Blocks.Add(paragraph);
        return EditDocument(Write(document), xml =>
        {
            var source = xml.Descendants(W + "p").Single();
            var properties = source.Element(W + "pPr"); properties?.Remove();
            XElement? style = mode == "absent" ? null : mode == "missing-val" ? new XElement(W + "pStyle")
                : new XElement(W + "pStyle", new XAttribute(W + "val", mode == "empty" ? "" : mode == "whitespace" ? " " : "Normal"));
            source.AddFirst(new XElement(W + "pPr", new XElement(W + "pStyle", new XAttribute(W + "val", "Heading1")),
                new XElement(W + "pPrChange", new XAttribute(W + "id", "5"),
                    new XAttribute(W + "author", "Fixture reviewer"), new XAttribute(W + "date", "2026-01-01T00:00:00Z"),
                    mode == "missing-properties" ? null : new XElement(W + "pPr", style))));
        });
    }
    private static TextDocument Materialize(TextDocument host, byte[] nested)
    {
        using var buffer = new MemoryStream(); buffer.Write(Write(host)); buffer.Position = 0;
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
        {
            var document = ReadXml(zip, "word/document.xml"); var body = document.Root!.Element(W + "body")!;
            var chunk = new XElement(W + "altChunk", new XAttribute(OfficeR + "id", "rIdTrackedChunk"));
            if (body.Element(W + "sectPr") is { } section) section.AddBeforeSelf(chunk); else body.Add(chunk);
            ReplaceXml(zip, "word/document.xml", document);
            var rels = ReadXml(zip, "word/_rels/document.xml.rels");
            rels.Root!.Add(new XElement(R + "Relationship", new XAttribute("Id", "rIdTrackedChunk"),
                new XAttribute("Type", Ooxml.AltChunkRelType), new XAttribute("Target", "tracked.docx")));
            ReplaceXml(zip, "word/_rels/document.xml.rels", rels);
            var types = ReadXml(zip, "[Content_Types].xml");
            types.Root!.Add(new XElement(Ct + "Override", new XAttribute("PartName", "/word/tracked.docx"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml")));
            ReplaceXml(zip, "[Content_Types].xml", types);
            using var target = zip.CreateEntry("word/tracked.docx").Open(); target.Write(nested);
        }
        return Read(buffer.ToArray());
    }
    private static byte[] EditDocument(byte[] bytes, Action<XDocument> edit)
    {
        using var buffer = new MemoryStream(); buffer.Write(bytes); buffer.Position = 0;
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
        { var xml = ReadXml(zip, "word/document.xml"); edit(xml); ReplaceXml(zip, "word/document.xml", xml); }
        return buffer.ToArray();
    }
    private static XDocument ReadXml(ZipArchive zip, string name)
    { using var source = zip.GetEntry(name)!.Open(); return XDocument.Load(source); }
    private static void ReplaceXml(ZipArchive zip, string name, XDocument xml)
    { zip.GetEntry(name)!.Delete(); using var target = zip.CreateEntry(name).Open(); xml.Save(target); }
    private static XDocument Xml(byte[] bytes)
    { using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read); return ReadXml(zip, "word/document.xml"); }
    private static byte[] Write(TextDocument document)
    { using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); return bytes.ToArray(); }
    private static TextDocument Read(byte[] bytes) => DocxReader.Read(new MemoryStream(bytes));
}
