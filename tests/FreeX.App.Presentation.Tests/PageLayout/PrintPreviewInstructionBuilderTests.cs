using FluentAssertions;

using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

/// <summary>
/// Unit tests for the non-UI glue that flattens a portable <see cref="PageContentLayout"/> into the
/// print-preview canvas's ordered paint primitives (rectangles, lines, text runs). The layouts
/// are hand-built so the mapping is verified deterministically without a running UI or font backend.
/// </summary>
public sealed class PrintPreviewInstructionBuilderTests
{
    private static readonly PageTextFont SampleFont =
        new("Segoe UI", 9, Bold: false, Italic: false, new PresentationRgb(10, 20, 30));

    private static PageContentLayout EmptyLayout(int pageNumber = 1) =>
        new(
            pageNumber,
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
            Pictures: [],
            Comments: []);

    [Fact]
    public void Build_AlwaysPaintsPageBackgroundFirst()
    {
        var painting = PrintPreviewInstructionBuilder.Build(EmptyLayout());

        painting.Instructions.Should().ContainSingle();
        var background = painting.Instructions[0];
        background.Kind.Should().Be(PrintPreviewPaintKind.Rectangle);
        background.Fill.Should().Be(PrintPreviewInstructionBuilder.PageBackground);
        background.Width.Should().Be(816);
        background.Height.Should().Be(1056);
        painting.PageBounds.Width.Should().Be(816);
    }

    [Fact]
    public void Build_PreservesPageNumber()
    {
        PrintPreviewInstructionBuilder.Build(EmptyLayout(pageNumber: 7)).PageNumber.Should().Be(7);
    }

    [Fact]
    public void Build_EmitsClippedShapeInstruction()
    {
        var sheet = new Workbook("test").AddSheet("Sheet1");
        var shape = new DrawingShapeModel { Anchor = new CellAddress(sheet.Id, 1, 1), RotationDegrees = 30 };
        var shapes = PageShapeLayoutPlanner.Build([shape], sheet, WorkbookTheme.Office, [1], [1], 48, 48,
            new PrintGridMeasurement(0, 0, 64, 20));
        var clip = new LayoutRect(48, 48, 64, 20);
        var painting = PrintPreviewInstructionBuilder.Build(EmptyLayout() with { Shapes = shapes, GridBounds = clip });
        var instruction = painting.Instructions.Should().ContainSingle(item => item.Kind == PrintPreviewPaintKind.Shape).Subject;
        instruction.ShapeBlock!.Id.Should().Be(shape.Id);
        instruction.ShapeBlock.Appearance.Transform.RotationDegrees.Should().Be(30);
        instruction.ShapeClip.Should().Be(clip);
    }

    [Fact]
    public void Build_EmitsClippedOlePreviewInDrawingOrder()
    {
        var model = new OleObjectModel { FileName = "report.docx" };
        var ole = new PageOleObjectBlock(model.Id, new LayoutRect(40, 50, 80, 60), model)
        {
            BodyClip = new LayoutRect(48, 48, 100, 100)
        };
        var picture = new PagePictureBlock(Guid.NewGuid(), new LayoutRect(50, 50, 20, 20), default, [], "image/png");
        var layout = EmptyLayout() with
        {
            OleObjects = [ole],
            Pictures = [picture],
            DrawingOrder = [new(SelectionPaneObjectKind.OleObject, model.Id), new(SelectionPaneObjectKind.Picture, picture.Id)]
        };
        var images = PrintPreviewInstructionBuilder.Build(layout).Instructions
            .Where(item => item.Kind == PrintPreviewPaintKind.Image).ToArray();
        images.Should().HaveCount(2);
        images[0].OleObjectBlock.Should().Be(ole);
        images[0].Clip.Should().Be(ole.BodyClip);
        images[1].PictureBlock.Should().Be(picture);
    }

