using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class FloatingGroupAccessibilityBoundsTests
{
    [Fact]
    public async Task Child_automation_bounds_follow_parent_group_rotation()
    {
        Rect bounds = default;
        IReadOnlyList<int>? objectPath = null;
        var ran = await HeadlessUiThread.Run(() =>
        {
            var child = Shape.TextBoxWith("Grouped text", 120, 40);
            child.AltText = "Grouped callout";
            var group = new DrawingGroup
            {
                WidthPt = 220,
                HeightPt = 110,
                RotationAngle = 90,
                Placement = new FloatingPlacement { Wrapping = ImageWrapping.Square }
            };
            group.Children.Add(child);
            group.ChildOffsets.Add((40, 20));

            var paragraph = new Paragraph { Runs = { Run.FromDrawingGroup(group) } };
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(800, 600));
            view.Arrange(new Rect(0, 0, 800, 600));

            var node = view.AutomationSemanticTree().ById.Values.Single(item =>
                item.Kind == DocumentAccessibilityNodeKind.Shape && item.Name == "Grouped callout");
            objectPath = node.ObjectPath;
            bounds = view.AutomationNodeBounds(node);
        });

        ran.Should().BeTrue();
        objectPath.Should().NotBeNull().And.NotBeEmpty();
        bounds.Width.Should().BeGreaterThan(0);
        bounds.Height.Should().BeGreaterThan(bounds.Width);
    }
}
