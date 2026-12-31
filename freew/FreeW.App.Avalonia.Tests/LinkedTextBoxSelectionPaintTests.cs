using System.Linq;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class LinkedTextBoxSelectionPaintTests
{
    [Fact]
    public async Task Boundary_caret_retains_the_clicked_frame_affinity()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var source = Shape.TextBoxWith(new string('a', 1000), 90, 30);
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
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 2000));
            view.SelectFloating(0, 1);
            view.EnterSelectedShapeTextEditing().Should().BeTrue();
            var point = view.LinkedFrameBoundaryPointForTest(0, 2);
            point.Should().NotBeNull();
            view.PlaceShapeTextCaretForTest(point!.Value).Should().BeTrue();
            view.ActiveShapeCaretFrameForTest().Should().Be((0, 2));
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Selection_and_caret_paint_in_continuation_frame()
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

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 2000));
            view.SelectFloating(0, 1);
            view.EnterSelectedShapeTextEditing().Should().BeTrue();
            var rect = view.FloatingShapeRects.Last().Rect;
            view.PlaceShapeTextCaretForTest(new Point(rect.X + 30, rect.Y + 8)).Should().BeTrue();
            view.ActiveShapeCaretFrameForTest().Should().Be((0, 2));
            view.BeginShapeTextSelectionForTest(new Point(rect.X + 5, rect.Y + 8)).Should().BeTrue();
            view.EndShapeTextSelectionForTest(new Point(rect.X + 45, rect.Y + 8));
            view.ShapeTextSelectionInfo.Should().NotBeNull();
            view.ShapeTextSelectionGlyphCountForTest(0, 2).Should().BeGreaterThan(0);
            view.ShapeTextSelectionGlyphCountForTest(0, 1).Should().Be(0);
        });
        ran.Should().BeTrue();
    }
}
