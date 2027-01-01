using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class CellEquationTests
{
    [Fact]
    public async Task Editing_own_unaccepted_equation_replaces_the_insertion()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            var original = EquationLinearFormat.Parse("x^2");
            var replacement = EquationLinearFormat.Parse("y^3");
            view.InsertEquation(original);
            view.ReplaceEquation(original, replacement);
            Assert.Null(EquationLocator.Find(doc, original));
            var location = EquationLocator.Find(doc, replacement)!;
            Assert.Equal(RevisionKind.Inserted, location.Paragraph.Runs[location.RunIndex].Revision);
            view.Undo();
            Assert.NotNull(EquationLocator.Find(doc, original));
            Assert.Null(EquationLocator.Find(doc, replacement));
        }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Enforced_tracking_records_equation_replacement(bool inCell, bool display)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var original = EquationLinearFormat.Parse("x^2");
            var replacement = EquationLinearFormat.Parse("y^3");
            replacement.IsDisplayMath = display;
            var table = Table.Create(1, 1);
            var paragraph = inCell ? table.Rows[0].Cells[0].Paragraphs[0] : new Paragraph();
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("before "));
            paragraph.Runs.Add(Run.FromEquation(original));
            paragraph.Runs.Add(new Run(" after"));
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            if (inCell) doc.Blocks.Add(table);
            else doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            view.ReplaceEquation(original, replacement);

            var deleted = EquationLocator.Find(doc, original)!;
            var inserted = EquationLocator.Find(doc, replacement)!;
            Assert.Equal(RevisionKind.Deleted, deleted.Paragraph.Runs[deleted.RunIndex].Revision);
            Assert.Equal(RevisionKind.Inserted, inserted.Paragraph.Runs[inserted.RunIndex].Revision);
            Assert.False(string.IsNullOrEmpty(inserted.Paragraph.Runs[inserted.RunIndex].RevisionAuthor));
            view.Undo();
            Assert.NotNull(EquationLocator.Find(doc, original));
            Assert.Null(EquationLocator.Find(doc, replacement));
            view.Redo();
            Assert.NotNull(EquationLocator.Find(doc, replacement));
        }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Enforced_tracking_marks_inserted_equations(bool inCell, bool display)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var table = Table.Create(1, 1);
            var paragraph = inCell ? table.Rows[0].Cells[0].Paragraphs[0] : new Paragraph("Body");
            if (inCell) doc.Blocks.Add(table);
            else doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            if (inCell)
            {
                view.Measure(new Size(800, 2000));
                view.SetCellTextSelectionForTest(0, 0, 0, 0, 0, 0, 0, 0, 0);
            }
            var equation = EquationLinearFormat.Parse("x^2");
            equation.IsDisplayMath = display;
            view.InsertEquation(equation);
            var location = EquationLocator.Find(doc, equation);
            Assert.NotNull(location);
            var run = location!.Paragraph.Runs[location.RunIndex];
            Assert.Equal(RevisionKind.Inserted, run.Revision);
            Assert.False(string.IsNullOrEmpty(run.RevisionAuthor));
            Assert.False(string.IsNullOrEmpty(run.RevisionDateXml));
            view.Undo();
            Assert.Null(EquationLocator.Find(doc, equation));
            view.Redo();
            Assert.NotNull(EquationLocator.Find(doc, equation));
        }));
    }

    [Fact]
    public async Task Nested_equation_is_selectable_replaceable_and_editable_at_boundaries()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var equation = EquationLinearFormat.Parse("x^2");
            var inner = Table.Create(1, 1);
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("ab"));
            paragraph.Runs.Add(Run.FromEquation(equation));
            paragraph.Runs.Add(new Run("cd"));
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 2000));
            var bounds = view.EquationBoundsForTest(equation)!.Value;
            view.TrySelectEquation(bounds.Center, edit: false).Should().BeTrue();
            view.SelectedEquation().Should().BeSameAs(equation);
            var replacement = EquationLinearFormat.Parse("y^3");
            view.ReplaceEquation(equation, replacement);
            view.SelectedEquation().Should().BeSameAs(replacement);
            view.MoveCaret(1, false);
            view.InsertText("Z");
            var edited = inner.Rows[0].Cells[0].Paragraphs[0];
            edited.PlainText.Should().EndWith("Zcd");
            edited.Runs.Count(run => run.Equation is not null).Should().Be(1);
            view.Undo();
            view.Undo();
            EquationLocator.Find(doc, equation).Should().NotBeNull();
            view.Measure(new Size(800, 2000));
            bounds = view.EquationBoundsForTest(equation)!.Value;
            view.TrySelectEquation(bounds.Center, edit: false).Should().BeTrue();
            view.MoveCaret(1, false);
            view.Backspace();
            EquationLocator.Find(doc, equation).Should().BeNull();
            view.Undo();
            EquationLocator.Find(doc, equation).Should().NotBeNull();
        });
        ran.Should().BeTrue();
    }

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
