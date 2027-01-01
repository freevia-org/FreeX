using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class CellSpacingToggleTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Rectangle_toggles_all_paragraphs_and_undoes_together(bool before)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            var paragraphs = table.Rows[0].Cells.SelectMany(c => c.Paragraphs).ToArray();
            SetValue(paragraphs[0], before, 6);
            SetValue(paragraphs[1], before, 0);
            var original = paragraphs.Select(p => p.Formatting).ToArray();
            view.SetCellBlockSelection(1, 0, 0, 0, 1);
            Toggle(view, before);
            Assert.All(paragraphs, p => Assert.Equal(12, Value(p, before)));
            Toggle(view, before);
            Assert.All(paragraphs, p => Assert.Equal(0, Value(p, before)));
            view.Undo();
            Assert.All(paragraphs, p => Assert.Equal(12, Value(p, before)));
            view.Undo();
            Assert.Equal(original, paragraphs.Select(p => p.Formatting));
            Assert.False(view.CanUndo);
            view.Redo();
            Assert.All(paragraphs, p => Assert.Equal(12, Value(p, before)));
            Assert.Equal(0, Value((Paragraph)view.Document.Blocks[0], before));
        }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cell_caret_changes_only_current_paragraph(bool before)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, table) = CreateView();
            var first = table.Rows[0].Cells[0].Paragraphs[0];
            var second = table.Rows[0].Cells[1].Paragraphs[0];
            view.PlaceCaretInCell(1, 0, 0, 0, 2);
            Toggle(view, before);
            Assert.Equal(12, Value(first, before));
            Assert.Equal(0, Value(second, before));
            view.Undo();
            Assert.Equal(0, Value(first, before));
            Assert.False(view.CanUndo);
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nested_cell_honors_enclosing_table_lock(bool locked)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, root) = CreateView();
            var nested = Table.Create(1, 1);
            nested.Rows[0].Cells[0] = new TableCell("Nested target");
            ClearSpacing(nested.Rows[0].Cells[0].Paragraphs[0]);
            root.Rows[0].Cells[0].NestedTables.Add(nested);
            if (locked)
                root.BlockContentControl = BlockContentControl.GroupRegion() with
                {
                    LockMode = ContentControlLockMode.ContentLocked
                };
            view.LoadDocument(view.Document);
            view.Measure(new global::Avalonia.Size(900, 4000));
            var stop = view.NestedCaretStopsForTest.First(s => s.Text == "Nested target" && s.Offset == 2);
            Assert.True(view.PlaceNestedCaretForTest(stop.Point));
            var paragraph = nested.Rows[0].Cells[0].Paragraphs[0];
            Toggle(view, true);
            Assert.Equal(locked ? 0 : 12, Value(paragraph, true));
            Assert.Equal(!locked, view.CanUndo);
            if (!locked)
            {
                view.Undo();
                Assert.Equal(0, Value(paragraph, true));
            }
        }));
    }

    private static void Toggle(DocumentView view, bool before)
    {
        if (before) view.ToggleSpaceBefore(); else view.ToggleSpaceAfter();
    }

    private static double Value(Paragraph paragraph, bool before) =>
        before ? paragraph.Formatting.SpaceBeforePt : paragraph.Formatting.SpaceAfterPt;

    private static void SetValue(Paragraph paragraph, bool before, double value) =>
        paragraph.Formatting = before
            ? paragraph.Formatting with { SpaceBeforePt = value }
            : paragraph.Formatting with { SpaceAfterPt = value };

    private static void ClearSpacing(Paragraph paragraph) =>
        paragraph.Formatting = paragraph.Formatting with { SpaceBeforePt = 0, SpaceAfterPt = 0 };

    private static (DocumentView View, Table Table) CreateView()
    {
        var table = Table.Create(1, 2);
        table.Rows[0].Cells[0] = new TableCell("First");
        table.Rows[0].Cells[1] = new TableCell("Second");
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Body"));
        document.Blocks.Add(table);
        ClearSpacing((Paragraph)document.Blocks[0]);
        foreach (var cell in table.Rows[0].Cells)
            ClearSpacing(cell.Paragraphs[0]);
        var view = new DocumentView();
        view.LoadDocument(document);
        return (view, table);
    }
}
