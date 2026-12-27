using System.Threading;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewTextInputMethodTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task Rtl_composition_cursor_follows_shaped_text_and_caret_formatting()
    {
        await Session.Dispatch(() =>
        {
            var view = NewView("\u05d0\u05d1\u05d2");
            var paragraph = (Paragraph)view.Document.Blocks[0];
            paragraph.Formatting = ParagraphFormatting.Default with { Rtl = true };
            paragraph.Runs[0].Formatting = RunFormatting.Default with { FontSizePt = 30 };
            view.Measure(new global::Avalonia.Size(816, 2000));
            view.SetBodySelectionForTest(0, 0, 0, 0);
            var client = RequestClient(view);
            client.SetPreeditText("\u05d0\u05d1", 0);
            var start = client.CursorRectangle;
            client.SetPreeditText("\u05d0\u05d1", 2);
            var end = client.CursorRectangle;
            Assert.True(end.X < start.X);
            Assert.True(start.X - end.X > 20, "Composition should use the 30pt caret font.");
            Assert.Equal("\u05d0\u05d1\u05d2", view.Document.PlainText);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Composition_cursor_does_not_split_a_grapheme()
    {
        await Session.Dispatch(() =>
        {
            var view = NewView("abc");
            view.Measure(new global::Avalonia.Size(816, 2000));
            var client = RequestClient(view);
            client.SetPreeditText("a\u0301b", 0);
            var start = client.CursorRectangle;
            client.SetPreeditText("a\u0301b", 1);
            Assert.Equal(start.X, client.CursorRectangle.X, 3);
            client.SetPreeditText("a\u0301b", 2);
            Assert.True(client.CursorRectangle.X > start.X);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Composition_does_not_change_document_until_committed()
    {
        await Session.Dispatch(() =>
        {
            var view = NewView("hello world");
            view.SetBodySelectionForTest(0, 6, 0, 11);
            var client = RequestClient(view);
            client.SupportsPreedit.Should().BeTrue();
            client.SupportsSurroundingText.Should().BeTrue();
            client.SurroundingText.Should().Be("hello world");
            client.Selection.Should().Be(new TextSelection(6, 11));

            client.SetPreeditText("\u65e5\u672c", 1);
            view.Document.PlainText.Should().Be("hello world");
            client.SetPreeditText(null);
            view.Document.PlainText.Should().Be("hello world");

            view.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "\u65e5\u672c" });
            view.Document.PlainText.Should().Be("hello \u65e5\u672c");
            view.Undo();
            view.Document.PlainText.Should().Be("hello world");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Selection_is_clamped_and_can_span_body_paragraphs()
    {
        await Session.Dispatch(() =>
        {
            var view = NewView("first");
            view.Document.Blocks.Add(new Paragraph("second"));
            var client = RequestClient(view);
            client.Selection = new TextSelection(99, -4);
            client.Selection.Should().Be(new TextSelection(5, 0));
            client.SurroundingText.Should().Be("first");

            view.SetBodySelectionForTest(0, 1, 1, 2);
            client.SupportsSurroundingText.Should().BeTrue();
            client.SurroundingText.Should().Be("first\nsecond");
            client.Selection.Should().Be(new TextSelection(1, 8));
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cross_paragraph_selection_anchors_ime_at_document_start(bool reverse)
    {
        await Session.Dispatch(() =>
        {
            var view = NewView("first paragraph");
            view.Document.Blocks.Add(new Paragraph("second paragraph"));
            view.Measure(new global::Avalonia.Size(816, 2000));
            view.SetBodySelectionForTest(0, 2, 0, 2);
            var client = RequestClient(view);
            var expected = client.CursorRectangle;
            expected.Height.Should().BeGreaterThan(0);

            if (reverse) view.SetBodySelectionForTest(1, 3, 0, 2);
            else view.SetBodySelectionForTest(0, 2, 1, 3);
            client.CursorRectangle.Should().Be(expected);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Header_composition_replaces_only_the_header_selection()
    {
        await Session.Dispatch(() =>
        {
            var view = NewView("body");
            view.Document.FinalSectionHeadersFooters.Header = new HeaderFooter("header text");
            view.Measure(new global::Avalonia.Size(816, 2000));
            view.PlaceCaretInHeaderFooter(footer: false, offset: 2);
            var client = RequestClient(view);
            client.SupportsSurroundingText.Should().BeTrue();
            client.SurroundingText.Should().Be("header text");
            client.Selection = new TextSelection(2, 6);
            client.Selection.Should().Be(new TextSelection(2, 6));
            view.InsertText("X");
            view.Document.FinalSectionHeadersFooters.Header!.PlainText.Should().Be("heX text");
            view.Document.PlainText.Should().Contain("body");
            view.Undo();
            view.Document.FinalSectionHeadersFooters.Header!.PlainText.Should().Be("header text");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Nested_cell_composition_uses_the_nested_paragraph()
    {
        await Session.Dispatch(() =>
        {
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("nested text");
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var point = view.NestedCaretStopsForTest.Single(s => s.Text == "nested text" && s.Offset == 1).Point;
            view.PlaceNestedCaretForTest(point).Should().BeTrue();
            var client = RequestClient(view);
            client.SurroundingText.Should().Be("nested text");
            client.Selection = new TextSelection(1, 6);
            view.InsertText("X");
            inner.Rows[0].Cells[0].PlainText.Should().Be("nX text");
            view.Undo();
            inner.Rows[0].Cells[0].PlainText.Should().Be("nested text");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Text_box_composition_spans_formatted_runs()
    {
        await Session.Dispatch(() =>
        {
            var view = NewView("body");
            var shape = new Shape(ShapeKind.TextBox, 144, 108, "#FFFFFF")
            {
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
            };
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("shape ", RunFormatting.Default with { Bold = true }));
            paragraph.Runs.Add(new Run("text"));
            shape.TextParagraphs.Add(paragraph);
            view.Document.Paragraphs.Single().Runs.Add(Run.FromShape(shape));
            view.Measure(new global::Avalonia.Size(816, 2000));
            view.SelectFloating(0, 1);
            view.EnterSelectedShapeTextEditing().Should().BeTrue();
            view.SelectShapeTextRangeForTest(0, 1, 5).Should().BeTrue();
            var client = RequestClient(view);
            client.SurroundingText.Should().Be("shape text");
            client.Selection.Should().Be(new TextSelection(1, 5));
            client.Selection = new TextSelection(3, 8);
            client.Selection.Should().Be(new TextSelection(3, 8));
            view.InsertText("X");
            shape.TextParagraphs[0].PlainText.Should().Be("shaXxt");
            view.Undo();
            shape.TextParagraphs[0].PlainText.Should().Be("shape text");
        }, CancellationToken.None);
    }

    private static DocumentView NewView(string text)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph(text));
        var view = new DocumentView();
        view.LoadDocument(document);
        return view;
    }

    private static TextInputMethodClient RequestClient(DocumentView view)
    {
        var args = new TextInputMethodClientRequestedEventArgs
        {
            RoutedEvent = InputElement.TextInputMethodClientRequestedEvent
        };
        view.RaiseEvent(args);
        return args.Client ?? throw new InvalidOperationException("Text input client was not provided.");
    }
}
