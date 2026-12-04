using System.Text.Json;

namespace FreeW.Core.IO.Tests;

public sealed class ParagraphFlowExportContextTests
{
    [Theory]
    [InlineData("rtf")]
    [InlineData("html")]
    [InlineData("odt")]
    public void ListSingleCellAndNestedCellsResolveAgainstTheOriginalDocument(string format)
    {
        var document = Context();
        var list = Source("FLOW_LIST"); list.Formatting = list.Formatting with { ListKind = ListKind.Number };
        document.Blocks.Add(list);
        var single = Table.Create(1, 1); single.Rows[0].Cells[0].Paragraphs.Clear();
        single.Rows[0].Cells[0].Paragraphs.Add(Source("FLOW_SINGLE_CELL")); document.Blocks.Add(single);
        var outer = Table.Create(1, 1); var cell = outer.Rows[0].Cells[0]; cell.Paragraphs.Clear();
        cell.Paragraphs.Add(Source("FLOW_OUTER_CELL"));
        var nested = Table.Create(1, 1); nested.Rows[0].Cells[0].Paragraphs.Clear();
        nested.Rows[0].Cells[0].Paragraphs.Add(Source("FLOW_NESTED_CELL"));
        cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(0); document.Blocks.Add(outer);
        var markers = new[] { "FLOW_LIST", "FLOW_SINGLE_CELL", "FLOW_OUTER_CELL", "FLOW_NESTED_CELL" };
        foreach (var source in Paragraphs(document.Blocks)) AssertFlow(document, source);
        var before = Snapshot(document); var read = RoundTrip(document, format);
        foreach (var marker in markers)
            AssertFlow(read, Paragraphs(read.Blocks).Single(p => p.PlainText.Contains(marker, StringComparison.Ordinal)));
        Snapshot(document).Should().Be(before);
    }

    [Theory]
    [InlineData("html")]
    [InlineData("odt")]
    public void BothNoteKindsUseTheOriginalDocumentDefaultsAndBasedOnStyles(string format)
    {
        var document = Context(); var body = Source("body");
        body.Runs.Add(Run.FootnoteReference(47)); body.Runs.Add(Run.EndnoteReference(49)); document.Blocks.Add(body);
        var footnote = new Footnote(47); footnote.Content.Add(Source("FLOW_FOOTNOTE")); document.Footnotes[47] = footnote;
        var endnote = new Endnote(49); endnote.Content.Add(Source("FLOW_ENDNOTE")); document.Endnotes[49] = endnote;
        AssertFlow(document, footnote.Content.Single()); AssertFlow(document, endnote.Content.Single());
        var before = Snapshot(document); var read = RoundTrip(document, format);
        AssertFlow(read, read.Footnotes.Values.SelectMany(note => note.Content).Single(p => p.PlainText.Contains("FLOW_FOOTNOTE", StringComparison.Ordinal)));
        AssertFlow(read, read.Endnotes.Values.SelectMany(note => note.Content).Single(p => p.PlainText.Contains("FLOW_ENDNOTE", StringComparison.Ordinal)));
        Snapshot(document).Should().Be(before);
    }

    private static TextDocument Context()
    {
        var document = new TextDocument { DefaultParagraph = ParagraphFormatting.Default with { PageBreakBefore = true } };
        document.Styles.Add("FlowBase", new DocumentStyle { Id = "FlowBase", Name = "Flow base",
            Paragraph = ParagraphFormatting.Default with { KeepWithNext = true, KeepLinesTogether = true } });
        document.Styles.Add("FlowLeaf", new DocumentStyle { Id = "FlowLeaf", Name = "Flow leaf", BasedOnStyleId = "FlowBase" });
        return document;
    }
    private static Paragraph Source(string text) => new(text) { StyleId = "FlowLeaf",
        MarkFormatting = RunFormatting.Default with { FontSizePt = 9 } };
    private static void AssertFlow(TextDocument document, Paragraph paragraph)
    {
        var effective = ParagraphStyleCascade.Resolve(document, paragraph);
        effective.PageBreakBefore.Should().BeTrue(); effective.KeepWithNext.Should().BeTrue(); effective.KeepLinesTogether.Should().BeTrue();
    }
    private static IEnumerable<Paragraph> Paragraphs(IEnumerable<Block> blocks)
    {
        foreach (var block in blocks)
            if (block is Paragraph paragraph) yield return paragraph;
            else if (block is Table table)
                foreach (var row in table.Rows)
                    foreach (var cell in row.Cells)
                    {
                        foreach (var child in cell.Paragraphs) yield return child;
                        foreach (var child in Paragraphs(cell.NestedTables)) yield return child;
                    }
    }
    private static TextDocument RoundTrip(TextDocument document, string format)
    {
        using var stream = new MemoryStream();
        if (format == "rtf") RtfWriter.Write(document, stream);
        else if (format == "html") new HtmlFileAdapter().Save(document, stream); else new OdtFileAdapter().Save(document, stream);
        stream.Position = 0;
        return format == "rtf" ? RtfReader.Read(stream) : format == "html" ? new HtmlFileAdapter().Load(stream) : new OdtFileAdapter().Load(stream);
    }
    private static string Snapshot(TextDocument d) => JsonSerializer.Serialize(new
        { Blocks = d.Blocks.Cast<object>().ToArray(), d.DefaultParagraph, d.DefaultRun, d.Styles, d.Footnotes, d.Endnotes });
}
