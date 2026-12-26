using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Tests.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class PrintedRichCellTextTests
{
    [Fact]
    public void TextFormatLiteralsAndRunStylesReachPrintedSpans()
    {
        var workbook = new Workbook();
        var style = new CellStyle { FontSize = 12, NumberFormat = @"0;0;0;""ID: ""@" };
        var runs = CellRichRunLayoutPlanner.Resolve(
            [new("A", true, null, null, null, "Arial", 12, null),
             new("B", null, true, null, null, "Arial", 12, null)], style, workbook.Theme, workbook.IndexedColors);
        var layout = new PrintedCellTextLayout([new("ID: AB", 2, 40, 100)], [], 12, null);
        var plan = PrintedRichCellTextPlanner.Plan("ID: AB", runs, layout, style, false, null,
            new FakeTextMeasurer(), new LayoutRect(0, 0, 200, 80), 1, 0)!;
        Assert.Equal("ID: AB", string.Concat(plan.Spans.Select(span => span.Text)));
        Assert.Contains(plan.Spans, span => span.Text.Contains("A") && span.Font.Bold);
        Assert.Contains(plan.Spans, span => span.Text.Contains("B") && span.Font.Italic);
    }

    [Fact]
    public void MixedDirectionRunsUseVisualPositionsAndKeepLogicalOffsets()
    {
        var workbook = new Workbook();
        var style = new CellStyle { FontSize = 12 };
        var runs = CellRichRunLayoutPlanner.Resolve(
            [new("abc ", true, null, null, null, "Arial", 12, null),
             new("שלום ", null, true, null, null, "Arial", 12, null),
             new("123", null, null, null, null, "Arial", 12, null)], style, workbook.Theme, workbook.IndexedColors);
        const string text = "abc שלום 123";
        var layout = new PrintedCellTextLayout([new(text, 2, 40, 100)], [], 12, null);
        var plan = PrintedRichCellTextPlanner.Plan(text, runs, layout, style, false, null,
            new BidiMeasurer(), new LayoutRect(0, 0, 200, 80), 1, 0)!;
        Assert.Equal(new[] { "abc ", "שלום ", "123" }, plan.Spans.Select(s => s.Text));
        Assert.Equal(new[] { 0, 4, 9 }, plan.Spans.Select(s => s.SourceOffset));
        Assert.True(plan.Spans[0].X < plan.Spans[2].X && plan.Spans[2].X < plan.Spans[1].X);
        Assert.True(plan.Spans[1].RightToLeft);
        Assert.All(plan.Spans, span => Assert.True(span.DirectionResolved));
    }

    [Theory]
    [InlineData(HorizontalAlignment.Justify)]
    [InlineData(HorizontalAlignment.Distributed)]
    public void ExpandedMixedDirectionLinesKeepVisualOrderAndLogicalOffsets(HorizontalAlignment alignment)
    {
        var workbook = new Workbook();
        var style = new CellStyle { FontSize = 12, HorizontalAlignment = alignment };
        var text = alignment == HorizontalAlignment.Justify ? "abc שלום 123 next" : "abc שלום 123";
        var runs = CellRichRunLayoutPlanner.Resolve(
            [new("abc ", true, null, null, null, "Arial", 12, null),
             new(text[4..], null, true, null, null, "Arial", 12, null)], style, workbook.Theme, workbook.IndexedColors);
        var layout = new PrintedCellTextLayout([new(text, 2, 40, 100)], [], 12, null);
        var plan = PrintedRichCellTextPlanner.Plan(text, runs, layout, style, false, null,
            new BidiMeasurer(), new LayoutRect(0, 0, 80, 80), 1, 0)!;
        var firstLine = plan.Spans.Where(span => span.SourceOffset < 12).ToArray();
        var hebrew = Assert.Single(firstLine, span => span.Text == "שלום");
        var digits = Assert.Single(firstLine, span => span.Text == "123");
        Assert.True(digits.X < hebrew.X);
        Assert.True(hebrew.RightToLeft);
        Assert.All(firstLine, span => Assert.True(span.DirectionResolved));
        Assert.Equal(76, firstLine.Sum(span => span.Width), 6);
        Assert.Equal("abc שלום 123", string.Concat(firstLine.Select(span => span.Text)));
    }

    [Theory]
    [InlineData(HorizontalAlignment.Justify)]
    [InlineData(HorizontalAlignment.Distributed)]
    public void PlainExpandedMixedTextProducesSelectableVisualSpans(HorizontalAlignment alignment)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ColumnWidths[1] = 40;
        var address = new CellAddress(sheet.Id, 1, 1);
        var cell = Cell.FromValue(new TextValue("abc שלום 123"));
        cell.StyleId = workbook.RegisterStyle(new CellStyle { FontSize = 12, HorizontalAlignment = alignment });
        sheet.SetCell(address, cell);
        var pages = PagePaginationPlanner.Paginate(new GridRange(address, address), sheet.ScaleToFit,
            sheet.PrintTitleRows, sheet.PrintTitleColumns, sheet.PaperSize, sheet.PageOrientation,
            sheet.PageMargins, sheet.RowPageBreaks, sheet.ColumnPageBreaks);
        var layout = PageContentRenderModelBuilder.Build(workbook, sheet, pages, 0, new BidiMeasurer(),
            new DateTime(2026, 1, 1))!;
        var spans = layout.Cells.Single(c => c.Row == 1 && c.Column == 1).RichTextLayout!.Spans;
        if (alignment == HorizontalAlignment.Justify)
        {
            // A final justified line is unexpanded but still follows visual order.
            Assert.True(spans.Single(s => s.Text == "123").X < spans.Single(s => s.Text == "שלום ").X);
        }
        else
        {
            Assert.True(spans.Single(s => s.Text == "123").X < spans.Single(s => s.Text == "שלום").X);
        }
        Assert.Equal("abc שלום 123", string.Concat(spans.Select(s => s.Text)));
        Assert.All(spans, span => Assert.True(span.DirectionResolved));
        var instructions = PrintPreviewInstructionBuilder.Build(layout).Instructions;
        Assert.Contains(instructions, i => i.TextSource is { Offset: 9 } && i.Text == "123");
    }

    private sealed class BidiMeasurer : FreeX.App.Presentation.Text.IBidirectionalTextMeasurer
    {
        public IReadOnlyList<FreeX.App.Presentation.Text.TextBidiRun>? GetBidiRuns(string text, bool rightToLeft) =>
            text == "abc שלום 123" ? [new(0, 4, false), new(9, 3, false), new(4, 5, true)] : null;
        public FreeX.App.Presentation.Text.TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic)
            => new((text?.Length ?? 0) * fontSize / 2, fontSize * 1.2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RightToLeftRichRunsKeepLogicalOffsetsAndPositionVisualOrder(bool rtlOnly)
    {
        var workbook = new Workbook();
        var style = new CellStyle { FontSize = 12 };
        var first = "שלום ";
        var second = rtlOnly ? "עולם" : "world";
        var text = first + second;
        var runs = CellRichRunLayoutPlanner.Resolve(
            [new(first, true, null, null, null, "Arial", 12, null),
             new(second, null, true, null, null, "Arial", 12, null)], style, workbook.Theme, workbook.IndexedColors);
        var layout = new PrintedCellTextLayout([new(text, 2, 40, 100)], [], 12, null);
        var plan = PrintedRichCellTextPlanner.Plan(text, runs, layout, style, true, null,
            new FakeTextMeasurer(), new LayoutRect(0, 0, 200, 80), 1, 0)!;
        Assert.Equal(2, plan.Spans.Count);
        Assert.Equal(0, plan.Spans[0].SourceOffset);
        Assert.Equal(first.Length, plan.Spans[1].SourceOffset);
        Assert.Equal(rtlOnly, plan.Spans[0].RightToLeft);
        Assert.Equal(rtlOnly, plan.Spans[1].RightToLeft);
        Assert.Equal(rtlOnly, plan.Spans[0].X > plan.Spans[1].X);
    }

    [Theory]
    [InlineData(CellTextRunVertAlign.Superscript, -0.33)]
    [InlineData(CellTextRunVertAlign.Subscript, 0.14)]
    public void ScriptOffsetUsesEachRunsOriginalFontSize(CellTextRunVertAlign alignment, double shift)
    {
        var workbook = new Workbook();
        var style = new CellStyle { FontSize = 12 };
        var runs = CellRichRunLayoutPlanner.Resolve(
        [
            new("base", null, null, null, null, "Arial", 12, null),
            new("script", null, null, null, null, "Arial", 24, null, alignment)
        ], style, workbook.Theme, workbook.IndexedColors);
        var layout = new PrintedCellTextLayout([new("basescript", 2, 40, 100)], [], 12, null);
        var plan = PrintedRichCellTextPlanner.Plan("basescript", runs, layout, style, false, null,
            new FakeTextMeasurer(), new LayoutRect(0, 0, 200, 80), 1, 0)!;
        Assert.Equal(24 * shift, plan.Spans[1].Baseline - plan.Spans[0].Baseline, 5);
    }

    [Fact]
    public void RichRunsInheritCellScriptWithoutDoubleScalingExplicitScripts()
    {
        var workbook = new Workbook();
        var style = new CellStyle { FontSize = 12, Superscript = true };
        var runs = CellRichRunLayoutPlanner.Resolve(
        [
            new("A", null, null, null, null, "Arial", 12, null),
            new("B", null, null, null, null, "Arial", 24, null, CellTextRunVertAlign.Subscript)
        ], style, workbook.Theme, workbook.IndexedColors);
        var layout = new PrintedCellTextLayout([new("AB", 2, 40, 100)], [], 12, null);
        var plan = PrintedRichCellTextPlanner.Plan("AB", runs, layout, style, false, null,
            new FakeTextMeasurer(), new LayoutRect(0, 0, 200, 80), 1, 0)!;
        Assert.Equal(12 * 0.583, plan.Spans[0].Font.FontSize, 5);
        Assert.Equal(40 - 12 * 0.33, plan.Spans[0].Baseline, 5);
        Assert.Equal(24 * 0.67, plan.Spans[1].Font.FontSize, 5);
        Assert.Equal(40 + 24 * 0.14, plan.Spans[1].Baseline, 5);
    }

    [Fact]
    public void ShrinkToFitMeasuresRichRunsAndPreservesTheirRelativeSizes()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        var style = new CellStyle { FontSize = 12, ShrinkToFit = true, HorizontalAlignment = HorizontalAlignment.Right };
        var cell = Cell.FromValue(new TextValue("Large small"));
        cell.StyleId = workbook.RegisterStyle(style);
        sheet.SetCell(address, cell);
        sheet.RichTextRuns[address] =
        [
            new("Large ", true, null, null, null, "Arial", 36, null),
            new("small", null, true, null, null, "Arial", 18, null)
        ];
        var pages = PagePaginationPlanner.Paginate(new GridRange(address, address), sheet.ScaleToFit,
            sheet.PrintTitleRows, sheet.PrintTitleColumns, sheet.PaperSize, sheet.PageOrientation,
            sheet.PageMargins, sheet.RowPageBreaks, sheet.ColumnPageBreaks);
        var layout = PageContentRenderModelBuilder.Build(workbook, sheet, pages, 0, new FakeTextMeasurer(),
            new DateTime(2026, 1, 1))!;
        var block = layout.Cells.Single(c => c.Row == 1 && c.Column == 1);
        var spans = block.RichTextLayout!.Spans;
        Assert.Equal(2, spans.Count);
        Assert.True(spans[0].Font.FontSize < 36 * (96.0 / 72.0));
        Assert.Equal(spans[0].Font.FontSize / 2, spans[1].Font.FontSize, 5);
        Assert.True(spans.Sum(s => s.Width) <= block.Bounds.Width);
        Assert.True(spans[0].Font.Bold && spans[1].Font.Italic);
        Assert.Equal(block.Bounds, block.RichTextLayout.Clip);
    }

    [Fact]
    public void ShrinkToFitUsesTheWidestRichTextLine()
    {
        var workbook = new Workbook();
        var style = new CellStyle { FontSize = 12, ShrinkToFit = true };
        var runs = CellRichRunLayoutPlanner.Resolve(
        [
            new("small\r", null, null, null, null, "Arial", 12, null),
            new("\nLong ", true, null, null, null, "Arial", 30, null),
            new("line", null, true, null, null, "Arial", 30, null)
        ], style, workbook.Theme, workbook.IndexedColors);
        var layout = new PrintedCellTextLayout([new("small Long line", 2, 14, 50)], [], 12, null);
        var plan = PrintedRichCellTextPlanner.Plan("small\r\nLong line", runs, layout, style, false, null,
            new FakeTextMeasurer(), new LayoutRect(0, 0, 80, 100), 1, 0)!;
        var large = plan.Spans.Single(s => s.Text == "Long ");
        var small = plan.Spans.Single(s => s.Text == "small");
        Assert.True(large.Font.FontSize < 30);
        Assert.Equal(large.Font.FontSize * 12 / 30, small.Font.FontSize, 5);
        Assert.True(large.Baseline > small.Baseline);
    }

    [Fact]
    public void PreviewUsesWorkbookColorsAndRunFormatting()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(address, new TextValue("Hello world"));
        sheet.RichTextRuns[address] =
        [
            new("Hello ", true, null, true, null, "Arial", 18, CellRunColor.FromTheme(4), DoubleUnderline: true),
            new("world", null, true, null, true, "Arial", 12, CellRunColor.FromIndexed(11))
        ];
        workbook.Theme = workbook.Theme.WithColor(WorkbookThemeColorSlot.Accent1, new CellColor(12, 34, 56));
        workbook.IndexedColors.SetColor(4, new CellColor(78, 90, 123));
        var range = new GridRange(address, address);
        var pages = PagePaginationPlanner.Paginate(range, sheet.ScaleToFit, sheet.PrintTitleRows,
            sheet.PrintTitleColumns, sheet.PaperSize, sheet.PageOrientation, sheet.PageMargins,
            sheet.RowPageBreaks, sheet.ColumnPageBreaks);
        var layout = PageContentRenderModelBuilder.Build(workbook, sheet, pages, 0, new FakeTextMeasurer(),
            new DateTime(2026, 1, 1))!;
        var block = layout.Cells.Single(c => c.Row == 1 && c.Column == 1);
        var spans = block.RichTextLayout!.Spans;
        Assert.Equal(2, spans.Count);
        Assert.Equal(new PresentationRgb(12, 34, 56), spans[0].Font.Color);
        Assert.Equal(new PresentationRgb(78, 90, 123), spans[1].Font.Color);
        Assert.True(spans[0].Font.Bold && spans[0].Underline && spans[0].DoubleUnderline);
        Assert.True(spans[1].Font.Italic && spans[1].Strikethrough);
        Assert.True(spans[0].Font.FontSize > spans[1].Font.FontSize);
        var instructions = PrintPreviewInstructionBuilder.Build(layout).Instructions;
        Assert.Contains(instructions, i => i.Text == "Hello " && i.Font.Color == spans[0].Font.Color);
        Assert.Contains(instructions, i => i.Text == "world" && i.Font.Color == spans[1].Font.Color);
        Assert.Equal(2, instructions.Count(i => i.Kind == PrintPreviewPaintKind.Line &&
            Math.Abs(i.X1 - spans[0].X) < 0.001 && i.Y1 > spans[0].Baseline &&
            i.Y1 < spans[0].Baseline + spans[0].Font.FontSize));
    }

    [Fact]
    public void WrapMeasuresActualRunSizesAndPreservesHardBreaks()
    {
        const string text = "small BIG WORDS\n\nend";
        var style = new CellStyle { FontSize = 12, WrapText = true };
        var workbook = new Workbook();
        var runs = CellRichRunLayoutPlanner.Resolve(
        [
            new("small ", null, null, null, null, null, 12, null),
            new("BIG WORDS\n\n", true, null, null, null, null, 24, null),
            new("end", null, null, null, null, null, 12, null)
        ], style, workbook.Theme, workbook.IndexedColors);
        var baseLayout = new PrintedCellTextLayout(
            [new PrintedCellTextLine(text, 0, 12, 100)], [], 12, null);
        var plan = PrintedRichCellTextPlanner.Plan(text, runs, baseLayout, style, false, null,
            new FakeTextMeasurer(), new LayoutRect(0, 0, 90, 200), 1, 0)!;
        Assert.True(plan.Spans.Select(s => s.Baseline).Distinct().Count() >= 3);
        var end = plan.Spans.Single(s => s.Text == "end");
        var words = plan.Spans.Single(s => s.Text == "WORDS");
        Assert.True(end.Baseline - words.Baseline > 24 * PrintedCellTextLayoutPlanner.LineHeightRatio);
        Assert.Equal(new LayoutRect(0, 0, 90, 200), plan.Clip);
    }

    [Fact]
    public void ConditionalFontOverridesApplyToEveryRun()
    {
        var workbook = new Workbook();
        var style = new CellStyle { FontSize = 12 };
        var runs = CellRichRunLayoutPlanner.Resolve(
        [
            new("A", true, false, null, null, null, null, null),
            new("B", false, false, null, null, null, null, null)
        ], style, workbook.Theme, workbook.IndexedColors);
        var layout = new PrintedCellTextLayout([new("AB", 2, 14, 14)], [], 12, null);
        var conditional = default(ConditionalFormatStylePlan) with
        {
            BoldOverride = false,
            ItalicOverride = true,
            Underline = true
        };
        var plan = PrintedRichCellTextPlanner.Plan("AB", runs, layout, style, false, null,
            new FakeTextMeasurer(), new LayoutRect(0, 0, 80, 20), 1, 0, conditional)!;
        Assert.All(plan.Spans, span =>
        {
            Assert.False(span.Font.Bold);
            Assert.True(span.Font.Italic);
            Assert.True(span.Underline);
        });
    }

    [Theory]
    [InlineData(45, -45)]
    [InlineData(-90, 90)]
    public void RotatedCellsUseSharedOrientationAndPreviewTransform(int rotation, double angle)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        var cell = Cell.FromValue(new TextValue("Rotate"));
        cell.StyleId = workbook.RegisterStyle(new CellStyle { TextRotation = rotation, Underline = true });
        sheet.SetCell(address, cell);
        var pages = PagePaginationPlanner.Paginate(new GridRange(address, address), sheet.ScaleToFit,
            sheet.PrintTitleRows, sheet.PrintTitleColumns, sheet.PaperSize, sheet.PageOrientation,
            sheet.PageMargins, sheet.RowPageBreaks, sheet.ColumnPageBreaks);
        var layout = PageContentRenderModelBuilder.Build(workbook, sheet, pages, 0, new FakeTextMeasurer(),
            new DateTime(2026, 1, 1))!;
        var block = layout.Cells.Single(c => c.Row == 1 && c.Column == 1);
        Assert.Equal(angle, block.TextLayout!.Rotation!.Degrees);
        Assert.Equal(block.Bounds, block.TextLayout.Clip);
        var instructions = PrintPreviewInstructionBuilder.Build(layout).Instructions;
        var text = Assert.Single(instructions, i => i.Text == "Rotate");
        Assert.Equal(angle, text.RotationDegrees);
        Assert.Contains(instructions, i => i.Kind == PrintPreviewPaintKind.Line && i.Clip == block.Bounds);
    }

    [Fact]
    public void StackedRichText_PreservesGraphemesAcrossRuns()
    {
        var workbook = new Workbook();
        var style = new CellStyle { TextRotation = 255, FontSize = 12 };
        const string text = "Ae\u0301B";
        var bounds = new LayoutRect(0, 0, 80, 120);
        var measurer = new FakeTextMeasurer();
        var layout = PrintedCellTextLayoutPlanner.Plan(text, style, new TextValue(text), null, workbook,
            new PrintedCellTextFont("Arial", 12, false, false, false, false, false),
            bounds, 1, 1, 0, false, false, (_, edge) => edge, measurer)!;
        var runs = CellRichRunLayoutPlanner.Resolve(
            [new("Ae", true, null, null, null, "Arial", 12, null),
             new("\u0301B", null, true, null, null, "Arial", 12, null)], style);
        var rich = PrintedRichCellTextPlanner.Plan(text, runs, layout, style, false, null, measurer, bounds, 1, 0)!;
        Assert.Equal("A\ne\u0301\nB", rich.SourceText);
        Assert.Equal(3, rich.Spans.Select(span => span.Baseline).Distinct().Count());
        Assert.Contains(rich.Spans, span => span.Font.Bold);
        Assert.Contains(rich.Spans, span => span.Font.Italic);
    }

    [Fact]
    public void StackedTextKeepsUnicodeGraphemesTogether()
    {
        Assert.Equal("A\n👩‍💻\né", FreeX.Core.Calc.CellTextOrientationLayoutPlanner.PrepareDisplayText("A👩‍💻é", 255));
    }

    [Fact]
    public void RotatedRichTextAlignsUsingRunDimensions()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        var cell = Cell.FromValue(new TextValue("Small Large"));
        cell.StyleId = workbook.RegisterStyle(new CellStyle
        {
            FontSize = 12, TextRotation = 45, HorizontalAlignment = HorizontalAlignment.Center
        });
        sheet.SetCell(address, cell);
        sheet.RichTextRuns[address] =
        [
            new("Small ", null, null, null, null, null, 12, null),
            new("Large", true, null, null, null, null, 24, null)
        ];
        var pages = PagePaginationPlanner.Paginate(new GridRange(address, address), sheet.ScaleToFit,
            sheet.PrintTitleRows, sheet.PrintTitleColumns, sheet.PaperSize, sheet.PageOrientation,
            sheet.PageMargins, sheet.RowPageBreaks, sheet.ColumnPageBreaks);
        var layout = PageContentRenderModelBuilder.Build(workbook, sheet, pages, 0, new FakeTextMeasurer(),
            new DateTime(2026, 1, 1))!;
        var block = layout.Cells.Single(c => c.Row == 1 && c.Column == 1);
        var rich = block.RichTextLayout!;
        Assert.Equal(-45, rich.Rotation!.Degrees);
        Assert.True(rich.Spans[1].Font.FontSize > rich.Spans[0].Font.FontSize);
        Assert.NotEqual(block.TextLayout!.Rotation!.Origin, rich.Rotation.Origin);
        Assert.All(PrintPreviewInstructionBuilder.Build(layout).Instructions.Where(i => i.Text is "Small " or "Large"),
            i => Assert.Equal(-45, i.RotationDegrees));
    }
}
