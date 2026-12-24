using System.Reflection;
using Avalonia;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Tests;

public sealed class InlineSelectionTransformTests
{
    [Theory]
    [InlineData("Chart")]
    [InlineData("WordArt")]
    [InlineData("SmartArt")]
    public async Task Inline_selection_outline_uses_the_rendered_object_transform(string kind)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var paragraph = new Paragraph();
            var chart = new Chart { Title = "Revenue", WidthPt = 160, HeightPt = 60, RotationAngle = 90, FlipH = true };
            chart.Categories.AddRange(["A", "B"]);
            chart.Series.Add(new ChartSeries("Series", [2, 4]));
            var wordArt = new WordArt("Transform", WordArtStyle.GlowBlue, 36) { RotationAngle = 90, FlipH = true };
            var smartArt = SmartArt.Create(SmartArtKind.Process, ["Start", "Finish"]);
            smartArt.WidthPt = 160;
            smartArt.HeightPt = 60;
            smartArt.RotationAngle = 90;
            smartArt.FlipH = true;
            paragraph.Runs.Add(kind switch
            {
                "Chart" => Run.FromChart(chart),
                "WordArt" => Run.FromWordArt(wordArt),
                _ => Run.FromSmartArt(smartArt)
            });
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));

            var node = view.AutomationSemanticTree().ById.Values.Single(item => item.Kind.ToString() == kind);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            object?[] args = [view.AutomationNodeBounds(node).Center, null];
            var hit = typeof(DocumentView).GetMethod("TryHitTestInlineDrawingObject", flags)!;
            ((bool)hit.Invoke(view, args)!).Should().BeTrue();
            typeof(DocumentView).GetMethod("SelectInlineDrawingObjectCore", flags)!.Invoke(view, [args[1]]);

            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
                view.Render(context);
            HasTransformedOutline(drawing, false).Should().BeTrue();
        });
        ran.Should().BeTrue();
    }

    private static bool HasTransformedOutline(Drawing drawing, bool transformed)
    {
        if (drawing is GeometryDrawing geometry)
            return transformed && Math.Abs((geometry.Pen?.Thickness ?? 0) - 1.5) < 0.01;
        if (drawing is not DrawingGroup group)
            return false;
        transformed |= group.Transform is MatrixTransform transform && Math.Abs(transform.Matrix.M12) > 0.9
            && transform.Matrix.M11 * transform.Matrix.M22 - transform.Matrix.M12 * transform.Matrix.M21 < -0.9;
        return group.Children.Any(child => HasTransformedOutline(child, transformed));
    }
}
