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
