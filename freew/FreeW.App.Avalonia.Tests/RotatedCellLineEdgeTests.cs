using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class RotatedCellLineEdgeTests
{
    [Theory]
    [InlineData(CellTextDirection.Horizontal)]
    [InlineData(CellTextDirection.Rotate90)]
    [InlineData(CellTextDirection.Rotate270)]
    public async Task Home_and_end_use_the_current_rotated_line(CellTextDirection direction)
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
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 4, 0, 0, 0, 4);

            view.MoveToLineEdge(toStart: true, extend: false);
            view.CellCaretInfo?.Offset.Should().Be(3);
            var home = view.CaretRectForTest!.Value;
            if (direction == CellTextDirection.Horizontal)
                home.Height.Should().BeGreaterThan(home.Width);
            else
                home.Width.Should().BeGreaterThan(home.Height, "the caret is horizontal in a rotated cell");

            view.MoveToLineEdge(toStart: false, extend: true);
            view.CellCaretInfo?.Offset.Should().Be(5);
            var end = view.CaretRectForTest!.Value;
            if (direction == CellTextDirection.Horizontal)
                end.Center.X.Should().BeGreaterThan(home.Center.X);
            else if (direction == CellTextDirection.Rotate90)
                end.Center.Y.Should().BeLessThan(home.Center.Y);
            else
                end.Center.Y.Should().BeGreaterThan(home.Center.Y);
        });
        ran.Should().BeTrue();
    }
}
