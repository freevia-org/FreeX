using System.Linq;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class LinkedTextBoxCaretTests
{
    [Fact]
    public async Task Pointer_in_overlapping_continuation_uses_that_frames_caret_stops()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var source = Shape.TextBoxWith(string.Join(" ", Enumerable.Repeat("continuation", 40)), 90, 30);
            var target = Shape.TextBoxWith("", 90, 30);
            source.TextBoxStoryId = 1;
            target.TextParagraphs.Clear();
            target.LinkedTextBox = new LinkedTextBoxReference(1, 1);
            source.Placement = new() { Wrapping = ImageWrapping.InFront, HorizontalAnchor = HorizontalAnchor.Column,
                VerticalAnchor = VerticalAnchor.Paragraph, ZOrderIndex = 0 };
            target.Placement = new() { Wrapping = ImageWrapping.InFront, HorizontalAnchor = HorizontalAnchor.Column,
                VerticalAnchor = VerticalAnchor.Paragraph, ZOrderIndex = 1 };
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
            var rect = view.FloatingShapeRects.First().Rect;
            view.PlaceShapeTextCaretForTest(new Point(rect.X + 5, rect.Y + 8)).Should().BeTrue();
            view.ShapeTextCaretInfo!.Value.Offset.Should().BeGreaterThan(0,
                "the topmost continuation starts after text laid out in the source frame");
        });
        ran.Should().BeTrue();
    }
}
