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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MoveAcrossHeaderAndNestedShape_UndoRestoresBothHalves(bool accept)
    {
        var (document, paragraphs) = CreateStories();
        var source = paragraphs[0];
        source.Runs.Clear();
        var from = new Run("moved") { Revision = RevisionKind.Deleted, MoveRevisionId = 42 };
        var to = new Run("moved") { Revision = RevisionKind.Inserted, MoveRevisionId = 42 };
        source.Runs.Add(from);
        paragraphs[4].Runs.Add(to);
        var bus = new DocumentCommandBus(new Context(document));
        var entry = RevisionList.Enumerate(document).Single(e => ReferenceEquals(e.Run, from));

        (accept ? RevisionResolutionCoordinator.Accept(bus, document, entry)
            : RevisionResolutionCoordinator.Reject(bus, document, entry)).Should().BeTrue();
        bus.Undo().Should().BeTrue();
        source.Runs.Should().Contain(from);
        paragraphs[4].Runs.Should().Contain(to);
        from.Revision.Should().Be(RevisionKind.Deleted);
        to.Revision.Should().Be(RevisionKind.Inserted);
        bus.Redo().Should().BeTrue();
        RevisionList.Accept(document, entry).Should().BeFalse();
    }

    [Fact]
    public void HeaderTableMark_DoesNotMergeAcrossCells_AndUndoPreservesFlatAliases()
    {
        var table = Table.Create(1, 2);
        var left = table.Rows[0].Cells[0].Paragraphs[0];
        var right = table.Rows[0].Cells[1].Paragraphs[0];
        left.Runs.Add(new Run("left"));
        left.MarkRevision = RevisionKind.Deleted;
        right.Runs.Add(new Run("right"));
        var header = new HeaderFooter { Table = table };
        header.Paragraphs.AddRange([left, right]);
        var document = new TextDocument { Header = header, Footer = header };
        var bus = new DocumentCommandBus(new Context(document));
        var entry = RevisionList.Enumerate(document).First();
        RevisionResolutionCoordinator.Accept(bus, document, entry).Should().BeTrue();
        left.PlainText.Should().Be("left");
        right.PlainText.Should().Be("right");
        bus.Undo().Should().BeTrue();
        header.Paragraphs.Should().Equal(left, right);
        left.MarkRevision.Should().Be(RevisionKind.Deleted);
        bus.Redo().Should().BeTrue();
        left.MarkRevision.Should().Be(RevisionKind.None);
    }

    [Fact]
    public void BulkSnapshot_AccountsForNestedShapeText()
    {
        var (document, paragraphs) = CreateStories();
        paragraphs[4].Runs[0].Text = new string('x', 100_000);
        var type = typeof(RevisionResolutionCoordinator).Assembly
            .GetType("FreeW.Core.Model.AcceptAllRevisionsCommand")!;
        var command = (IDocumentCommand)Activator.CreateInstance(type, nonPublic: true)!;
        command.Apply(new Context(document));
        command.EstimatedBytes.Should().BeGreaterThan(200_000);
        command.Revert(new Context(document));
        paragraphs[4].Runs[0].Text.Length.Should().Be(100_000);
    }

    [Fact]
    public void NestedHeaderTableRevision_IsOwnedAndRestored()
    {
        var table = Table.Create(1, 1);
        var nested = Table.Create(1, 1);
        table.Rows[0].Cells[0].NestedTables.Add(nested);
        var paragraph = nested.Rows[0].Cells[0].Paragraphs[0];
        var run = new Run("nested") { Revision = RevisionKind.Inserted };
        paragraph.Runs.Add(run);
        var header = new HeaderFooter { Table = table };
        header.Paragraphs.AddRange(table.Rows[0].Cells[0].Paragraphs);
        var document = new TextDocument { Header = header };
        var bus = new DocumentCommandBus(new Context(document));
        var entry = RevisionList.Enumerate(document).Single();

        RevisionResolutionCoordinator.Reject(bus, document, entry).Should().BeTrue();
        paragraph.Runs.Should().BeEmpty();
        bus.Undo().Should().BeTrue();
        paragraph.Runs.Should().Contain(run);
        bus.Redo().Should().BeTrue();
        paragraph.Runs.Should().BeEmpty();
        header.Paragraphs.Single().Should().BeSameAs(table.Rows[0].Cells[0].Paragraphs[0]);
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
