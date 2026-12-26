using Avalonia;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Tests;

public sealed class TableCellSelectionPaintTests
{
    [Theory]
    [InlineData(CellTextDirection.Horizontal, false)]
    [InlineData(CellTextDirection.Rotate90, false)]
    [InlineData(CellTextDirection.Rotate90, true)]
    [InlineData(CellTextDirection.Rotate270, false)]
    [InlineData(CellTextDirection.Rotate270, true)]
    public async Task Cell_text_selection_paints_only_selected_glyphs_under_the_cell_transform(
        CellTextDirection direction, bool reverse)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("ABCD") { TextDirection = direction };
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));
            view.SetCellTextSelectionForTest(0, 0, 0, 0, reverse ? 3 : 1,
                0, 0, 0, reverse ? 1 : 3);

            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
                view.Render(context);

            var highlights = Highlights(drawing, false).ToArray();
            var glyphs = view.GetPlacedForBlock(0).Where(g => g.Ch is 'B' or 'C').ToArray();
            highlights.Should().HaveCount(2);
            foreach (var glyph in glyphs)
                highlights.Should().Contain(h => Math.Abs(h.Bounds.X - glyph.X) < 0.1
                    && Math.Abs(h.Bounds.Y - glyph.Y) < 0.1
                    && h.Rotated == (direction != CellTextDirection.Horizontal));
        });
        ran.Should().BeTrue();
    }

    private static IEnumerable<(Rect Bounds, bool Rotated)> Highlights(Drawing drawing, bool rotated)
    {
        if (drawing is GeometryDrawing { Brush: ISolidColorBrush brush, Geometry: { } geometry }
            && brush.Color == Color.FromArgb(0x55, 0x33, 0x99, 0xFF))
            yield return (geometry.Bounds, rotated);
        if (drawing is not DrawingGroup group)
            yield break;
        rotated |= group.Transform is MatrixTransform transform && Math.Abs(transform.Matrix.M12) > 0.5;
        foreach (var child in group.Children)
        foreach (var highlight in Highlights(child, rotated))
            yield return highlight;
    }
}
