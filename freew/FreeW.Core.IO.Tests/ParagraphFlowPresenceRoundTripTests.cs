using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class ParagraphFlowPresenceRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData("pageBreakBefore")]
    [InlineData("keepNext")]
    [InlineData("keepLines")]
    public void FalseOverridesSurviveBodyAndStyleXmlReadbackAndOwnerUndoRedo(string field)
    {
        var document = new TextDocument();
        document.DefaultParagraph = Format(field, true, false); // Legacy true remains an authored value.
        document.Styles.Add("FlowBase", new DocumentStyle { Id = "FlowBase", Name = "Flow base", Paragraph = Format(field, true, false) });
        document.Styles.Add("FlowDerived", new DocumentStyle { Id = "FlowDerived", Name = "Flow derived", BasedOnStyleId = "FlowBase", Paragraph = Format(field, false, true) });
        var source = new Paragraph { StyleId = "FlowBase", MarkFormatting = RunFormatting.Default with { FontSizePt = 9 } };
        source.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber });
        source.Runs.Add(new Run(" literal", RunFormatting.Default with { Italic = true }));
        document.Blocks.Add(source); var before = Snapshot(document); var raw = Raw(source);
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new SourceBoundParagraphFormattingCommand(document, 0, source, Format(field, false, true)));
        IsSet(source.Formatting, field).Should().BeTrue(); Value(source.Formatting, field).Should().BeFalse();
        var after = Snapshot(document); Raw(source).Should().Be(raw);
        var bytes = Write(document);
        Token(Xml(bytes, "word/document.xml").Descendants(W + "pPr").First(), field).Should().Be("0");
        var styles = Xml(bytes, "word/styles.xml");
        Token(styles.Descendants(W + "style").Single(e => (string?)e.Attribute(W + "styleId") == "FlowDerived").Element(W + "pPr")!, field).Should().Be("0");
        var read = Read(bytes); var readSource = (Paragraph)read.Blocks[0];
        IsSet(readSource.Formatting, field).Should().BeTrue(); Value(readSource.Formatting, field).Should().BeFalse();
        IsSet(read.Styles["FlowDerived"].Paragraph, field).Should().BeTrue(); Value(read.Styles["FlowDerived"].Paragraph, field).Should().BeFalse();
        Value(read.Styles["FlowBase"].Paragraph, field).Should().BeTrue(); Value(read.DefaultParagraph, field).Should().BeTrue();
        readSource.Runs.Where(r => r.FieldKind == RunFieldKind.PageNumber).Select(r => r.Text).Should().Contain("cached-source");
        Snapshot(document).Should().Be(after, "save/readback must not mutate the source graph");
        bus.Undo().Should().BeTrue(); Snapshot(document).Should().Be(before); bus.CanRedo.Should().BeTrue();
        bus.Redo().Should().BeTrue(); Snapshot(document).Should().Be(after); Raw(source).Should().Be(raw);
        Token(Xml(Write(document), "word/document.xml").Descendants(W + "pPr").First(), field).Should().Be("0");
    }

    [Theory]
    [InlineData("pageBreakBefore")]
    [InlineData("keepNext")]
    [InlineData("keepLines")]
    public void HeaderFooterAndBothNoteKindsPreserveExplicitFalse(string field)
    {
        var document = new TextDocument(); var body = new Paragraph("body");
        body.Runs.Add(Run.FootnoteReference(47)); body.Runs.Add(Run.EndnoteReference(49)); document.Blocks.Add(body);
        document.Header = new HeaderFooter("header"); document.Footer = new HeaderFooter("footer");
        document.Footnotes[47] = new Footnote(47, "footnote"); document.Endnotes[49] = new Endnote(49, "endnote");
        foreach (var paragraph in Stories(document)) paragraph.Formatting = Format(field, false, true);
        var bytes = Write(document);
        using (var stream = new MemoryStream(bytes))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
        {
            var parts = zip.Entries.Where(e => e.FullName.StartsWith("word/header", StringComparison.Ordinal)
                || e.FullName.StartsWith("word/footer", StringComparison.Ordinal)
                || e.FullName is "word/footnotes.xml" or "word/endnotes.xml").ToArray();
            parts.Should().HaveCount(4);
            foreach (var part in parts)
            {
                using var input = part.Open(); var xml = XDocument.Load(input);
                xml.Descendants(W + field).Should().Contain(e => (string?)e.Attribute(W + "val") == "0");
            }
        }
        var read = Read(bytes);
        foreach (var paragraph in Stories(read))
        { IsSet(paragraph.Formatting, field).Should().BeTrue(); Value(paragraph.Formatting, field).Should().BeFalse(); }
        foreach (var paragraph in Stories(Read(Write(read))))
        { IsSet(paragraph.Formatting, field).Should().BeTrue(); Value(paragraph.Formatting, field).Should().BeFalse(); }
    }

    [Theory]
    [InlineData("pageBreakBefore", false)] [InlineData("pageBreakBefore", true)]
    [InlineData("keepNext", false)] [InlineData("keepNext", true)]
    [InlineData("keepLines", false)] [InlineData("keepLines", true)]
    public void DocumentDefaultsRetainValuesWithoutAuthoringThemOnUnformattedParagraphs(string field, bool value)
    {
        var document = new TextDocument { DefaultParagraph = Format(field, value, !value) };
        document.Blocks.Add(new Paragraph("inherits defaults"));
        for (var pass = 0; pass < 2; pass++)
        {
            var bytes = Write(document); var styles = Xml(bytes, "word/styles.xml");
            var token = styles.Root!.Element(W + "docDefaults")!.Element(W + "pPrDefault")!.Element(W + "pPr")!.Element(W + field)!;
            token.Should().NotBeNull(); ((string?)token.Attribute(W + "val")).Should().Be(value ? null : "0");
            Xml(bytes, "word/document.xml").Descendants(W + field).Should().BeEmpty();
            document = Read(bytes); Value(document.DefaultParagraph, field).Should().Be(value); IsSet(document.DefaultParagraph, field).Should().BeTrue();
            var paragraph = (Paragraph)document.Blocks[0]; Value(paragraph.Formatting, field).Should().BeFalse(); IsSet(paragraph.Formatting, field).Should().BeFalse();
        }
    }

    [Theory]
    [InlineData("pageBreakBefore")]
    [InlineData("keepNext")]
    [InlineData("keepLines")]
    public void PreviousTrackedParagraphFormattingKeepsExplicitFalse(string field)
    {
        var document = new TextDocument(); var source = new Paragraph("tracked") { Formatting = Format(field, true, false),
            ParagraphFormatRevision = new ParagraphFormatRevision(Format(field, false, true), "Reviewer", "2026-01-01T00:00:00Z") };
        document.Blocks.Add(source); var bytes = Write(document);
        Token(Xml(bytes, "word/document.xml").Descendants(W + "pPrChange").Single().Element(W + "pPr")!, field).Should().Be("0");
        var previous = ((Paragraph)Read(bytes).Blocks[0]).ParagraphFormatRevision!.PreviousParagraphFormatting;
        IsSet(previous, field).Should().BeTrue(); Value(previous, field).Should().BeFalse();
    }

    [Theory]
    [InlineData("rtf", false)] [InlineData("rtf", true)]
    [InlineData("html", false)] [InlineData("html", true)]
    [InlineData("odt", false)] [InlineData("odt", true)]
    public void InterchangeDirectFlowValuesKeepExplicitPresence(string format, bool value)
    {
        var document = new TextDocument(); var source = new Paragraph("flow metadata") { Formatting = ParagraphFormatting.Default with
            { PageBreakBefore = value, PageBreakBeforeIsSet = true, KeepWithNext = value, KeepWithNextIsSet = true,
                KeepLinesTogether = value, KeepLinesTogetherIsSet = true } };
        document.Blocks.Add(source); using var stream = new MemoryStream();
        if (format == "rtf") RtfWriter.Write(document, stream);
        else if (format == "html") new HtmlFileAdapter().Save(document, stream); else new OdtFileAdapter().Save(document, stream);
        stream.Position = 0;
        var read = format == "rtf" ? RtfReader.Read(stream) : format == "html" ? new HtmlFileAdapter().Load(stream) : new OdtFileAdapter().Load(stream);
        var actual = read.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "flow metadata").Formatting;
        foreach (var field in new[] { "pageBreakBefore", "keepNext", "keepLines" })
        { IsSet(actual, field).Should().BeTrue(); Value(actual, field).Should().Be(value); }
    }

    private static IEnumerable<Paragraph> Stories(TextDocument d) => d.Header!.Paragraphs.Concat(d.Footer!.Paragraphs)
        .Concat(d.Footnotes[47].Content).Concat(d.Endnotes[49].Content);
    private static ParagraphFormatting Format(string field, bool value, bool presence) => field switch
    {
        "pageBreakBefore" => ParagraphFormatting.Default with { PageBreakBefore = value, PageBreakBeforeIsSet = presence },
        "keepNext" => ParagraphFormatting.Default with { KeepWithNext = value, KeepWithNextIsSet = presence },
        "keepLines" => ParagraphFormatting.Default with { KeepLinesTogether = value, KeepLinesTogetherIsSet = presence },
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };
    private static bool Value(ParagraphFormatting p, string field) => field switch
    { "pageBreakBefore" => p.PageBreakBefore, "keepNext" => p.KeepWithNext, "keepLines" => p.KeepLinesTogether, _ => throw new ArgumentOutOfRangeException(nameof(field)) };
    private static bool IsSet(ParagraphFormatting p, string field) => field switch
    { "pageBreakBefore" => p.PageBreakBeforeIsSet, "keepNext" => p.KeepWithNextIsSet, "keepLines" => p.KeepLinesTogetherIsSet, _ => throw new ArgumentOutOfRangeException(nameof(field)) };
    private static byte[] Write(TextDocument d) { using var stream = new MemoryStream(); DocxWriter.Write(d, stream); return stream.ToArray(); }
    private static TextDocument Read(byte[] bytes) { using var stream = new MemoryStream(bytes); return DocxReader.Read(stream); }
    private static XDocument Xml(byte[] bytes, string part) { using var stream = new MemoryStream(bytes); using var zip = new ZipArchive(stream, ZipArchiveMode.Read); using var input = zip.GetEntry(part)!.Open(); return XDocument.Load(input); }
    private static string? Token(XElement pPr, string field) => (string?)pPr.Element(W + field)?.Attribute(W + "val");
    private static string Raw(Paragraph p) => JsonSerializer.Serialize(new { p.StyleId, p.MarkFormatting, Runs = p.Runs.ToArray() });
    private static string Snapshot(TextDocument d) => JsonSerializer.Serialize(new { Blocks = d.Blocks.Cast<object>().ToArray(), d.DefaultParagraph, d.Styles });
    private sealed class Context(TextDocument d) : IDocumentCommandContext { public TextDocument Document => d; }
}
