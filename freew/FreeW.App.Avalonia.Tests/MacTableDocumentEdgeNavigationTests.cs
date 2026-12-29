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
    [InlineData(false, false, Key.Up)]
    [InlineData(false, false, Key.Down)]
    [InlineData(false, true, Key.Up)]
    [InlineData(false, true, Key.Down)]
    [InlineData(true, false, Key.Up)]
    [InlineData(true, false, Key.Down)]
    [InlineData(true, true, Key.Up)]
    [InlineData(true, true, Key.Down)]
    public async Task CommandShiftArrowPreservesAnExistingTextSelectionAnchor(bool nested, bool reverse, Key firstEdge)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (view, _, _) = CreateDocument(nested);
            var anchor = reverse ? 3 : 1;
            if (nested)
            {
                var stops = view.NestedCaretStopsForTest;
                Assert.True(view.PlaceNestedCaretForTest(stops.First(s => s.Text == "middle" && s.Offset == anchor).Point));
                Assert.True(view.PlaceNestedCaretForTest(stops.First(s => s.Text == "middle" && s.Offset == 2).Point, true));
            }
            else
            {
                view.PlaceCaretInCell(1, 0, 0, 0, anchor);
                ShiftArrow(view, reverse ? Key.Left : Key.Right);
            }
            Assert.Equal(reverse ? "d" : "i", view.SelectedText);

            var start = reverse ? "first\nmid" : "first\nm";
            // The outer cell retains its required empty paragraph after the nested table.
            var separator = nested ? "\n\n" : "\n";
            var end = (reverse ? "dle" : "iddle") + separator + "last";
            Assert.True(Navigate(view, firstEdge, shift: true));
            Assert.Equal(firstEdge == Key.Up ? start : end, view.SelectedText);
            Assert.True(Navigate(view, firstEdge == Key.Up ? Key.Down : Key.Up, shift: true));
            Assert.Equal(firstEdge == Key.Up ? end : start, view.SelectedText);
            Assert.True(Navigate(view, firstEdge, shift: true));
            Assert.Equal(firstEdge == Key.Up ? start : end, view.SelectedText);

            // Shift back to the original anchor, then extend again to check the caret was restored.
            for (var i = 0; i < 40 && view.SelectedText.Length != 0; i++)
                ShiftArrow(view, firstEdge == Key.Up ? Key.Right : Key.Left);
            Assert.Empty(view.SelectedText);
            ShiftArrow(view, Key.Right);
            Assert.Equal(reverse ? "d" : "i", view.SelectedText);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task CommandShiftArrowLeavesRectangularCellSelectionIntact()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var table = Table.Create(1, 2);
            table.Rows[0].Cells[0] = new TableCell("one");
            table.Rows[0].Cells[1] = new TableCell("two");
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            view.SetCellBlockSelection(0, 0, 0, 0, 1);
            var selection = view.SelectedCellRange;
            var text = view.SelectedText;
            Assert.NotNull(selection);
            Assert.True(Navigate(view, Key.Up, shift: true));
            Assert.Equal(selection, view.SelectedCellRange);
            Assert.Equal(text, view.SelectedText);
            Assert.True(Navigate(view, Key.Down, shift: true));
            Assert.Equal(selection, view.SelectedCellRange);
            Assert.Equal(text, view.SelectedText);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task CommandShiftArrowLeavesNestedRectangularSelectionIntact()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var outer = Table.Create(1, 1);
            var nested = Table.Create(1, 2);
            nested.Rows[0].Cells[0] = new TableCell("one");
            nested.Rows[0].Cells[1] = new TableCell("two");
            outer.Rows[0].Cells[0].NestedTables.Add(nested);
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            var stops = view.NestedCaretStopsForTest;
            Assert.True(view.PlaceNestedCaretForTest(stops.First(s => s.Text == "one" && s.Offset == 1).Point));
            Assert.True(view.PlaceNestedCaretForTest(stops.First(s => s.Text == "two" && s.Offset == 1).Point, true));
            var text = view.SelectedText;
            Assert.NotEmpty(text);
            Assert.True(Navigate(view, Key.Up, shift: true));
            Assert.Equal(text, view.SelectedText);
            Assert.True(Navigate(view, Key.Down, shift: true));
            Assert.Equal(text, view.SelectedText);
        });
        Assert.True(ran);
    }

    private static void ShiftArrow(DocumentView view, Key key) => view.RaiseEvent(new KeyEventArgs
    {
        RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = KeyModifiers.Shift
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CommandShiftArrowRetainsTheOriginalParagraphOfAMultiParagraphSelection(bool nested, bool reverse)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("first"));
            var outer = Table.Create(1, 1);
            var target = nested ? Table.Create(1, 1) : outer;
            var cell = new TableCell("abc");
            cell.Paragraphs.Add(new Paragraph("def"));
            target.Rows[0].Cells[0] = cell;
            if (nested) outer.Rows[0].Cells[0].NestedTables.Add(target);
            document.Blocks.Add(outer);
            document.Blocks.Add(new Paragraph("last"));
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            if (nested)
            {
                var stops = view.NestedCaretStopsForTest;
                var anchor = stops.First(s => s.Text == (reverse ? "def" : "abc") && s.Offset == (reverse ? 2 : 1));
                var focus = stops.First(s => s.Text == (reverse ? "abc" : "def") && s.Offset == (reverse ? 1 : 2));
                Assert.True(view.PlaceNestedCaretForTest(anchor.Point));
                Assert.True(view.PlaceNestedCaretForTest(focus.Point, true));
            }
            else
            {
                view.PlaceCaretInCell(1, 0, 0, reverse ? 1 : 0, reverse ? 2 : 1);
                for (var i = 0; i < 5; i++) ShiftArrow(view, reverse ? Key.Left : Key.Right);
            }
            Assert.Equal("bc\nde", view.SelectedText);
            Assert.True(Navigate(view, Key.Up, shift: true));
            Assert.EndsWith(reverse ? "abc\nde" : "a", view.SelectedText);
            Assert.True(Navigate(view, Key.Down, shift: true));
            Assert.StartsWith(reverse ? "f" : "bc\ndef", view.SelectedText);
            Assert.True(Navigate(view, Key.Up, shift: true));
            Assert.EndsWith(reverse ? "abc\nde" : "a", view.SelectedText);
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
