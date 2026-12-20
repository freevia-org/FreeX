extern alias ProductionAvalonia;

using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using FreeX.App.Presentation.DrawingUI;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class PreviewRichTextBidiTests
{
    [Fact]
    public Task RenderedParagraph_PreservesDirectionFormattingAndLogicalSelection()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);
        return session.Dispatch(() =>
        {
            var document = new DrawingShapeTextDocument([
                new DrawingShapeTextParagraph([
                    new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "שלום ", style: new(Bold: true)),
                    new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "Hello 123")
                ], rightToLeft: true)
            ]);
            var paragraph = ShapeTextStyleResolver.Resolve(document, WorkbookTheme.Office)[0];
            var font = new PageTextFont("Arial", 16, false, false, new PresentationRgb(0, 0, 0));
            var instruction = PrintPreviewPaintInstruction.TextRun(new LayoutPoint(10, 10), 200,
                document.PlainText, font, PageTextAlignment.Left) with
            {
                RichParagraph = paragraph,
                TextScale = 1,
                TextSource = new(0, document.PlainText, 0)
            };
            var main = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
            var canvasType = main.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!;
            var canvas = (Canvas)Activator.CreateInstance(canvasType)!;
            main.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [canvas, new[] { instruction }, null]);
            var block = canvas.Children.OfType<SelectableTextBlock>().Single();
            block.FlowDirection.Should().Be(FlowDirection.RightToLeft);
            block.Inlines!.Count.Should().Be(2);
            block.Measure(new Size(300, 100));
            canvasType.GetMethod("SelectMatch")!.Invoke(canvas, [new PrintPreviewTextMatch(0, 0, 0, 4)]);
            canvasType.GetMethod("GetSelectedText")!.Invoke(canvas, null).Should().Be("שלום");
            return true;
        }, CancellationToken.None);
    }
}
