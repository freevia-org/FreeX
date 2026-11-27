namespace FreeW.Core.Model.Tests;

public sealed class EmptyTableHeaderFooterTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EnsurePreservesRunlessTableAndOriginalParagraphAliases(bool footer)
    {
        var table = Table.Create(1, 2);
        table.Rows[0].HeightPt = 60;
        table.Rows[0].HeightRule = TableRowHeightRule.Exact;
        table.Rows[0].Cells[0].ShadingColorHex = "#943634";
        var story = new HeaderFooter { Table = table };
        foreach (var cell in table.Rows[0].Cells) { cell.Paragraphs[0].Runs.Clear(); story.Paragraphs.Add(cell.Paragraphs[0]); }
        var document = TextDocument.CreateEmpty();
        if (footer) document.Footer = story; else document.Header = story;
        story.IsEmpty.Should().BeTrue();
        var clone = DocumentModelCloner.CloneHeaderFooter(story, RevisionClonePolicy.Preserve)!;
        clone.Table.Should().NotBeSameAs(table);
        clone.Paragraphs[1].Should().BeSameAs(clone.Table!.Rows[0].Cells[1].Paragraphs[0]);
        clone.Paragraphs.Should().OnlyContain(p => p.Runs.Count == 0);
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new EnsureHeaderFooterCommand(footer));
        (footer ? document.Footer : document.Header).Should().BeSameAs(story);
        bus.Undo().Should().BeTrue();
        (footer ? document.Footer : document.Header).Should().BeSameAs(story);
        story.Paragraphs[1].Should().BeSameAs(table.Rows[0].Cells[1].Paragraphs[0]);
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
