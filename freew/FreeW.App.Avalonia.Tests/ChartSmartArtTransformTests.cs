using Avalonia;
using Avalonia.Media;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Tests;

public sealed class ChartSmartArtTransformTests
{
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public async Task Screen_pdf_and_accessibility_follow_object_transform(bool smartArt, int placement)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var chart = new Chart { Title = "Revenue", WidthPt = 160, HeightPt = 60, RotationAngle = 90, FlipH = true };
            chart.Categories.AddRange(["A", "B"]);
            chart.Series.Add(new ChartSeries("Series", [2, 4]));
            var diagram = SmartArt.Create(SmartArtKind.Process, ["Start", "Finish"]);
            diagram.WidthPt = 160;
            diagram.HeightPt = 60;
            diagram.RotationAngle = 90;
            diagram.FlipH = true;

            var paragraph = new Paragraph();
            if (placement == 2)
            {
                var group = new FreeW.Core.Model.DrawingGroup
                {
                    WidthPt = 200,
                    HeightPt = 100,
                    Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square }
                };
                group.Children.Add(smartArt ? diagram : chart);
                group.ChildOffsets.Add((20, 20));
                paragraph.Runs.Add(Run.FromDrawingGroup(group));
            }
            else
            {
                if (placement == 1)
                {
                    chart.Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square };
                    diagram.Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square };
                }
                paragraph.Runs.Add(smartArt ? Run.FromSmartArt(diagram) : Run.FromChart(chart));
            }

            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));

            var kind = smartArt ? DocumentAccessibilityNodeKind.SmartArt : DocumentAccessibilityNodeKind.Chart;
            var node = view.AutomationSemanticTree().ById.Values.Single(item => item.Kind == kind);
            var bounds = view.AutomationNodeBounds(node);
            bounds.Height.Should().BeGreaterThan(bounds.Width);

            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
                view.Render(context);
            HasFlippedRotation(drawing).Should().BeTrue("the screen must transform the object ink");

            var rotations = view.BuildPdfContent().Pages.SelectMany(page => Rotations(page.Ops));
            rotations.Should().Contain(group => Math.Abs(group.RotationDegrees - 90) < 0.01 && group.FlipH);
        });
        ran.Should().BeTrue();
    }

    private static bool HasFlippedRotation(Drawing drawing)
    {
        if (drawing is not DrawingGroup group)
            return false;
        if (group.Transform is MatrixTransform transform)
        {
            var matrix = transform.Matrix;
            if (Math.Abs(matrix.M12) > 0.9 && matrix.M11 * matrix.M22 - matrix.M12 * matrix.M21 < -0.9
                && group.Children.Count > 0)
                return true;
        }
        return group.Children.Any(HasFlippedRotation);
    }

    private static IEnumerable<PdfRotationGroup> Rotations(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
        {
            if (operation is PdfRotationGroup rotation)
            {
                yield return rotation;
                foreach (var nested in Rotations(rotation.Ops))
                    yield return nested;
            }
            else if (operation is PdfClipGroup clip)
            {
                foreach (var nested in Rotations(clip.Ops))
                    yield return nested;
            }
        }
    }
}
