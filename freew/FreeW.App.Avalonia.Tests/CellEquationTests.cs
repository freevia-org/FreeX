using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class CellEquationTests
{
    [Fact]
    public async Task Display_equation_inserts_at_cell_caret_in_merged_grid_and_undoes_once()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var row = new TableRow();
            row.Cells.Add(new TableCell("wide") { GridSpan = 2 });
            var cell = new TableCell("abcd");
            row.Cells.Add(cell);
            var table = new Table();
            table.Rows.Add(row);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 2000));
            view.SetCellTextSelectionForTest(0, 0, 2, 0, 2, 0, 2, 0, 2);
            var equation = EquationLinearFormat.Parse("x^2");
            equation.IsDisplayMath = true;
            view.InsertEquation(equation);
            cell.Paragraphs.Count.Should().Be(3);
            cell.Paragraphs[0].PlainText.Should().Be("ab");
            cell.Paragraphs[2].PlainText.Should().Be("cd");
            view.SelectedEquation().Should().BeSameAs(equation);
            view.Undo();
            cell.Paragraphs.Count.Should().Be(1);
            cell.Paragraphs[0].PlainText.Should().Be("abcd");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Cell_equation_is_selectable_replaceable_and_undoable()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var equation = EquationLinearFormat.Parse("x^2");
            var cell = new TableCell("ab");
            cell.Paragraphs[0].Runs.Add(Run.FromEquation(equation));
            cell.Paragraphs[0].Runs.Add(new Run("cd"));
            var row = new TableRow();
            row.Cells.Add(cell);
            var table = new Table();
            table.Rows.Add(row);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 2000));
            var bounds = view.EquationBoundsForTest(equation)!.Value;
            view.TrySelectEquation(bounds.Center, edit: false).Should().BeTrue();
            view.SelectedEquation().Should().BeSameAs(equation);
            var replacement = EquationLinearFormat.Parse("y^3");
            view.ReplaceEquation(equation, replacement);
            view.SelectedEquation().Should().BeSameAs(replacement);
            EquationLocator.Find(doc, replacement).Should().NotBeNull();
            view.Undo();
            EquationLocator.Find(doc, equation).Should().NotBeNull();
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Cell_text_edits_preserve_equation_and_arrow_keys_skip_it()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var equation = EquationLinearFormat.Parse("x^2");
            var cell = new TableCell("ab");
            cell.Paragraphs[0].Runs.Add(Run.FromEquation(equation));
            cell.Paragraphs[0].Runs.Add(new Run("cd"));
            var row = new TableRow();
            row.Cells.Add(cell);
            var table = new Table();
            table.Rows.Add(row);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 2000));
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 2, 0, 0, 0, 2);
            view.MoveCaret(1, false);
            view.CellCaretInfo!.Value.Offset.Should().Be(2 + equation.LinearText.Length);
            view.InsertText("Z");
            cell.Paragraphs[0].Runs.Count(run => run.Equation is not null).Should().Be(1);
            cell.Paragraphs[0].PlainText.Should().EndWith("Zcd");
            view.Backspace();
            view.Backspace();
            cell.Paragraphs[0].Runs.Should().NotContain(run => run.Equation != null);
            view.Undo();
            cell.Paragraphs[0].Runs.Count(run => run.Equation is not null).Should().Be(1);
        });
        ran.Should().BeTrue();
    }
}
