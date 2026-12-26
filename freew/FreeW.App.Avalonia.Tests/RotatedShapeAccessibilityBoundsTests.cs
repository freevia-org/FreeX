using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class RotatedShapeAccessibilityBoundsTests
{
    [Fact]
    public async Task Rotated_floating_shape_bounds_follow_its_rendered_rotation()
    {
        Rect bounds = default;
        var ran = await HeadlessUiThread.Run(() =>
        {
            var shape = Shape.TextBoxWith("Accessible shape", 160, 60);
            shape.AltText = "Rotated callout";
            shape.RotationAngle = 90;
            shape.Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square };
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromShape(shape));
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);

            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 400));
            view.Arrange(new Rect(0, 0, 800, 400));
            var node = view.AutomationSemanticTree().ById.Values.Single(item =>
                item.Kind == DocumentAccessibilityNodeKind.Shape && item.Name == "Rotated callout");
            bounds = view.AutomationNodeBounds(node);
        });

        ran.Should().BeTrue();
        bounds.Width.Should().BeGreaterThan(0);
        bounds.Height.Should().BeGreaterThan(bounds.Width);
    }
}
