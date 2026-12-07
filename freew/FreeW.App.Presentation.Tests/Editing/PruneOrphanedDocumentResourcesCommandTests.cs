using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class PruneOrphanedDocumentResourcesCommandTests
{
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
        if (inNote)
        {
            var foreignNote = new Footnote(99, ""); foreignNote.Content.Clear(); foreignNote.Content.Add(anchor);
            document.Footnotes[99] = foreignNote;
        }
        else document.Blocks.Add(anchor);
        bus.RecordExternalMutation(); var text = ((Paragraph)document.Blocks[0]).PlainText;
        var alignment = ((Paragraph)document.Blocks[0]).Formatting; var state = bus.GetCommittedState();

        Action replay = redo ? () => bus.Redo() : () => bus.Undo();
        replay.Should().Throw<InvalidOperationException>();

        ((Paragraph)document.Blocks[0]).PlainText.Should().Be(text);
        ((Paragraph)document.Blocks[0]).Formatting.Should().Be(alignment); anchor.Runs[0].CommentId.Should().Be(7);
        bus.GetCommittedState().Identity.Should().Be(state.Identity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RealBodyEditsBeforePruningComposeLegalStagedUndoRedo(bool crossParagraph)
    {
        var document = Document(); var source = (Paragraph)document.Blocks[0]; source.Runs[0].CommentId = 7;
        if (crossParagraph) { var second = new Paragraph("CD"); second.Runs[0].CommentId = 7; document.Blocks.Add(second); }
        var resource = Add(document, "comment", 7, 7); var beforeText = document.PlainText;
        var session = new DocumentEditingSession(); session.LoadDocument(document); var bus = session.Commands; var before = bus.GetCommittedState();
        bus.BeginUndoGroup();
        session.TryReplaceBodyText(Range(0, 1, 0, 1), "X", null, out _).Should().BeTrue();
        var end = document.Blocks.Count - 1;
        session.TryDeleteBodyText(Range(0, 0, end, ((Paragraph)document.Blocks[end]).PlainText.Length), out _).Should().BeTrue();
        bus.Execute(new PruneOrphanedDocumentResourcesCommand(document)); bus.CommitUndoGroup("Body and resource edits");
        document.PlainText.Should().BeEmpty(); document.Comments.Should().BeEmpty(); var after = bus.GetCommittedState();

        bus.Undo().Should().BeTrue();

        document.PlainText.Should().Be(beforeText); document.Comments[7].Should().BeSameAs(resource);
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
}