    [Fact]
    public void Build_RespectsShapeAndTextBoxDrawingOrder()
    {
        var sheet = new Workbook("test").AddSheet("Sheet1");
        var shape = new DrawingShapeModel { Anchor = new CellAddress(sheet.Id, 1, 1) };
        var text = new TextBoxModel { Anchor = shape.Anchor, Text = "First" };
        var measurement = new PrintGridMeasurement(0, 0, 64, 20);
        var shapes = PageShapeLayoutPlanner.Build([shape], sheet, WorkbookTheme.Office, [1], [1], 48, 48, measurement);
        var textBoxes = PageTextBoxLayoutPlanner.Build([text], WorkbookTheme.Office, [1], [1], 48, 48, measurement);
        var layout = EmptyLayout() with { Shapes = shapes, TextBoxes = textBoxes,
            DrawingOrder = [new(SelectionPaneObjectKind.TextBox, text.Id), new(SelectionPaneObjectKind.Shape, shape.Id)] };
        var instructions = PrintPreviewInstructionBuilder.Build(layout).Instructions;
        var textIndex = instructions.ToList().FindIndex(item => item.Kind == PrintPreviewPaintKind.Text && item.Text == "First");
        var shapeIndex = instructions.ToList().FindIndex(item => item.Kind == PrintPreviewPaintKind.Shape);
        textIndex.Should().BeGreaterThanOrEqualTo(0).And.BeLessThan(shapeIndex);
    }

    [Fact]
    public void Build_RespectsCellRangeSnapshotAndTextBoxDrawingOrder()
    {
        var textBoxId = Guid.NewGuid();
        var pictureId = Guid.NewGuid();
        var picture = new PagePictureBlock(
            pictureId,
            new LayoutRect(60, 60, 80, 40),
            default,
            [],
            string.Empty)
        {
            CellRangeSnapshot = new DrawingPictureGrid(1, 1,
                [new PictureCellSnapshot(0, 0, "Copied", CellStyle.Default)]),
        };
        var textBox = new PageTextBoxBlock(
            textBoxId,
            new LayoutRect(60, 60, 80, 40),
            new LayoutRect(64, 64, 72, 32),
            "Overlay",
            Fill: null,
            FillAlpha: 255,
            Outline: null,
            OutlineThickness: 0,
            SampleFont);
        var layout = EmptyLayout() with
        {
            Pictures = [picture],
            TextBoxes = [textBox],
            DrawingOrder =
            [
                new(SelectionPaneObjectKind.TextBox, textBoxId),
                new(SelectionPaneObjectKind.Picture, pictureId),
            ],
        };

        var instructions = PrintPreviewInstructionBuilder.Build(layout).Instructions;
        var textBoxTextIndex = instructions.ToList().FindIndex(item => item.Kind == PrintPreviewPaintKind.Text && item.Text == "Overlay");
        var snapshotIndex = instructions.ToList().FindIndex(item => item.Kind == PrintPreviewPaintKind.CellRangeSnapshot);

        textBoxTextIndex.Should().BeGreaterThanOrEqualTo(0).And.BeLessThan(snapshotIndex,
            "the cell-range picture should paint above the text box when its drawing-order entry comes later");
    }

    [Fact]
    public void Build_CellFillBecomesRectangleAndTextUsesPrintRendererAlignment()
    {
        var cellFill = new PresentationRgb(200, 100, 50);
        var cell = new PageCellBlock(
            new LayoutRect(48, 48, 60, 20),
            Row: 1,
            Column: 1,
            cellFill,
            Text: "Hello",
            SampleFont,
            PageTextAlignment.Right,
            PageCellBorders.None,
            new LayoutPoint(50, 53));

        var layout = EmptyLayout() with { Cells = [cell] };

        var painting = PrintPreviewInstructionBuilder.Build(layout);

        // Background, then the fill rectangle, then the text run (no gridlines/borders here).
        painting.Instructions.Should().HaveCount(3);

        var fill = painting.Instructions[1];
        fill.Kind.Should().Be(PrintPreviewPaintKind.Rectangle);
        fill.Fill.Should().Be(cellFill);
        fill.Left.Should().Be(48);
        fill.Width.Should().Be(60);

        var text = painting.Instructions[2];
        text.Kind.Should().Be(PrintPreviewPaintKind.Text);
        text.Text.Should().Be("Hello");
        text.Alignment.Should().Be(PageTextAlignment.Left);
        text.Left.Should().Be(50);
        text.Top.Should().Be(53);
        text.Width.Should().Be(60);
        text.Font.Should().Be(SampleFont);
    }

