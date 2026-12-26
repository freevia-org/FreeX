using Avalonia;
using Avalonia.Media;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Tests;

public sealed class TableCellTextDirectionTests
{
    [Theory]
    [InlineData(CellTextDirection.Rotate90)]
    [InlineData(CellTextDirection.Rotate270)]
    public async Task Rotated_cell_text_draws_with_rotation_and_hit_tests_in_visual_coordinates(
        CellTextDirection direction)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var cell = new TableCell("ABCD") { TextDirection = direction };
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = cell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);

            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));

            var cellRect = CellHitRect(view);
            var glyph = view.GetPlacedForBlock(0).Single(item => item.Ch == 'B');
            var angle = direction == CellTextDirection.Rotate90 ? -Math.PI / 2 : Math.PI / 2;
            var localPoint = new Point(glyph.X + glyph.W * 0.75, glyph.Y + glyph.LineHeight / 2);
            var visualPoint = RotateAround(localPoint, cellRect.Center, angle);
            view.TestHitTest(visualPoint).Should().NotBeNull();
            view.CellCaretInfo?.Offset.Should().Be(2,
                "the visual trailing half of B must map back to its logical trailing caret stop");

            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
                view.Render(context);

            Descendants(drawing)
                .OfType<DrawingGroup>()
                .Select(group => group.Transform)
                .OfType<MatrixTransform>()
                .Should().Contain(transform => Math.Abs(transform.Matrix.M12) > 0.5,
                    "cell glyphs must be painted under the same quarter-turn as their pointer geometry");

            var pdfGroups = view.BuildPdfContent().Pages
                .SelectMany(page => page.Ops)
                .OfType<PdfRotationGroup>()
                .ToArray();
            pdfGroups.Should().Contain(group =>
                    Math.Abs(group.RotationDegrees - (direction == CellTextDirection.Rotate90 ? 270 : 90)) < 0.01,
                "PDF output must preserve the authored table-cell text direction");
            pdfGroups.SelectMany(group => group.Ops).OfType<PdfText>().Should().NotBeEmpty();
        });

        ran.Should().BeTrue("the headless Avalonia drawing backend must be available");
    }

    private static Rect CellHitRect(DocumentView view)
    {
        var field = typeof(DocumentView).GetField("_cellHits",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new MissingFieldException("_cellHits");
        var item = ((System.Collections.IEnumerable)field.GetValue(view)!).Cast<object>().Single();
        return (Rect)item.GetType().GetField("Item1")!.GetValue(item)!;
    }

    private static Point RotateAround(Point point, Point center, double angle)
    {
        var dx = point.X - center.X;
        var dy = point.Y - center.Y;
        return new Point(
            center.X + dx * Math.Cos(angle) - dy * Math.Sin(angle),
            center.Y + dx * Math.Sin(angle) + dy * Math.Cos(angle));
    }

    private static IEnumerable<Drawing> Descendants(Drawing drawing)
    {
        yield return drawing;
        if (drawing is not DrawingGroup group)
            yield break;
        foreach (var child in group.Children)
            foreach (var descendant in Descendants(child))
                yield return descendant;
    }
}
