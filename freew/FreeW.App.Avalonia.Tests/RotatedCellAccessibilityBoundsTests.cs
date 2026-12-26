using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class RotatedCellAccessibilityBoundsTests
{
    [Theory]
    [InlineData(CellTextDirection.Rotate90)]
    [InlineData(CellTextDirection.Rotate270)]
    public async Task Text_run_bounds_follow_the_rotated_visual_text(CellTextDirection direction)
    {
        Rect bounds = default;
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 1);
            table.Rows[0].HeightPt = 150;
            table.Rows[0].Cells[0] = new TableCell("Rotated accessibility")
            {
                TextDirection = direction
            };
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);

            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));
            var node = view.AutomationSemanticTree().ById.Values.Single(item =>
                item.Kind == DocumentAccessibilityNodeKind.TextRun && item.Value == "Rotated accessibility");
            bounds = view.AutomationNodeBounds(node);
        });

        ran.Should().BeTrue();
        bounds.Width.Should().BeGreaterThan(0);
        bounds.Height.Should().BeGreaterThan(bounds.Width);
    }
}