    [Fact]
    public void Build_CellWithoutFillOrTextEmitsNoCellPrimitives()
    {
        // A cell carrying only borders: no fill rect and no text run, just the border edges.
        var borders = new PageCellBorders(
            new PageBorderEdge(BorderStyle.Thin, new PresentationRgb(0, 0, 0)),
            PageBorderEdge.None,
            PageBorderEdge.None,
            PageBorderEdge.None);
        var cell = new PageCellBlock(
            new LayoutRect(48, 48, 60, 20),
            1, 1,
            Fill: null,
            Text: "",
            SampleFont,
            PageTextAlignment.Left,
            borders,
            new LayoutPoint(50, 53));

        var painting = PrintPreviewInstructionBuilder.Build(EmptyLayout() with { Cells = [cell] });

        painting.Instructions.Should().HaveCount(2); // background + one border edge.
        painting.Instructions.Should().NotContain(i => i.Kind == PrintPreviewPaintKind.Text);
        painting.Instructions[1].Kind.Should().Be(PrintPreviewPaintKind.Line);
    }

    [Fact]
    public void Build_GridLinesBecomeLinePrimitives()
    {
        var layout = EmptyLayout() with
        {
            GridLines =
            [
                new PageGridLine(new LayoutPoint(48, 48), new LayoutPoint(48, 88)),
                new PageGridLine(new LayoutPoint(48, 48), new LayoutPoint(108, 48)),
            ],
        };

        var painting = PrintPreviewInstructionBuilder.Build(layout);

        var lines = painting.Instructions.Where(i => i.Kind == PrintPreviewPaintKind.Line).ToList();
        lines.Should().HaveCount(2);
        lines.Should().OnlyContain(l => l.Stroke == PrintPreviewInstructionBuilder.GridLineColor);
        lines[0].X1.Should().Be(48);
        lines[0].Y2.Should().Be(88);
    }

    [Fact]
    public void Build_EmitsOneLinePerVisibleCellBorderEdge()
    {
        var color = new PresentationRgb(1, 2, 3);
        var borders = new PageCellBorders(
            new PageBorderEdge(BorderStyle.Thin, color),
            new PageBorderEdge(BorderStyle.Medium, color),
            new PageBorderEdge(BorderStyle.Thick, color),
            PageBorderEdge.None); // left absent
        var cell = new PageCellBlock(
            new LayoutRect(10, 20, 40, 30),
            1, 1, Fill: null, Text: "",
            SampleFont, PageTextAlignment.Left, borders, new LayoutPoint(12, 25));

        var painting = PrintPreviewInstructionBuilder.Build(EmptyLayout() with { Cells = [cell] });

        var lines = painting.Instructions.Where(i => i.Kind == PrintPreviewPaintKind.Line).ToList();
        lines.Should().HaveCount(3); // top, right, bottom (left absent).

        // Thicknesses follow the style mapping.
        lines.Select(l => l.StrokeThickness).Should().BeEquivalentTo(new[] { 1.0, 2.0, 3.0 });

        // Top edge spans the top of the cell rect.
        var top = lines[0];
        top.Y1.Should().Be(20);
        top.Y2.Should().Be(20);
        top.X1.Should().Be(10);
        top.X2.Should().Be(50);
    }

    [Fact]
    public void Build_HeadingsEmitFillRectThenCenteredTextRun()
    {
        var heading = new PageHeadingCell(new LayoutRect(48, 20, 60, 28), "A", new LayoutPoint(50, 27));
        var layout = EmptyLayout() with { ColumnHeadings = [heading] };

        var painting = PrintPreviewInstructionBuilder.Build(layout);

        var fills = painting.Instructions
            .Where(i => i.Kind == PrintPreviewPaintKind.Rectangle && i.Fill == PrintPreviewInstructionBuilder.HeadingFill)
            .ToList();
        fills.Should().ContainSingle();

        var text = painting.Instructions.Single(i => i.Kind == PrintPreviewPaintKind.Text);
        text.Text.Should().Be("A");
        text.Alignment.Should().Be(PageTextAlignment.Center);
    }

