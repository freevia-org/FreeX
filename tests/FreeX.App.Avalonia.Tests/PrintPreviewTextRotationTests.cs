extern alias ProductionAvalonia;

using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;
using Free.Shared.Pdf;
using FreeX.App.Services;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class PrintPreviewTextRotationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PlainCellTextUsesPreviewReadingOrder(bool rightToLeft) => Session.Dispatch(() =>
    {
        var main = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
        var canvas = (Canvas)Activator.CreateInstance(main.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!)!;
        var font = new PageTextFont("Arial", 16, false, false, new PresentationRgb(0, 0, 0));
        var instruction = PrintPreviewPaintInstruction.TextRun(new LayoutPoint(10, 10), 100,
            "שלום 123", font, PageTextAlignment.Left) with { TextRightToLeft = rightToLeft };
        main.GetMethod("AddPreviewText", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [canvas, 0, instruction, false]);
        var text = Assert.Single(canvas.Children.OfType<SelectableTextBlock>());
        if (rightToLeft) Assert.Equal(global::Avalonia.Media.FlowDirection.RightToLeft, text.FlowDirection);
        else Assert.NotEqual(global::Avalonia.Media.FlowDirection.RightToLeft, text.FlowDirection);
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 0)]
    [InlineData(true, true, 90)]
    public Task RichTextBoxFlipsUseBoxCenterAndPageClip(bool horizontal, bool vertical, double rotation) => Session.Dispatch(() =>
    {
        var main = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
        var canvasType = main.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!;
        var canvas = (Canvas)Activator.CreateInstance(canvasType)!;
        canvas.Width = canvas.Height = 300;
        var font = new PageTextFont("Arial", 16, false, false, new PresentationRgb(0, 0, 0));
        var instruction = PrintPreviewPaintInstruction.TextRun(new LayoutPoint(100, 100), 100,
            "Flipped", font, PageTextAlignment.Left) with
        {
            Baseline = 115,
            RotationDegrees = rotation,
            TextBoxRotationCenter = new LayoutPoint(150, 125),
            TextBoxFlipHorizontal = horizontal,
            TextBoxFlipVertical = vertical,
            TextBoxTextClip = new LayoutRect(100, 100, 100, 50),
            Clip = new LayoutRect(80, 80, 150, 100)
        };
        main.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [canvas, new[] { instruction }, null]);
        SelectableTextBlock text;
        if (rotation == 0)
        {
            text = Assert.Single(canvas.Children.OfType<SelectableTextBlock>());
            Assert.Null(text.RenderTransform);
        }
        else
        {
            var host = Assert.Single(canvas.Children.OfType<Canvas>());
            Assert.NotNull(host.Clip);
            text = Assert.Single(host.Children.OfType<SelectableTextBlock>());
            Assert.Equal(rotation, Assert.IsType<RotateTransform>(text.RenderTransform).Angle);
        }
        Assert.NotNull(text.Clip);
    }, CancellationToken.None);

    [Theory]
    [InlineData(0)]
    [InlineData(45)]
    public Task PlainTextBoxPreviewFlipsKeepTextReadable(double rotation) => Session.Dispatch(() =>
    {
        var font = new PageTextFont("Arial", 16, false, false, new PresentationRgb(0, 0, 0));
        var box = new PageTextBoxBlock(Guid.NewGuid(), new(10, 10, 200, 100), new(14, 14, 192, 92),
            "Readable note", null, 0, null, 0, font)
        {
            RotationDegrees = rotation, FlipHorizontal = true, FlipVertical = true
        };
        var layout = new PageContentLayout(1, new(0, 0, 300, 200), new(0, 0, 300, 200), new(0, 0, 0, 0),
            Cells: [], GridLines: [], ColumnHeadings: [], RowHeadings: [], Charts: [],
            TextBoxes: [box], HeaderRuns: [], FooterRuns: [], Pictures: [], Comments: []);
        var main = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
        var canvas = (Canvas)Activator.CreateInstance(main.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!)!;
        main.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [canvas, PrintPreviewInstructionBuilder.Build(layout).Instructions, null]);
        var text = Assert.Single(canvas.Children.OfType<SelectableTextBlock>());
        if (rotation == 0) Assert.Null(text.RenderTransform);
        else Assert.Equal(rotation, Assert.IsType<RotateTransform>(text.RenderTransform).Angle);
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 45)]
    [InlineData(true, 0)]
    [InlineData(true, 45)]
    public void PdfTextBoxFlipsKeepTextReadable(bool rich, double rotation)
    {
        var workbook = new Workbook("Text box");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("A1"));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var box = new TextBoxModel
        {
            Anchor = new CellAddress(sheet.Id, 3, 2), Width = 180, Height = 80,
            Text = "Readable note", RotationDegrees = rotation, FlipHorizontal = true, FlipVertical = true
        };
        if (rich)
        {
            var document = new DrawingShapeTextDocument([new DrawingShapeTextParagraph([
                new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "Readable note", style: new(Bold: true, Underline: "sng"))
            ])]);
            typeof(TextBoxModel).GetProperty("SourceTextDocument", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(box, document);
        }
        sheet.TextBoxes.Add(box);
        var print = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
        Assert.True(print.IsReady);
        var pdf = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(print, workbook));

        static IEnumerable<(PdfText Text, bool Flipped)> Texts(IEnumerable<PdfDrawOp> ops, bool flipped = false)
        {
            foreach (var op in ops)
            {
                if (op is PdfText text) yield return (text, flipped);
                if (op is PdfClipGroup clip)
                    foreach (var item in Texts(clip.Ops, flipped)) yield return item;
                if (op is PdfRotationGroup group)
                    foreach (var item in Texts(group.Ops, flipped || group.FlipH || group.FlipV)) yield return item;
            }
        }

        var note = Assert.Single(Texts(pdf.Pages.Single().Ops), t => t.Text.Text == "Readable note");
        Assert.False(note.Flipped);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ShapePreview_PreservesUnderline(bool underline) => Session.Dispatch(() =>
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var shape = new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 1, 1),
            ShapeText = "Printed label",
            ShapeTextUnderline = underline
        };
        var block = PageShapeLayoutPlanner.Build([shape], sheet, workbook.Theme, [1], [1], 0, 0,
            new PrintGridMeasurement(0, 0, 100, 50)).Single();
        Assert.Equal(underline, block.TextUnderline);
        block = block with { TextFont = block.TextFont with { FontFamily = "Courier New" } };
        var instruction = new PrintPreviewPaintInstruction { ShapeBlock = block, ShapeClip = block.BodyClip };
        var canvas = new Canvas();
        var main = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
        main.GetMethod("AddPreviewShape", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [canvas, instruction]);
        var layer = Assert.Single(canvas.Children.OfType<Canvas>());
        var frame = Assert.Single(layer.Children.OfType<Border>());
        var text = Assert.IsType<TextBlock>(frame.Child);
        Assert.Equal(underline, text.TextDecorations?.Any(d => d.Location == TextDecorationLocation.Underline) == true);
        var family = (string)main.GetMethod("ResolvePreviewFontFamily", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, ["Courier New", false, false])!;
        Assert.Equal(new FontFamily(family), text.FontFamily);
    }, CancellationToken.None);

    [Fact]
    public Task RotatedTextIsClippedAndHitTestedInItsOwnCoordinates() => Session.Dispatch(() =>
    {
        var main = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
        var canvasType = main.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!;
        var canvas = (Canvas)Activator.CreateInstance(canvasType)!;
        canvas.Width = 300;
        canvas.Height = 300;
        var font = new PageTextFont("Arial", 16, false, false, new PresentationRgb(0, 0, 0));
        var instruction = PrintPreviewPaintInstruction.TextRun(new LayoutPoint(100, 100), 100,
            "Rotated", font, PageTextAlignment.Left) with
        {
            Baseline = 115,
            RotationDegrees = -45,
            Clip = new LayoutRect(70, 70, 150, 150)
        };
        var render = main.GetMethod("RenderPreviewInstructions", BindingFlags.NonPublic | BindingFlags.Static)!;
        render.Invoke(null, [canvas, new[] { instruction }, null]);
        var window = new Window { Width = 300, Height = 300, Content = canvas };
        window.Show();
        window.Measure(new Size(300, 300));
        window.Arrange(new Rect(0, 0, 300, 300));
        try
        {
            var host = Assert.Single(canvas.Children.OfType<Canvas>());
            Assert.NotNull(host.Clip);
            var text = Assert.Single(host.Children.OfType<SelectableTextBlock>());
            Assert.IsType<RotateTransform>(text.RenderTransform);
            var point = text.TranslatePoint(new Point(2, 2), canvas);
            Assert.NotNull(point);
            var hit = canvasType.GetMethod("HitText", BindingFlags.NonPublic | BindingFlags.Instance)!;
            Assert.NotNull(hit.Invoke(canvas, [point.Value, true]));
        }
        finally
        {
            window.Close();
        }
    }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ClippedTextCannotBeSelectedByClickingOutsideTheClip(bool clipAncestor) => Session.Dispatch(() =>
    {
        var main = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow);
        var canvasType = main.Assembly.GetType("FreeX.App.Avalonia.PrintPreviewTextCanvas")!;
        var canvas = (Canvas)Activator.CreateInstance(canvasType)!;
        canvas.Width = canvas.Height = 300;
        var host = new Canvas { Width = 200, Height = 100 };
        var text = new SelectableTextBlock
        {
            Text = "A long printed line",
            FontSize = 16,
            Width = 150,
            Height = 30,
            RenderTransform = new RotateTransform(10),
            RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Absolute)
        };
        if (clipAncestor)
            host.Clip = new RectangleGeometry(new Rect(20, 10, 35, 40));
        else
            text.Clip = new RectangleGeometry(new Rect(0, 0, 35, 30));
        Canvas.SetLeft(host, 50);
        Canvas.SetTop(host, 50);
        Canvas.SetLeft(text, 20);
        Canvas.SetTop(text, 10);
        host.Children.Add(text);
        canvas.Children.Add(host);
        canvasType.GetMethod("RegisterText")!.Invoke(canvas, [0, text, null]);
        var window = new Window { Width = 300, Height = 300, Content = canvas };
        window.Show();
        window.Measure(new Size(300, 300));
        window.Arrange(new Rect(0, 0, 300, 300));
        try
        {
            var hit = canvasType.GetMethod("HitText", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var visible = text.TranslatePoint(new Point(5, 5), canvas)!.Value;
            var clipped = text.TranslatePoint(new Point(80, 5), canvas)!.Value;
            Assert.NotNull(hit.Invoke(canvas, [visible, true]));
            Assert.Null(hit.Invoke(canvas, [clipped, true]));
        }
        finally
        {
            window.Close();
        }
    }, CancellationToken.None);

}
