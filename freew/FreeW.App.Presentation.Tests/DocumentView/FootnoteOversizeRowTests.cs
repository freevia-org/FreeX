using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.DocumentView;

public sealed class FootnoteOversizeRowTests
{
    [Fact]
    public void OversizeMergedGroup_PreservesGridAndContinuesOwningCells()
    {
        var document = TextDocument.CreateEmpty();
        var note = new Footnote(1);
        var table = Table.Create(2, 2);
        table.Rows[0].Cells[0].VerticalMerge = VerticalMergeState.Restart;
        table.Rows[1].Cells[0].VerticalMerge = VerticalMergeState.Continue;
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run(new string('a', 65)));
        table.Rows[1].Cells[1].Paragraphs[0].Runs.Add(new Run(new string('b', 35)));
        NoteStory.SetBlocks(note.Content, note.StoryBlocks, [table]);
        document.Footnotes[1] = note;

        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [1], 1, 600, 28, 28,
            atomicEquations: true, preserveTables: true, measureFragment: fragment =>
                fragment.TableSlice is { IsPartial: true, CellRanges: { } ranges }
                    ? 5 + ranges.Max(range => range.End - range.Start) : 100);

        var parts = plan.Pages.SelectMany(page => page.Fragments).Select(fragment => fragment.TableSlice!).ToArray();
        parts.Length.Should().BeGreaterThan(1);
        parts.Should().OnlyContain(part => part.IsPartial && part.RowCount == 2);
        var projected = parts[0].CreateTable(_ => [new Paragraph()]);
        projected.Rows[0].Cells[0].VerticalMerge.Should().Be(VerticalMergeState.Restart);
        projected.Rows[1].Cells[0].VerticalMerge.Should().Be(VerticalMergeState.Continue);
        string.Concat(parts.Select(part => part.CellRanges![0].Text)).Should().Be(new string('a', 65));
        string.Concat(parts.Select(part => part.CellRanges![3].Text)).Should().Be(new string('b', 35));
    }

    [Fact]
    public void OversizeRow_ContinuesCellsInParallelWithoutLosingText()
    {
        var document = TextDocument.CreateEmpty();
        var note = new Footnote(1);
        var table = Table.Create(1, 2);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run(new string('a', 65)));
        table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(new Run(new string('b', 35)));
        NoteStory.SetBlocks(note.Content, note.StoryBlocks, [table]);
        document.Footnotes[1] = note;

        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [1], 1, 600, 28, 28,
            atomicEquations: true, preserveTables: true, measureFragment: fragment =>
                fragment.TableSlice is { IsPartial: true, CellRanges: { } ranges }
                    ? 5 + ranges.Max(range => range.End - range.Start) : 100);

        var parts = plan.Pages.SelectMany(page => page.Fragments).Select(fragment => fragment.TableSlice!).ToArray();
        parts.Length.Should().BeGreaterThan(1);
        parts.Should().OnlyContain(part => part.IsPartial);
        string.Concat(parts.Select(part => part.CellRanges![0].Text)).Should().Be(new string('a', 65));
        string.Concat(parts.Select(part => part.CellRanges![1].Text)).Should().Be(new string('b', 35));
        parts[0].CellRanges![0].Text.Length.Should().Be(parts[0].CellRanges![1].Text.Length);
        plan.Pages[^1].Fragments[^1].EndsNote.Should().BeTrue();
    }
}
