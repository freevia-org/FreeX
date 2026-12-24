using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class RotatedCellArrowTests
{
    [Theory]
    [InlineData(CellTextDirection.Rotate90)]
    [InlineData(CellTextDirection.Rotate270)]
    public async Task Screen_arrows_follow_rotated_text_and_line_axes(CellTextDirection direction)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 1);
            table.Rows[0].HeightPt = 90;
            table.Rows[0].Cells[0] = new TableCell("AB\nCD") { TextDirection = direction };
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 1, 0, 0, 0, 1);

            MoveVertical(view, 1, false);
            view.CellCaretInfo?.Offset.Should().Be(direction == CellTextDirection.Rotate90 ? 0 : 2);
            MoveVertical(view, -1, true);
            view.CellCaretInfo?.Offset.Should().Be(1);

            var nextLine = direction == CellTextDirection.Rotate90 ? 1 : -1;
            view.MoveCaret(nextLine, false);
            view.CellCaretInfo?.Offset.Should().Be(4);
            view.MoveCaret(-nextLine, false);
            view.CellCaretInfo?.Offset.Should().Be(1);
        });
        ran.Should().BeTrue();
    }

    private static void MoveVertical(DocumentView view, int direction, bool extend) =>
        typeof(DocumentView).GetMethod("MoveCaretVertical", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.Invoke(view, [direction, extend]);
}
