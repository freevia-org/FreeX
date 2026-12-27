using System.Threading;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewTypingUndoTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task Adjacent_typing_is_one_undo_and_redo()
    {
        await Session.Dispatch(() =>
        {
            var view = NewView("hello world");
            view.SetBodySelectionForTest(0, 0, 0, 5);
            Type(view, "G", "a", "m", "m", "a");
            Assert.Equal("Gamma world", view.Document.PlainText);
            view.Undo();
            Assert.Equal("hello world", view.Document.PlainText);
            view.Redo();
            Assert.Equal("Gamma world", view.Document.PlainText);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Explicit_boundary_preserves_previous_undo_step()
    {
        await Session.Dispatch(() =>
        {
            var view = NewView("");
            Type(view, "a", "b");
            view.EndTypingUndoGroup();
            Type(view, "c", "d");
            view.Undo();
            Assert.Equal("ab", view.Document.PlainText);
            view.Undo();
            Assert.Equal("", view.Document.PlainText);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Cell_typing_groups_without_crossing_cells()
    {
        await Session.Dispatch(() =>
        {
            var table = Table.Create(1, 2);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView { AutoCorrectEnabled = false };
            view.LoadDocument(document);
            view.PlaceCaretInCell(0, 0, 0, 0, 0);
            Type(view, "a", "b");
            view.PlaceCaretInCell(0, 0, 1, 0, 0);
            Type(view, "c", "d");
            view.Undo();
            Assert.Equal("ab", table.Rows[0].Cells[0].Paragraphs[0].PlainText);
            Assert.Equal("", table.Rows[0].Cells[1].Paragraphs[0].PlainText);
            view.Undo();
            Assert.Equal("", table.Rows[0].Cells[0].Paragraphs[0].PlainText);
            view.Redo();
            Assert.Equal("ab", table.Rows[0].Cells[0].Paragraphs[0].PlainText);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Header_typing_is_one_undo_without_changing_body()
    {
        await Session.Dispatch(() =>
        {
            var view = NewView("body");
            var header = new HeaderFooter("header");
            view.Document.FinalSectionHeadersFooters.Header = header;
            view.PlaceCaretInHeaderFooter(false, 0, 6);
            Type(view, "a", "b", "c");
            Assert.Equal("headerabc", header.Paragraphs[0].PlainText);
            view.Undo();
            Assert.Equal("header", header.Paragraphs[0].PlainText);
            Assert.Equal("body", view.Document.PlainText);
            view.Redo();
            Assert.Equal("headerabc", header.Paragraphs[0].PlainText);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Text_box_typing_is_one_undo()
    {
        await Session.Dispatch(() =>
        {
            var view = NewView("body");
            var paragraph = (Paragraph)view.Document.Blocks[0];
            var shape = new Shape(ShapeKind.TextBox, 144, 108, "#FFFFFF")
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
            };
            shape.TextParagraphs.Add(new Paragraph("box"));
            paragraph.Runs.Add(new Run(string.Empty, RunFormatting.Default) { Shape = shape });
            view.Measure(new Size(816, 2000));
            view.SelectFloating(0, 1);
            Assert.True(view.EnterSelectedShapeTextEditing());
            Type(view, "a", "b", "c");
            Assert.Equal("boxabc", shape.TextParagraphs[0].PlainText);
            view.Undo();
            Assert.Equal("box", shape.TextParagraphs[0].PlainText);
            view.Redo();
            Assert.Equal("boxabc", shape.TextParagraphs[0].PlainText);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Nested_cell_typing_is_one_undo()
    {
        await Session.Dispatch(() =>
        {
            var nested = Table.Create(1, 1);
            nested.Rows[0].Cells[0] = new TableCell("nested");
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(nested);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(outer);
            var view = new DocumentView { AutoCorrectEnabled = false };
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            var stop = view.NestedCaretStopsForTest.First(s => s.Text == "nested" && s.Offset == 6);
            Assert.True(view.PlaceNestedCaretForTest(stop.Point));
            Type(view, "a", "b", "c");
            Assert.Equal("nestedabc", nested.Rows[0].Cells[0].Paragraphs[0].PlainText);
            view.Undo();
            Assert.Equal("nested", nested.Rows[0].Cells[0].Paragraphs[0].PlainText);
            view.Redo();
            Assert.Equal("nestedabc", nested.Rows[0].Cells[0].Paragraphs[0].PlainText);
        }, CancellationToken.None);
    }

    private static DocumentView NewView(string text)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph(text));
        var view = new DocumentView { AutoCorrectEnabled = false };
        view.LoadDocument(document);
        return view;
    }

    private static void Type(DocumentView view, params string[] characters)
    {
        foreach (var character in characters)
            view.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = character });
    }
}
