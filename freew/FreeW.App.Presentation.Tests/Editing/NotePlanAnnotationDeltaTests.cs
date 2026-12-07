using System.Runtime.CompilerServices;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class NotePlanAnnotationDeltaTests
{
    [Theory]
    [InlineData("body", false)]
    [InlineData("body", true)]
    [InlineData("header", false)]
    [InlineData("header", true)]
    [InlineData("note", false)]
    [InlineData("note", true)]
    [InlineData("source", false)]
    [InlineData("source", true)]
    public void ForeignAnchorRefusesBeforeTheBodySibling(string owner, bool redo)
    {
        using var fixture = new Fixture(); fixture.Apply(); if (redo) fixture.Body.Commands.Undo().Should().BeTrue();
        var foreign = new Paragraph("Foreign"); foreign.Runs[0].CommentId = 7;
        if (owner == "body") fixture.Document.Blocks.Add(foreign);
        else if (owner == "header") fixture.Document.Header = new HeaderFooter { Paragraphs = { foreign } };
        else if (owner == "note")
        { var note = new Footnote(99, ""); note.Content.Clear(); note.Content.Add(foreign); fixture.Document.Footnotes[99] = note; }
        else fixture.Note.Content[0].Runs.Add(foreign.Runs[0]);
        fixture.Open.RecordExternalMutation();
        var formatting = fixture.BodyParagraph.Formatting; var texts = fixture.Note.Content.Select(paragraph => paragraph.PlainText).ToArray();

        Action replay = redo ? () => fixture.Body.Commands.Redo() : () => fixture.Body.Commands.Undo();
        replay.Should().Throw<InvalidOperationException>();

        fixture.BodyParagraph.Formatting.Should().Be(formatting);
        fixture.Note.Content.Select(paragraph => paragraph.PlainText).Should().Equal(texts);
        foreign.Runs[0].CommentId.Should().Be(7);
    }

    [Fact]
    public void AForeignResourceRefusesBeforeTheBodySibling()
    {
        using var fixture = new Fixture(); fixture.Apply();
        var foreign = new Comment(7, "Foreign source"); fixture.Document.Comments[7] = foreign; fixture.Open.RecordExternalMutation();
        Action undo = () => fixture.Body.Commands.Undo(); undo.Should().Throw<InvalidOperationException>();
        fixture.BodyParagraph.Formatting.Alignment.Should().Be(TextAlignment.Center);
        fixture.Note.Content.Select(paragraph => paragraph.PlainText).Should().Equal("X", "Y");
        fixture.Document.Comments[7].Should().BeSameAs(foreign);
    }

    [Fact]
    public void ADetachedCertifiedAfterNodeCannotBeAdoptedByAnotherStory()
    {
        using var fixture = new Fixture(); fixture.Apply(); var retainedAfter = fixture.Note.Content[1];
        fixture.Body.Commands.Undo().Should().BeTrue(); fixture.Document.Blocks.Add(retainedAfter); fixture.Open.RecordExternalMutation();
        Action redo = () => fixture.Body.Commands.Redo(); redo.Should().Throw<InvalidOperationException>();
        fixture.BodyParagraph.Formatting.Alignment.Should().Be(TextAlignment.Left);
        fixture.Note.Content.Should().ContainSingle().Which.Should().BeSameAs(fixture.Source);
        fixture.Source.PlainText.Should().Be("A"); fixture.Document.Blocks.Last().Should().BeSameAs(retainedAfter);
    }

    [Fact]
    public void TwoCertifiedPlansCoalesceTheirRealSourceEdgesWithoutAnIntermediatePublication()
    {
        using var fixture = new Fixture(); var before = fixture.Open.GetCommittedState();
        var changed = 0; var receipts = new List<DocumentCommittedTransition>(); fixture.Open.Changed += () => changed++;
        using var subscription = fixture.Open.ObserveCommittedTransitions(receipts.Add, _ => { });
        fixture.Body.Commands.BeginUndoGroup();
        fixture.Paste(fixture.Source, 0, 0, ["X", "Y"]); // The original A survives in the later inserted paragraph.
        fixture.Document.Comments[7].Should().BeSameAs(fixture.Original);
        var later = fixture.Note.Content[1]; later.PlainText.Should().Be("YA");
        fixture.Paste(later, 0, later.PlainText.Length, ["Q", "R"]);
        fixture.Body.Commands.CommitUndoGroup("Two canonical source plans");

        fixture.Note.Content.Select(paragraph => paragraph.PlainText).Should().Equal("X", "Q", "R");
        fixture.Document.Comments.Should().BeEmpty(); changed.Should().Be(1); receipts.Should().ContainSingle();
        var after = fixture.Open.GetCommittedState(); fixture.Body.Commands.Undo().Should().BeTrue();
        fixture.Note.Content.Should().ContainSingle().Which.Should().BeSameAs(fixture.Source);
        fixture.Source.PlainText.Should().Be("A"); fixture.Document.Comments[7].Should().BeSameAs(fixture.Original);
        fixture.Open.GetCommittedState().Identity.Should().Be(before.Identity);
        fixture.Body.Commands.Redo().Should().BeTrue(); fixture.Note.Content.Select(paragraph => paragraph.PlainText).Should().Equal("X", "Q", "R");
        fixture.Document.Comments.Should().BeEmpty(); fixture.Open.GetCommittedState().Identity.Should().Be(after.Identity);
    }

    [Fact]
    public void ReferenceRunsAndBookmarkBoundariesRestoreWithTheActualResource()
    {
        using var fixture = new Fixture(); var reference = AddReference(fixture.Document);
        var originalRuns = reference.Runs.ToArray(); var originalBookmarks = reference.BookmarkBoundaries.ToArray();
        fixture.Apply(); reference.Runs.Should().HaveCount(2); reference.BookmarkBoundaries.Single().RunIndex.Should().Be(1);
        fixture.Body.Commands.Undo().Should().BeTrue();
        reference.Runs.Should().Equal(originalRuns); reference.BookmarkBoundaries.Should().Equal(originalBookmarks);
        fixture.Document.Comments[7].Should().BeSameAs(fixture.Original);
        fixture.Body.Commands.Redo().Should().BeTrue(); reference.Runs.Should().HaveCount(2);
        reference.BookmarkBoundaries.Single().RunIndex.Should().Be(1);
    }

    [Theory]
    [InlineData("cell")]
    [InlineData("header")]
    [InlineData("note")]
    [InlineData("shape")]
    public void NonBodyReferenceParentsPreserveMarkerAndBookmarkUndoRedo(string owner)
    {
        using var fixture = new Fixture(); var (reference, _, _) = AddExternalReference(fixture.Document, owner);
        var runs = reference.Runs.ToArray(); var bookmarks = reference.BookmarkBoundaries.ToArray();
        fixture.Apply(); reference.Runs.Should().HaveCount(2); reference.BookmarkBoundaries.Single().RunIndex.Should().Be(1);
        fixture.Body.Commands.Undo().Should().BeTrue();
        reference.Runs.Should().Equal(runs); reference.BookmarkBoundaries.Should().Equal(bookmarks);
        fixture.Document.Comments[7].Should().BeSameAs(fixture.Original);
        fixture.Body.Commands.Redo().Should().BeTrue(); reference.Runs.Should().HaveCount(2);
        reference.BookmarkBoundaries.Single().RunIndex.Should().Be(1); fixture.Document.Comments.Should().BeEmpty();
    }

    [Theory]
    [InlineData("cell")]
    [InlineData("header")]
    [InlineData("note")]
    [InlineData("shape")]
    public void ForeignNonBodyReferenceParentRefusesBeforeTheBodySibling(string owner)
    {
        using var fixture = new Fixture(); var (_, replace, readParent) = AddExternalReference(fixture.Document, owner);
        fixture.Apply(); replace(); var foreign = readParent(); fixture.Open.RecordExternalMutation();
        Action undo = () => fixture.Body.Commands.Undo(); undo.Should().Throw<InvalidOperationException>();
        fixture.BodyParagraph.Formatting.Alignment.Should().Be(TextAlignment.Center);
        fixture.Note.Content.Select(paragraph => paragraph.PlainText).Should().Equal("X", "Y");
        readParent().Should().BeSameAs(foreign); fixture.Document.Comments.Should().BeEmpty();
    }

    [Fact]
    public void AReplacedReferenceParagraphRefusesBeforeTheBodySibling()
    {
        using var fixture = new Fixture(); var reference = AddReference(fixture.Document); fixture.Apply();
        var replacement = new Paragraph(reference.PlainText); fixture.Document.Blocks[2] = replacement; fixture.Open.RecordExternalMutation();
        Action undo = () => fixture.Body.Commands.Undo(); undo.Should().Throw<InvalidOperationException>();
        fixture.BodyParagraph.Formatting.Alignment.Should().Be(TextAlignment.Center);
        fixture.Document.Blocks[2].Should().BeSameAs(replacement); replacement.PlainText.Should().Be("RS");
    }

    [Fact]
    public void RollbackNeverOverwritesAForeignPublishedReferenceSnapshot()
    {
        using var fixture = new Fixture(); var reference = AddReference(fixture.Document);
        using var scope = fixture.Body.Commands.BeginCommandScope(); fixture.Apply();
        var foreign = new Run("Foreign"); reference.Runs.Add(foreign);
        var bookmark = new BookmarkBoundary("foreign", BookmarkBoundaryKind.Start, 2, "Foreign"); reference.BookmarkBoundaries.Add(bookmark);
        var runs = reference.Runs.ToArray(); var bookmarks = reference.BookmarkBoundaries.ToArray();

        scope.Rollback().Should().NotBeEmpty();

        reference.Runs.Should().Equal(runs); reference.BookmarkBoundaries.Should().Equal(bookmarks);
        fixture.Open.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
    }

    [Fact]
    public void ACacheFailureAfterPostPlanCleanupRestoresSourceResourcesAndReferences()
    {
        using var fixture = new Fixture(); var reference = AddReference(fixture.Document);
        var originalRuns = reference.Runs.ToArray(); var originalBookmarks = reference.BookmarkBoundaries.ToArray();
        var before = fixture.Open.GetCommittedState(); var failure = new InvalidOperationException("Synthetic post-plan cache failure");
        var callbacks = 0; var receipts = new List<DocumentCommittedTransition>();
        using var subscription = fixture.Open.ObserveCommittedTransitions(receipts.Add, _ => { });
        using var scope = fixture.Body.Commands.BeginCommandScope(() => { if (++callbacks == 3) throw failure; });

        Action paste = () => fixture.Paste(fixture.Source, 0, 1, ["X", "Y"]);
        paste.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(failure);
        scope.Rollback().Should().BeEmpty();

        callbacks.Should().BeGreaterThanOrEqualTo(3);
        fixture.Note.Content.Should().ContainSingle().Which.Should().BeSameAs(fixture.Source);
        fixture.Source.PlainText.Should().Be("A"); fixture.Document.Comments[7].Should().BeSameAs(fixture.Original);
        reference.Runs.Should().Equal(originalRuns); reference.BookmarkBoundaries.Should().Equal(originalBookmarks);
        receipts.Should().BeEmpty(); fixture.Open.GetCommittedState().Identity.Should().Be(before.Identity);
    }

    [Fact]
    public void AcceptedDeltaDoesNotRetainUnrelatedRemovedCommentPayloads()
    {
        using var fixture = new Fixture(); var weak = ApplyAndRemoveUnrelated(fixture);
        for (var attempt = 0; attempt < 8 && weak.IsAlive; attempt++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
        weak.IsAlive.Should().BeFalse(); fixture.Body.Commands.CanUndo.Should().BeTrue(); GC.KeepAlive(fixture);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ApplyAndRemoveUnrelated(Fixture fixture)
    {
        var unrelated = new Comment(99, new string('u', 128 * 1024)); fixture.Document.Comments[99] = unrelated;
        fixture.Apply(); var weak = new WeakReference(unrelated); fixture.Document.Comments.Remove(99); fixture.Open.RecordExternalMutation(); return weak;
    }
    private static Paragraph AddReference(TextDocument document)
    {
        var paragraph = Reference(); document.Blocks.Add(paragraph); return paragraph;
    }
    private static Paragraph Reference()
    {
        var paragraph = new Paragraph("R"); paragraph.Runs.Add(new Run("") { CommentId = 7, IsCommentReference = true }); paragraph.Runs.Add(new Run("S"));
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("tail", BookmarkBoundaryKind.Start, 2, "Tail")); return paragraph;
    }
    private static (Paragraph Reference, Action Replace, Func<object> Parent) AddExternalReference(TextDocument document, string owner)
    {
        var reference = Reference();
        if (owner == "cell")
        {
            var root = Table.Create(1, 1); var nested = TableWith(reference);
            root.Rows[0].Cells[0].NestedTables.Add(nested); root.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(0); document.Blocks.Add(root);
            return (reference, () => nested.Rows[0].Cells[0] = TableWith(new Paragraph("RS")).Rows[0].Cells[0], () => nested.Rows[0].Cells[0]);
        }
        if (owner == "header")
        {
            document.Header = HeaderFooter.FromOrderedBlocks([TableWith(reference), new Paragraph("Tail")]);
            return (reference, () => document.Header = HeaderFooter.FromOrderedBlocks([TableWith(new Paragraph("RS")), new Paragraph("Tail")]), () => document.Header!);
        }
        if (owner == "note")
        {
            document.Footnotes[99] = Footnote.FromOrderedBlocks(99, [TableWith(reference), new Paragraph("Tail")]);
            return (reference, () => document.Footnotes[99] = Footnote.FromOrderedBlocks(99, [TableWith(new Paragraph("RS")), new Paragraph("Tail")]), () => document.Footnotes[99]);
        }
        var shape = new Shape(); shape.TextParagraphs.Add(reference);
        var group = new DrawingGroup(); group.Children.Add(shape); group.Children.Add(new Shape());
        var host = new Paragraph(); host.Runs.Add(new Run("") { DrawingGroup = group }); document.Blocks.Add(host);
        return (reference, () => { var replacement = new Shape(); replacement.TextParagraphs.Add(new Paragraph("RS")); group.Children[0] = replacement; }, () => group.Children[0]);
    }
    private static Table TableWith(Paragraph paragraph)
    { var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(paragraph); return table; }
    private sealed class Fixture : IDisposable
    {
        public TextDocument Document { get; } = new();
        public Paragraph BodyParagraph { get; } = new("BODY");
        public Paragraph Source { get; } = new("A");
        public Footnote Note { get; } = new(55, "");
        public Comment Original { get; } = new(7, "Original source");
        public OpenDocumentEditingSession Open { get; }
        public DocumentEditingSession Body { get; } = new();
        private readonly DocumentEditingSession _noteView = new();
        private readonly IDisposable _bodyLease;
        private readonly IDisposable _noteLease;
        public Fixture()
        {
            Source.Runs[0].CommentId = 7; Document.Comments[7] = Original;
            Note.Content.Clear(); Note.Content.Add(Source); Document.Footnotes[55] = Note; Document.Blocks.Add(BodyParagraph);
            var anchor = new Paragraph(); anchor.Runs.Add(new Run("") { FootnoteId = 55 }); Document.Blocks.Add(anchor);
            Open = new(Document); _bodyLease = Open.AttachBodyView(Body); _noteLease = Open.AttachNoteView(_noteView, new TextDocument(), 55, true);
        }
        public void Paste(Paragraph paragraph, int from, int to, string[] lines)
        {
            var owner = NoteStoryOwner.Capture(Document, 55, true);
            var start = PointAt(paragraph, from); var end = PointAt(paragraph, to);
            var plan = NoteEditorPlanner.PasteLines(owner.ParagraphAddress(paragraph), start, end, lines);
            plan.Should().NotBeNull(); NoteAnnotationCleanupPlanner.Execute(plan!, _noteView.Commands, "Paste canonical note lines");
        }
        private static NoteTextPoint PointAt(Paragraph paragraph, int offset)
        {
            var position = 0;
            for (var index = 0; index < paragraph.Runs.Count; index++)
            {
                var run = paragraph.Runs[index];
                if (offset >= position && offset <= position + run.Text.Length)
                {
                    var point = new NoteTextPoint(run, index, offset - position);
                    NoteLiteralEditPlanner.TryOffset(paragraph, point, out var roundTrip).Should().BeTrue();
                    roundTrip.Should().Be(offset); return point;
                }
                position += run.Text.Length;
            }
            throw new InvalidOperationException("The synthetic literal test range is outside its source runs.");
        }
        public void Apply()
        {
            Body.Commands.BeginUndoGroup(); Paste(Source, 0, 1, ["X", "Y"]);
            Body.Commands.Execute(new SourceBoundParagraphFormattingCommand(ParagraphFormattingTarget.ForBody(Document, 0, BodyParagraph),
                BodyParagraph.Formatting with { Alignment = TextAlignment.Center }));
            Body.Commands.CommitUndoGroup("Canonical plan and later body sibling");
        }
        public void Dispose() { _noteLease.Dispose(); _bodyLease.Dispose(); Open.Dispose(); }
    }
}
