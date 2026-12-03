using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.DocumentView;

public sealed class DocumentNoteReferenceMarkProjectionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AuthoredMarkerKeepsItsSourcePositionStyleAndSemanticNumber(bool endnote)
    {
        const int id = 47;
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        document.DefaultRun = RunFormatting.Default; document.Styles.Clear();
        var body = new Paragraph();
        body.Runs.Add(endnote ? Run.EndnoteReference(id) : Run.FootnoteReference(id));
        document.Blocks.Add(body);
        var options = endnote ? document.EndnoteNumbering : document.FootnoteNumbering;
        options.StartAt = 3; options.NumberFormat = NoteNumberFormat.Decimal;
        var effective = RunFormatting.Default with
        {
            FontFamily = "Carlito", FontSizePt = 16, ColorHex = "#602B80", Bold = true,
            VerticalAlign = VerticalAlign.Baseline,
        };
        document.Styles["marker-character"] = new DocumentStyle
        {
            Id = "marker-character", Name = "Explicit marker character style", Type = StyleType.Character, Run = effective,
        };
        var raw = RunFormatting.Default;
        var marker = new Run(string.Empty, raw)
        {
            NoteReferenceMark = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote,
            StyleId = "marker-character",
        };
        var paragraph = new Paragraph(); paragraph.Runs.AddRange([new Run("before"), marker, new Run("after")]);
        var content = new List<Paragraph>();
        if (endnote) content.Add(new Paragraph("earlier"));
        content.Add(paragraph);
        if (endnote) document.Endnotes[id] = new Endnote(id);
        else document.Footnotes[id] = new Footnote(id);
        if (endnote) document.Endnotes[id].Content.AddRange(content);
        else document.Footnotes[id].Content.AddRange(content);
        var runs = paragraph.Runs.ToArray();

        var region = endnote
            ? DocumentNoteRegionPlanner.BuildEndnoteRegion(document, [id], 1, 400, false)
            : DocumentNoteRegionPlanner.BuildFootnoteRegion(document, [id], 1, 400);
        var row = Assert.Single(region.Rows);
        var projection = row.TextProjection!;
        Assert.NotNull(projection);
        var span = Assert.Single(projection.Spans.Where(item => ReferenceEquals(item.SourceRun, marker)));

        // Establish exact source ownership and raw spelling before the display-policy assertions.
        Assert.Equal(runs, paragraph.Runs); Assert.Same(raw, marker.Formatting);
        Assert.Equal(string.Empty, marker.Text); Assert.Equal("marker-character", marker.StyleId);
        Assert.Same(paragraph, span.SourceParagraph); Assert.Equal(1, span.RunIndex);
        Assert.Equal(effective, span.EffectiveFormatting);
        Assert.Equal(0, span.SourceStartUtf16); Assert.Equal(0, span.SourceLengthUtf16);
        Assert.Equal(endnote ? 1 : 0, span.ParagraphIndex);

        Assert.Equal(endnote ? "earlier" + Environment.NewLine + "before3after" : "before3after", projection.Text);
        Assert.Equal("3", span.DisplayText);
        Assert.Equal((endnote ? "earlier".Length + Environment.NewLine.Length : 0) + "before".Length, span.DisplayStartUtf16);
        Assert.True(span.IsAtomic); Assert.False(span.HasOneToOneSourceMapping);
        Assert.Equal(string.Empty, row.Label); // No second synthesized leading marker.
        Assert.Equal(projection.Text, row.TextRange!.Text);
    }

    [Fact]
    public void MarkerlessLegacyNoteKeepsTheExistingAutomaticLeadingLabel()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var body = new Paragraph(); body.Runs.Add(Run.FootnoteReference(47)); document.Blocks.Add(body);
        document.FootnoteNumbering.StartAt = 3;
        var note = new Footnote(47); note.Content.Add(new Paragraph("legacy text")); document.Footnotes.Add(47, note);

        var row = Assert.Single(DocumentNoteRegionPlanner.BuildFootnoteRegion(document, [47], 1, 400).Rows);

        Assert.Equal("3", row.Label); Assert.Equal("legacy text", row.Text);
        Assert.DoesNotContain(row.TextProjection!.Spans, span => span.SourceRun?.NoteReferenceMark is not null);
    }
}
