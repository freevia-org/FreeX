extern alias ProductionAvalonia;

using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class WorksheetTextBoxVisualTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task ShapeTextRendersIndividualRunsAndParagraphAlignment()
    {
        return Session.Dispatch(() =>
        {
            var document = new DrawingShapeTextDocument(
            [
                new DrawingShapeTextParagraph(
                [
                    new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "Bold ",
                        style: new DrawingShapeTextRunStyle(FontFamily: "Cambria", FontSizePoints: 18, Bold: true)),
                    new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "italic",
                        style: new DrawingShapeTextRunStyle(Italic: true, Color: new CellColor(12, 34, 56)))
                ], DrawingShapeTextHAlign.Right),
                new DrawingShapeTextParagraph([new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "Next")])
            ]);
            var bounds = new DrawingObjectBounds(SelectionPaneObjectKind.Shape, Guid.NewGuid(), "Shape",
                1, 1, 0, 0, 200, 100, ShapeKind: DrawingShapeKind.Rectangle, ShapeText: document.PlainText)
            { ShapeTextDocument = document };
            var method = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow).GetMethod(
                "CreateShapeTextOverlay", BindingFlags.NonPublic | BindingFlags.Static)!;
            var panel = (StackPanel)method.Invoke(null, [bounds, 200d, 100d, WorkbookTheme.Office, 1d, null, null])!;
            var first = (TextBlock)panel.Children[0];
            first.TextAlignment.Should().Be(TextAlignment.Right);
            var runs = first.Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().ToArray();
            runs.Should().HaveCount(2);
            runs[0].FontFamily.Name.Should().StartWith("Cambria");
            runs[0].FontSize.Should().Be(24);
            runs[0].FontWeight.Should().Be(FontWeight.Bold);
            runs[1].FontStyle.Should().Be(FontStyle.Italic);
            ((ISolidColorBrush)runs[1].Foreground!).Color.Should().Be(Color.FromRgb(12, 34, 56));
            panel.Children.Should().HaveCount(2);
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task WorksheetShapeKeepsTextReadableWhenFlipped(bool horizontal, bool vertical)
    {
        return Session.Dispatch(() =>
        {
            var bounds = new DrawingObjectBounds(SelectionPaneObjectKind.Shape, Guid.NewGuid(), "Shape",
                1, 1, 0, 0, 200, 100, FlipHorizontal: horizontal, FlipVertical: vertical,
                ShapeKind: DrawingShapeKind.Rectangle, ShapeText: "Readable text");
            var plan = new DrawingObjectRenderPlan(bounds, DrawingObjectRenderPrimitiveKind.Shape);
            var method = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow).GetMethod(
                "CreateDrawingObjectVisual", BindingFlags.NonPublic | BindingFlags.Static)!;
            var grid = (Grid)method.Invoke(null, [plan, 200d, 100d, WorkbookTheme.Office, false, 1d, true])!;
            var text = (Grid)grid.Children.Last();
            text.ClipToBounds.Should().BeTrue();
            grid.ClipToBounds.Should().BeFalse("shape effects may extend beyond the text bounds");
            if (horizontal || vertical)
            {
                var textLayer = text;
                textLayer.Width.Should().Be(200);
                textLayer.Height.Should().Be(100);
                textLayer.Children.Should().ContainSingle();
                var outer = (TransformGroup)grid.RenderTransform!;
                var inner = (TransformGroup)textLayer.RenderTransform!;
                var outerScale = (ScaleTransform)outer.Children[0];
                var innerScale = (ScaleTransform)inner.Children[0];
                (outerScale.ScaleX * innerScale.ScaleX).Should().Be(1);
                (outerScale.ScaleY * innerScale.ScaleY).Should().Be(1);
            }
            else
            {
                text.RenderTransform.Should().BeNull();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task WorksheetShapeClipsLongRichTextToItsBounds()
    {
        return Session.Dispatch(() =>
        {
            var document = new DrawingShapeTextDocument(Enumerable.Range(0, 12)
                .Select(index => new DrawingShapeTextParagraph(
                    [new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, $"Paragraph {index}")]))
                .ToArray());
            var bounds = new DrawingObjectBounds(SelectionPaneObjectKind.Shape, Guid.NewGuid(), "Shape",
                1, 1, 0, 0, 100, 25, ShapeKind: DrawingShapeKind.Rectangle, ShapeText: document.PlainText)
            { ShapeTextDocument = document };
            var plan = new DrawingObjectRenderPlan(bounds, DrawingObjectRenderPrimitiveKind.Shape);
            var method = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow).GetMethod(
                "CreateDrawingObjectVisual", BindingFlags.NonPublic | BindingFlags.Static)!;
            var visual = (Grid)method.Invoke(null, [plan, 100d, 25d, WorkbookTheme.Office, false, 1d, true])!;
            var textLayer = (Grid)visual.Children.Last();
            textLayer.ClipToBounds.Should().BeTrue();
            textLayer.Width.Should().Be(100);
            textLayer.Height.Should().Be(25);
            ((StackPanel)textLayer.Children.Single()).Children.Should().HaveCount(12);
            visual.ClipToBounds.Should().BeFalse();
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task WorksheetTextBoxRendersAuthoredFormattingAndKeepsFlippedTextReadable()
    {
        return Session.Dispatch(() =>
        {
            var bounds = new DrawingObjectBounds(SelectionPaneObjectKind.TextBox, Guid.NewGuid(), "Note",
                1, 1, 0, 0, 160, 80, RotationDegrees: 45, FlipHorizontal: true, Text: "Formatted note")
            {
                TextBoxStyle = new DrawingTextBoxStyle("Cambria", 18, true, true, new CellColor(12, 34, 56),
                    DrawingShapeTextHAlign.Right, DrawingShapeTextVAnchor.Bottom)
            };
            var method = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow).GetMethod(
                "CreateDrawingTextBoxVisual", BindingFlags.NonPublic | BindingFlags.Static)!;
            var grid = (Grid)method.Invoke(null, [bounds, 160d, 80d, WorkbookTheme.Office, 1d])!;
            var frame = grid.Children.OfType<Border>().First();
            var textFrame = grid.Children.OfType<Border>().Last();
            var text = (TextBlock)textFrame.Child!;
            frame.RenderTransform.Should().BeOfType<TransformGroup>();
            textFrame.RenderTransform.Should().BeOfType<RotateTransform>();
            text.FontSize.Should().Be(24);
            text.FontWeight.Should().Be(FontWeight.Bold);
            text.FontStyle.Should().Be(FontStyle.Italic);
            text.TextAlignment.Should().Be(TextAlignment.Right);
            text.VerticalAlignment.Should().Be(global::Avalonia.Layout.VerticalAlignment.Bottom);
            ((ISolidColorBrush)text.Foreground!).Color.Should().Be(Color.FromRgb(12, 34, 56));
            return true;
        }, CancellationToken.None);
    }

}