    [Fact]
    public void Build_HeadingsOutlineEachCellAndTheBlankCorner()
    {
        var layout = EmptyLayout() with
        {
            ColumnHeadings = [new PageHeadingCell(new LayoutRect(48, 20, 60, 28), "A", new LayoutPoint(50, 27))],
            RowHeadings = [new PageHeadingCell(new LayoutRect(8, 48, 40, 20), "1", new LayoutPoint(10, 52))]
        };

        var instructions = PrintPreviewInstructionBuilder.Build(layout).Instructions;
        var headings = instructions.Where(i => i.Kind == PrintPreviewPaintKind.Rectangle &&
            i.Fill == PrintPreviewInstructionBuilder.HeadingFill).ToList();

        headings.Should().HaveCount(3);
        headings.Should().OnlyContain(i => i.Stroke == PrintPreviewInstructionBuilder.HeadingBorder && i.StrokeThickness == 0.5);
        headings.Should().ContainSingle(i => i.X1 == 8 && i.Y1 == 20 && i.X2 == 40 && i.Y2 == 28);
        instructions.Where(i => i.Kind == PrintPreviewPaintKind.Text).Select(i => i.Text)
            .Should().Equal("A", "1");
    }

    [Fact]
    public void Build_HeaderAndFooterRunsBecomeTextRunsWithBandAlignment()
    {
        var layout = EmptyLayout() with
        {
            HeaderRuns =
            [
                new PageHeaderFooterRun(new LayoutRect(48, 4, 240, 16), "Title", [], PageTextAlignment.Center, new LayoutPoint(50, 6)),
            ],
            FooterRuns =
            [
                new PageHeaderFooterRun(new LayoutRect(48, 1000, 240, 16), "Page 1", [], PageTextAlignment.Right, new LayoutPoint(50, 1002)),
            ],
        };

        var painting = PrintPreviewInstructionBuilder.Build(layout);

        var texts = painting.Instructions.Where(i => i.Kind == PrintPreviewPaintKind.Text).ToList();
        texts.Should().HaveCount(2);
        texts.Should().Contain(t => t.Text == "Title" && t.Alignment == PageTextAlignment.Center);
        texts.Should().Contain(t => t.Text == "Page 1" && t.Alignment == PageTextAlignment.Right);
    }

    [Fact]
    public void Build_OrderIsFillsThenLinesThenText()
    {
        var cell = new PageCellBlock(
            new LayoutRect(48, 48, 60, 20),
            1, 1,
            new PresentationRgb(10, 10, 10),
            "X",
            SampleFont,
            PageTextAlignment.Left,
            new PageCellBorders(
                new PageBorderEdge(BorderStyle.Thin, new PresentationRgb(0, 0, 0)),
                PageBorderEdge.None, PageBorderEdge.None, PageBorderEdge.None),
            new LayoutPoint(50, 53));
        var layout = EmptyLayout() with
        {
            Cells = [cell],
            GridLines = [new PageGridLine(new LayoutPoint(48, 48), new LayoutPoint(108, 48))],
        };

        var kinds = PrintPreviewInstructionBuilder.Build(layout).Instructions
            .Select(i => i.Kind)
            .ToList();

        // background(rect) -> cell fill(rect) -> gridline(line) -> border(line) -> cell text(text)
        var lastRect = kinds.LastIndexOf(PrintPreviewPaintKind.Rectangle);
        var firstLine = kinds.IndexOf(PrintPreviewPaintKind.Line);
        var firstText = kinds.IndexOf(PrintPreviewPaintKind.Text);
        lastRect.Should().BeLessThan(firstLine);
        firstLine.Should().BeLessThan(firstText);
    }

