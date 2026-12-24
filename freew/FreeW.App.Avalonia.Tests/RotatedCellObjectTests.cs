using Avalonia;
using Avalonia.Media;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Tests;

public sealed class RotatedCellObjectTests
{
    [Theory]
    [InlineData(CellTextDirection.Rotate90)]
    [InlineData(CellTextDirection.Rotate270)]
    public async Task Equation_pdf_uses_cell_rotation_and_exact_row_clip(CellTextDirection direction)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 1);
            table.Rows[0].HeightPt = 90;
            table.Rows[0].HeightRule = TableRowHeightRule.Exact;
            var cell = table.Rows[0].Cells[0];
            cell.TextDirection = direction;
            cell.Paragraphs[0].Runs.Clear();
            var equation = EquationLinearFormat.Parse("x^2");
            cell.Paragraphs[0].Runs.Add(Run.FromEquation(equation));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 1056));
            var cellHit = FieldEnumerable(view, "_cellHits").Single();
            var cellRect = (Rect)cellHit.GetType().GetField("Item1")!.GetValue(cellHit)!;
            var bounds = view.EquationBoundsForTest(equation)!.Value;
            var delta = bounds.Center - cellRect.Center;
            var visual = direction == CellTextDirection.Rotate90
                ? new Point(cellRect.Center.X + delta.Y, cellRect.Center.Y - delta.X)
                : new Point(cellRect.Center.X - delta.Y, cellRect.Center.Y + delta.X);
            view.TrySelectEquation(visual, edit: false).Should().BeTrue();
            view.SelectedEquation().Should().BeSameAs(equation);
            var clips = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfClipGroup>();
            clips.SelectMany(clip => clip.Ops).OfType<PdfRotationGroup>()
                .Should().Contain(group => Math.Abs(group.RotationDegrees -
                    (direction == CellTextDirection.Rotate90 ? 270 : 90)) < 0.01 && group.Ops.Count > 0);
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(CellTextDirection.Rotate90)]
    [InlineData(CellTextDirection.Rotate270)]
    public async Task Embedded_objects_follow_cell_rotation_and_page_alignment(CellTextDirection direction)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(1, 1);
            table.Rows[0].HeightPt = 90;
            table.Rows[0].HeightRule = TableRowHeightRule.Exact;
            var cell = table.Rows[0].Cells[0];
            cell.TextDirection = direction;
            cell.Paragraphs[0].Runs.Clear();
            cell.Paragraphs[0].Runs.Add(Run.FromEmbeddedObject(
                EmbeddedObject.Create([1, 2, 3], "Acme.Package", widthPt: 32, heightPt: 24)));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            document.Page.VerticalAlignment = PageVerticalAlignment.Center;
            document.Page.MirrorMargins = true;
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));

            var objects = FieldEnumerable(view, "_inlineEmbeddedObjects");
            var embedded = objects.Single();
            var objectRect = Property<Rect>(embedded, "Rect");
            var center = Property<Point>(embedded, "CellTextRotationCenter");
            var clip = Property<Rect>(embedded, "CellTextClip");
            center.X.Should().BeApproximately(clip.Center.X, 0.1);
            center.Y.Should().BeApproximately(clip.Center.Y, 0.1);
            var cellHit = FieldEnumerable(view, "_cellHits").Single();
            var cellRect = (Rect)cellHit.GetType().GetField("Item1")!.GetValue(cellHit)!;
            center.X.Should().BeApproximately(cellRect.Center.X, 0.1);
            center.Y.Should().BeApproximately(cellRect.Center.Y, 0.1);

            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
                view.Render(context);
            HasRotatedGeometry(drawing, objectRect, false).Should().BeTrue();

            var clips = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfClipGroup>();
            clips.SelectMany(clipGroup => clipGroup.Ops).OfType<PdfRotationGroup>()
                .Should().Contain(group => Math.Abs(group.RotationDegrees -
                    (direction == CellTextDirection.Rotate90 ? 270 : 90)) < 0.01
                    && group.Ops.OfType<PdfFillRect>().Any());
        });
        ran.Should().BeTrue();
    }

    private static IEnumerable<object> FieldEnumerable(DocumentView view, string name) =>
        ((System.Collections.IEnumerable)typeof(DocumentView).GetField(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(view)!).Cast<object>();

    private static T Property<T>(object instance, string name) =>
        (T)instance.GetType().GetProperty(name)!.GetValue(instance)!;

    private static bool HasRotatedGeometry(Drawing drawing, Rect rect, bool rotated)
    {
        if (rotated && drawing is GeometryDrawing { Geometry: { } geometry }
            && Math.Abs(geometry.Bounds.X - rect.X) < 0.1 && Math.Abs(geometry.Bounds.Y - rect.Y) < 0.1
            && Math.Abs(geometry.Bounds.Width - rect.Width) < 0.1 && Math.Abs(geometry.Bounds.Height - rect.Height) < 0.1)
            return true;
        if (drawing is not DrawingGroup group)
            return false;
        rotated |= group.Transform is MatrixTransform transform && Math.Abs(transform.Matrix.M12) > 0.5;
        return group.Children.Any(child => HasRotatedGeometry(child, rect, rotated));
    }
}
