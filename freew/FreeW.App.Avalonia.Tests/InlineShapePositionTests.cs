using System.Reflection;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class InlineShapePositionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Shape_position_edits_preserve_wrapping_and_undo(bool floating)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var shape = new Shape(ShapeKind.Rectangle, 160, 40)
            {
                Placement = new FloatingPlacement
                {
                    Wrapping = floating ? ImageWrapping.Square : ImageWrapping.Inline
                }
            };
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph { Runs = { Run.FromShape(shape) } });
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 1056));
            view.Arrange(new Rect(0, 0, 816, 1056));
            if (floating)
            {
                view.SelectFloating(0, 0);
            }
            else
            {
                var node = view.AutomationSemanticTree().ById.Values.Single(item => item.Kind.ToString() == "Shape");
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                object?[] hit = [view.AutomationNodeBounds(node).Center, null];
                ((bool)typeof(DocumentView).GetMethod("TryHitTestInlineDrawingObject", flags)!.Invoke(view, hit)!).Should().BeTrue();
                typeof(DocumentView).GetMethod("SelectInlineDrawingObjectCore", flags)!.Invoke(view, [hit[1]]);
            }

            var original = view.GetSelectedShapePosition();
            original.Should().NotBeNull();
            view.SetSelectedShapePosition(46, 29, HorizontalAnchor.Page, VerticalAnchor.Page);
            view.GetSelectedShapePosition().Should().Be((46d, 29d, HorizontalAnchor.Page, VerticalAnchor.Page, false));
            shape.Placement!.Wrapping.Should().Be(floating ? ImageWrapping.Square : ImageWrapping.Inline);
            view.Undo();
            view.GetSelectedShapePosition().Should().Be(original);
            view.Redo();
            view.GetSelectedShapePosition().Should().Be((46d, 29d, HorizontalAnchor.Page, VerticalAnchor.Page, false));
            shape.Placement.Wrapping.Should().Be(floating ? ImageWrapping.Square : ImageWrapping.Inline);
        });
        ran.Should().BeTrue();
    }
}
