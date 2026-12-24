using FluentAssertions;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Services;
using FreeX.Core.Model;
using Free.Shared.Pdf;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Cell text in the page-setup PDF export (the macOS/Linux Save-As-PDF path) printed the way Excel
/// prints it: wrapping, number-format colors, strikethrough/underline, '#' for numbers that don't
/// fit, text spilling only into empty neighbors, merged areas laid out as one cell, and drawing
/// objects widening the default print range.
/// </summary>
public sealed class PdfCellTextExcelParityTests
{
    private static IReadOnlyList<PdfDrawOp> BuildOps(Workbook workbook)
    {
        var intent = new WorkbookExportPrintIntent(
            WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0);
        var exportPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook, intent);
        exportPlan.IsReady.Should().BeTrue(exportPlan.StatusText);
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(exportPlan);
        pdfPlan.IsReady.Should().BeTrue(pdfPlan.StatusText);
        return WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan).Pages[0].Ops;
    }

    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> ops)
    {
        foreach (var op in ops)
        {
            yield return op;
            if (op is PdfClipGroup clip)
                foreach (var child in Flatten(clip.Ops))
                    yield return child;
        }
    }

    private static void Set(Workbook workbook, Sheet sheet, uint row, uint col, ScalarValue value, CellStyle? style = null)
    {
        var cell = Cell.FromValue(value);
        if (style is not null)
            cell.StyleId = workbook.RegisterStyle(style);
        sheet.SetCell(new CellAddress(sheet.Id, row, col), cell);
    }

    [Fact]
    public void DynamicArraySpillMemberIsPaintedWithItsNumberFormat()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var anchor = new CellAddress(sheet.Id, 1, 1);
        sheet.SetFormula(anchor, "SEQUENCE(1,2)");
        sheet.SetSpillRange(anchor, new RangeValue(new ScalarValue[,] { { new NumberValue(1), new NumberValue(2) } }, 1, 1));
        sheet.SetStyleOnly(1, 2, workbook.RegisterStyle(new CellStyle { NumberFormat = "0.00" }));

        Flatten(BuildOps(workbook)).OfType<PdfText>().Should().ContainSingle(t => t.Text == "2.00");
    }

    [Fact]
    public void DistributedText_PrintsAcrossTheCell()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ColumnWidths[1] = 18;
        Set(workbook, sheet, 1, 1, new TextValue("A B C"),
            new CellStyle { HorizontalAlignment = HorizontalAlignment.Distributed });

        var texts = Flatten(BuildOps(workbook)).OfType<PdfText>().ToArray();
        texts.Select(t => t.Text).Should().Equal("A ", "B ", "C");
        texts.Select(t => t.Y).Distinct().Should().ContainSingle();
        texts.Select(t => t.X).Should().BeInAscendingOrder();
        (texts[2].X - texts[1].X).Should().BeGreaterThan(10);
    }

    [Fact]
    public void JustifiedText_PrintsExpandedSoftWrappedLines()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.RowHeights[1] = 120;
        sheet.ColumnWidths[1] = 18;
        Set(workbook, sheet, 1, 1, new TextValue("one two three four five six seven eight nine ten"),
            new CellStyle { HorizontalAlignment = HorizontalAlignment.Justify, FontSize = 12 });

        var rows = Flatten(BuildOps(workbook)).OfType<PdfText>().GroupBy(t => t.Y).ToArray();
        rows.Length.Should().BeGreaterThan(1);
        rows[0].Count().Should().BeGreaterThan(1, string.Join(" | ", rows.Select(row => string.Join("/", row.Select(t => t.Text)))));
        rows[0].Select(t => t.X).Should().BeInAscendingOrder();
        rows[^1].Count().Should().Be(1);
    }

    [Fact]
    public void RichWrappedText_IsClippedToItsCell()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        Set(workbook, sheet, 1, 1, new TextValue("Small Large words"),
            new CellStyle { WrapText = true, FontSize = 12 });
        sheet.RichTextRuns[new CellAddress(sheet.Id, 1, 1)] =
        [
            new("Small ", null, null, null, null, null, 12, null),
            new("Large words", true, null, null, null, null, 24, null)
        ];
        var clip = BuildOps(workbook).OfType<PdfClipGroup>()
            .Single(c => c.Ops.OfType<PdfText>().Any());
        clip.Width.Should().BeGreaterThan(0);
        clip.Height.Should().BeGreaterThan(0);
        clip.Ops.OfType<PdfText>().Select(t => t.Y).Distinct().Count().Should().BeGreaterThan(1);
        clip.Ops.OfType<PdfText>().Should().Contain(t => t.FontSize == 24);
    }

    [Theory]
    [InlineData(45, -45)]
    [InlineData(-90, 90)]
    public void RotatedText_PrintsInsideClippedRotationGroup(int rotation, double angle)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        Set(workbook, sheet, 1, 1, new TextValue("Rotate"), new CellStyle { TextRotation = rotation });
        var clip = BuildOps(workbook).OfType<PdfClipGroup>().Single(c => c.Ops.OfType<PdfRotationGroup>().Any());
        var group = clip.Ops.OfType<PdfRotationGroup>().Single();
        group.RotationDegrees.Should().Be(angle);
        group.Ops.OfType<PdfText>().Single().Text.Should().Be("Rotate");
    }

    [Fact]
    public void RichText_ShrinkToFitPreservesRunSizeRatiosInPdf()
    {
        var workbook = new Workbook("Rich shrink");
        var sheet = workbook.AddSheet("Sheet1");
        Set(workbook, sheet, 1, 1, new TextValue("Large small"),
            new CellStyle { FontSize = 12, ShrinkToFit = true });
        sheet.RichTextRuns[new CellAddress(sheet.Id, 1, 1)] =
        [
            new("Large ", true, null, null, null, "Arial", 36, null),
            new("small", null, true, null, null, "Arial", 18, null)
        ];

        var texts = Flatten(BuildOps(workbook)).OfType<PdfText>().ToList();
        texts.Should().HaveCount(2);
        texts[0].FontSize.Should().BeLessThan(36);
        texts[1].FontSize.Should().BeApproximately(texts[0].FontSize / 2, 0.001);
        texts[1].X.Should().BeGreaterThan(texts[0].X);
    }

    [Fact]
    public void RichText_PrintsRunFontsColorsAndDecorations()
    {
        var workbook = new Workbook("Rich");
        var sheet = workbook.AddSheet("Sheet1");
        Set(workbook, sheet, 1, 1, new TextValue("Hello world"), new CellStyle { FontSize = 12 });
        sheet.RichTextRuns[new CellAddress(sheet.Id, 1, 1)] =
        [
            new("Hello ", true, null, true, null, "Arial", 18, CellRunColor.FromRgb(new CellColor(255, 0, 0)), DoubleUnderline: true),
            new("world", null, true, null, true, "Arial", 12, CellRunColor.FromRgb(new CellColor(0, 0, 255)))
        ];

        var ops = Flatten(BuildOps(workbook)).ToList();
        var texts = ops.OfType<PdfText>().ToList();
        texts.Should().HaveCount(2);
        texts[0].Text.Should().Be("Hello ");
        texts[0].FontSize.Should().Be(18);
        texts[0].Color.Should().Be(new PdfColor(255, 0, 0));
        texts[0].Face.Should().Be(PdfFontFace.Bold);
        texts[1].Color.Should().Be(new PdfColor(0, 0, 255));
        texts[1].Face.Should().Be(PdfFontFace.Italic);
        texts[1].X.Should().BeGreaterThan(texts[0].X);
        ops.OfType<PdfLine>().Should().HaveCountGreaterThanOrEqualTo(3);
    }

    [Fact]
    public void WrapText_BreaksIntoSeveralLinesInsideTheCell()
    {
        var workbook = new Workbook("Wrap");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.RowHeights[1] = 120;
        Set(workbook, sheet, 1, 1, new TextValue("We are going to make this some very long text that has to wrap"),
            new CellStyle { WrapText = true });

        var texts = Flatten(BuildOps(workbook)).OfType<PdfText>().ToList();

        texts.Count.Should().BeGreaterThan(2);
        string.Join(" ", texts.Select(t => t.Text)).Should().Be("We are going to make this some very long text that has to wrap");
        texts.Select(t => t.Y).Should().BeInDescendingOrder("each wrapped line sits below the previous one");
        texts.Select(t => t.X).Distinct().Should().HaveCount(1, "left-aligned lines share the cell's left inset");
    }

    [Fact]
    public void NumberFormatColorSection_PrintsInThatColor()
    {
        var workbook = new Workbook("Red");
        var sheet = workbook.AddSheet("Sheet1");
        Set(workbook, sheet, 1, 1, new NumberValue(-5), new CellStyle { NumberFormat = "0.00;[Red]-0.00" });

        var text = Flatten(BuildOps(workbook)).OfType<PdfText>().Single();

        text.Text.Should().Be("-5.00");
        text.Color.R.Should().Be(255);
        text.Color.G.Should().Be(0);
        text.Color.B.Should().Be(0);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ConditionalFontDecorations_AppearOrClearInPdf(bool rich, bool enabled)
    {
        var workbook = new Workbook("Decorations");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        Set(workbook, sheet, 1, 1, new TextValue("sample"), new CellStyle
        {
            Underline = !enabled, DoubleUnderline = !enabled, Strikethrough = !enabled
        });
        if (rich)
            sheet.RichTextRuns[address] = [new("sample", null, null, !enabled, !enabled, null, null, null, DoubleUnderline: !enabled)];
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            RuleType = CfRuleType.NoBlanks, AppliesTo = new GridRange(address, address),
            FormatIfTrue = new CellStyle { DxfUnderline = enabled, DxfStrikethrough = enabled }
        });

        Flatten(BuildOps(workbook)).OfType<PdfLine>().Should().HaveCount(enabled ? 2 : 0);
    }

    [Fact]
    public void Strikethrough_AndUnderline_DrawLinesAcrossTheText()
    {
        var workbook = new Workbook("Decorations");
        var sheet = workbook.AddSheet("Sheet1");
        Set(workbook, sheet, 1, 1, new TextValue("struck"), new CellStyle { Strikethrough = true });
        Set(workbook, sheet, 3, 1, new TextValue("under"), new CellStyle { Underline = true });

        var ops = Flatten(BuildOps(workbook)).ToList();
        var struck = ops.OfType<PdfText>().Single(t => t.Text == "struck");
        var under = ops.OfType<PdfText>().Single(t => t.Text == "under");
        var lines = ops.OfType<PdfLine>().Where(l => l.Y1 == l.Y2).ToList();

        lines.Should().Contain(l => l.X1 == struck.X && l.Y1 > struck.Y, "strikethrough sits above the baseline");
        lines.Should().Contain(l => l.X1 == under.X && l.Y1 < under.Y, "underline sits below the baseline");
    }

    [Fact]
    public void NumberWiderThanItsColumn_PrintsHashes()
    {
        var workbook = new Workbook("Hashes");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ColumnWidths[1] = 3;
        Set(workbook, sheet, 1, 1, new NumberValue(123456.75), new CellStyle { NumberFormat = "#,##0.00" });

        var text = Flatten(BuildOps(workbook)).OfType<PdfText>().Single();

        text.Text.Should().MatchRegex("^#+$");
    }

    [Fact]
    public void LongText_SpillsIntoEmptyNeighbors_AndIsClippedAtTheNextFilledCell()
    {
        var workbook = new Workbook("Spill");
        var sheet = workbook.AddSheet("Sheet1");
        const string longText = "A long label that needs several columns of room";
        Set(workbook, sheet, 1, 1, new TextValue(longText));
        Set(workbook, sheet, 1, 4, new TextValue("stop"));
        Set(workbook, sheet, 2, 1, new TextValue(longText));
        Set(workbook, sheet, 2, 2, new TextValue("x"));

        var clips = BuildOps(workbook).OfType<PdfClipGroup>()
            .Where(c => c.Ops.OfType<PdfText>().Any(t => t.Text == longText))
            .OrderByDescending(c => c.Y)
            .ToList();

        clips.Should().HaveCount(2);
        var spilled = clips[0];
        var blocked = clips[1];
        blocked.X.Should().Be(spilled.X);
        spilled.Width.Should().BeApproximately(blocked.Width * 3, 0.01,
            "row 1 spills across the empty B and C and stops at D; row 2 is stopped by B");
    }

    [Fact]
    public void MergeClippedByPrintArea_PrintsOriginalAnchorOnce()
    {
        var workbook = new Workbook("Clipped merge");
        var sheet = workbook.AddSheet("Sheet1");
        var anchor = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(anchor, new TextValue("Merged heading"));
        sheet.AddMergedRegion(new GridRange(anchor, new CellAddress(sheet.Id, 3, 3)));
        sheet.PrintArea = new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 3, 3));

        Flatten(BuildOps(workbook)).OfType<PdfText>()
            .Count(t => t.Text == "Merged heading").Should().Be(1);
    }

    [Fact]
    public void MergedArea_CentersTextAcrossTheWholeArea_AndHidesInnerBorders()
    {
        var workbook = new Workbook("Merge");
        var sheet = workbook.AddSheet("Sheet1");
        var red = new CellColor(200, 0, 0);
        var boxed = new CellStyle
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            BorderTop = new CellBorder(BorderStyle.Thin, red),
            BorderBottom = new CellBorder(BorderStyle.Thin, red),
            BorderLeft = new CellBorder(BorderStyle.Thin, red),
            BorderRight = new CellBorder(BorderStyle.Thin, red),
        };
        Set(workbook, sheet, 1, 1, new TextValue("Title"), boxed);
        Set(workbook, sheet, 1, 2, BlankValue.Instance, boxed);
        sheet.AddMergedRegion(new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 2)));

        var ops = Flatten(BuildOps(workbook)).ToList();
        var verticalBorders = ops.OfType<PdfLine>().Where(l => l.Color.R == 200 && l.X1 == l.X2).ToList();
        var edges = verticalBorders.Select(l => l.X1).Distinct().OrderBy(v => v).ToList();

        edges.Should().HaveCount(2, "only the merged area's outer left/right edges print");
        var left = edges[0];
        var right = edges[1];
        var text = ops.OfType<PdfText>().Single();
        text.X.Should().BeGreaterThan(left + ((right - left) / 4), "the text is centered across both merged columns");
        text.X.Should().BeLessThan(left + ((right - left) / 2));
    }

    [Theory]
    [InlineData(BorderStyle.Dashed, 2, 0.5)]
    [InlineData(BorderStyle.Dotted, 2, 0.5)]
    [InlineData(BorderStyle.DashDot, 4, 0.5)]
    [InlineData(BorderStyle.DashDotDot, 6, 0.5)]
    [InlineData(BorderStyle.MediumDashed, 2, 1.5)]
    [InlineData(BorderStyle.MediumDashDot, 4, 1.5)]
    [InlineData(BorderStyle.MediumDashDotDot, 6, 1.5)]
    [InlineData(BorderStyle.SlantDashDot, 4, 1.5)]
    public void PdfBorders_PreserveDashPatterns(BorderStyle style, int segments, double width)
    {
        var workbook = new Workbook("Dashes");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintGridlines = false;
        Set(workbook, sheet, 1, 1, new TextValue("Border"), new CellStyle
        {
            BorderTop = new CellBorder(style, new CellColor(220, 20, 20))
        });
        var path = BuildOps(workbook).OfType<PdfPath>().Single(p => p.StrokeColor is { R: 220, G: 20, B: 20 });
        path.StrokeWidth.Should().Be(width);
        path.StrokeDash.Should().NotBeNull();
        path.StrokeDash!.Segments.Should().HaveCount(segments);
        path.StrokeDash.Segments.Should().OnlyContain(length => length > 0);
        path.Contours.Should().ContainSingle();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DiagonalBorders_SpanFullCellOrMergeAndPaintAboveFill(bool merge)
    {
        var workbook = new Workbook("Diagonal");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintGridlines = false;
        var style = new CellStyle
        {
            FillColor = new CellColor(230, 230, 230),
            BorderDiagonalDown = new CellBorder(BorderStyle.Thin, new CellColor(220, 20, 20)),
            BorderDiagonalUp = new CellBorder(BorderStyle.Thin, new CellColor(20, 40, 220))
        };
        Set(workbook, sheet, 1, 1, new TextValue("Diagonal"), style);
        if (merge)
            sheet.AddMergedRegion(new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 2)));

        var ops = BuildOps(workbook).ToList();
        var down = ops.OfType<PdfLine>().Single(l => l.Color.R == 220 && l.Color.G == 20);
        var up = ops.OfType<PdfLine>().Single(l => l.Color.R == 20 && l.Color.B == 220);
        down.X1.Should().BeLessThan(down.X2);
        down.Y1.Should().BeGreaterThan(down.Y2);
        up.X1.Should().BeLessThan(up.X2);
        up.Y1.Should().BeLessThan(up.Y2);
        var fillIndex = ops.FindIndex(op => op is PdfFillRect rect && rect.Color.R == 230);
        fillIndex.Should().BeGreaterThanOrEqualTo(0);
        ops.IndexOf(down).Should().BeGreaterThan(fillIndex);
        ops.IndexOf(up).Should().BeGreaterThan(fillIndex);
        if (merge)
        {
            var single = new Workbook("Single");
            var singleSheet = single.AddSheet("Sheet1");
            Set(single, singleSheet, 1, 1, new TextValue("Diagonal"), style);
            var singleDown = BuildOps(single).OfType<PdfLine>().Single(l => l.Color.R == 220 && l.Color.G == 20);
            (down.X2 - down.X1).Should().BeGreaterThan(singleDown.X2 - singleDown.X1);
            Math.Abs(down.Y2 - down.Y1).Should().BeGreaterThan(Math.Abs(singleDown.Y2 - singleDown.Y1));
        }
    }

    [Fact]
    public void Gridlines_SkipMergedAreasAndSpilledText_AndPrintUnderTheText()
    {
        var workbook = new Workbook("Grid");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintGridlines = true;
        const string longText = "A long label that needs several columns of room";
        Set(workbook, sheet, 1, 1, new TextValue(longText));
        Set(workbook, sheet, 1, 4, new TextValue("stop"));
        Set(workbook, sheet, 2, 1, new TextValue("Merged"));
        sheet.AddMergedRegion(new GridRange(new CellAddress(sheet.Id, 2, 1), new CellAddress(sheet.Id, 2, 2)));
        Set(workbook, sheet, 3, 1, new TextValue("short"));

        var ops = BuildOps(workbook).ToList();
        var flat = Flatten(ops).ToList();
        var label = flat.OfType<PdfText>().Single(t => t.Text == longText);
        var merged = flat.OfType<PdfText>().Single(t => t.Text == "Merged");
        var shortText = flat.OfType<PdfText>().Single(t => t.Text == "short");
        var gridlines = ops.OfType<PdfLine>().Where(l => l.X1 == l.X2 && Math.Abs(l.LineWidth - 0.4) < 0.001).ToList();
        var columnB = gridlines.Select(l => l.X1).Where(x => x > label.X).Min();
        bool CrossesBaseline(PdfText text) => gridlines.Any(l =>
            l.X1 == columnB && Math.Min(l.Y1, l.Y2) < text.Y && Math.Max(l.Y1, l.Y2) > text.Y);

        CrossesBaseline(label).Should().BeFalse("the spilled label covers the A|B gridline");
        CrossesBaseline(merged).Should().BeFalse("no gridline is printed inside a merged area");
        CrossesBaseline(shortText).Should().BeTrue("a cell whose text fits keeps its gridline");
        ops.FindIndex(op => op is PdfLine line && line.LineWidth == 0.4)
            .Should().BeLessThan(ops.FindIndex(op => op is PdfText or PdfClipGroup), "text prints over the gridlines");
    }

    [Fact]
    public void ShapeOnlySheet_ExtendsTheDefaultPrintRangeToTheShape()
    {
        var workbook = new Workbook("Shape");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 2, 2),
            AnchorOffsetX = 10,
            AnchorOffsetY = 5,
            Width = 200,
            Height = 100,
        });

        var range = PrintedObjectExtentPlanner.ExtendUsedRange(sheet, sheet.GetUsedRange());

        range.Should().NotBeNull();
        range!.Value.Start.Row.Should().Be(2u);
        range.Value.Start.Col.Should().Be(2u);
        range.Value.End.Col.Should().BeGreaterThan(3u);
        range.Value.End.Row.Should().BeGreaterThan(5u);
    }
}