    [Fact]
    public void Build_TextBoxesEmitRectangleAndTextAfterCellTextBeforeHeaderFooter()
    {
        var cell = new PageCellBlock(
            new LayoutRect(48, 48, 60, 20),
            1, 1,
            Fill: null,
            Text: "Cell",
            SampleFont,
            PageTextAlignment.Left,
            PageCellBorders.None,
            new LayoutPoint(50, 53));
        var textBoxFont = new PageTextFont("Segoe UI", 9, Bold: false, Italic: false, new PresentationRgb(0, 0, 0));
        var textBox = new PageTextBoxBlock(
            Guid.NewGuid(),
            new LayoutRect(60, 70, 96, 42),
            new LayoutRect(64, 74, 88, 34),
            "Box",
            Fill: new PresentationRgb(200, 220, 240),
            FillAlpha: 242,
            Outline: new PresentationRgb(20, 70, 120),
            OutlineThickness: 1,
            textBoxFont);
        var header = new PageHeaderFooterRun(
            new LayoutRect(48, 4, 240, 16),
            "Header",
            [],
            PageTextAlignment.Center,
            new LayoutPoint(50, 6));
        var layout = EmptyLayout() with
        {
            Cells = [cell],
            TextBoxes = [textBox],
            HeaderRuns = [header],
        };

        var painting = PrintPreviewInstructionBuilder.Build(layout);
        var texts = painting.Instructions.Where(i => i.Kind == PrintPreviewPaintKind.Text).ToList();

        texts.Select(i => i.Text).Should().ContainInOrder("Cell", "Box", "Header");
        var boxRect = painting.Instructions.Single(i =>
            i.Kind == PrintPreviewPaintKind.Rectangle &&
            i.Left == 60 &&
            i.Top == 70);
        boxRect.Fill.Should().Be(new PresentationRgb(200, 220, 240));
        boxRect.Stroke.Should().Be(new PresentationRgb(20, 70, 120));
        boxRect.StrokeThickness.Should().Be(1);
        var boxText = texts.Single(i => i.Text == "Box");
        boxText.Left.Should().Be(64);
        boxText.Top.Should().Be(74);
        boxText.Width.Should().Be(88);
        boxText.Font.Should().Be(textBoxFont);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Build_TextBoxHonorsBlackAndWhitePrinting(bool forceBlack)
    {
        var font = new PageTextFont("Cambria", 18, true, true, new PresentationRgb(12, 34, 56));
        var box = new PageTextBoxBlock(Guid.NewGuid(), new LayoutRect(60, 70, 96, 42),
            new LayoutRect(64, 74, 88, 34), "Box", null, 255, null, 0, font)
            { ForceBlackText = forceBlack };
        var text = PrintPreviewInstructionBuilder.Build(EmptyLayout() with { TextBoxes = [box] })
            .Instructions.Single(i => i.Kind == PrintPreviewPaintKind.Text && i.Text == "Box");
        text.Font.Should().Be(forceBlack ? font with { Color = new PresentationRgb(0, 0, 0) } : font);
    }

    [Fact]
    public void Build_RotatedChartFallbackText_PreservesRotationAndAnchor()
    {
        var chart = new PageChartBlock(Guid.NewGuid(), new LayoutRect(70, 80, 220, 140), null,
            new PresentationRgb(40, 50, 60), 1,
            [new PrintChartTextOverlayPlan("Value axis", 90, 100, 12, new PresentationRgb(0, 0, 0), -90)]);
        var text = PrintPreviewInstructionBuilder.Build(EmptyLayout() with { Charts = [chart] })
            .Instructions.Single(i => i.Text == "Value axis");
        text.RotationDegrees.Should().Be(-90);
        text.X1.Should().BeApproximately(102, 0.01);
        text.Baseline.Should().BeApproximately(100, 0.01);
    }

    [Fact]
    public void Build_ChartsEmitRectangleAndOverlayTextBeforeTextBoxes()
    {
        var chart = new PageChartBlock(
            Guid.NewGuid(),
            new LayoutRect(70, 80, 220, 140),
            new PresentationRgb(250, 252, 255),
            new PresentationRgb(40, 50, 60),
            OutlineThickness: 1,
            TextOverlays:
            [
                new PrintChartTextOverlayPlan(
                    "Chart title",
                    90,
                    92,
                    16,
                    new PresentationRgb(20, 30, 40),
                    RotationDegrees: 0),
            ]);
        var textBox = new PageTextBoxBlock(
            Guid.NewGuid(),
            new LayoutRect(100, 120, 96, 42),
            new LayoutRect(104, 124, 88, 34),
            "Box",
            Fill: new PresentationRgb(200, 220, 240),
            FillAlpha: 242,
            Outline: new PresentationRgb(20, 70, 120),
            OutlineThickness: 1,
            SampleFont);

        var painting = PrintPreviewInstructionBuilder.Build(EmptyLayout() with
        {
            Charts = [chart],
            TextBoxes = [textBox],
        });

        var chartRect = painting.Instructions.Single(i =>
            i.Kind == PrintPreviewPaintKind.Rectangle &&
            i.Left == 70 &&
            i.Top == 80);
        chartRect.Fill.Should().Be(new PresentationRgb(250, 252, 255));
        chartRect.Stroke.Should().Be(new PresentationRgb(40, 50, 60));

        var texts = painting.Instructions.Where(i => i.Kind == PrintPreviewPaintKind.Text).ToList();
        texts.Select(i => i.Text).Should().ContainInOrder("Chart title", "Box");
        texts.Single(i => i.Text == "Chart title").Font.FontFamily.Should().Be(PrintChartTextOverlayPlanner.FontFamily);
    }

    private sealed class FixedMeasurer : FreeX.App.Presentation.Text.ITextMeasurer
    {
        public FreeX.App.Presentation.Text.TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic) =>
            new((text?.Length ?? 0) * fontSize / 2, fontSize * 1.2);
    }

