using System.Text.Json;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class ReviewStoryCommandTests
{
    public static IEnumerable<object[]> Stories() => new[]
    { "body", "cell", "nested", "header", "footer", "firstHeader", "firstFooter", "evenHeader", "evenFooter",
      "footnote", "endnote", "orderedFootnote", "orderedEndnote", "shape" }
        .SelectMany(story => new[] { true, false }.Select(accept => new object[] { story, accept }));

    [Theory]
    [MemberData(nameof(Stories))]
    public void PublicReviewResolvesTheActualStoryMarkAndRestoresItsContainer(string story, bool accept)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("body"));
        var first = new Paragraph("LEFT ") { StyleId = "Same", MarkRevision = accept ? RevisionKind.Deleted : RevisionKind.Inserted };
        var last = new Paragraph("RIGHT") { StyleId = "Same" };
        first.BookmarkNames.Add("First"); first.BookmarkBoundaries.Add(new("range", BookmarkBoundaryKind.Start, 0, "Range"));
        last.BookmarkNames.Add("Last"); last.BookmarkBoundaries.Add(new("range", BookmarkBoundaryKind.End, 1));
        var paragraphs = Attach(document, story, first, last);
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        var before = Snapshot(document);
        var entry = session.Review.ListRevisions().Should().ContainSingle().Which;
        entry.Paragraph.Should().BeSameAs(first); entry.Run.Should().BeNull();
        var target = session.Review.ResolveRevisionTarget(entry); target.Should().NotBeNull();
        session.Review.TryResolveRevision(target!, accept ? RevisionResolutionAction.Accept : RevisionResolutionAction.Reject).Should().BeTrue();
        paragraphs().Should().Equal(last); last.PlainText.Should().Be("LEFT RIGHT");
        last.BookmarkNames.Should().Equal("First", "Last");
        last.BookmarkBoundaries.Should().Equal(new BookmarkBoundary("range", BookmarkBoundaryKind.Start, 0, "Range"),
            new BookmarkBoundary("range", BookmarkBoundaryKind.End, 2));
        var resolved = Snapshot(document);
        session.Commands.Undo().Should().BeTrue(); Snapshot(document).Should().Be(before);
        paragraphs().Should().Equal(first, last); session.Commands.CanUndo.Should().BeFalse();
        session.Commands.Redo().Should().BeTrue(); Snapshot(document).Should().Be(resolved);
        paragraphs().Should().Equal(last); session.Commands.CanRedo.Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RefusedChildBoundaryMarkKeepsAnExistingRedo(bool accept)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("body"));
        var table = Table.Create(1, 1); document.Blocks.Add(table); var cell = table.Rows[0].Cells[0];
        var first = new Paragraph("FIRST") { MarkRevision = accept ? RevisionKind.Deleted : RevisionKind.Inserted };
        cell.Paragraphs.Clear(); cell.Paragraphs.AddRange([first, new Paragraph("LAST")]);
        cell.NestedTables.Add(Table.Create(1, 1)); cell.NestedTableParagraphOffsets.Add(1);
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        session.Commands.Execute(new ReplaceParagraphRunsCommand(0, paragraph => paragraph.Runs.Insert(0, new Run("seed "))));
        session.Commands.Undo().Should().BeTrue(); session.Commands.CanRedo.Should().BeTrue();
        var before = Snapshot(document); var entry = session.Review.ListRevisions().Should().ContainSingle().Which;
        var target = session.Review.ResolveRevisionTarget(entry); target.Should().NotBeNull();
        session.Review.TryResolveRevision(target!, accept ? RevisionResolutionAction.Accept : RevisionResolutionAction.Reject).Should().BeFalse();
        Snapshot(document).Should().Be(before); session.Commands.CanUndo.Should().BeFalse(); session.Commands.CanRedo.Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReviewThenCellSpliceInOneHistoryGroupSupportsUndoAndRedo(bool accept)
    {
        var document = new TextDocument(); var table = Table.Create(1, 1); document.Blocks.Add(table);
        var cell = table.Rows[0].Cells[0];
        var first = new Paragraph("LEFT ") { MarkRevision = accept ? RevisionKind.Deleted : RevisionKind.Inserted };
        var last = new Paragraph("RIGHT"); cell.Paragraphs.Clear(); cell.Paragraphs.AddRange([first, last]);
        var session = new DocumentEditingSession(); session.LoadDocument(document); var before = Snapshot(document);
        var entry = session.Review.ListRevisions().Should().ContainSingle().Which;
        var target = session.Review.ResolveRevisionTarget(entry); target.Should().NotBeNull();
        session.Commands.BeginUndoGroup();
        session.Review.TryResolveRevision(target!, accept ? RevisionResolutionAction.Accept : RevisionResolutionAction.Reject).Should().BeTrue();
        cell.Paragraphs.Should().Equal(last);
        var splice = SourceBoundCellParagraphSpliceCommand.TryCreate(document, 0, [], 0, 0, 0,
            [last], [new Paragraph("CUT"), new Paragraph("TAIL")]);
        splice.Should().NotBeNull(); session.Commands.Execute(splice!);
        session.Commands.CommitUndoGroup("Review and splice");
        cell.Paragraphs.Should().HaveCount(2); var resolved = Snapshot(document);
        session.Commands.Undo().Should().BeTrue(); Snapshot(document).Should().Be(before);
        session.Commands.CanUndo.Should().BeFalse(); session.Commands.Redo().Should().BeTrue();
        Snapshot(document).Should().Be(resolved); session.Commands.CanRedo.Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(Stories))]
    public void ReviewAndFollowingBodyInsertionReplayEachActualStoryOwner(string story, bool accept)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("body"));
        var first = new Paragraph("LEFT ") { MarkRevision = accept ? RevisionKind.Deleted : RevisionKind.Inserted };
        var last = new Paragraph("RIGHT"); var paragraphs = Attach(document, story, first, last);
        var session = new DocumentEditingSession(); session.LoadDocument(document); var before = Snapshot(document);
        var target = session.Review.ResolveRevisionTarget(session.Review.ListRevisions().Should().ContainSingle().Which);
        target.Should().NotBeNull(); session.Commands.BeginUndoGroup();
        session.Review.TryResolveRevision(target!, accept ? RevisionResolutionAction.Accept : RevisionResolutionAction.Reject).Should().BeTrue();
        session.Commands.Execute(new InsertParagraphCommand(0, new Paragraph("INSERTED")));
        session.Commands.CommitUndoGroup("Review and insert"); var after = Snapshot(document);
        session.Commands.Undo().Should().BeTrue(); Snapshot(document).Should().Be(before);
        paragraphs().Should().Equal(first, last);
        session.Commands.Redo().Should().BeTrue(); Snapshot(document).Should().Be(after);
        last.PlainText.Should().Be("LEFT RIGHT");
    }

    [Theory]
    [InlineData("insert", true)]
    [InlineData("insert", false)]
    [InlineData("delete", true)]
    [InlineData("delete", false)]
    [InlineData("format", true)]
    [InlineData("format", false)]
    public void CreatedFieldRunUsesThePublicReviewTargetOnEveryReplay(string kind, bool accept)
    {
        var document = new TextDocument(); var table = Table.Create(1, 1); document.Blocks.Add(table);
        var cell = table.Rows[0].Cells[0]; var original = cell.Paragraphs.Single();
        var field = new Run("cached-source") { FieldKind = RunFieldKind.PageNumber, FieldLocked = true,
            StyleId = "SourceStyle", Control = new(ContentControlKind.RichText, LockMode: ContentControlLockMode.ControlLocked) };
        if (kind == "format")
        {
            field.Formatting = RunFormatting.Default with { Bold = true };
            // This fixture changes only direct formatting; the complete prior rPr retains rStyle.
            field.FormatRevision = new(RunFormatting.Default, "Fixture", "2026-01-01T00:00:00Z")
                { PreviousStyleId = field.StyleId };
        }
        else field.Revision = kind == "insert" ? RevisionKind.Inserted : RevisionKind.Deleted;
        var payload = new Paragraph(); payload.Runs.Add(field); payload.Runs.Add(new Run(" tail"));
        payload.BookmarkBoundaries.Add(new("field", BookmarkBoundaryKind.Start, 0, "Field"));
        payload.BookmarkBoundaries.Add(new("field", BookmarkBoundaryKind.End, 1));
        var supplied = JsonSerializer.Serialize(payload);
        var session = new DocumentEditingSession(); session.LoadDocument(document); var before = Snapshot(document);
        var splice = SourceBoundCellParagraphSpliceCommand.TryCreate(document, 0, [], 0, 0, 0, [original], [payload]);
        splice.Should().NotBeNull(); session.Commands.BeginUndoGroup(); session.Commands.Execute(splice!);
        var target = session.Review.ResolveRevisionTarget(session.Review.ListRevisions().Should().ContainSingle().Which);
        target.Should().NotBeNull();
        session.Review.TryResolveRevision(target!, accept ? RevisionResolutionAction.Accept : RevisionResolutionAction.Reject).Should().BeTrue();
        session.Commands.CommitUndoGroup("Create field and review");
        var removed = kind == "insert" && !accept || kind == "delete" && accept;
        var output = cell.Paragraphs.Single(); output.PlainText.Should().Be(removed ? " tail" : "cached-source tail");
        if (!removed)
        {
            output.Runs[0].FieldKind.Should().Be(RunFieldKind.PageNumber);
            output.Runs[0].FieldLocked.Should().BeTrue(); output.Runs[0].StyleId.Should().Be("SourceStyle");
            output.Runs[0].Control.Should().BeSameAs(field.Control);
        }
        var after = Snapshot(document);
        for (var cycle = 0; cycle < 2; cycle++)
        {
            session.Commands.Undo().Should().BeTrue(); Snapshot(document).Should().Be(before);
            session.Commands.Redo().Should().BeTrue(); Snapshot(document).Should().Be(after);
            session.Review.ListRevisions().Should().BeEmpty();
        }
        JsonSerializer.Serialize(payload).Should().Be(supplied);
    }

    private static Func<IEnumerable<Paragraph>> Attach(TextDocument document, string location, Paragraph first, Paragraph last)
    {
        if (location == "body") { document.Blocks.Clear(); document.Blocks.AddRange([first, last]); return () => document.Blocks.Cast<Paragraph>(); }
        if (location is "cell" or "nested")
        {
            var table = Table.Create(1, 1); document.Blocks.Add(table); var cell = table.Rows[0].Cells[0];
            if (location == "nested") { var child = Table.Create(1, 1); cell.NestedTables.Add(child); cell.NestedTableParagraphOffsets.Add(0); cell = child.Rows[0].Cells[0]; }
            cell.Paragraphs.Clear(); cell.Paragraphs.AddRange([first, last]); return () => cell.Paragraphs;
        }
        if (location == "shape")
        {
            var shape = new Shape(ShapeKind.TextBox, 100, 50); shape.TextParagraphs.AddRange([first, last]);
            ((Paragraph)document.Blocks[0]).Runs.Add(Run.FromShape(shape)); return () => shape.TextParagraphs;
        }
        if (location is "footnote" or "orderedFootnote")
        {
            var note = location == "orderedFootnote" ? Footnote.FromOrderedBlocks(7, [first, last]) : new Footnote(7);
            if (!note.HasOrderedBlocks) note.Content.AddRange([first, last]); document.Footnotes.Add(7, note);
            ((Paragraph)document.Blocks[0]).Runs.Add(Run.FootnoteReference(7)); return () => note.Content;
        }
        if (location is "endnote" or "orderedEndnote")
        {
            var note = location == "orderedEndnote" ? Endnote.FromOrderedBlocks(9, [first, last]) : new Endnote(9);
            if (!note.HasOrderedBlocks) note.Content.AddRange([first, last]); document.Endnotes.Add(9, note);
            ((Paragraph)document.Blocks[0]).Runs.Add(Run.EndnoteReference(9)); return () => note.Content;
        }
        var header = HeaderFooter.FromOrderedBlocks([first, last]); var slots = document.FinalSectionHeadersFooters;
        switch (location)
        {
            case "header": slots.Header = header; break; case "footer": slots.Footer = header; break;
            case "firstHeader": slots.FirstHeader = header; break; case "firstFooter": slots.FirstFooter = header; break;
            case "evenHeader": slots.EvenHeader = header; break; case "evenFooter": slots.EvenFooter = header; break;
            default: throw new ArgumentOutOfRangeException(nameof(location));
        }
        return () => header.Paragraphs;
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { body = document.Blocks.Cast<object>().ToArray(), slots = document.Sections.Select(section => section.HeadersFooters).ToArray(),
      footnotes = document.Footnotes.OrderBy(pair => pair.Key).ToArray(), endnotes = document.Endnotes.OrderBy(pair => pair.Key).ToArray() });
}
