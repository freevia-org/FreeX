extern alias ProductionAvalonia;

using System.Reflection;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.VisualTree;

using FreeX.App.Presentation.DrawingInteraction;
using FreeX.App.Presentation.DrawingUI;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.Shapes;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class PrintPreviewPictureInstructionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ShapeTextIsSearchableAndSelectableWithoutPaintingItTwice(bool rich)
    {
        var workbook = new Workbook("Shape search");
        var document = new DrawingShapeTextDocument(
        [
            new DrawingShapeTextParagraph(
            [
                new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, rich ? "Printed שלום" : "Printed ",
                    style: new DrawingShapeTextRunStyle(Bold: true)),
                .. (rich ? new[] { new DrawingShapeTextInline(DrawingShapeTextInlineKind.Break, "") } : Array.Empty<DrawingShapeTextInline>()),
                new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "label")
            ])
        ]);
        var model = new DrawingShapeModel { Kind = DrawingShapeKind.Rectangle, ShapeTextDocument = document };
        var bounds = new LayoutRect(20, 20, 160, 80);
        var shape = new PageShapeBlock(model.Id, bounds, ShapeGeometryBuilder.Build(model.Kind, bounds),
            DrawingObjectRenderMetadataPlanner.ResolveDrawingShapeRenderMetadata(model, workbook.Theme),
            document.PlainText, new PageTextFont("Segoe UI", 14, false, false, new PresentationRgb(0, 0, 0)),
            DrawingShapeTextHAlign.Left, DrawingShapeTextVAnchor.Middle, true)
        {
            BodyClip = new LayoutRect(0, 0, 200, 120),
            RichText = rich ? ShapeTextStyleResolver.Resolve(document, workbook.Theme) : null
        };
        var layout = new PageContentLayout(1, new LayoutRect(0, 0, 200, 120), new LayoutRect(0, 0, 200, 120),
            new LayoutRect(0, 0, 0, 0), Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [],
            Charts: [], TextBoxes: [], HeaderRuns: [], FooterRuns: [], Pictures: [], Comments: [])
        { Shapes = [shape] };
        return Session.Dispatch(() =>
        {
            var measurer = new ProductionAvalonia::FreeX.App.Avalonia.Charts.AvaloniaTextMeasurer();
            var painting = PrintPreviewInstructionBuilder.Build(layout, measurer);
            if (rich)
            {
                var paragraph = painting.Instructions.Single(i => i.SearchOnly && i.RichParagraph is not null);
                paragraph.Font.FontSize.Should().BeApproximately(11 * (96d / 72), 0.0001);
            }
            var query = rich ? "label" : "Printed label";
            var match = PrintPreviewTextSearch.Find(1, 0, _ => painting, query, null, false);
            match.Should().NotBeNull();
            painting.Instructions[match!.Value.InstructionIndex].SearchOnly.Should().BeTrue();
            var main = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
            var canvas = (Canvas)Activator.CreateInstance(main.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!)!;
            main.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [canvas, painting.Instructions, null]);
            canvas.Children.OfType<Canvas>().Any(c => c.Children.OfType<Border>().Any()).Should().BeTrue();
            var runs = canvas.Children.OfType<SelectableTextBlock>()
                .Concat(canvas.Children.OfType<Canvas>().SelectMany(c => c.Children.OfType<SelectableTextBlock>())).ToArray();
            runs.Should().NotBeEmpty();
            runs.Should().OnlyContain(run => ((ISolidColorBrush)run.Foreground!).Color == Colors.Transparent);
            canvas.GetType().GetMethod("SelectMatch")!.Invoke(canvas, [match.Value]).Should().NotBeNull();
            canvas.GetType().GetMethod("GetSelectedText")!.Invoke(canvas, null).Should().Be(query);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task OlePreviewClipsTheCachedVisualToThePrintableBody()
    {
        var model = new OleObjectModel { FileName = "report.docx" };
        var clip = new LayoutRect(20, 30, 150, 100);
        var block = new PageOleObjectBlock(model.Id, new LayoutRect(-40, 30, 300, 100), model) { BodyClip = clip };
        var layout = new PageContentLayout(1, new LayoutRect(0, 0, 200, 150), clip, clip,
            Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [], Charts: [],
            TextBoxes: [], HeaderRuns: [], FooterRuns: [], Pictures: [], Comments: []) { OleObjects = [block] };
        return Session.Dispatch(() =>
        {
            var mainWindowType = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
            var canvas = (Canvas)Activator.CreateInstance(
                mainWindowType.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!)!;
            mainWindowType.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout).Instructions, null]);
            var layer = canvas.Children.OfType<Canvas>().Single();
            layer.ClipToBounds.Should().BeTrue();
            layer.Width.Should().Be(150);
            Canvas.GetLeft(layer).Should().Be(20);
            var visual = layer.Children.Single();
            visual.GetType().Name.Should().Be("OleObjectPreviewVisual");
            Canvas.GetLeft(visual).Should().Be(-60);
            visual.Width.Should().Be(300);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task ChartPreviewClipsTheFullVisualToThePrintableBody()
    {
        var workbook = new Workbook("Chart clip");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:B2", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, Width = 300, Height = 100
        };
        sheet.Charts.Add(chart);
        var clip = new LayoutRect(20, 30, 150, 100);
        var block = new PageChartBlock(chart.Id, new LayoutRect(-40, 30, 300, 100), null,
            new(20, 30, 40), 1, []) { BodyClip = clip };
        var instruction = new PrintPreviewPaintInstruction(PrintPreviewPaintKind.Chart, -40, 30, 300, 100,
            null, null, 0, "", default, PageTextAlignment.Left) { ChartBlock = block };
        return Session.Dispatch(() =>
        {
            var mainWindowType = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
            var canvas = (Canvas)Activator.CreateInstance(
                mainWindowType.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!)!;
            mainWindowType.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [canvas, new[] { instruction }, workbook]);
            var layer = canvas.Children.OfType<Canvas>().Single();
            layer.ClipToBounds.Should().BeTrue();
            layer.Width.Should().Be(150);
            Canvas.GetLeft(layer).Should().Be(20);
            var visual = layer.Children.OfType<Viewbox>().Single();
            Canvas.GetLeft(visual).Should().Be(-60);
            visual.Width.Should().Be(300);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task RenderedChartTextRemainsSelectableWithoutPaintingASecondCopy()
    {
        var workbook = new Workbook("Chart selection");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("North"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:B2", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, Width = 300, Height = 100
        };
        sheet.Charts.Add(chart);
        var block = new PageChartBlock(chart.Id, new LayoutRect(20, 30, 300, 100), null,
            new(20, 30, 40), 1, []);
        var visual = new PrintPreviewPaintInstruction(PrintPreviewPaintKind.Chart, 20, 30, 300, 100,
            null, null, 0, "", default, PageTextAlignment.Left) { ChartBlock = block };
        var label = PrintPreviewPaintInstruction.TextRun(new LayoutPoint(40, 100), 80, "North",
            new PageTextFont("Arial", 12, false, false, new PresentationRgb(0, 0, 0)),
            PageTextAlignment.Left) with { ChartBlock = block };
        return Session.Dispatch(() =>
        {
            var mainWindowType = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
            var canvas = (Canvas)Activator.CreateInstance(
                mainWindowType.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!)!;
            mainWindowType.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [canvas, new[] { visual, label }, workbook]);
            var text = canvas.Children.OfType<SelectableTextBlock>().Single();
            ((ISolidColorBrush)text.Foreground!).Color.Should().Be(Colors.Transparent);
            var match = new PrintPreviewTextMatch(0, 1, 0, 5);
            canvas.GetType().GetMethod("SelectMatch")!.Invoke(canvas, [match]);
            canvas.GetType().GetMethod("GetSelectedText")!.Invoke(canvas, null).Should().Be("North");
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(DrawingShapeEffectPreset.Shadow)]
    [InlineData(DrawingShapeEffectPreset.Glow)]
    [InlineData(DrawingShapeEffectPreset.SoftEdges)]
    [InlineData(DrawingShapeEffectPreset.Reflection)]
    [InlineData(DrawingShapeEffectPreset.Bevel)]
    [InlineData(DrawingShapeEffectPreset.ThreeDRotation)]
    public Task ShapePreviewRendersAuthoredEffects(DrawingShapeEffectPreset preset)
    {
        var model = new DrawingShapeModel { Kind = DrawingShapeKind.Rectangle, EffectPreset = preset };
        var bounds = new LayoutRect(20, 20, 160, 80);
        var shape = new PageShapeBlock(model.Id, bounds, ShapeGeometryBuilder.Build(model.Kind, bounds),
            DrawingObjectRenderMetadataPlanner.ResolveDrawingShapeRenderMetadata(model, WorkbookTheme.Office),
            null, new PageTextFont("Arial", 14, false, false, new PresentationRgb(0, 0, 0)),
            DrawingShapeTextHAlign.Left, DrawingShapeTextVAnchor.Middle, true)
        {
            BodyClip = new LayoutRect(0, 0, 200, 120),
            Effect = FreeX.Core.Calc.ViewportService.BuildShapeEffect(model, WorkbookTheme.Office)
        };
        var layout = new PageContentLayout(1, new(0, 0, 200, 120), new(0, 0, 200, 120), new(0, 0, 0, 0),
            Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [], Charts: [], TextBoxes: [],
            HeaderRuns: [], FooterRuns: [], Pictures: [], Comments: []) { Shapes = [shape] };
        return Session.Dispatch(() =>
        {
            var main = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
            var canvas = (Canvas)Activator.CreateInstance(main.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!)!;
            main.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout).Instructions, null]);
            var visual = canvas.Children.OfType<Canvas>().Single().Children.Single();
            if (preset is DrawingShapeEffectPreset.Reflection or DrawingShapeEffectPreset.Bevel or DrawingShapeEffectPreset.ThreeDRotation)
                ((Canvas)visual).Children.Count.Should().BeGreaterThan(1);
            else
                visual.Effect.Should().NotBeNull();
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(DrawingShapeEffectPreset.Shadow)]
    [InlineData(DrawingShapeEffectPreset.Glow)]
    [InlineData(DrawingShapeEffectPreset.Reflection)]
    [InlineData(DrawingShapeEffectPreset.ThreeDRotation)]
    public Task MonochromeShapePreviewConvertsEffectColors(DrawingShapeEffectPreset preset)
    {
        var red = new CellColor(210, 30, 40);
        var model = new DrawingShapeModel
        {
            Kind = DrawingShapeKind.Rectangle, FillColor = red, OutlineColor = red, EffectPreset = preset
        };
        var bounds = new LayoutRect(20, 20, 160, 80);
        var shape = new PageShapeBlock(model.Id, bounds, ShapeGeometryBuilder.Build(model.Kind, bounds),
            DrawingObjectRenderMetadataPlanner.ResolveDrawingShapeRenderMetadata(model, WorkbookTheme.Office),
            null, new PageTextFont("Arial", 14, false, false, new PresentationRgb(0, 0, 0)),
            DrawingShapeTextHAlign.Left, DrawingShapeTextVAnchor.Middle, true)
        {
            BodyClip = new LayoutRect(0, 0, 200, 120),
            Effect = FreeX.Core.Calc.ViewportService.BuildShapeEffect(model, WorkbookTheme.Office)! with { Color = red },
            BlackAndWhite = true
        };
        var layout = new PageContentLayout(1, new(0, 0, 200, 120), new(0, 0, 200, 120), new(0, 0, 0, 0),
            Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [], Charts: [], TextBoxes: [],
            HeaderRuns: [], FooterRuns: [], Pictures: [], Comments: []) { Shapes = [shape] };

        static IEnumerable<Color> ColorsIn(Control control)
        {
            if (control.Effect is DropShadowEffect shadow)
                yield return shadow.Color;
            if (control is global::Avalonia.Controls.Shapes.Shape path)
            {
                if (path.Fill is ISolidColorBrush fill) yield return fill.Color;
                if (path.Stroke is ISolidColorBrush stroke) yield return stroke.Color;
            }
            if (control is Canvas panel)
                foreach (var child in panel.Children)
                    foreach (var color in ColorsIn(child)) yield return color;
            if (control is Border { Child: { } content })
                foreach (var color in ColorsIn(content)) yield return color;
        }

        return Session.Dispatch(() =>
        {
            var main = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
            Canvas Render(PageShapeBlock block)
            {
                var canvas = (Canvas)Activator.CreateInstance(main.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!)!;
                main.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                    .Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout with { Shapes = [block] }).Instructions, null]);
                return canvas;
            }
            var colors = ColorsIn(Render(shape)).ToArray();
            colors.Should().NotBeEmpty();
            colors.Should().OnlyContain(color => color.R == color.G && color.G == color.B);
            ColorsIn(Render(shape with { BlackAndWhite = false }))
                .Should().Contain(color => color.R != color.G || color.G != color.B);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task ShapePreviewPreservesIndependentRunFormatting()
    {
        var workbook = new Workbook("Shape preview");
        var document = new DrawingShapeTextDocument(
        [
            new DrawingShapeTextParagraph(
            [
                new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "Bold ",
                    style: new DrawingShapeTextRunStyle(FontFamily: "Cambria", FontSizePoints: 18, Bold: true)),
                new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "italic",
                    style: new DrawingShapeTextRunStyle(Italic: true, Color: new CellColor(12, 34, 56)))
            ], DrawingShapeTextHAlign.Right)
        ]);
        var model = new DrawingShapeModel { Kind = DrawingShapeKind.Rectangle, ShapeTextDocument = document, FillColor = new CellColor(20, 30, 40) };
        var bounds = new LayoutRect(20, 20, 160, 80);
        var shape = new PageShapeBlock(model.Id, bounds, ShapeGeometryBuilder.Build(model.Kind, bounds),
            DrawingObjectRenderMetadataPlanner.ResolveDrawingShapeRenderMetadata(model, workbook.Theme),
            document.PlainText, new PageTextFont("Segoe UI", 14, false, false, new PresentationRgb(0, 0, 0)),
            DrawingShapeTextHAlign.Left, DrawingShapeTextVAnchor.Middle, true)
        {
            BodyClip = new LayoutRect(0, 0, 200, 120),
            RichText = ShapeTextStyleResolver.Resolve(document, workbook.Theme),
            DefaultTextFamily = workbook.Theme.MinorFontName,
            BlackAndWhite = true
        };
        var layout = new PageContentLayout(1, new LayoutRect(0, 0, 200, 120), new LayoutRect(0, 0, 200, 120),
            new LayoutRect(0, 0, 0, 0), Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [],
            Charts: [], TextBoxes: [], HeaderRuns: [], FooterRuns: [], Pictures: [], Comments: [])
        { Shapes = [shape] };
        return Session.Dispatch(() =>
        {
            var mainWindowType = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
            var canvasType = mainWindowType.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!;
            var canvas = (Canvas)Activator.CreateInstance(canvasType)!;
            mainWindowType.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout).Instructions, null]);
            var layer = canvas.Children.OfType<Canvas>().Single(c => c.Children.OfType<Border>().Any());
            var frame = layer.Children.OfType<Border>().Single();
            var panel = (StackPanel)frame.Child!;
            var block = (TextBlock)panel.Children.Single();
            block.TextAlignment.Should().Be(TextAlignment.Right);
            var runs = block.Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().ToArray();
            runs[0].FontSize.Should().Be(24);
            runs[0].FontWeight.Should().Be(FontWeight.Bold);
            runs[1].FontStyle.Should().Be(FontStyle.Italic);
            ((ISolidColorBrush)runs[1].Foreground!).Color.Should().Be(Colors.Black);
            ((ISolidColorBrush)block.Foreground!).Color.Should().Be(Colors.Black);
            var colorCanvas = (Canvas)Activator.CreateInstance(canvasType)!;
            var colorLayout = layout with { Shapes = [shape with { BlackAndWhite = false }] };
            mainWindowType.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [colorCanvas, PrintPreviewInstructionBuilder.Build(colorLayout).Instructions, null]);
            var colorBlock = (TextBlock)((StackPanel)colorCanvas.Children.OfType<Canvas>().Single(c => c.Children.OfType<Border>().Any())
                .Children.OfType<Border>().Single().Child!).Children.Single();
            ((ISolidColorBrush)colorBlock.Foreground!).Color.Should().Be(Colors.White);
            var colorRuns = colorBlock.Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().ToArray();
            ((ISolidColorBrush)colorRuns[1].Foreground!).Color.Should().Be(Color.FromRgb(12, 34, 56));
            var scaledCanvas = (Canvas)Activator.CreateInstance(canvasType)!;
            var scaledLayout = layout with { Shapes = [shape with { RichText = null, TextScale = 0.5 }] };
            mainWindowType.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [scaledCanvas, PrintPreviewInstructionBuilder.Build(scaledLayout).Instructions, null]);
            var scaledFrame = scaledCanvas.Children.OfType<Canvas>().Single(c => c.Children.OfType<Border>().Any()).Children.OfType<Border>().Single();
            scaledFrame.Padding.Should().Be(new global::Avalonia.Thickness(2));
            var wordArtLayout = layout with
            {
                Shapes = [shape with
                {
                    RichText = null, BlackAndWhite = false, WordArtParagraphDirections = [true, false],
                    WordArt = new PageWordArtTextStyle(new CellColor(20, 40, 60), new CellColor(100, 120, 140),
                        new CellColor(1, 2, 3), 1, false)
                }]
            };
            var wordArtCanvas = (Canvas)Activator.CreateInstance(canvasType)!;
            mainWindowType.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [wordArtCanvas, PrintPreviewInstructionBuilder.Build(wordArtLayout).Instructions, null]);
            var wordArtFrame = wordArtCanvas.Children.OfType<Canvas>().Single(c => c.Children.OfType<Border>().Any()).Children.OfType<Border>().Single();
            wordArtFrame.Child!.GetType().Name.Should().Be("WordArtOutlineControl");
            var directions = wordArtFrame.Child.GetType().GetProperty("ParagraphDirections",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(wordArtFrame.Child);
            ((IReadOnlyList<bool>)directions!).Should().Equal(true, false);
            var gradientOnly = wordArtLayout with
            {
                Shapes = [wordArtLayout.Shapes.Single() with
                {
                    WordArt = wordArtLayout.Shapes.Single().WordArt! with { OutlineColor = null }
                }]
            };
            var gradientCanvas = (Canvas)Activator.CreateInstance(canvasType)!;
            mainWindowType.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [gradientCanvas, PrintPreviewInstructionBuilder.Build(gradientOnly).Instructions, null]);
            gradientCanvas.Children.OfType<Canvas>().Single(c => c.Children.OfType<Border>().Any())
                .Children.OfType<Border>().Single().Child!.GetType().Name.Should().Be("WordArtOutlineControl");
            var unoutlined = wordArtLayout with
            {
                Shapes = [wordArtLayout.Shapes.Single() with
                {
                    Text = "שלום\nHello",
                    WordArt = wordArtLayout.Shapes.Single().WordArt! with { OutlineColor = null, GradientEndColor = null }
                }]
            };
            var plainCanvas = (Canvas)Activator.CreateInstance(canvasType)!;
            mainWindowType.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [plainCanvas, PrintPreviewInstructionBuilder.Build(unoutlined).Instructions, null]);
            var paragraphs = (StackPanel)plainCanvas.Children.OfType<Canvas>().Single(c => c.Children.OfType<Border>().Any())
                .Children.OfType<Border>().Single().Child!;
            var blocks = paragraphs.Children.OfType<TextBlock>().ToArray();
            blocks[0].FlowDirection.Should().Be(global::Avalonia.Media.FlowDirection.RightToLeft);
            blocks[1].FlowDirection.Should().Be(global::Avalonia.Media.FlowDirection.LeftToRight);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task RichTextBoxPreviewRendersAndSelectsIndependentRuns()
    {
        var document = new DrawingShapeTextDocument([
            new DrawingShapeTextParagraph([
                new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "Bold ", style: new(Bold: true)),
                new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "italic", style: new(Italic: true, Color: new(12, 34, 56)))
            ]),
            new DrawingShapeTextParagraph([new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "Second")],
                DrawingShapeTextHAlign.Right)
        ]);
        var box = new PageTextBoxBlock(Guid.NewGuid(), new(20, 20, 160, 80), new(24, 24, 152, 72),
            document.PlainText, null, 0, null, 0, new("Calibri", 12, false, false, new(0, 0, 0)))
        {
            RichText = ShapeTextStyleResolver.Resolve(document, WorkbookTheme.Office)
        };
        var layout = new PageContentLayout(1, new(0, 0, 200, 120), new(0, 0, 200, 120), new(0, 0, 0, 0),
            Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [], Charts: [], TextBoxes: [box],
            HeaderRuns: [], FooterRuns: [], Pictures: [], Comments: []);
        return Session.Dispatch(() =>
        {
            var main = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
            var canvas = (Canvas)Activator.CreateInstance(main.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!)!;
            var measurer = new ProductionAvalonia::FreeX.App.Avalonia.Charts.AvaloniaTextMeasurer();
            var instructions = PrintPreviewInstructionBuilder.Build(layout, measurer).Instructions;
            main.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [canvas, instructions, null]);
            var runs = canvas.Children.OfType<SelectableTextBlock>().ToArray();
            runs.Should().Contain(t => t.Text == "Bold " && t.FontWeight == FontWeight.Bold);
            runs.Should().Contain(t => t.Text == "italic" && t.FontStyle == FontStyle.Italic);
            canvas.GetType().GetMethod("SelectAllText")!.Invoke(canvas, null);
            canvas.GetType().GetMethod("GetSelectedText")!.Invoke(canvas, null).Should().Be(document.PlainText);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task FormattedTextBoxPreviewPreservesTransformAndAlignment()
    {
        var box = new PageTextBoxBlock(Guid.NewGuid(), new LayoutRect(20, 20, 160, 80),
            new LayoutRect(24, 24, 152, 72), "Formatted note", new(210, 220, 230), 242,
            new(70, 80, 90), 1, new PageTextFont("Cambria", 18, true, true, new(12, 34, 56)))
        {
            RotationDegrees = 45, FlipHorizontal = true,
            HorizontalAlignment = DrawingShapeTextHAlign.Right, VerticalAlignment = DrawingShapeTextVAnchor.Bottom
        };
        var layout = new PageContentLayout(1, new LayoutRect(0, 0, 200, 120), new LayoutRect(0, 0, 200, 120),
            new LayoutRect(0, 0, 0, 0), Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [],
            Charts: [], TextBoxes: [box], HeaderRuns: [], FooterRuns: [], Pictures: [], Comments: []);
        return Session.Dispatch(() =>
        {
            var instructions = PrintPreviewInstructionBuilder.Build(layout).Instructions;
            var mainWindowType = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
            var canvasType = mainWindowType.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!;
            var canvas = (Canvas)Activator.CreateInstance(canvasType)!;
            mainWindowType.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [canvas, instructions, null]);
            var text = canvas.Children.OfType<SelectableTextBlock>().Single(t => t.Text == "Formatted note");
            text.TextAlignment.Should().Be(TextAlignment.Right);
            text.FontSize.Should().Be(18);
            text.FontWeight.Should().Be(FontWeight.Bold);
            text.RenderTransform.Should().BeOfType<RotateTransform>().Which.Angle.Should().Be(45);
            Canvas.GetTop(text).Should().BeGreaterThan(box.TextBounds.Top);
            var frame = canvas.Children.OfType<global::Avalonia.Controls.Shapes.Rectangle>()
                .Single(r => r.Width == box.Bounds.Width && r.Height == box.Bounds.Height);
            frame.RenderTransform.Should().BeOfType<TransformGroup>();
            ((ISolidColorBrush)frame.Fill!).Color.A.Should().Be(242);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task TextBoxPreviewClipsFrameAndTextToPrintableBody()
    {
        var box = new PageTextBoxBlock(Guid.NewGuid(), new LayoutRect(-20, 20, 160, 80),
            new LayoutRect(-16, 24, 152, 72), "Across pages", new(210, 220, 230), 242,
            new(70, 80, 90), 1, new PageTextFont("Cambria", 18, false, false, new(12, 34, 56)))
        { BodyClip = new LayoutRect(20, 20, 100, 80), RotationDegrees = 15, FlipHorizontal = true };
        var layout = new PageContentLayout(1, new LayoutRect(0, 0, 200, 120), new LayoutRect(0, 0, 200, 120),
            new LayoutRect(0, 0, 0, 0), Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [],
            Charts: [], TextBoxes: [box], HeaderRuns: [], FooterRuns: [], Pictures: [], Comments: []);
        return Session.Dispatch(() =>
        {
            var mainWindowType = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
            var canvas = (Canvas)Activator.CreateInstance(
                mainWindowType.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!)!;
            mainWindowType.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout).Instructions, null]);
            var layers = canvas.Children.OfType<Canvas>().ToArray();
            layers.Length.Should().Be(2);
            layers.Should().OnlyContain(layer => layer.ClipToBounds && layer.Width == 100);
            layers[0].Children.OfType<global::Avalonia.Controls.Shapes.Rectangle>().Single().Width.Should().Be(160);
            layers[1].Children.OfType<SelectableTextBlock>().Single().Text.Should().Be("Across pages");
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task WorksheetPicturesBecomeCroppedImageVisuals()
    {
        var bytes = new byte[] { 1, 2, 3, 4 };
        var crop = new PictureCropRatios(0.1, 0.2, 0.3, 0.1);
        var picture = new PagePictureBlock(
            Guid.NewGuid(),
            new LayoutRect(80, 90, 160, 100),
            crop,
            bytes,
            "image/png");
        var layout = new PageContentLayout(
            1,
            new LayoutRect(0, 0, 816, 1056),
            new LayoutRect(48, 48, 720, 960),
            new LayoutRect(48, 48, 0, 0),
            Cells: [],
            GridLines: [],
            ColumnHeadings: [],
            RowHeadings: [],
            Charts: [],
            TextBoxes: [],
            HeaderRuns: [],
            FooterRuns: [],
            Pictures: [picture],
            Comments: []);

        return Session.Dispatch(() =>
        {
            var instructions = PrintPreviewInstructionBuilder.Build(layout).Instructions;
            var imageInstruction = instructions.Should()
                .ContainSingle(item => item.Kind == PrintPreviewPaintKind.Image)
                .Subject;
            imageInstruction.ImageBytes.Should().BeSameAs(bytes);
            imageInstruction.ImageContentType.Should().Be("image/png");
            imageInstruction.ImageCrop.Should().Be(crop);
            imageInstruction.Left.Should().Be(80);
            imageInstruction.Top.Should().Be(90);
            imageInstruction.Width.Should().Be(160);
            imageInstruction.Height.Should().Be(100);

            var mainWindowType = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
            var canvasType = mainWindowType.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas");
            canvasType.Should().NotBeNull();
            var canvas = (Canvas)Activator.CreateInstance(canvasType!)!;
            var renderInstructions = mainWindowType.GetMethod(
                "RenderPreviewInstructions",
                BindingFlags.NonPublic | BindingFlags.Static);
            renderInstructions.Should().NotBeNull();
            renderInstructions!.Invoke(null, [canvas, instructions, null]);

            var clippedImage = canvas.Children.OfType<Canvas>().Should().ContainSingle().Subject;
            clippedImage.Width.Should().Be(160);
            clippedImage.Height.Should().Be(100);
            Canvas.GetLeft(clippedImage).Should().Be(80);
            Canvas.GetTop(clippedImage).Should().Be(90);

            var image = clippedImage.Children.OfType<Image>().Should().ContainSingle().Subject;
            image.Width.Should().BeApproximately(160 / (1 - crop.Left - crop.Right), 0.001);
            image.Height.Should().BeApproximately(100 / (1 - crop.Top - crop.Bottom), 0.001);
            Canvas.GetLeft(image).Should().BeApproximately(-image.Width * crop.Left, 0.001);
            Canvas.GetTop(image).Should().BeApproximately(-image.Height * crop.Top, 0.001);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task WorksheetPictureOutsetsPreserveEmptyMarginsInPrintPreview()
    {
        var bytes = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAQAAAAECAYAAACp8Z5+AAAAEklEQVR4nGP4z8DwHxkzkC4AADxAH+HggXe0AAAAAElFTkSuQmCC");
        var picture = new PagePictureBlock(
            Guid.NewGuid(), new LayoutRect(80, 90, 160, 100),
            new PictureCropRatios(-0.5, 0, 0.25, -0.25), bytes, "image/png");
        var layout = new PageContentLayout(
            1, new LayoutRect(0, 0, 816, 1056), new LayoutRect(48, 48, 720, 960),
            new LayoutRect(48, 48, 0, 0),
            Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [], Charts: [],
            TextBoxes: [], HeaderRuns: [], FooterRuns: [], Pictures: [picture], Comments: []);

        return Session.Dispatch(() =>
        {
            var mainWindowType = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
            var canvas = (Canvas)Activator.CreateInstance(
                mainWindowType.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!)!;
            mainWindowType.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout).Instructions, null]);

            var frame = canvas.Children.OfType<Canvas>().Single();
            var content = frame.Children.OfType<Canvas>().Single();
            frame.ClipToBounds.Should().BeTrue();
            content.ClipToBounds.Should().BeTrue();
            Canvas.GetLeft(content).Should().BeApproximately(64, 0.001);
            Canvas.GetTop(content).Should().BeApproximately(0, 0.001);
            content.Width.Should().BeApproximately(96, 0.001);
            content.Height.Should().BeApproximately(80, 0.001);
            var image = content.Children.OfType<Image>().Single();
            // The headless bitmap backend can report a placeholder pixel size.
            image.Width.Should().BeGreaterThanOrEqualTo(content.Width);
            image.Height.Should().BeGreaterThanOrEqualTo(content.Height);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task UndecodableWorksheetPicturePlaceholderRetainsTransformAndPageClip()
    {
        var clip = new LayoutRect(20, 30, 150, 100);
        var picture = new PagePictureBlock(Guid.NewGuid(), new LayoutRect(-40, 30, 300, 100),
            default, [], "image/png")
        {
            BodyClip = clip,
            RotationDegrees = 30,
            FlipHorizontal = true
        };
        var layout = new PageContentLayout(1, new LayoutRect(0, 0, 200, 150), clip, clip,
            Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [], Charts: [],
            TextBoxes: [], HeaderRuns: [], FooterRuns: [], Pictures: [picture], Comments: []);
        return Session.Dispatch(() =>
        {
            var mainWindowType = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
            var canvas = (Canvas)Activator.CreateInstance(
                mainWindowType.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!)!;
            mainWindowType.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout).Instructions, null]);
            var layer = canvas.Children.OfType<Canvas>().Single();
            layer.ClipToBounds.Should().BeTrue();
            Canvas.GetLeft(layer).Should().Be(20);
            var placeholder = layer.Children.OfType<global::Avalonia.Controls.Shapes.Rectangle>().Single();
            Canvas.GetLeft(placeholder).Should().Be(-60);
            placeholder.RenderTransform.Should().BeOfType<TransformGroup>();
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public Task CellRangeSnapshotBecomesASeparateGridVisual()
    {
        var grid = new DrawingPictureGrid(2, 2,
        [
            new PictureCellSnapshot(0, 0, "red", new CellStyle { FillColor = new CellColor(230, 30, 30) }),
            new PictureCellSnapshot(0, 1, "green", new CellStyle { FillColor = new CellColor(30, 190, 60) }),
        ]);
        var picture = new PagePictureBlock(
            Guid.NewGuid(),
            new LayoutRect(20, 20, 160, 80),
            default,
            [],
            string.Empty)
        {
            CellRangeSnapshot = grid,
            IsRightToLeft = true,
        };
        var layout = new PageContentLayout(
            1,
            new LayoutRect(0, 0, 200, 120),
            new LayoutRect(0, 0, 200, 120),
            new LayoutRect(0, 0, 0, 0),
            Cells: [],
            GridLines: [],
            ColumnHeadings: [],
            RowHeadings: [],
            Charts: [],
            TextBoxes: [],
            HeaderRuns: [],
            FooterRuns: [],
            Pictures: [picture],
            Comments: []);

        return Session.Dispatch(() =>
        {
            var instructions = PrintPreviewInstructionBuilder.Build(layout).Instructions;
            var instruction = instructions.Should()
                .ContainSingle(item => item.Kind == PrintPreviewPaintKind.CellRangeSnapshot)
                .Subject;
            instruction.CellRangeSnapshot.Should().BeSameAs(grid);
            instruction.CellRangeSnapshotIsRightToLeft.Should().BeTrue();
            instruction.Left.Should().Be(20);
            instruction.Top.Should().Be(20);

            var mainWindowType = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
            var canvasType = mainWindowType.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas");
            canvasType.Should().NotBeNull();
            var canvas = (Canvas)Activator.CreateInstance(canvasType!)!;
            var renderInstructions = mainWindowType.GetMethod(
                "RenderPreviewInstructions",
                BindingFlags.NonPublic | BindingFlags.Static);
            renderInstructions.Should().NotBeNull();
            renderInstructions!.Invoke(null, [canvas, instructions, null]);

            canvas.Children.OfType<Border>().Should().ContainSingle(border => border.Width == 160 && border.Height == 80);
            canvas.GetVisualDescendants().OfType<TextBlock>()
                .Should().Contain(text => text.Text == "red" && text.FlowDirection == FlowDirection.RightToLeft,
                    "the print preview should retain the sheet's RTL reading direction for copied cell text");
            return true;
        }, CancellationToken.None);
    }
}
