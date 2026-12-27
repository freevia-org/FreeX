using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewHorizontalSelectionTests
{
    [Theory]
    [InlineData(false, Key.Left)]
    [InlineData(false, Key.Right)]
    [InlineData(true, Key.Left)]
    [InlineData(true, Key.Right)]
    public async Task Bidi_selection_collapses_to_visual_edge(bool cell, Key collapse)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            if (cell)
            {
                var table = Table.Create(1, 1);
                table.Rows[0].Cells[0] = new TableCell("אבגדה");
                doc.Blocks.Add(table);
            }
            else doc.Blocks.Add(new Paragraph("אבגדה"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            if (cell) view.PlaceCaretInCell(0, 0, 0, 0, 0);
            var right = view.CaretLeft;
            view.SimulateKeyForTest(Key.Left, shift: true);
            view.SimulateKeyForTest(Key.Left, shift: true);
            var left = view.CaretLeft;
            Assert.True(left < right);
            view.SimulateKeyForTest(collapse);
            Assert.Equal(collapse == Key.Left ? left : right, view.CaretLeft, 3);
            Assert.Empty(view.SelectedText);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Shift_arrows_extend_from_initial_caret_and_plain_arrows_collapse(bool cell)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            if (cell)
            {
                var table = Table.Create(1, 1);
                table.Rows[0].Cells[0] = new TableCell("abc");
                doc.Blocks.Add(table);
            }
            else doc.Blocks.Add(new Paragraph("abc"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            if (cell) view.PlaceCaretInCell(0, 0, 0, 0, 0);
            view.SimulateKeyForTest(Key.Right, shift: true);
            Assert.Equal("a", view.SelectedText);
            view.SimulateKeyForTest(Key.Right);
            view.SimulateKeyForTest(Key.Right, shift: true);
            Assert.Equal("b", view.SelectedText);
            view.SimulateKeyForTest(Key.Left);
            view.SimulateKeyForTest(Key.Left, shift: true);
            Assert.Equal("a", view.SelectedText);
        });
        Assert.True(ran);
    }
}
