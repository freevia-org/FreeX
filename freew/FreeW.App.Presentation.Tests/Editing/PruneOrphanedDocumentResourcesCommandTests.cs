using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class PruneOrphanedDocumentResourcesCommandTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LargeOrderedNoteDrawingPayloadIsChargedAndItsOriginalObjectsSurviveReplay(bool endnote)
    {
        var image = new InlineImage(new byte[1024 * 1024], 20, 20)
        {
            NativeArtisticSourceBytes = new byte[256 * 1024],
            ResolvedLinkedImageBytes = new byte[128 * 1024]
        };
        var group = new DrawingGroup(); group.Children.Add(image);
        var shape = new Shape(); var drawingText = new Paragraph(new string('x', 8192));
        drawingText.Runs.Add(new Run("") { DrawingGroup = group }); shape.TextParagraphs.Add(drawingText);
        var cellText = new Paragraph(); cellText.Runs.Add(Run.FromShape(shape));
        var nested = Table.Create(1, 1); nested.Rows[0].Cells[0].Paragraphs.Clear();
        nested.Rows[0].Cells[0].Paragraphs.Add(cellText);
        var table = Table.Create(1, 1); table.Rows[0].Cells[0].NestedTables.Add(nested);
        table.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(0);
        var document = Document(); object note;
        if (endnote) document.Endnotes[7] = (Endnote)(note = Endnote.FromOrderedBlocks(7, [table, new Paragraph("Tail")]));
        else document.Footnotes[7] = (Footnote)(note = Footnote.FromOrderedBlocks(7, [table, new Paragraph("Tail")]));
        var session = new DocumentEditingSession(); session.LoadDocument(document); var bus = session.Commands;
        var command = new PruneOrphanedDocumentResourcesCommand(document);

        command.EstimatedBytes.Should().BeGreaterThanOrEqualTo(image.Bytes.Length
            + image.NativeArtisticSourceBytes.Length + image.ResolvedLinkedImageBytes.Length + 8192 * 2);
        bus.Execute(command); Read(document, endnote ? "endnote" : "footnote", 7).Should().BeNull();
        bus.Undo().Should().BeTrue(); Read(document, endnote ? "endnote" : "footnote", 7).Should().BeSameAs(note);
        group.Children.Single().Should().BeSameAs(image); shape.TextParagraphs.Single().Should().BeSameAs(drawingText);
        bus.Redo().Should().BeTrue(); Read(document, endnote ? "endnote" : "footnote", 7).Should().BeNull();
    }

    [Theory]
    [InlineData("footnote")]
    [InlineData("endnote")]
    [InlineData("comment")]
    public void PruneRestoresTheActualDictionaryKeyAndOriginalObjectOnUndoRedo(string kind)
    {
        var document = Document(); var resource = Add(document, kind, 7, 70);
        var session = new DocumentEditingSession(); session.LoadDocument(document); var bus = session.Commands;
        var before = bus.GetCommittedState();

        bus.Execute(new PruneOrphanedDocumentResourcesCommand(document));

        Read(document, kind, 7).Should().BeNull(); Read(document, kind, 70).Should().BeNull();
        var after = bus.GetCommittedState(); bus.Undo().Should().BeTrue();
        Read(document, kind, 7).Should().BeSameAs(resource); bus.GetCommittedState().Identity.Should().Be(before.Identity);
        bus.Redo().Should().BeTrue(); Read(document, kind, 7).Should().BeNull();
        bus.GetCommittedState().Identity.Should().Be(after.Identity);
    }

    [Fact]
    public void NoActualOrphanAddsNoHistoryTransitionOrIdentity()
    {
        var document = Document(); Add(document, "footnote", 7, 7); Add(document, "endnote", 8, 8); Add(document, "comment", 9, 9);
        var paragraph = (Paragraph)document.Blocks[0];
        paragraph.Runs.AddRange([new Run("") { FootnoteId = 7 }, new Run("") { EndnoteId = 8 }, new Run("Annotation") { CommentId = 9 }]);
        var session = new DocumentEditingSession(); session.LoadDocument(document); var bus = session.Commands;
        var before = bus.GetCommittedState(); var receipts = new List<DocumentCommittedTransition>();
        using var subscription = bus.ObserveCommittedTransitions(receipts.Add, _ => { });

        bus.Execute(new PruneOrphanedDocumentResourcesCommand(document));

        bus.CanUndo.Should().BeFalse(); receipts.Should().BeEmpty(); bus.GetCommittedState().Identity.Should().Be(before.Identity);
    }

    [Theory]
    [InlineData("footnote", false)]
    [InlineData("footnote", true)]
    [InlineData("endnote", false)]
    [InlineData("endnote", true)]
    [InlineData("comment", false)]
    [InlineData("comment", true)]
    public void ForeignSameKeyResourceRefusesWholeReplayBeforeAnyTextSiblingWrites(string kind, bool redo)
    {
        var document = Document(); Add(document, kind, 7, 7); var session = new DocumentEditingSession(); session.LoadDocument(document);
        ApplyGroup(session); var bus = session.Commands;
        if (redo) bus.Undo().Should().BeTrue();
        var foreign = Add(document, kind, 7, 77); bus.RecordExternalMutation();
        var text = document.PlainText; var alignment = ((Paragraph)document.Blocks[0]).Formatting; var before = bus.GetCommittedState();

        Action replay = redo ? () => bus.Redo() : () => bus.Undo();
        replay.Should().Throw<InvalidOperationException>();

        document.PlainText.Should().Be(text); ((Paragraph)document.Blocks[0]).Formatting.Should().Be(alignment);
        Read(document, kind, 7).Should().BeSameAs(foreign); bus.GetCommittedState().Identity.Should().Be(before.Identity);
        bus.CanRedo.Should().Be(redo); bus.CanUndo.Should().Be(!redo);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ForeignAnchorInBodyOrANewNoteRefusesReplayBeforeTextWrites(bool redo, bool inNote)
    {
        var document = Document(); Add(document, "comment", 7, 7); var session = new DocumentEditingSession(); session.LoadDocument(document);
        ApplyGroup(session); var bus = session.Commands; if (redo) bus.Undo().Should().BeTrue();
        var anchor = new Paragraph(); anchor.Runs.Add(new Run("Foreign anchor") { CommentId = 7 });
        Footnote? foreignNote = null;
        if (inNote)
        {
            foreignNote = new Footnote(99, ""); foreignNote.Content.Clear(); foreignNote.Content.Add(anchor);
            document.Footnotes[99] = foreignNote;
        }
        else document.Blocks.Add(anchor);
        bus.RecordExternalMutation(); var text = ((Paragraph)document.Blocks[0]).PlainText;
        var alignment = ((Paragraph)document.Blocks[0]).Formatting; var state = bus.GetCommittedState();

        Action replay = redo ? () => bus.Redo() : () => bus.Undo();
        replay.Should().Throw<InvalidOperationException>();

        ((Paragraph)document.Blocks[0]).PlainText.Should().Be(text);
        ((Paragraph)document.Blocks[0]).Formatting.Should().Be(alignment); anchor.Runs[0].CommentId.Should().Be(7);
        if (inNote) document.Footnotes[99].Should().BeSameAs(foreignNote);
        else document.Blocks.Last().Should().BeSameAs(anchor);
        bus.GetCommittedState().Identity.Should().Be(state.Identity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RealBodyEditsBeforePruningComposeLegalStagedUndoRedo(bool crossParagraph)
    {
        var document = Document(); var source = (Paragraph)document.Blocks[0]; source.Runs[0].CommentId = 7;
        if (crossParagraph) { var second = new Paragraph("CD"); second.Runs[0].CommentId = 7; document.Blocks.Add(second); }
        var resource = Add(document, "comment", 7, 7); var orphan = Add(document, "comment", 8, 8);
        var beforeText = document.PlainText;
        var session = new DocumentEditingSession(); session.LoadDocument(document); var bus = session.Commands; var before = bus.GetCommittedState();
        bus.BeginUndoGroup();
        session.TryReplaceBodyText(Range(0, 1, 0, 1), "X", null, out _).Should().BeTrue();
        var end = document.Blocks.Count - 1;
        session.TryDeleteBodyText(Range(0, 0, end, ((Paragraph)document.Blocks[end]).PlainText.Length), out _).Should().BeTrue();
        bus.Execute(new PruneOrphanedDocumentResourcesCommand(document)); bus.CommitUndoGroup("Body and resource edits");
        document.PlainText.Should().BeEmpty(); document.Comments.Should().BeEmpty(); var after = bus.GetCommittedState();

        bus.Undo().Should().BeTrue();

        document.PlainText.Should().Be(beforeText); document.Comments[7].Should().BeSameAs(resource);
        document.Comments[8].Should().BeSameAs(orphan);
        bus.GetCommittedState().Identity.Should().Be(before.Identity);
        bus.Redo().Should().BeTrue(); document.PlainText.Should().BeEmpty(); document.Comments.Should().BeEmpty();
        bus.GetCommittedState().Identity.Should().Be(after.Identity);
    }

    [Fact]
    public void QuietRollbackRestoresBothSourceTextAndAdmittedResourceObjects()
    {
        var document = Document(); var resource = Add(document, "comment", 7, 7);
        var session = new DocumentEditingSession(); session.LoadDocument(document); var bus = session.Commands;
        var before = bus.GetCommittedState(); using var scope = bus.BeginCommandScope();
        session.TryReplaceBodyText(Range(0, 0, 0, 0), "X", null, out _).Should().BeTrue();
        bus.Execute(new PruneOrphanedDocumentResourcesCommand(document)); document.Comments.Should().BeEmpty();

        scope.Rollback().Should().BeEmpty();

        document.PlainText.Should().Be("AB"); document.Comments[7].Should().BeSameAs(resource);
        bus.CanUndo.Should().BeFalse(); bus.GetCommittedState().Identity.Should().Be(before.Identity);
    }

    [Theory]
    [InlineData("footnote")]
    [InlineData("endnote")]
    [InlineData("comment")]
    public void UnrelatedForeignEntriesSurviveUndoAndRedoWithoutACatalogRebuild(string kind)
    {
        var document = Document(); var original = Add(document, kind, 7, 7);
        var session = new DocumentEditingSession(); session.LoadDocument(document); var bus = session.Commands;
        bus.Execute(new PruneOrphanedDocumentResourcesCommand(document));
        var foreign = Add(document, kind, 99, 99); bus.RecordExternalMutation();

        bus.Undo().Should().BeTrue();

        Read(document, kind, 7).Should().BeSameAs(original); Read(document, kind, 99).Should().BeSameAs(foreign);
        bus.GetCommittedState().Identity.Should().BeNull("old history cannot recover equivalence across the explicit external barrier");
        bus.Redo().Should().BeTrue(); Read(document, kind, 7).Should().BeNull();
        Read(document, kind, 99).Should().BeSameAs(foreign);
    }

    [Fact]
    public void ARealLaterSourceFailureRollsTheResourceDeltaBackWithItsText()
    {
        var document = Document(); var original = Add(document, "comment", 7, 7);
        var session = new DocumentEditingSession(); session.LoadDocument(document); var bus = session.Commands;
        var before = bus.GetCommittedState(); var alignment = ((Paragraph)document.Blocks[0]).Formatting;
        using var scope = bus.BeginCommandScope();
        session.TryReplaceBodyText(Range(0, 0, 0, 0), "X", null, out _).Should().BeTrue();
        bus.Execute(new PruneOrphanedDocumentResourcesCommand(document));
        var fault = new FaultAfterApply(new SetParagraphFormattingCommand(0, alignment with { Alignment = TextAlignment.Center }));

        Action apply = () => bus.Execute(fault);
        apply.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(fault.Failure);
        scope.Rollback().Should().BeEmpty();

        document.PlainText.Should().Be("AB"); ((Paragraph)document.Blocks[0]).Formatting.Should().Be(alignment);
        document.Comments[7].Should().BeSameAs(original); bus.GetCommittedState().Identity.Should().Be(before.Identity);
        bus.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void RefusedRollbackPreservesTheForeignResourceAndLeavesIdentityUncertain()
    {
        var document = Document(); Add(document, "comment", 7, 7);
        var session = new DocumentEditingSession(); session.LoadDocument(document); var bus = session.Commands;
        var receipts = new List<DocumentCommittedTransition>();
        using var subscription = bus.ObserveCommittedTransitions(receipts.Add, _ => { });
        using var scope = bus.BeginCommandScope();
        session.TryReplaceBodyText(Range(0, 0, 0, 0), "X", null, out _).Should().BeTrue();
        bus.Execute(new PruneOrphanedDocumentResourcesCommand(document));
        var foreign = Add(document, "comment", 7, 77);

        scope.Rollback().Should().ContainSingle();

        document.Comments[7].Should().BeSameAs(foreign); document.PlainText.Should().Be("AB");
        bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
        bus.GetCommittedState().Identity.Should().BeNull();
        receipts.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.UncertainMutation);
    }

    private static void ApplyGroup(DocumentEditingSession session)
    {
        var bus = session.Commands; bus.BeginUndoGroup();
        session.TryReplaceBodyText(Range(0, 0, 0, 2), "Changed", null, out _).Should().BeTrue();
        bus.Execute(new PruneOrphanedDocumentResourcesCommand(session.Document));
        bus.Execute(new SetParagraphFormattingCommand(0, ((Paragraph)session.Document.Blocks[0]).Formatting with { Alignment = TextAlignment.Center }));
        bus.CommitUndoGroup("Text resource and later sibling");
    }
    private static object Add(TextDocument document, string kind, int key, int id)
    {
        if (kind == "footnote") { var value = new Footnote(id, "Footnote source"); document.Footnotes[key] = value; return value; }
        if (kind == "endnote") { var value = new Endnote(id, "Endnote source"); document.Endnotes[key] = value; return value; }
        var comment = new Comment(id, "Comment source"); document.Comments[key] = comment; return comment;
    }
    private static object? Read(TextDocument document, string kind, int key) => kind switch
    { "footnote" => document.Footnotes.GetValueOrDefault(key), "endnote" => document.Endnotes.GetValueOrDefault(key), _ => document.Comments.GetValueOrDefault(key) };
    private static DocumentTextRange Range(int startBlock, int startOffset, int endBlock, int endOffset) =>
        new(new(startBlock, startOffset), new(endBlock, endOffset));
    private static TextDocument Document()
    { var document = new TextDocument(); document.Blocks.Add(new Paragraph("AB")); return document; }
    private sealed class FaultAfterApply(IDocumentCommand inner) : IDocumentCommand
    {
        public InvalidOperationException Failure { get; } = new("Synthetic later source failure");
        public string Label => inner.Label;
        public void Apply(IDocumentCommandContext context) { inner.Apply(context); throw Failure; }
        public void Revert(IDocumentCommandContext context) => inner.Revert(context);
    }
}
