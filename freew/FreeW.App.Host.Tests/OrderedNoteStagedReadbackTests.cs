using FreeW.App.Host.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Panes;
using FreeW.Core.Model;
using Xunit;

namespace FreeW.App.Host.Tests;

public sealed class OrderedNoteStagedReadbackTests
{
    [StaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void NativeStagedReadbackAndApplyPreserveTheUntouchedNoteTableAndCachedField(bool footnote)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("BODY")); var table = Table.Create(1, 1);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber });
        Block[] roots = [new Paragraph("before"), table, new Paragraph("after")];
        if (footnote) document.Footnotes[47] = Footnote.FromOrderedBlocks(47, roots); else document.Endnotes[47] = Endnote.FromOrderedBlocks(47, roots);
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        var pane = new DocumentNotesPaneSession(() => session.Document,
            new((id, kind, paragraphs) => { session.References.ReplaceNoteContent(id, kind, paragraphs); return true; }, (_, _) => false,
                (id, kind, blocks) => { session.References.ReplaceNoteBlocks(id, kind, blocks); return true; }));
        pane.ShowAndSelect(footnote, 47); var native = new DocumentView(); native.LoadModel(pane.State.EditorDocument!);
        var first = native.Document.Blocks.OfType<System.Windows.Documents.Paragraph>().First();
        new System.Windows.Documents.TextRange(first.ContentStart, first.ContentEnd).Text = "changed";
        native.CommitToModel(); pane.Apply(native.Model.Blocks).MutationApplied.Should().BeTrue();
        var owner = NoteStoryOwner.Capture(document, 47, footnote); owner.Roots.Should().HaveCount(3);
        ((Paragraph)owner.Roots[0]).PlainText.TrimEnd('\r', '\n').Should().Be("changed");
        var applied = owner.Roots[1].Should().BeOfType<Table>().Which;
        applied.Rows[0].Cells[0].Paragraphs[0].Runs.Single(run => run.FieldKind == RunFieldKind.PageNumber).Text.Should().Be("cached-source");
        session.Commands.Undo(); owner.Roots.Should().Equal(roots); session.Commands.Redo(); owner.Roots[1].Should().BeSameAs(applied);
    }
}
