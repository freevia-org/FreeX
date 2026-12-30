using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Media;
using FreeX.App.Presentation.DrawingUI;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ShapeTextReadingDirectionTests
{
    [Fact]
    public Task RichShapeParagraphs_DoNotInheritFirstParagraphAlignment()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
        return session.Dispatch(() =>
        {
            var document = new DrawingShapeTextDocument(
                [new([new(DrawingShapeTextInlineKind.Run, "Centered")], DrawingShapeTextHAlign.Center),
                 new([new(DrawingShapeTextInlineKind.Run, "Default")])]);
            var bounds = new DrawingObjectBounds(SelectionPaneObjectKind.Shape, Guid.NewGuid(), "Shape",
                1, 1, 0, 0, 200, 100, ShapeText: document.PlainText,
                ShapeTextHAlign: DrawingShapeTextHAlign.Center) { ShapeTextDocument = document };
            var create = typeof(MainWindow).GetMethod("CreateShapeTextOverlay", BindingFlags.Static | BindingFlags.NonPublic)!;
            var panel = (StackPanel)create.Invoke(null, [bounds, 200d, 100d, WorkbookTheme.Office, 1d, null, null])!;
            panel.Children.OfType<TextBlock>().Select(block => block.TextAlignment)
                .Should().Equal(TextAlignment.Center, TextAlignment.Left);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task RichShapeParagraphs_InheritShapeAlignmentUnlessExplicitlySet()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
        return session.Dispatch(() =>
        {
            var document = new DrawingShapeTextDocument(
                [new([new(DrawingShapeTextInlineKind.Run, "Inherited")]),
                 new([new(DrawingShapeTextInlineKind.Run, "Explicit")], DrawingShapeTextHAlign.Left)]);
            var bounds = new DrawingObjectBounds(SelectionPaneObjectKind.Shape, Guid.NewGuid(), "Shape",
                1, 1, 0, 0, 200, 100, ShapeText: document.PlainText,
                ShapeTextHAlign: DrawingShapeTextHAlign.Center) { ShapeTextDocument = document };
            var create = typeof(MainWindow).GetMethod("CreateShapeTextOverlay", BindingFlags.Static | BindingFlags.NonPublic)!;
            var panel = (StackPanel)create.Invoke(null, [bounds, 200d, 100d, WorkbookTheme.Office, 1d, null, null])!;
            panel.Children.OfType<TextBlock>().Select(block => block.TextAlignment)
                .Should().Equal(TextAlignment.Center, TextAlignment.Left);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task ShapeWordUnderline_LeavesWhitespaceUnmarked()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
        return session.Dispatch(() =>
        {
            var document = new DrawingShapeTextDocument([new([
                new(DrawingShapeTextInlineKind.Run, "One Two", style: new(Underline: "words"))
            ])]);
            var resolved = ShapeTextStyleResolver.Resolve(document, WorkbookTheme.Office);
            var create = typeof(MainWindow).GetMethod("CreateResolvedShapeRichTextOverlay", BindingFlags.Static | BindingFlags.NonPublic)!;
            var panel = (StackPanel)create.Invoke(null, [resolved, "Arial", true, 14d, Brushes.Black, 1d,
                new Thickness(0), global::Avalonia.Layout.VerticalAlignment.Top, false])!;
            var runs = panel.Children.OfType<TextBlock>().Single().Inlines!.OfType<Run>().ToArray();
            runs.Select(r => r.Text).Should().Equal("One", " ", "Two");
            runs[0].TextDecorations.Should().NotBeNull();
            runs[1].TextDecorations.Should().BeNull();
            runs[2].TextDecorations.Should().NotBeNull();
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task ShapeUnderline_PreservesDoubleStroke()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
        return session.Dispatch(() =>
        {
            var create = typeof(MainWindow).GetMethod("CreateShapeTextUnderline", BindingFlags.Static | BindingFlags.NonPublic)!;
            var decorations = (TextDecorationCollection)create.Invoke(null, ["dbl"])!;
            decorations.Should().HaveCount(2);
            decorations[0].StrokeOffset.Should().BeLessThan(decorations[1].StrokeOffset);
            ((TextDecorationCollection)create.Invoke(null, ["sng"])!).Should().HaveCount(1);
            create.Invoke(null, ["none"]).Should().BeNull();
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task RichShapeParagraphs_UseTheirResolvedReadingDirection()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
        return session.Dispatch(() =>
        {
            var document = new DrawingShapeTextDocument(
                [new([new(DrawingShapeTextInlineKind.Run, "שלום 123")], rightToLeft: true),
                 new([new(DrawingShapeTextInlineKind.Run, "Hello")], rightToLeft: false)]);
            var resolved = ShapeTextStyleResolver.Resolve(document, WorkbookTheme.Office);
            var create = typeof(MainWindow).GetMethod("CreateResolvedShapeRichTextOverlay", BindingFlags.Static | BindingFlags.NonPublic)!;
            var panel = (StackPanel)create.Invoke(null, [resolved, "Arial", true, 14d, Brushes.Black, 1d,
                new Thickness(0), global::Avalonia.Layout.VerticalAlignment.Top, false])!;
            var blocks = panel.Children.OfType<TextBlock>().ToArray();
            blocks.Select(b => b.FlowDirection).Should().Equal(FlowDirection.RightToLeft, FlowDirection.LeftToRight);
            blocks[0].Inlines!.Count.Should().Be(1);
            return true;
        }, CancellationToken.None);
    }
}
