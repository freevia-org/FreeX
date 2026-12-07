using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class NoteAnnotationCleanupPlannerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LiteralCleanupUsesCanonicalResourcesAndPreservesTheNoteReplayProtocol(bool footnote)
    {
        var (document, paragraph) = Document(footnote); var original = document.Comments[7];
        using var open = new OpenDocumentEditingSession(document);
        var body = new DocumentEditingSession(); using var bodyLease = open.AttachBodyView(body);
        var note = new DocumentEditingSession(); using var noteLease = open.AttachNoteView(note, new TextDocument(), 55, footnote);
        var before = open.GetCommittedState();

        ApplyGroup(body, note, document, paragraph, footnote);

        paragraph.PlainText.Should().BeEmpty(); document.Comments.Should().BeEmpty(); var after = open.GetCommittedState();
        body.Commands.Undo().Should().BeTrue();
        paragraph.PlainText.Should().Be("A"); document.Comments[7].Should().BeSameAs(original);
        open.GetCommittedState().Identity.Should().Be(before.Identity);
        body.Commands.Redo().Should().BeTrue(); paragraph.PlainText.Should().BeEmpty(); document.Comments.Should().BeEmpty();
        open.GetCommittedState().Identity.Should().Be(after.Identity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AForeignNoteOwnerRefusesWholeReplayBeforeAnUnrelatedBodySibling(bool footnote)
    {
        var (document, paragraph) = Document(footnote);
        using var open = new OpenDocumentEditingSession(document);
        var body = new DocumentEditingSession(); using var bodyLease = open.AttachBodyView(body);
        var note = new DocumentEditingSession(); using var noteLease = open.AttachNoteView(note, new TextDocument(), 55, footnote);
        ApplyGroup(body, note, document, paragraph, footnote);
        object foreign;
        if (footnote) document.Footnotes[55] = (Footnote)(foreign = new Footnote(55, "Foreign source"));
        else document.Endnotes[55] = (Endnote)(foreign = new Endnote(55, "Foreign source"));
        open.RecordExternalMutation();

        Action undo = () => body.Commands.Undo(); undo.Should().Throw<InvalidOperationException>();

        ((Paragraph)document.Blocks[0]).Formatting.Alignment.Should().Be(TextAlignment.Center);
        paragraph.PlainText.Should().BeEmpty(); document.Comments.Should().BeEmpty();
        (footnote ? (object)document.Footnotes[55] : document.Endnotes[55]).Should().BeSameAs(foreign);
        body.Commands.CanUndo.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AForeignSameIdCommentRefusesWholeReplayBeforeAnUnrelatedBodySibling(bool footnote)
    {
        var (document, paragraph) = Document(footnote);
        using var open = new OpenDocumentEditingSession(document);
        var body = new DocumentEditingSession(); using var bodyLease = open.AttachBodyView(body);
        var note = new DocumentEditingSession(); using var noteLease = open.AttachNoteView(note, new TextDocument(), 55, footnote);
        ApplyGroup(body, note, document, paragraph, footnote);
        var foreign = new Comment(7, "Foreign annotation"); document.Comments[7] = foreign; open.RecordExternalMutation();

        Action undo = () => body.Commands.Undo(); undo.Should().Throw<InvalidOperationException>();

        ((Paragraph)document.Blocks[0]).Formatting.Alignment.Should().Be(TextAlignment.Center);
        paragraph.PlainText.Should().BeEmpty(); document.Comments[7].Should().BeSameAs(foreign);
        body.Commands.CanUndo.Should().BeTrue();
    }

    private static void ApplyGroup(DocumentEditingSession body, DocumentEditingSession note,
        TextDocument document, Paragraph paragraph, bool footnote)
    {
        var owner = NoteStoryOwner.Capture(document, 55, footnote);
        var run = paragraph.Runs[0]; var plan = NoteEditorPlanner.Literal(owner.ParagraphAddress(paragraph),
            new NoteTextPoint(run, 0, 0), new NoteTextPoint(run, 0, 1), "")!;
        var coupled = NoteAnnotationCleanupPlanner.CoupleLiteralEdit(plan);
        coupled.CaretParagraph.Should().BeSameAs(plan.CaretParagraph);
        coupled.CaretSourceOffset.Should().Be(plan.CaretSourceOffset); coupled.CaretAtParagraphStart.Should().Be(plan.CaretAtParagraphStart);
        body.Commands.BeginUndoGroup(); coupled.Execute(note.Commands, "Remove annotated note text");
        body.Commands.Execute(new SetParagraphFormattingCommand(0, ((Paragraph)document.Blocks[0]).Formatting with { Alignment = TextAlignment.Center }));
        body.Commands.Execute(new PruneOrphanedDocumentResourcesCommand(document));
        body.Commands.CommitUndoGroup("Canonical note and body sibling");
    }
    private static (TextDocument Document, Paragraph Paragraph) Document(bool footnote)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("BODY"));
        var paragraph = new Paragraph("A"); paragraph.Runs[0].CommentId = 7; document.Comments[7] = new Comment(7, "Annotation source");
        if (footnote) { var note = new Footnote(55, ""); note.Content.Clear(); note.Content.Add(paragraph); document.Footnotes[55] = note; }
        else { var note = new Endnote(55, ""); note.Content.Clear(); note.Content.Add(paragraph); document.Endnotes[55] = note; }
        var anchor = new Paragraph(); anchor.Runs.Add(footnote ? new Run("") { FootnoteId = 55 } : new Run("") { EndnoteId = 55 });
        document.Blocks.Add(anchor); return (document, paragraph);
    }
}
