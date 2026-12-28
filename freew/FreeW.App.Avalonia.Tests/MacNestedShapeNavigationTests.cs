using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacNestedShapeNavigationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WordAndLineGesturesStayInNestedOrShapeText(bool shapeStory)
    {
        if (!OperatingSystem.IsMacOS()) return;
        var ran = await HeadlessUiThread.Run(() =>
        {
            const string text = "alpha beta";
            var document = TextDocument.CreateEmpty();
            Paragraph paragraph;
            Shape? shapeTarget = null;
            if (shapeStory)
            {
                document.Blocks.Clear();
                var body = new Paragraph();
                var shape = new Shape(ShapeKind.TextBox, 144, 108, "#FFFFFF")
                {
                    Placement = new FloatingPlacement { Wrapping = ImageWrapping.InFront }
                };
                shapeTarget = shape;
                paragraph = new Paragraph(text);
                shape.TextParagraphs.Add(paragraph);
                body.Runs.Add(new Run(string.Empty, RunFormatting.Default) { Shape = shape });
                document.Blocks.Add(body);
            }
            else
            {
                var inner = Table.Create(1, 1);
                inner.Rows[0].Cells[0] = new TableCell(text);
                paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
                var outer = Table.Create(1, 1);
                outer.Rows[0].Cells[0].NestedTables.Add(inner);
                document.Blocks.Clear();
                document.Blocks.Add(outer);
            }

            string LiveText() => shapeTarget is null ? paragraph.PlainText : shapeTarget.TextParagraphs[0].PlainText;
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            if (shapeStory)
            {
                view.SelectFloating(0, 0);
                Assert.True(view.EnterSelectedShapeTextEditing());
            }

            void Place(int offset)
            {
                if (shapeStory)
                    view.SelectShapeTextRangeForTest(0, offset, offset);
                else
                {
                    var stop = view.NestedCaretStopsForTest.First(s => s.Text == text && s.Offset == offset);
                    Assert.True(view.PlaceNestedCaretForTest(stop.Point));
                }
            }
            Place(0);
            Press(view, Key.Right, KeyModifiers.Alt | KeyModifiers.Shift);
            Assert.Equal("alpha ", view.SelectedText);
            Place(5);
            Press(view, Key.Left, KeyModifiers.Meta | KeyModifiers.Shift);
            Assert.Equal("alpha", view.SelectedText);
            Place(5);
            Press(view, Key.Right, KeyModifiers.Meta | KeyModifiers.Shift);
            Assert.Equal(" beta", view.SelectedText);
            Place(10);
            Press(view, Key.Back, KeyModifiers.Alt);
            Assert.Equal("alpha ", LiveText());
            view.Undo();
            Assert.Equal(text, LiveText());
            view.Measure(new Size(900, 4000));
            Place(0);
            view.SetProtection(ProtectionMode.CommentsOnly);
            Press(view, Key.Delete, KeyModifiers.Alt);
            Assert.Equal(text, LiveText());
        });
        Assert.True(ran);
    }

    private static void Press(DocumentView view, Key key, KeyModifiers modifiers)
    {
        var args = new KeyEventArgs { Key = key, KeyModifiers = modifiers, RoutedEvent = DocumentView.KeyDownEvent };
        view.RaiseKeyDownForContextMenuTests(args);
        Assert.True(args.Handled);
    }
}
