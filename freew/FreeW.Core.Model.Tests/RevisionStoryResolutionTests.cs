namespace FreeW.Core.Model.Tests;

public class RevisionStoryResolutionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SingleResolution_ReachesEveryStoryAndRestoresOriginalRuns(bool accept)
    {
        var (document, paragraphs) = CreateStories();
        var bus = new DocumentCommandBus(new Context(document));
        var entries = RevisionList.Enumerate(document);
        entries.Should().HaveCount(paragraphs.Length);
        foreach (var entry in entries)
        {
            var run = entry.Run!;
            var resolved = accept
                ? RevisionResolutionCoordinator.Accept(bus, document, entry)
                : RevisionResolutionCoordinator.Reject(bus, document, entry);
            resolved.Should().BeTrue();
            bus.Undo().Should().BeTrue();
            entry.Paragraph.Runs.Any(candidate => ReferenceEquals(candidate, run)).Should().BeTrue();
            run.Revision.Should().Be(RevisionKind.Inserted);
            bus.Redo().Should().BeTrue();
        }
        RevisionList.Enumerate(document).Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BulkUndo_RestoresNonBodyParagraphsRowsAndAliases(bool accept)
    {
        var (document, paragraphs) = CreateStories();
        var header = document.Header!;
        var table = header.Table!;
        var row = table.Rows[0];
        row.RowRevision = accept ? RevisionKind.Deleted : RevisionKind.Inserted;
        var note = document.Footnotes[1];
        var first = note.Content[0];
        var second = new Paragraph("next");
        first.MarkRevision = row.RowRevision;
        note.Content.Add(second);
        var runs = paragraphs.Select(p => p.Runs.ToArray()).ToArray();
        var bus = new DocumentCommandBus(new Context(document));
        (accept ? RevisionResolutionCoordinator.AcceptAll(bus, document)
            : RevisionResolutionCoordinator.RejectAll(bus, document)).Should().BeTrue();
        TrackChanges.HasRevisions(document).Should().BeFalse();
        bus.Undo().Should().BeTrue();
        table.Rows[0].Should().BeSameAs(row);
        header.Paragraphs[0].Should().BeSameAs(row.Cells[0].Paragraphs[0]);
        note.Content.Should().Equal(first, second);
        for (var i = 0; i < paragraphs.Length; i++)
        {
            paragraphs[i].Runs.Should().Equal(runs[i]);
            runs[i].Should().ContainSingle().Which.Revision.Should().Be(RevisionKind.Inserted);
        }
        first.MarkRevision.Should().Be(accept ? RevisionKind.Deleted : RevisionKind.Inserted);
        bus.Redo().Should().BeTrue();
        TrackChanges.HasRevisions(document).Should().BeFalse();
    }

    [Fact]
    public void DetachedOrMismatchedEntryCannotResolveEvenThroughListApi()
    {
        var (document, paragraphs) = CreateStories();
        var entry = RevisionList.Enumerate(document).First();
        var detached = new TextDocument();
        RevisionList.Accept(detached, entry).Should().BeFalse();
        RevisionList.Reject(document, entry with { Kind = RevisionEntryKind.Deletion }).Should().BeFalse();
        entry.Run!.Revision.Should().Be(RevisionKind.Inserted);
    }

    private static (TextDocument Document, Paragraph[] Paragraphs) CreateStories()
    {
        static Paragraph Tracked(string text)
        {
            var p = new Paragraph();
            p.Runs.Add(new Run(text) { Revision = RevisionKind.Inserted });
            return p;
        }

        var headerTable = Table.Create(1, 1);
        var header = headerTable.Rows[0].Cells[0].Paragraphs[0];
        header.Runs.Add(new Run("header") { Revision = RevisionKind.Inserted });
        var story = new HeaderFooter { Table = headerTable };
        story.Paragraphs.Add(header);
        var footer = Tracked("footer");
        var foot = Tracked("footnote");
        var end = Tracked("endnote");
        var box = Tracked("box");
        var inner = new Shape(ShapeKind.TextBox, 100, 50);
        inner.TextParagraphs.Add(box);
        var outer = new Shape(ShapeKind.TextBox, 100, 50);
        var nested = new Paragraph();
        nested.Runs.Add(Run.FromShape(inner));
        outer.TextParagraphs.Add(nested);
        var host = new Paragraph();
        host.Runs.Add(Run.FromShape(outer));
        var document = new TextDocument { Header = story, Footer = new HeaderFooter() };
        document.Footer.Paragraphs.Add(footer);
        var footnote = new Footnote(1);
        footnote.Content.Add(foot);
        document.Footnotes[1] = footnote;
        var endnote = new Endnote(1);
        endnote.Content.Add(end);
        document.Endnotes[1] = endnote;
        document.Blocks.Add(host);
        return (document, [header, footer, foot, end, box]);
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
    }
}
