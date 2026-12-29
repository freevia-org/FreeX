using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacTableDocumentEdgeNavigationTests
{
    [Theory]
    [InlineData(false, Key.Up)]
    [InlineData(false, Key.Down)]
    [InlineData(true, Key.Up)]
    [InlineData(true, Key.Down)]
    public async Task CommandArrowMovesFromCellOrNestedCellToDocumentEdge(bool nested, Key key)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (view, document, middle) = CreateDocument(nested);
            Assert.False(Navigate(view, key, shift: false, isMacOS: false));
            Assert.True(Navigate(view, key));
            view.InsertText("!");
            Assert.Equal(key == Key.Up ? "!first" : "first", ((Paragraph)document.Blocks[0]).PlainText);
            Assert.Equal(key == Key.Down ? "last!" : "last", ((Paragraph)document.Blocks[2]).PlainText);
            Assert.Equal("middle", middle.PlainText);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommandShiftArrowRetainsTheCellTextAnchorWhenReversing(bool nested)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (view, document, middle) = CreateDocument(nested);
            Assert.True(Navigate(view, Key.Up, shift: true));
            Assert.Equal("first\nmi", view.SelectedText);
            Assert.True(Navigate(view, Key.Down, shift: true));
            Assert.StartsWith("ddle", view.SelectedText);
            Assert.EndsWith("last", view.SelectedText);
            Assert.True(Navigate(view, Key.Up, shift: true));
            Assert.Equal("first\nmi", view.SelectedText);
            Assert.Equal("middle", middle.PlainText);
            Assert.Equal("first", ((Paragraph)document.Blocks[0]).PlainText);
            Assert.Equal("last", ((Paragraph)document.Blocks[2]).PlainText);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(Key.Up, "mi")]
    [InlineData(Key.Down, "ddle")]
    public async Task CommandShiftArrowSelectsOnlyTheTextToTheEdgeOfATableOnlyDocument(Key key, string expected)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("middle");
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            view.PlaceCaretInCell(0, 0, 0, 0, 2);
            Assert.True(Navigate(view, key, shift: true));
            Assert.Equal(expected, view.SelectedText);
            Assert.Equal("middle", table.Rows[0].Cells[0].Paragraphs[0].PlainText);
        });
        Assert.True(ran);
    }

    private static (DocumentView View, TextDocument Document, Paragraph Middle) CreateDocument(bool nested)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("first"));
        var table = Table.Create(1, 1);
        var target = nested ? Table.Create(1, 1) : table;
        target.Rows[0].Cells[0] = new TableCell("middle");
        if (nested) table.Rows[0].Cells[0].NestedTables.Add(target);
        var middle = target.Rows[0].Cells[0].Paragraphs[0];
        document.Blocks.Add(table);
        document.Blocks.Add(new Paragraph("last"));
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(900, 4000));
        if (nested)
        {
            var stop = view.NestedCaretStopsForTest.First(item => item.Text == "middle" && item.Offset == 2);
            Assert.True(view.PlaceNestedCaretForTest(stop.Point));
        }
        else view.PlaceCaretInCell(1, 0, 0, 0, 2);
        return (view, document, middle);
    }

    private static bool Navigate(DocumentView view, Key key, bool shift = false, bool isMacOS = true)
    {
        var args = new KeyEventArgs { Key = key, KeyModifiers = KeyModifiers.Meta
            | (shift ? KeyModifiers.Shift : KeyModifiers.None) };
        return view.TryHandleMacBodyNavigation(args, isMacOS);
    }
}
