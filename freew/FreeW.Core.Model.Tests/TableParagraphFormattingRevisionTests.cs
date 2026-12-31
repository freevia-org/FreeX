namespace FreeW.Core.Model.Tests;

public sealed class TableParagraphFormattingRevisionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FormattingTracksAndRestoresRevisionAndNumbering(bool recursive)
    {
        var (context, paragraph) = CreateContext();
        context.Document.TrackRevisions = true;
        var original = paragraph.Formatting;
        var numbering = paragraph.PreservedNumbering;
        var bus = new DocumentCommandBus(context);
        var updated = original with { ListKind = ListKind.Bullet, Alignment = TextAlignment.Center };
        IDocumentCommand command = recursive
            ? new SetTableParagraphFormattingCommand(0, new TableParagraphAddress(0, 0, 0), updated)
            : new SetCellParagraphFormattingCommand(0, 0, 0, 0, updated);

        bus.Execute(command);
        paragraph.Formatting.Should().Be(updated);
        paragraph.PreservedNumbering.Should().BeNull();
        paragraph.ParagraphFormatRevision.Should().NotBeNull();
        paragraph.ParagraphFormatRevision!.PreviousParagraphFormatting.Should().Be(original);
        paragraph.ParagraphFormatRevision.Author.Should().Be("Reviewer");

        bus.Undo().Should().BeTrue();
        paragraph.Formatting.Should().Be(original);
        paragraph.PreservedNumbering.Should().Be(numbering);
        paragraph.ParagraphFormatRevision.Should().BeNull();
        bus.Redo().Should().BeTrue();
        paragraph.Formatting.Should().Be(updated);
        paragraph.PreservedNumbering.Should().BeNull();
        paragraph.ParagraphFormatRevision.Should().NotBeNull();

        RevisionResolutionCoordinator.RejectAll(bus, context.Document).Should().BeTrue();
        paragraph.Formatting.Should().Be(original);
        paragraph.ParagraphFormatRevision.Should().BeNull();
        bus.Undo().Should().BeTrue();
        paragraph.Formatting.Should().Be(updated);
        paragraph.ParagraphFormatRevision.Should().NotBeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnrelatedFormattingPreservesNumberingAndHonorsTrackingPolicy(bool recursive)
    {
        var (context, paragraph) = CreateContext();
        context.Document.TrackRevisions = true;
        context.Document.DoNotTrackFormatting = true;
        var numbering = paragraph.PreservedNumbering;
        var updated = paragraph.Formatting with { KeepWithNext = true };
        var bus = new DocumentCommandBus(context);
        bus.Execute(recursive
            ? new SetTableParagraphFormattingCommand(0, new TableParagraphAddress(0, 0, 0), updated)
            : new SetCellParagraphFormattingCommand(0, 0, 0, 0, updated));
        paragraph.PreservedNumbering.Should().Be(numbering);
        paragraph.ParagraphFormatRevision.Should().BeNull();
        bus.Undo().Should().BeTrue();
        paragraph.PreservedNumbering.Should().Be(numbering);
    }

    private static (Context Context, Paragraph Paragraph) CreateContext()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var table = Table.Create(1, 1);
        var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
        paragraph.PreservedNumbering = new PreservedNumbering(12, 0);
        document.Blocks.Add(table);
        return (new Context(document), paragraph);
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
        public string RevisionAuthor => "Reviewer";
    }
}
