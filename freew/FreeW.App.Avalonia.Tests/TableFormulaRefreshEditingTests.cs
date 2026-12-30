using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class TableFormulaRefreshEditingTests
{
    [Fact]
    public async Task EditingSourceCell_RefreshesDependentFormulaAndUndoRedo()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(2, 2);
            table.Rows[0].Cells[0] = new TableCell("10");
            table.Rows[0].Cells[1] = new TableCell("7");
            var formula = Run.TableFormulaFieldRun(new("=A1*2"), "20");
            var unrelated = Run.TableFormulaFieldRun(new("=B1+1"), "cached");
            table.Rows[1].Cells[0].Paragraphs[0].Runs.Clear();
            table.Rows[1].Cells[0].Paragraphs[0].Runs.Add(formula);
            table.Rows[1].Cells[1].Paragraphs[0].Runs.Clear();
            table.Rows[1].Cells[1].Paragraphs[0].Runs.Add(unrelated);
            var view = new DocumentView();
            view.LoadDocument(new TextDocument { Blocks = { table } });
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 0, 0, 0, 0, 2);
            view.SimulateTextInputForTest("3");
            formula.Text.Should().Be("6");
            unrelated.Text.Should().Be("cached");
            view.Undo();
            formula.Text.Should().Be("20");
            view.Redo();
            formula.Text.Should().Be("6");
            unrelated.Text.Should().Be("cached");
        });
        ran.Should().BeTrue();
    }
}
