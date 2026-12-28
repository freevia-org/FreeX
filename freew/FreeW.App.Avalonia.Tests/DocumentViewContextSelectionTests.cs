using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.ContextMenus;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewContextSelectionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task Right_click_inside_body_selection_preserves_it_and_enables_edit_commands(
        bool reverse, bool multiParagraph) => Session.Dispatch(() =>
    {
        var (view, window) = CreateView();
        try
        {
            var point = GlyphPoint(view, multiParagraph ? 1 : 0, multiParagraph ? 2 : 5);
            if (reverse)
                view.SetBodySelectionForTest(multiParagraph ? 1 : 0, multiParagraph ? 4 : 8, 0, 3);
            else
                view.SetBodySelectionForTest(0, 3, multiParagraph ? 1 : 0, multiParagraph ? 4 : 8);

            var selected = view.SelectedText;
            var caret = view.CaretRectForTest;
            selected.Should().NotBeNullOrEmpty();
            RightClick(window, view, point);

            view.SelectedText.Should().Be(selected);
            view.CaretRectForTest.Should().Be(caret);
            var menu = view.ActiveContextMenuForTests;
            menu.Should().NotBeNull();
            Command(menu!, FreeWContextMenuPlanner.EditorCut).IsEnabled.Should().BeTrue();
            Command(menu!, FreeWContextMenuPlanner.EditorCopy).IsEnabled.Should().BeTrue();
        }
        finally
        {
            view.ActiveContextMenuForTests?.Close();
            window.Close();
        }
    }, CancellationToken.None);

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public Task Right_click_outside_body_selection_moves_caret_and_disables_selection_commands(int offset) =>
        Session.Dispatch(() =>
        {
            var (view, window) = CreateView();
            try
            {
                var point = GlyphPoint(view, 0, offset);
                view.MoveCaretToBlockForTest(0, offset);
                var expectedCaret = view.CaretRectForTest;
                view.SetBodySelectionForTest(0, 3, 0, 8);
                RightClick(window, view, point);

                view.SelectedText.Should().BeEmpty();
                view.CaretRectForTest!.Value.X.Should().BeApproximately(expectedCaret!.Value.X, 1);
                var menu = view.ActiveContextMenuForTests;
                menu.Should().NotBeNull();
                Command(menu!, FreeWContextMenuPlanner.EditorCut).IsEnabled.Should().BeFalse();
                Command(menu!, FreeWContextMenuPlanner.EditorCopy).IsEnabled.Should().BeFalse();
            }
            finally
            {
                view.ActiveContextMenuForTests?.Close();
                window.Close();
            }
        }, CancellationToken.None);

    private static (DocumentView, Window) CreateView()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("AAAA BBBB CCCC"));
        document.Blocks.Add(new Paragraph("DDDD EEEE"));
        var view = new DocumentView();
        view.LoadDocument(document);
        var window = new Window { Width = 900, Height = 700, Content = view };
        window.Show();
        window.Measure(new Size(900, 700));
        window.Arrange(new Rect(0, 0, 900, 700));
        return (view, window);
    }

    private static Point GlyphPoint(DocumentView view, int block, int offset)
    {
        view.MoveCaretToBlockForTest(block, offset);
        var start = view.CaretRectForTest!.Value;
        view.MoveCaretToBlockForTest(block, offset + 1);
        var end = view.CaretRectForTest!.Value;
        return new Point(start.X + (end.X - start.X) * 0.25, start.Y + start.Height / 2);
    }

    private static void RightClick(Window window, DocumentView view, Point point)
    {
        var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
        var rootPoint = view.TranslatePoint(point, window) ?? point;
        view.RaiseEvent(new PointerPressedEventArgs(
            view, pointer, window, rootPoint, 0,
            new PointerPointProperties(RawInputModifiers.RightMouseButton, PointerUpdateKind.RightButtonPressed),
            KeyModifiers.None));
    }

    private static MenuItem Command(ContextMenu menu, string id) =>
        menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, id));
}
