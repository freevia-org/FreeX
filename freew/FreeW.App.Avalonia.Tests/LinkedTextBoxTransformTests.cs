using System;
using System.Linq;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class LinkedTextBoxTransformTests
{
    [Theory]
    [InlineData(37, true, false)]
    [InlineData(-90, false, true)]
    public async Task Pointer_in_transformed_continuation_resolves_same_story_offset(double angle, bool flipH, bool flipV)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var source = Shape.TextBoxWith(string.Join(" ", Enumerable.Repeat("continuation", 40)), 90, 30);
            var target = new Shape(ShapeKind.TextBox, 90, 30) { LinkedTextBox = new(1, 1) };
            source.TextBoxStoryId = 1;
            source.Placement = new() { Wrapping = ImageWrapping.InFront, HorizontalAnchor = HorizontalAnchor.Column,
                VerticalAnchor = VerticalAnchor.Paragraph };
            target.Placement = new() { Wrapping = ImageWrapping.InFront, HorizontalAnchor = HorizontalAnchor.Column,
                VerticalAnchor = VerticalAnchor.Paragraph, HorizontalOffsetPt = 200 };
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("anchor"));
            paragraph.Runs.Add(Run.FromShape(source));
            paragraph.Runs.Add(Run.FromShape(target));
            doc.Blocks.Add(paragraph);

            int Hit(bool transformed)
            {
                target.RotationAngle = transformed ? angle : 0;
                target.FlipH = transformed && flipH;
                target.FlipV = transformed && flipV;
                var view = new DocumentView();
                view.LoadDocument(doc);
                view.Measure(new Size(816, 2000));
                view.SelectFloating(0, 1);
                view.EnterSelectedShapeTextEditing().Should().BeTrue();
                var rect = view.FloatingShapeRects.Last().Rect;
                var x = rect.X + 8 - rect.Center.X;
                var y = rect.Y + 8 - rect.Center.Y;
                if (target.FlipH) x = -x;
                if (target.FlipV) y = -y;
                var radians = target.RotationAngle * Math.PI / 180;
                var point = new Point(rect.Center.X + x * Math.Cos(radians) - y * Math.Sin(radians),
                    rect.Center.Y + x * Math.Sin(radians) + y * Math.Cos(radians));
                view.PlaceShapeTextCaretForTest(point).Should().BeTrue();
                return view.ShapeTextCaretInfo!.Value.Offset;
            }

            var expected = Hit(false);
            expected.Should().BeGreaterThan(0);
            Hit(true).Should().Be(expected);
        });
        ran.Should().BeTrue();
    }
}
