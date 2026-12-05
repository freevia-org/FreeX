namespace FreeW.Core.Model.Tests;

public sealed class ParagraphDecorationCompareCopyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BodyComparePreservesRevisedRawIntentAndAnExistingPreviousSnapshot(bool changedText)
    {
        var previous = Formatting();
        var current = previous with
        {
            // Same cached RGB, but a deliberate theme-to-literal edit is distinct raw intent.
            Shading = previous.Shading! with { Background = WordParagraphColor.Literal("010203") },
            BorderDefinition = ParagraphBorder.Cleared with { SourceXml = "<opaque-border/>" },
        };
        var original = new TextDocument();
        original.Blocks.Add(new Paragraph("original content") { Formatting = previous });
        var revised = new TextDocument();
        var source = new Paragraph(changedText ? "revised content" : "original content")
        {
            Formatting = current,
            ParagraphFormatRevision = new(previous, "test-editor", "2026-01-01T00:00:00Z"),
        };
        revised.Blocks.Add(source);

        var result = DocumentCompare.Compare(original, revised, "test-reviewer", "2026-01-02T00:00:00Z");
        var copy = result.Paragraphs.Single();

        copy.Should().NotBeSameAs(source);
        copy.Formatting.Shading.Should().Be(current.Shading);
        copy.Formatting.Shading!.Background!.Theme.Should().BeNull();
        copy.Formatting.Shading.Background.LiteralToken.Should().Be("010203");
        copy.Formatting.Shading.Foreground.Should().Be(previous.Shading!.Foreground);
        copy.Formatting.Shading.SourceXml.Should().Be(previous.Shading.SourceXml);
        copy.Formatting.BorderDefinition.Should().Be(current.BorderDefinition);
        copy.Formatting.Border.Should().BeNull("explicit off is retained as raw border metadata");
        var prior = copy.ParagraphFormatRevision!.PreviousParagraphFormatting;
        prior.Shading.Should().Be(previous.Shading); prior.BorderDefinition.Should().Be(previous.BorderDefinition);
        prior.Shading!.Background!.Theme.Should().Be(previous.Shading.Background!.Theme);
        prior.BorderDefinition!.Edges.Top!.Color!.Theme.Should().Be(previous.BorderDefinition!.Edges.Top!.Color!.Theme);
        source.Formatting.Should().BeSameAs(current);
        original.Paragraphs.Single().Formatting.Should().BeSameAs(previous);
        previous.Shading.Background.Theme.Should().NotBeNull();
    }

    [Fact]
    public void MatchedCellCompareKeepsParagraphDecorationsSeparateFromScalarCellShading()
    {
        var raw = Formatting() with { Shading = ParagraphShading.Nil with { SourceXml = "<opaque-nil/>" } };
        var original = new TextDocument(); var revised = new TextDocument();
        original.Blocks.Add(TableWith("old cell", ParagraphFormatting.Default));
        var source = TableWith("new cell", raw); revised.Blocks.Add(source);

        var result = DocumentCompare.Compare(original, revised, "test-reviewer", "2026-01-02T00:00:00Z");
        var cell = result.Blocks.OfType<Table>().Single().Rows.Single().Cells.Single();
        var paragraph = cell.Paragraphs.Single();

        cell.ShadingColorHex.Should().Be("#C0D0E0", "cell shading remains the existing independent scalar property");
        paragraph.Formatting.Shading.Should().Be(raw.Shading); paragraph.Formatting.Shading!.IsNil.Should().BeTrue();
        paragraph.Formatting.Shading.SourceXml.Should().Be("<opaque-nil/>");
        paragraph.Formatting.BorderDefinition.Should().Be(raw.BorderDefinition);
        paragraph.Formatting.BorderDefinition!.Edges.Right!.StyleToken.Should().Be("nil");
        paragraph.Formatting.BorderDefinition.Edges.Top!.Color!.Theme.Should().Be(raw.BorderDefinition!.Edges.Top!.Color!.Theme);
        paragraph.Formatting.BorderDefinition.Edges.Top.SourceXml.Should().Be(raw.BorderDefinition.Edges.Top.SourceXml);
        source.Rows.Single().Cells.Single().Paragraphs.Single().Formatting.Should().BeSameAs(raw);
    }

    private static Table TableWith(string text, ParagraphFormatting formatting)
    {
        var table = new Table(); var row = new TableRow(); var cell = new TableCell { ShadingColorHex = "#C0D0E0" };
        cell.Paragraphs.Add(new Paragraph(text) { Formatting = formatting }); row.Cells.Add(cell); table.Rows.Add(row);
        return table;
    }

    private static ParagraphFormatting Formatting()
    {
        var background = WordParagraphColor.FromTheme(new("accent1", "010203", "99", "BF"));
        var foreground = WordParagraphColor.FromTheme(new("accent2", "040506"));
        return new ParagraphFormatting
        {
            Shading = new() { PatternToken = "pct20", Background = background, Foreground = foreground, SourceXml = "<opaque-shading/>" },
            BorderDefinition = ParagraphBorder.FromNative(new(
                Top: new() { StyleToken = "double", WidthPt = 2, SpacePt = 3, Color = background, SourceXml = "<opaque-top/>" },
                Right: ParagraphBorderStroke.Nil), "<opaque-border/>"),
        };
    }
}
