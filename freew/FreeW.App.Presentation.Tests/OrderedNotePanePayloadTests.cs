using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Panes;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class OrderedNotePanePayloadTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StagedEditorDeepClonesTheWholeGraphAndApplyPublishesTablesThroughTheOwner(bool footnote)
    {
        var f = Create(footnote, live: false); var originalRoots = f.Note.Roots.ToArray(); var originalTable = (Table)originalRoots[1];
        var draft = f.Pane.State.EditorDocument!; draft.Blocks.Should().HaveCount(3);
        var table = (Table)draft.Blocks[1]; table.Should().NotBeSameAs(originalTable);
        table.Rows[0].Cells[0].Paragraphs[0].Should().NotBeSameAs(originalTable.Rows[0].Cells[0].Paragraphs[0]);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Last().Text = "changed";
        originalTable.Rows[0].Cells[0].Paragraphs[0].PlainText.Should().Be("cached-sourcecell");
        f.Pane.Apply(draft.Blocks).MutationApplied.Should().BeTrue();
        var applied = (Table)f.Note.Roots[1]; applied.Should().NotBeSameAs(table);
        applied.Rows[0].Cells[0].Paragraphs[0].PlainText.Should().Be("cached-sourcechanged");
        applied.Rows[0].Cells[0].NestedTables.Should().ContainSingle();
        applied.Rows[0].Cells[0].Paragraphs[0].Runs[0].FieldKind.Should().Be(RunFieldKind.PageNumber);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Last().Text = "draft only";
        applied.Rows[0].Cells[0].Paragraphs[0].PlainText.Should().Be("cached-sourcechanged");
        f.Session.Commands.Undo(); f.Note.Roots.Should().Equal(originalRoots); f.Session.Commands.Redo(); f.Note.Roots[1].Should().BeSameAs(applied);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStaleDraftCannotOverwriteAChangedSameOwnerNoteButAnUnrelatedBodyEditDoesNotStaleIt(bool noteChange)
    {
        var f = Create(true, live: false); var draft = f.Pane.State.EditorDocument!;
        ((Paragraph)draft.Blocks[0]).Runs[0].Text = "draft edit";
        if (noteChange) ((Paragraph)f.Note.Roots[0]).Runs[0].Text = "live edit";
        else ((Paragraph)f.Session.Document.Blocks[0]).Runs[0].Text = "unrelated body edit";
        f.Pane.Apply(draft.Blocks).MutationApplied.Should().Be(!noteChange);
        ((Paragraph)f.Note.Roots[0]).PlainText.Should().Be(noteChange ? "live edit" : "draft edit");
        ((Table)f.Note.Roots[1]).Rows[0].Cells[0].NestedTables.Should().ContainSingle();
    }

    [Fact]
    public void LiveProjectionSharesCanonicalRootsAndOpeningAnUnchangedDraftCreatesNoHistory()
    {
        var live = Create(false, live: true); live.Pane.State.EditorDocument!.Blocks.Should().Equal(live.Note.Roots);
        live.Pane.State.CanApply.Should().BeFalse();
        var staged = Create(true, live: false); staged.Pane.Apply(staged.Pane.State.EditorDocument!.Blocks).MutationApplied.Should().BeFalse();
        staged.Session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ParagraphOnlyPanePortRefusesTablePayloadInsteadOfFilteringIt()
    {
        var f = Create(true, live: false); var calls = 0;
        var pane = new DocumentNotesPaneSession(() => f.Session.Document, new((_, _, _) => { calls++; return true; }, (_, _) => false));
        pane.ShowAndSelect(true, 47); var draft = pane.State.EditorDocument!; ((Paragraph)draft.Blocks[0]).Runs[0].Text = "edit";
        pane.Apply(draft.Blocks).MutationApplied.Should().BeFalse(); calls.Should().Be(0); f.Note.Roots.Should().HaveCount(3);
    }

    private static Fixture Create(bool footnote, bool live)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("BODY")); var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0];
        cell.Paragraphs[0].Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber }); cell.Paragraphs[0].Runs.Add(new Run("cell"));
        cell.NestedTables.Add(Table.Create(1, 1)); cell.NestedTableParagraphOffsets.Add(0);
        Block[] roots = [new Paragraph("before"), table, new Paragraph("after")];
        if (footnote) document.Footnotes[47] = Footnote.FromOrderedBlocks(47, roots); else document.Endnotes[47] = Endnote.FromOrderedBlocks(47, roots);
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        var pane = new DocumentNotesPaneSession(() => session.Document,
            new((id, kind, paragraphs) => { session.References.ReplaceNoteContent(id, kind, paragraphs); return true; }, (_, _) => false,
                (id, kind, blocks) => { session.References.ReplaceNoteBlocks(id, kind, blocks); return true; }), liveEditing: live);
        pane.ShowAndSelect(footnote, 47); return new(session, pane, NoteStoryOwner.Capture(document, 47, footnote));
    }
    private sealed record Fixture(DocumentEditingSession Session, DocumentNotesPaneSession Pane, NoteStoryOwner Note);
}
