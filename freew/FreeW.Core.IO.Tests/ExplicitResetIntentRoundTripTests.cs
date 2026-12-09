using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FreeW.Core.IO.Tests;

public sealed class ExplicitResetIntentRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData("hidden")]
    [InlineData("double-strike")]
    [InlineData("baseline")]
    public void DefaultsStyleChainMarkAndPreviousRevisionRetainIntentWhileOmissionStaysAbsent(string property)
    {
        var (on, reset) = Values(property);
        var document = new TextDocument { DefaultRun = reset };
        document.Styles.Add("Ancestor", new DocumentStyle { Id = "Ancestor", Name = "Ancestor", Run = on });
        document.Styles.Add("Reset", new DocumentStyle { Id = "Reset", Name = "Reset", BasedOnStyleId = "Ancestor", Run = reset });
        document.Styles.Add("Leaf", new DocumentStyle { Id = "Leaf", Name = "Leaf", BasedOnStyleId = "Reset" });
        var omitted = new Run("OMITTED");
        var authored = new Run("RESET", reset);
        var revised = new Run("CURRENT", on)
        {
            FormatRevision = new FormatRevision(reset, "Reviewer", "2026-01-01T00:00:00Z"),
        };
        var paragraph = new Paragraph { StyleId = "Leaf", MarkFormatting = reset, Runs = { omitted, authored, revised } };
        document.Blocks.Add(paragraph);
        var bytes = Write(document);
        using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        {
            var body = Part(zip, "word/document.xml"); var styles = Part(zip, "word/styles.xml");
            var runs = body.Descendants(W + "r").ToArray(); runs.Should().HaveCount(3);
            runs[0].Element(W + "rPr")?.Element(Element(property)).Should().BeNull();
            AssertToken(runs[1].Element(W + "rPr")!, property);
            AssertToken(runs[2].Element(W + "rPr")!.Element(W + "rPrChange")!.Element(W + "rPr")!, property);
            AssertToken(body.Descendants(W + "pPr").Single().Element(W + "rPr")!, property);
            AssertToken(styles.Descendants(W + "docDefaults").Single().Element(W + "rPrDefault")!.Element(W + "rPr")!, property);
            AssertToken(styles.Descendants(W + "style").Single(s => s.Attribute(W + "styleId")?.Value == "Reset").Element(W + "rPr")!, property);
            styles.Descendants(W + "style").Single(s => s.Attribute(W + "styleId")?.Value == "Leaf")
                .Element(W + "rPr")?.Element(Element(property)).Should().BeNull();
        }
        AssertSchema(bytes);
        var reopened = Read(bytes); var restored = reopened.Paragraphs.Single();
        AssertIntent(reopened.DefaultRun, property); AssertIntent(reopened.Styles["Reset"].Run, property);
        reopened.Styles["Leaf"].BasedOnStyleId.Should().Be("Reset");
        AssertOmitted(restored.Runs[0].Formatting, property); AssertIntent(restored.Runs[1].Formatting, property);
        AssertIntent(restored.MarkFormatting!, property); AssertIntent(restored.Runs[2].FormatRevision!.PreviousFormatting, property);
        AssertOff(RunStyleCascade.Resolve(reopened, restored, restored.Runs[0]), property);
        AssertOn(RunStyleCascade.Resolve(reopened, restored, restored.Runs[2]), property);
        restored.Runs.Select(r => r.Text).Should().Equal("OMITTED", "RESET", "CURRENT");
        paragraph.Runs[0].Should().BeSameAs(omitted); paragraph.Runs[1].Should().BeSameAs(authored);
        paragraph.Runs[2].Should().BeSameAs(revised); authored.Formatting.Should().BeSameAs(reset);
    }

    [Theory]
    [InlineData("hidden")]
    [InlineData("double-strike")]
    [InlineData("baseline")]
    public void NestedDocumentStyleMaterializationRetainsAResetAboveAnOnAncestor(string property)
    {
        var (on, reset) = Values(property);
        var nested = new TextDocument { DefaultRun = on };
        nested.Styles.Add("Ancestor", new DocumentStyle { Id = "Ancestor", Name = "Nested ancestor", Run = on });
        nested.Styles.Add("Reset", new DocumentStyle { Id = "Reset", Name = "Nested reset", BasedOnStyleId = "Ancestor", Run = reset });
        nested.Styles.Add("Leaf", new DocumentStyle { Id = "Leaf", Name = "Nested leaf", BasedOnStyleId = "Reset" });
        nested.Blocks.Add(new Paragraph("nested literal") { StyleId = "Leaf" });
        var nestedBytes = Write(nested); AssertSchema(nestedBytes);
        var imported = Read(AuthorHost(nestedBytes)); var paragraph = imported.Paragraphs.Single();
        paragraph.PlainText.Should().Be("nested literal"); paragraph.StyleId.Should().NotBeNull();
        var importedStyle = imported.Styles[paragraph.StyleId!];
        AssertIntent(importedStyle.Run, property); AssertOff(RunStyleCascade.Resolve(imported, paragraph, paragraph.Runs.Single()), property);
        AssertOmitted(paragraph.Runs.Single().Formatting, property);
        var saved = Write(imported); AssertSchema(saved);
        var reopened = Read(saved); var restored = reopened.Paragraphs.Single();
        AssertIntent(reopened.Styles[restored.StyleId!].Run, property);
        AssertOff(RunStyleCascade.Resolve(reopened, restored, restored.Runs.Single()), property);
        nested.Styles["Reset"].Run.Should().BeSameAs(reset);
    }

    private static (RunFormatting On, RunFormatting Reset) Values(string property) => property switch
    {
        "hidden" => (new() { Hidden = true }, new() { ExplicitlyOff = RunToggleOverrides.Hidden }),
        "double-strike" => (new() { DoubleStrikethrough = true }, new() { ExplicitlyOff = RunToggleOverrides.DoubleStrikethrough }),
        "baseline" => (new() { VerticalAlign = VerticalAlign.Superscript }, new() { VerticalAlignExplicitBaseline = true }),
        _ => throw new ArgumentOutOfRangeException(nameof(property)),
    };
    private static XName Element(string property) => W + (property == "hidden" ? "vanish" : property == "double-strike" ? "dstrike" : "vertAlign");
    private static void AssertToken(XElement rPr, string property) =>
        rPr.Element(Element(property))!.Attribute(W + "val")!.Value.Should().Be(property == "baseline" ? "baseline" : "0");
    private static void AssertIntent(RunFormatting value, string property)
    {
        AssertOff(value, property);
        if (property == "hidden") value.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Hidden);
        else if (property == "double-strike") value.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.DoubleStrikethrough);
        else value.VerticalAlignExplicitBaseline.Should().BeTrue();
    }
    private static void AssertOmitted(RunFormatting value, string property)
    {
        if (property == "baseline") value.VerticalAlignExplicitBaseline.Should().BeFalse();
        else (value.ExplicitlyOff & (property == "hidden" ? RunToggleOverrides.Hidden : RunToggleOverrides.DoubleStrikethrough)).Should().Be(RunToggleOverrides.None);
    }
    private static void AssertOn(RunFormatting value, string property)
    {
        if (property == "hidden") value.Hidden.Should().BeTrue();
        else if (property == "double-strike") value.DoubleStrikethrough.Should().BeTrue();
        else value.VerticalAlign.Should().Be(VerticalAlign.Superscript);
    }
    private static void AssertOff(RunFormatting value, string property)
    {
        if (property == "hidden") value.Hidden.Should().BeFalse();
        else if (property == "double-strike") value.DoubleStrikethrough.Should().BeFalse();
        else value.VerticalAlign.Should().Be(VerticalAlign.Baseline);
    }
    private static byte[] Write(TextDocument document) { using var stream = new MemoryStream(); DocxWriter.Write(document, stream); return stream.ToArray(); }
    private static TextDocument Read(byte[] bytes) { using var stream = new MemoryStream(bytes); return DocxReader.Read(stream); }
    private static XDocument Part(ZipArchive zip, string name) { using var stream = zip.GetEntry(name)!.Open(); return XDocument.Load(stream); }
    private static void AssertSchema(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes); using var package = WordprocessingDocument.Open(stream, false);
        new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Select(e => e.Description).Should().BeEmpty();
    }
    private static byte[] AuthorHost(byte[] nested)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            void Xml(string name, string xml) { using var writer = new StreamWriter(zip.CreateEntry(name).Open()); writer.Write(xml); }
            Xml("[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/><Override PartName="/word/nested.docx" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>
                """);
            Xml("_rels/.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="main" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>
                """);
            Xml("word/document.xml", """
                <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><w:body><w:altChunk r:id="nested"/></w:body></w:document>
                """);
            Xml("word/_rels/document.xml.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="nested" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/aFChunk" Target="nested.docx"/></Relationships>
                """);
            using var payload = zip.CreateEntry("word/nested.docx").Open(); payload.Write(nested);
        }
        return stream.ToArray();
    }
}
