using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class CellRunFlagTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task MixedCellSelectionTogglesAndUndoes(bool reverse, bool subscript)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 1);
            var p = table.Rows[0].Cells[0].Paragraphs[0];
            p.Runs.Clear();
            var script = subscript ? VerticalAlign.Subscript : VerticalAlign.Superscript;
            p.Runs.Add(new Run("abcd", new RunFormatting { VerticalAlign = script }));
            p.Runs.Add(new Run("efgh"));
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.SetCellTextSelectionForTest(0, 0, 0, 0, reverse ? 7 : 1, 0, 0, 0, reverse ? 1 : 7);
            if (subscript) view.ToggleSubscript(); else view.ToggleSuperscript();
            Assert.All(p.Runs.Where(r => r.Text.Contains('b') || r.Text.Contains('e')),
                r => Assert.Equal(script, r.Formatting.VerticalAlign));
            Assert.Contains(p.Runs, r => r.Text == "efg" && r.Formatting.VerticalAlign == script);
            view.Undo();
            Assert.Equal(script, p.Runs[0].Formatting.VerticalAlign);
            Assert.Equal(VerticalAlign.Baseline, p.Runs[1].Formatting.VerticalAlign);
            Assert.False(view.CanUndo);
        }));
    }

    [Fact]
    public async Task CollapsedCellCaretFormatsOnlyNewText()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 1);
            var p = table.Rows[0].Cells[0].Paragraphs[0];
            p.Runs.Clear();
            p.Runs.Add(new Run("abcd"));
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 2, 0, 0, 0, 2);
            view.ToggleBold();
            Assert.False(view.CanUndo);
            view.InsertText("X");
            Assert.Equal("abXcd", p.PlainText);
            Assert.Contains(p.Runs, r => r.Text == "X" && r.Formatting.Bold);
            view.Undo();
            Assert.Equal("abcd", p.PlainText);
        }));
    }
}
