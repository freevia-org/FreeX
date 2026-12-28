using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.DocumentView;

public sealed class FootnoteTableContinuationTests
{
    [Fact]
    public void Continuation_KeepsMergedRowsTogetherAndPreservesSourceOrder()
    {
        var document = TextDocument.CreateEmpty();
        var note = new Footnote(1);
        var table = Table.Create(3, 2);
        table.Rows[0].Cells[0].VerticalMerge = VerticalMergeState.Restart;
        table.Rows[1].Cells[0].VerticalMerge = VerticalMergeState.Continue;
        NoteStory.SetBlocks(note.Content, note.StoryBlocks, [new Paragraph("Before"), table, new Paragraph("After")]);
        document.Footnotes[1] = note;

        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [1], 1, 600, 40, 40,
            atomicEquations: true, measureFragment: fragment => fragment.TableSlice is null ? 12 : 25,
            preserveTables: true);

        var fragments = plan.Pages.SelectMany(page => page.Fragments).ToArray();
        var slices = fragments.Where(fragment => fragment.TableSlice is not null).Select(fragment => fragment.TableSlice!).ToArray();
        slices.Select(slice => (slice.FirstRow, slice.RowCount)).Should().Equal((0, 2), (2, 1));
        slices[0].CreateTable().Rows[0].Should().BeSameAs(table.Rows[0]);
        string.Concat(fragments.Select(fragment => fragment.Text + fragment.BoundarySeparator))
            .Should().Be(string.Join("\n", note.Content.Select(paragraph => string.Concat(paragraph.Runs.Select(run => run.Text)))));
        fragments.Last().EndsNote.Should().BeTrue();
    }
}
