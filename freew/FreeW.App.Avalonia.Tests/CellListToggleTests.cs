using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class CellListToggleTests
{
    [Theory]
    [InlineData(ListKind.Bullet)]
    [InlineData(ListKind.Number)]
    public async Task Caret_toggles_only_its_cell_paragraph_and_undoes(ListKind kind)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            var first = table.Rows[0].Cells[0].Paragraphs[0];
            var second = table.Rows[0].Cells[1].Paragraphs[0];
            view.PlaceCaretInCell(1, 0, 0, 0, 2);
            view.ToggleList(kind);
            Assert.Equal(kind, first.Formatting.ListKind);
            Assert.Equal(kind == ListKind.Number ? 1 : (int?)null, first.Formatting.ListStartOverride);
            Assert.Equal(ListKind.None, second.Formatting.ListKind);
            Assert.Equal(ListKind.None, ((Paragraph)view.Document.Blocks[0]).Formatting.ListKind);
            view.ToggleList(kind);
            Assert.Equal(ListKind.None, first.Formatting.ListKind);
            Assert.Null(first.Formatting.ListStartOverride);
            view.Undo();
            Assert.Equal(kind, first.Formatting.ListKind);
            view.Undo();
            Assert.Equal(ListKind.None, first.Formatting.ListKind);
            Assert.False(view.CanUndo);
        }));
    }

    [Fact]
    public async Task Numbering_continues_the_preceding_cell_paragraph_without_restarting()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            var cell = table.Rows[0].Cells[0];
            var preceding = cell.Paragraphs[0];
            preceding.Formatting = preceding.Formatting with { ListKind = ListKind.Number, ListStartOverride = 4 };
            cell.Paragraphs.Add(new Paragraph("Next"));
            view.PlaceCaretInCell(1, 0, 0, 1, 0);

            view.ToggleList(ListKind.Number);
            Assert.Equal(ListKind.Number, cell.Paragraphs[1].Formatting.ListKind);
            Assert.Null(cell.Paragraphs[1].Formatting.ListStartOverride);
            Assert.Equal(4, preceding.Formatting.ListStartOverride);
            view.Undo();
            Assert.Equal(ListKind.None, cell.Paragraphs[1].Formatting.ListKind);
        }));
    }

    [Fact]
    public async Task Cross_cell_selection_includes_empty_paragraph_and_undoes_as_one_edit()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            table.Rows[0].Cells[1].Paragraphs[0].Runs.Clear();
            var paragraphs = table.Rows[0].Cells.SelectMany(c => c.Paragraphs).ToArray();
            view.SetCellTextSelectionForTest(1, 0, 0, 0, 1, 0, 2, 0, 2);
            view.ToggleList(ListKind.Number);
            Assert.All(paragraphs, p => Assert.Equal(ListKind.Number, p.Formatting.ListKind));
            Assert.Equal(1, paragraphs[0].Formatting.ListStartOverride);
            Assert.Null(paragraphs[1].Formatting.ListStartOverride);
            Assert.Null(paragraphs[2].Formatting.ListStartOverride);
            view.Undo();
            Assert.All(paragraphs, p => Assert.Equal(ListKind.None, p.Formatting.ListKind));
            Assert.False(view.CanUndo);
        }));
    }

    [Fact]
    public async Task Rectangle_enables_mixed_lists_then_clears_and_rejects_locked_cells()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            var paragraphs = table.Rows[0].Cells.SelectMany(c => c.Paragraphs).ToArray();
            paragraphs[0].Formatting = paragraphs[0].Formatting with { ListKind = ListKind.Bullet, ListLevel = 2 };
            view.SetCellBlockSelection(1, 0, 0, 0, 2);
            view.ToggleList(ListKind.Bullet);
            Assert.All(paragraphs, p => Assert.Equal(ListKind.Bullet, p.Formatting.ListKind));
            view.ToggleList(ListKind.Bullet);
            Assert.All(paragraphs, p => Assert.Equal(ListKind.None, p.Formatting.ListKind));
            Assert.Equal(0, paragraphs[0].Formatting.ListLevel);
            view.Undo();
            view.Undo();
            Assert.Equal(ListKind.Bullet, paragraphs[0].Formatting.ListKind);
            Assert.Equal(ListKind.None, paragraphs[1].Formatting.ListKind);

            var control = Run.PlainTextControl("locked", tag: "Locked");
            control.Control = control.Control! with { LockMode = ContentControlLockMode.ContentLocked };
            paragraphs[1].Runs.Clear();
            paragraphs[1].Runs.Add(control);
            view.SetCellBlockSelection(1, 0, 0, 0, 2);
            view.ToggleList(ListKind.Number);
            Assert.Equal(ListKind.Bullet, paragraphs[0].Formatting.ListKind);
            Assert.Equal(ListKind.None, paragraphs[1].Formatting.ListKind);
            Assert.False(view.CanUndo);
            view.SetProtection(ProtectionMode.ReadOnly);
            view.ToggleList(ListKind.Number);
            Assert.Equal(ListKind.Bullet, paragraphs[0].Formatting.ListKind);
        }));
    }

    private static (DocumentView View, Table Table) CreateView()
    {
        var table = Table.Create(1, 3);
        table.Rows[0].Cells[0] = new TableCell("First");
        table.Rows[0].Cells[1] = new TableCell("Middle");
        table.Rows[0].Cells[2] = new TableCell("Last");
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Body"));
        document.Blocks.Add(table);
        var view = new DocumentView();
        view.LoadDocument(document);
        return (view, table);
    }
}
