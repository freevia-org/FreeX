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

public sealed class DocumentViewCellContextSelectionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task Right_click_inside_cell_text_keeps_selection_and_enables_commands(bool reverse, bool multiParagraph) =>
        Session.Dispatch(() =>
        {
            var table = Table.Create(1, 2);
            var cell = table.Rows[0].Cells[0];
            cell.Paragraphs.Clear();
            cell.Paragraphs.Add(new Paragraph("ABCDE"));
            cell.Paragraphs.Add(new Paragraph("FGHIJ"));
            var (view, window) = CreateView(table);
            try
            {
                var point = CellPoint(view, 0, multiParagraph ? 1 : 0, 2);
                var endParagraph = multiParagraph ? 1 : 0;
                if (reverse)
                    view.SetCellTextSelectionForTest(0, 0, 0, endParagraph, 4, 0, 0, 0, 1);
                else
                    view.SetCellTextSelectionForTest(0, 0, 0, 0, 1, 0, 0, endParagraph, 4);
                var selected = view.SelectedText;
                var caret = view.CellCaretInfo;
                selected.Should().NotBeNullOrEmpty();
                RightClick(window, view, point);
                view.SelectedText.Should().Be(selected);
                view.CellCaretInfo.Should().Be(caret);
                AssertCommands(view, true);
            }
            finally { Close(window, view); }
        }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Right_click_outside_cell_selection_places_caret_in_clicked_cell(bool otherCell) =>
        Session.Dispatch(() =>
        {
            var table = Table.Create(1, 2);
            table.Rows[0].Cells[0] = new TableCell("ABCDE");
            table.Rows[0].Cells[1] = new TableCell("XYZ");
            var (view, window) = CreateView(table);
            try
            {
                var point = CellPoint(view, otherCell ? 1 : 0, 0, 0);
                view.SetCellTextSelectionForTest(0, 0, 0, 0, 1, 0, 0, 0, 4);
                RightClick(window, view, point);
                view.SelectedText.Should().BeEmpty();
                view.CellCaretInfo.Should().Be((0, 0, otherCell ? 1 : 0, 0, 0));
                AssertCommands(view, false);
            }
            finally { Close(window, view); }
        }, CancellationToken.None);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task Nested_cell_right_click_respects_the_owning_table(bool reverse, bool otherTable) =>
        Session.Dispatch(() =>
        {
            var outerA = Table.Create(1, 1);
            var outerB = Table.Create(1, 1);
            var innerA = Table.Create(1, 1);
            var innerB = Table.Create(1, 1);
            innerA.Rows[0].Cells[0] = new TableCell("ABCDE");
            innerB.Rows[0].Cells[0] = new TableCell("XYZ");
            outerA.Rows[0].Cells[0].NestedTables.Add(innerA);
            outerB.Rows[0].Cells[0].NestedTables.Add(innerB);
            var (view, window) = CreateView(outerA, outerB);
            try
            {
                var stops = view.NestedCaretStopsForTest.ToArray();
                Point Stop(string text, int offset) => stops.Single(s => s.Text == text && s.Offset == offset).Point;
                view.PlaceNestedCaretForTest(Stop("ABCDE", reverse ? 4 : 1)).Should().BeTrue();
                view.PlaceNestedCaretForTest(Stop("ABCDE", reverse ? 1 : 4), true).Should().BeTrue();
                view.SelectedText.Should().Be("BCD");
                var caretOffset = view.NestedCaretOffsetForTest;
                RightClick(window, view, Stop(otherTable ? "XYZ" : "ABCDE", 2));
                if (otherTable)
                {
                    view.SelectedText.Should().BeEmpty();
                    view.NestedCaretTextForTest.Should().Be("XYZ");
                    view.NestedCaretOffsetForTest.Should().Be(2);
                }
                else
                {
                    view.SelectedText.Should().Be("BCD");
                    view.NestedCaretTextForTest.Should().Be("ABCDE");
                    view.NestedCaretOffsetForTest.Should().Be(caretOffset);
                }
                AssertCommands(view, !otherTable);
            }
            finally { Close(window, view); }
        }, CancellationToken.None);

    private static (DocumentView, Window) CreateView(params Table[] tables)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        foreach (var table in tables) document.Blocks.Add(table);
        var view = new DocumentView();
        view.LoadDocument(document);
        var window = new Window { Width = 900, Height = 1000, Content = view };
        window.Show();
        window.Measure(new Size(900, 1000));
        window.Arrange(new Rect(0, 0, 900, 1000));
        return (view, window);
    }

    private static Point CellPoint(DocumentView view, int col, int paragraph, int offset)
    {
        view.PlaceCaretInCell(0, 0, col, paragraph, offset);
        var start = view.CaretRectForTest!.Value;
        view.PlaceCaretInCell(0, 0, col, paragraph, offset + 1);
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

    private static void AssertCommands(DocumentView view, bool enabled)
    {
        var menu = view.ActiveContextMenuForTests;
        menu.Should().NotBeNull();
        foreach (var id in new[] { FreeWContextMenuPlanner.EditorCut, FreeWContextMenuPlanner.EditorCopy })
            menu!.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, id)).IsEnabled.Should().Be(enabled);
    }

    private static void Close(Window window, DocumentView view)
    {
        view.ActiveContextMenuForTests?.Close();
        window.Close();
    }
}
