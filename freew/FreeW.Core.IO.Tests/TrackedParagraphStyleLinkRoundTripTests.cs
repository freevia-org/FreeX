using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class TrackedParagraphStyleLinkRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AuthoredStyleOnlyChangeWritesCurrentAndPreviousParagraphStyle(bool oldStyleAbsent)
    {
        var oldStyle = oldStyleAbsent ? null : "Normal";
        var document = Create(oldStyle);
        var paragraph = (Paragraph)document.Blocks[0];
        var rawFormatting = paragraph.Formatting;
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new SetParagraphStyleCommand(0, "Heading1"));
        paragraph.ParagraphFormatRevision.Should().NotBeNull();
        var bytes = Write(document);
        var pPr = DocumentXml(bytes).Root!.Element(W + "body")!.Element(W + "p")!.Element(W + "pPr")!;
        ((string?)pPr.Element(W + "pStyle")?.Attribute(W + "val")).Should().Be("Heading1");
        var change = pPr.Element(W + "pPrChange");
        change.Should().NotBeNull();
        pPr.Elements().Last().Should().BeSameAs(change);
        ((string?)change!.Element(W + "pPr")!.Element(W + "pStyle")?.Attribute(W + "val")).Should().Be(oldStyle);
        ((string?)change.Attribute(W + "author")).Should().Be("Fixture reviewer");
        paragraph.Formatting.Should().BeSameAs(rawFormatting);
        paragraph.StyleId.Should().Be("Heading1");

        var reopened = Read(bytes);
        TrackChanges.RejectAll(reopened);
        ((Paragraph)reopened.Blocks[0]).StyleId.Should().Be(oldStyle);
        ((Paragraph)Read(Write(reopened)).Blocks[0]).StyleId.Should().Be(oldStyle);
        DocumentXml(Write(reopened)).Descendants(W + "pPrChange").Should().BeEmpty();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void IndependentPriorPropertiesKeepStyleAndDirectFormattingThroughResolution(bool oldStyleAbsent, bool accept)
    {
        var oldStyle = oldStyleAbsent ? null : "Normal";
        var document = Read(IndependentInput(oldStyle));
        var paragraph = (Paragraph)document.Blocks[0];
        paragraph.StyleId.Should().Be("Heading1");
        paragraph.Formatting.Alignment.Should().Be(TextAlignment.Center);
        paragraph.Formatting.SpaceAfterPt.Should().Be(12);
        paragraph.ParagraphFormatRevision.Should().NotBeNull();
        paragraph.ParagraphFormatRevision!.PreviousParagraphFormatting.Alignment.Should().Be(TextAlignment.Left);
        paragraph.ParagraphFormatRevision.PreviousParagraphFormatting.SpaceAfterPt.Should().Be(6);
        paragraph.ParagraphFormatRevision.Author.Should().Be("Fixture reviewer");
        paragraph.ParagraphFormatRevision.DateXml.Should().Be("2026-01-01T00:00:00Z");

        var saved = Write(document);
        var previous = DocumentXml(saved).Descendants(W + "pPrChange").Single().Element(W + "pPr")!;
        ((string?)previous.Element(W + "pStyle")?.Attribute(W + "val")).Should().Be(oldStyle,
            "a reader/writer cycle must preserve independently authored prior pStyle, including absence");
        var reopened = Read(saved);
        if (accept) TrackChanges.AcceptAll(reopened); else TrackChanges.RejectAll(reopened);
        var resolved = (Paragraph)Read(Write(reopened)).Blocks[0];
        resolved.StyleId.Should().Be(accept ? "Heading1" : oldStyle);
        resolved.Formatting.Alignment.Should().Be(accept ? TextAlignment.Center : TextAlignment.Left);
        resolved.Formatting.SpaceAfterPt.Should().Be(accept ? 12 : 6);
        resolved.ParagraphFormatRevision.Should().BeNull();
        resolved.Runs.Single().Text.Should().Be("Body style link");
        resolved.Runs.Single().StyleId.Should().Be("Emphasis");
        paragraph.StyleId.Should().Be("Heading1", "saving and resolving a reopened document must not mutate the source");
        paragraph.ParagraphFormatRevision.Should().NotBeNull();
    }

    [Fact]
    public void LegacyDirectFormattingRevisionPreservesItsUnchangedNamedStyleAfterReopen()
    {
        var document = Create("Heading1");
        var paragraph = (Paragraph)document.Blocks[0];
        paragraph.ParagraphFormatRevision = new ParagraphFormatRevision(paragraph.Formatting,
            "Fixture reviewer", "2026-01-01T00:00:00Z");
        paragraph.Formatting = paragraph.Formatting with { Alignment = TextAlignment.Center };
        var reopened = Read(Write(document));
        TrackChanges.RejectAll(reopened);
        var resolved = (Paragraph)Read(Write(reopened)).Blocks[0];
        resolved.StyleId.Should().Be("Heading1");
        resolved.Formatting.Alignment.Should().Be(TextAlignment.Left);
        resolved.Formatting.SpaceAfterPt.Should().Be(6);
        resolved.ParagraphFormatRevision.Should().BeNull();
    }

    private static TextDocument Create(string? style)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        document.TrackRevisions = true; document.DoNotTrackFormatting = false;
        var paragraph = new Paragraph { StyleId = style,
            Formatting = ParagraphFormatting.Default with { SpaceAfterPt = 6, SpaceAfterIsSet = true } };
        paragraph.Runs.Add(new Run("Body style link") { StyleId = "Emphasis" });
        document.Blocks.Add(paragraph); return document;
    }

    private static byte[] IndependentInput(string? oldStyle)
    {
        // Use the real package writer for relationships/styles, then independently author only the
        // paragraph XML under test. Expected prior linkage is not obtained from FreeW's revision writer.
        using var buffer = new MemoryStream();
        var initial = Write(Create("Heading1")); buffer.Write(initial); buffer.Position = 0;
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("word/document.xml")!;
            XDocument xml;
            using (var stream = entry.Open()) xml = XDocument.Load(stream);
            var paragraph = xml.Root!.Element(W + "body")!.Element(W + "p")!;
            paragraph.Element(W + "pPr")?.Remove();
            paragraph.AddFirst(new XElement(W + "pPr",
                new XElement(W + "pStyle", new XAttribute(W + "val", "Heading1")),
                new XElement(W + "spacing", new XAttribute(W + "after", "240")),
                new XElement(W + "jc", new XAttribute(W + "val", "center")),
                new XElement(W + "pPrChange", new XAttribute(W + "id", "5"),
                    new XAttribute(W + "author", "Fixture reviewer"), new XAttribute(W + "date", "2026-01-01T00:00:00Z"),
                    new XElement(W + "pPr",
                        oldStyle is null ? null : new XElement(W + "pStyle", new XAttribute(W + "val", oldStyle)),
                        new XElement(W + "spacing", new XAttribute(W + "after", "120")),
                        new XElement(W + "jc", new XAttribute(W + "val", "left"))))));
            entry.Delete();
            using var output = zip.CreateEntry("word/document.xml").Open(); xml.Save(output);
        }
        return buffer.ToArray();
    }

    private static byte[] Write(TextDocument document)
    {
        using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); return bytes.ToArray();
    }

    private static TextDocument Read(byte[] bytes) => DocxReader.Read(new MemoryStream(bytes, writable: false));

    private static XDocument DocumentXml(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        using var input = zip.GetEntry("word/document.xml")!.Open(); return XDocument.Load(input);
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
        public string? RevisionAuthor => "Fixture reviewer";
    }
}
