using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class ScriptSelectionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void MixedParagraphSelectionSetsRequestedScriptAndUndoesOnce(bool reverse, bool subscript)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        var script = subscript ? VerticalAlign.Subscript : VerticalAlign.Superscript;
        var first = new Paragraph();
        first.Runs.Add(new Run("first", new RunFormatting { VerticalAlign = script }));
        var second = new Paragraph("second");
        document.Blocks.Add(first);
        document.Blocks.Add(second);
        var view = new DocumentView();
        view.LoadDocument(document);
        if (reverse) view.SetSelectionRangePublic(1, 3, 0, 1);
        else view.SetSelectionRangePublic(0, 1, 1, 3);
        if (subscript) view.ToggleSubscript(); else view.ToggleSuperscript();
        Assert.All(first.Runs.Where(r => r.Text != "f"), r => Assert.Equal(script, r.Formatting.VerticalAlign));
        Assert.Equal(script, second.Runs[0].Formatting.VerticalAlign);
        Assert.Equal(VerticalAlign.Baseline, second.Runs.Last().Formatting.VerticalAlign);
        view.Undo();
        Assert.Equal(script, first.Runs.Single().Formatting.VerticalAlign);
        Assert.Equal(VerticalAlign.Baseline, second.Runs.Single().Formatting.VerticalAlign);
        Assert.False(view.CanUndo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NestedSelectionUsesItsOwnFormatting(bool subscript)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("abcd");
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            var script = subscript ? VerticalAlign.Subscript : VerticalAlign.Superscript;
            paragraph.Runs[0].Formatting = new RunFormatting { VerticalAlign = script };
            paragraph.Runs.Add(new Run("efgh"));
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            var stop = view.NestedCaretStopsForTest.First(s => s.Text == "abcdefgh" && s.Offset == 0);
            Assert.True(view.PlaceNestedCaretForTest(stop.Point));
            view.SimulateKeyForTest(Key.Right, control: true, shift: true);
            if (subscript) view.ToggleSubscript(); else view.ToggleSuperscript();
            Assert.All(paragraph.Runs, run => Assert.Equal(script, run.Formatting.VerticalAlign));
            view.Undo();
            Assert.Equal(script, paragraph.Runs[0].Formatting.VerticalAlign);
            Assert.Equal(VerticalAlign.Baseline, paragraph.Runs[1].Formatting.VerticalAlign);
        }));
    }
}