    [Theory]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 0)]
    [InlineData(true, true, 90)]
    public void Build_KeepsRichTextUnderlinesReadableWhenBoxFlips(bool horizontal, bool vertical, double rotation)
    {
        var document = new DrawingShapeTextDocument([
            new DrawingShapeTextParagraph([
                new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "Underlined", style: new(Underline: "sng"))
            ])
        ]);
        var box = new PageTextBoxBlock(Guid.NewGuid(), new(10, 10, 200, 100), new(14, 14, 192, 92),
            document.PlainText, null, 0, null, 0, SampleFont)
        {
            RichText = FreeX.App.Presentation.DrawingUI.ShapeTextStyleResolver.Resolve(document, WorkbookTheme.Office)
        };
        PrintPreviewPaintInstruction[] Build(PageTextBoxBlock b) => PrintPreviewInstructionBuilder
            .Build(EmptyLayout() with { TextBoxes = [b] }, new FixedMeasurer()).Instructions.ToArray();
        var original = Build(box).Single(i => i.Kind == PrintPreviewPaintKind.Line);
        var transformed = Build(box with { FlipHorizontal = horizontal, FlipVertical = vertical, RotationDegrees = rotation });
        var text = transformed.Single(i => i.Kind == PrintPreviewPaintKind.Text);
        text.TextBoxFlipHorizontal.Should().Be(horizontal);
        text.TextBoxFlipVertical.Should().Be(vertical);
        text.RotationDegrees.Should().Be(rotation);
        text.TextBoxRotationCenter.Should().Be(new LayoutPoint(110, 60));
        var line = transformed.Single(i => i.Kind == PrintPreviewPaintKind.Line);
        (double x, double y) Transform(double x, double y)
        {
            var dx = x - 110;
            var dy = y - 60;
            var radians = rotation * Math.PI / 180;
            return (110 + dx * Math.Cos(radians) - dy * Math.Sin(radians),
                60 + dx * Math.Sin(radians) + dy * Math.Cos(radians));
        }
        var start = Transform(original.X1, original.Y1);
        var end = Transform(original.X2, original.Y2);
        line.X1.Should().BeApproximately(start.x, 0.00001);
        line.Y1.Should().BeApproximately(start.y, 0.00001);
        line.X2.Should().BeApproximately(end.x, 0.00001);
        line.Y2.Should().BeApproximately(end.y, 0.00001);
    }

    [Fact]
    public void Build_RichTextBoxPositionsRunsAndPreservesSourceOffsets()
    {
        var document = new DrawingShapeTextDocument([
            new DrawingShapeTextParagraph([
                new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "Bold ", style: new(Bold: true)),
                new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "italic", style: new(Italic: true, Color: new(12, 34, 56)))
            ], DrawingShapeTextHAlign.Center),
            new DrawingShapeTextParagraph([new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "Right")],
                DrawingShapeTextHAlign.Right)
        ]);
        var box = new PageTextBoxBlock(Guid.NewGuid(), new(10, 10, 200, 100), new(14, 14, 192, 92),
            document.PlainText, null, 0, null, 0, SampleFont)
        {
            RichText = FreeX.App.Presentation.DrawingUI.ShapeTextStyleResolver.Resolve(document, WorkbookTheme.Office)
        };
        var instructions = PrintPreviewInstructionBuilder.Build(EmptyLayout() with { TextBoxes = [box] }, new FixedMeasurer())
            .Instructions.Where(i => i.Kind == PrintPreviewPaintKind.Text).ToArray();
        instructions.Should().Contain(i => i.Text == "Bold " && i.Font.Bold);
        instructions.Should().Contain(i => i.Text == "italic" && i.Font.Italic && i.Font.Color == new PresentationRgb(12, 34, 56));
        var right = instructions.Single(i => i.Text == "Right");
        right.Left.Should().BeGreaterThan(instructions[0].Left);
        right.TextSource!.Offset.Should().Be(document.PlainText.IndexOf("Right", StringComparison.Ordinal));
        instructions.Select(i => i.TextSource!.GroupIndex).Distinct().Should().ContainSingle();
    }

    [Fact]
    public void Build_WordUnderlineLeavesSpacesUnmarked()
    {
        var document = new DrawingShapeTextDocument([new DrawingShapeTextParagraph([
            new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "One Two", style: new(Underline: "words"))
        ])]);
        var box = new PageTextBoxBlock(Guid.NewGuid(), new(10, 10, 200, 100), new(14, 14, 192, 92),
            document.PlainText, null, 0, null, 0, SampleFont)
        {
            RichText = FreeX.App.Presentation.DrawingUI.ShapeTextStyleResolver.Resolve(document, WorkbookTheme.Office)
        };
        var lines = PrintPreviewInstructionBuilder.Build(EmptyLayout() with { TextBoxes = [box] }, new FixedMeasurer())
            .Instructions.Where(i => i.Kind == PrintPreviewPaintKind.Line).ToArray();
        lines.Should().HaveCount(2);
        lines[0].X2.Should().BeLessThan(lines[1].X1);
    }

    [Fact]
    public void Build_DoubleUnderlineRetainsBothStrokes()
    {
        var document = new DrawingShapeTextDocument([new DrawingShapeTextParagraph([
            new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "Double", style: new(Underline: "dbl"))
        ])]);
        var box = new PageTextBoxBlock(Guid.NewGuid(), new(10, 10, 200, 100), new(14, 14, 192, 92),
            document.PlainText, null, 0, null, 0, SampleFont)
        {
            RichText = FreeX.App.Presentation.DrawingUI.ShapeTextStyleResolver.Resolve(document, WorkbookTheme.Office)
        };
        var lines = PrintPreviewInstructionBuilder.Build(EmptyLayout() with { TextBoxes = [box] }, new FixedMeasurer())
            .Instructions.Where(i => i.Kind == PrintPreviewPaintKind.Line).ToArray();
        lines.Should().HaveCount(2);
        lines[0].Y1.Should().BeLessThan(lines[1].Y1);
        lines[0].X1.Should().Be(lines[1].X1);
        lines[0].X2.Should().Be(lines[1].X2);
    }

    [Fact]
    public void Build_BidirectionalTextBoxKeepsParagraphsAndSourceOffsets()
    {
        var document = new DrawingShapeTextDocument([
            new DrawingShapeTextParagraph([
                new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "שלום ", style: new(Bold: true)),
                new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "Hello 123")
            ], rightToLeft: true),
            new DrawingShapeTextParagraph([new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "Next")])
        ]);
        var box = new PageTextBoxBlock(Guid.NewGuid(), new(10, 10, 200, 100), new(14, 14, 192, 92),
            document.PlainText, null, 0, null, 0, SampleFont)
        {
            RichText = FreeX.App.Presentation.DrawingUI.ShapeTextStyleResolver.Resolve(document, WorkbookTheme.Office)
        };
        var instructions = PrintPreviewInstructionBuilder.Build(EmptyLayout() with { TextBoxes = [box] }, new FixedMeasurer())
            .Instructions.Where(i => i.Kind == PrintPreviewPaintKind.Text).ToArray();
        instructions.Should().HaveCount(2);
        instructions[0].Text.Should().Be("שלום Hello 123");
        instructions[0].RichParagraph!.RightToLeft.Should().BeTrue();
        instructions[0].RichParagraph!.Inlines.Should().HaveCount(2);
        instructions[1].TextSource!.Offset.Should().Be(document.PlainText.IndexOf("Next", StringComparison.Ordinal));
    }

    [Fact]
    public void BorderThickness_MapsStyles()
    {
        PrintPreviewInstructionBuilder.BorderThickness(BorderStyle.Thin).Should().Be(1);
        PrintPreviewInstructionBuilder.BorderThickness(BorderStyle.Medium).Should().Be(2);
        PrintPreviewInstructionBuilder.BorderThickness(BorderStyle.Thick).Should().Be(3);
        PrintPreviewInstructionBuilder.BorderThickness(BorderStyle.Double).Should().Be(2);
        PrintPreviewInstructionBuilder.BorderThickness(BorderStyle.Dashed).Should().Be(1);
        PrintPreviewInstructionBuilder.BorderThickness(BorderStyle.None).Should().Be(0);
    }
}
