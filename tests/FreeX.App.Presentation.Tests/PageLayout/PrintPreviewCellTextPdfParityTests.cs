using FluentAssertions;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Tests.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

/// <summary>
/// The macOS/Linux print preview lays out cell text with the same planner as the PDF export
/// (PrintedCellTextLayoutPlanner): wrapping, number-format colors, strikethrough/underline, '#' for
/// numbers that don't fit, spill into empty neighbors only, merged areas as one cell, point sizes
/// converted to page pixels, and black-and-white printing.
/// </summary>
public sealed class PrintPreviewCellTextPdfParityTests
{
    private static readonly FakeTextMeasurer Measurer = new();

    private static IReadOnlyList<PrintPreviewPaintInstruction> Paint(Workbook workbook, Sheet sheet)
    {
        PrintPreviewPaginationContext.TryCreate(workbook, sheet, Measurer, out var context).Should().BeTrue();
        return context.BuildPainting(0)!.Instructions;
    }

    private static List<PrintPreviewPaintInstruction> Texts(IEnumerable<PrintPreviewPaintInstruction> instructions) =>
        instructions.Where(i => i.Kind == PrintPreviewPaintKind.Text && i.Baseline is not null).ToList();

    private static void Set(Workbook workbook, Sheet sheet, uint row, uint col, ScalarValue value, CellStyle? style = null)
    {
        var cell = Cell.FromValue(value);
        if (style is not null)
            cell.StyleId = workbook.RegisterStyle(style);
        sheet.SetCell(new CellAddress(sheet.Id, row, col), cell);
    }

    [Fact]
    public void CellFontSize_IsConvertedFromPointsToPagePixels()
    {
        var workbook = new Workbook("Size");
        var sheet = workbook.AddSheet("Sheet1");
        Set(workbook, sheet, 1, 1, new TextValue("eleven"), new CellStyle { FontSize = 12 });

        var text = Texts(Paint(workbook, sheet)).Single();

        text.Font.FontSize.Should().BeApproximately(16, 0.001, "12 pt is 16 px on the 96-dpi preview page");
    }

    [Theory]
    [InlineData(true, false, -0.33)]
    [InlineData(false, true, 0.14)]
    public void CellScriptsUseReducedSizeAndShiftedBaseline(bool superscript, bool subscript, double shift)
    {
        var workbook = new Workbook("Scripts");
        var sheet = workbook.AddSheet("Sheet1");
        Set(workbook, sheet, 1, 1, new TextValue("base"), new CellStyle { FontSize = 12 });
        Set(workbook, sheet, 2, 1, new TextValue("script"), new CellStyle
        {
            FontSize = 12, Superscript = superscript, Subscript = subscript, Underline = true
        });
        var texts = Texts(Paint(workbook, sheet));
        var normal = texts.Single(t => t.Text == "base");
        var script = texts.Single(t => t.Text == "script");
        Assert.Equal(normal.Font.FontSize * 0.583, script.Font.FontSize, 5);
        var layout = PageLayoutFor(workbook, sheet);
        var normalCell = layout.Cells.Single(c => c.Text == "base");
        var scriptCell = layout.Cells.Single(c => c.Text == "script");
        var relativeNormal = normal.Baseline!.Value - normalCell.Bounds.Top;
        var relativeScript = script.Baseline!.Value - scriptCell.Bounds.Top;
        Assert.Equal(normal.Font.FontSize * shift, relativeScript - relativeNormal, 5);
        Assert.Equal(script.Baseline.Value + script.Font.FontSize * 0.12,
            scriptCell.TextLayout!.Decorations[0].Y, 5);
    }

    [Fact]
    public void WrapText_BreaksIntoSeveralLinesInsideTheCell()
    {
        var workbook = new Workbook("Wrap");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.RowHeights[1] = 160;
        const string value = "We are going to make this some very long text that has to wrap";
        Set(workbook, sheet, 1, 1, new TextValue(value), new CellStyle { WrapText = true });

        var texts = Texts(Paint(workbook, sheet));
        texts.Count.Should().BeGreaterThan(2);
        string.Join(" ", texts.Select(t => t.Text)).Should().Be(value);
        texts.Select(t => t.Baseline!.Value).Should().BeInAscendingOrder("each wrapped line sits below the previous one");
        texts.Select(t => t.Left).Distinct().Should().HaveCount(1, "left-aligned lines share the cell's left inset");
    }

    [Fact]
    public void VerticalAlignment_PlacesTheLineInTheCell()
    {
        var workbook = new Workbook("VAlign");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.RowHeights[1] = 60;
        sheet.RowHeights[2] = 60;
        sheet.RowHeights[3] = 60;
        Set(workbook, sheet, 1, 1, new TextValue("top"), new CellStyle { VerticalAlignment = VerticalAlignment.Top });
        Set(workbook, sheet, 2, 1, new TextValue("mid"), new CellStyle { VerticalAlignment = VerticalAlignment.Center });
        Set(workbook, sheet, 3, 1, new TextValue("bottom"));

        var layout = PageLayoutFor(workbook, sheet);
        double Offset(string text)
        {
            var cell = layout.Cells.Single(c => c.Text == text);
            return cell.TextLayout!.Lines[0].Baseline - cell.Bounds.Top;
        }

        Offset("top").Should().BeLessThan(Offset("mid"));
        Offset("mid").Should().BeLessThan(Offset("bottom"));
    }

    [Fact]
    public void NumberFormatColorSection_PrintsInThatColor()
    {
        var workbook = new Workbook("Red");
        var sheet = workbook.AddSheet("Sheet1");
        Set(workbook, sheet, 1, 1, new NumberValue(-5), new CellStyle { NumberFormat = "0.00;[Red]-0.00" });

        var text = Texts(Paint(workbook, sheet)).Single();

        text.Text.Should().Be("-5.00");
        text.Font.Color.Should().Be(new PresentationRgb(255, 0, 0));
    }

    [Fact]
    public void Strikethrough_AndUnderline_DrawLinesAcrossTheText()
    {
        var workbook = new Workbook("Decorations");
        var sheet = workbook.AddSheet("Sheet1");
        Set(workbook, sheet, 1, 1, new TextValue("struck"), new CellStyle { Strikethrough = true });
        Set(workbook, sheet, 3, 1, new TextValue("under"), new CellStyle { Underline = true });

        var instructions = Paint(workbook, sheet);
        var texts = Texts(instructions);
        var struck = texts.Single(t => t.Text == "struck");
        var under = texts.Single(t => t.Text == "under");
        var lines = instructions.Where(i => i.Kind == PrintPreviewPaintKind.Line && i.Y1 == i.Y2).ToList();

        lines.Should().Contain(l => l.X1 == struck.Left && l.Y1 < struck.Baseline, "strikethrough sits above the baseline");
        lines.Should().Contain(l => l.X1 == under.Left && l.Y1 > under.Baseline, "underline sits below the baseline");
    }

    [Fact]
    public void NumberWiderThanItsColumn_PrintsHashes()
    {
        var workbook = new Workbook("Hashes");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ColumnWidths[1] = 3;
        Set(workbook, sheet, 1, 1, new NumberValue(123456.75), new CellStyle { NumberFormat = "#,##0.00" });

        var text = Texts(Paint(workbook, sheet)).Single();

        text.Text.Should().MatchRegex("^#+$");
    }

    [Fact]
    public void RightAlignedNumber_EndsAtTheCellsRightInset()
    {
        var workbook = new Workbook("Right");
        var sheet = workbook.AddSheet("Sheet1");
        Set(workbook, sheet, 1, 1, new NumberValue(42));

        var cell = PageLayoutFor(workbook, sheet).Cells.Single();
        var line = cell.TextLayout!.Lines.Single();

        (line.X + line.Width).Should().BeApproximately(cell.Bounds.Right - (2 * 96.0 / 72.0), 0.001);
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

        var clips = Texts(Paint(workbook, sheet))
            .Where(t => t.Text == longText)
            .OrderBy(t => t.Baseline)
            .Select(t => t.Clip)
            .ToList();

        clips.Should().HaveCount(2).And.OnlyContain(c => c != null);
        var spilled = clips[0]!.Value;
        var blocked = clips[1]!.Value;
        blocked.Left.Should().Be(spilled.Left);
        spilled.Width.Should().BeApproximately(blocked.Width * 3, 0.01,
            "row 1 spills across the empty B and C and stops at D; row 2 is stopped by B");
    }

    [Fact]
    public void GeneralBooleanAndError_CenterInPrintedCells()
    {
        var workbook = new Workbook("General alignment");
        var sheet = workbook.AddSheet("Sheet1");
        Set(workbook, sheet, 1, 1, new BoolValue(true));
        Set(workbook, sheet, 2, 1, ErrorValue.DivByZero);

        foreach (var cell in PageLayoutFor(workbook, sheet).Cells.Where(c => c.Row is 1 or 2))
        {
            var line = cell.TextLayout!.Lines.Single();
            (line.X + line.Width / 2).Should().BeApproximately(cell.Bounds.Left + cell.Bounds.Width / 2, 0.001);
        }

        PageLayoutFor(workbook, sheet).Cells.Count(c => c.Row is 1 or 2).Should().Be(2);
    }

    [Fact]
    public void MergedArea_CentersTextAcrossTheWholeArea()
    {
        var workbook = new Workbook("Merge");
        var sheet = workbook.AddSheet("Sheet1");
        Set(workbook, sheet, 1, 1, new TextValue("Title"), new CellStyle { HorizontalAlignment = HorizontalAlignment.Center });
        sheet.AddMergedRegion(new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 3)));

        var cell = PageLayoutFor(workbook, sheet).Cells.Single();
        var line = cell.TextLayout!.Lines.Single();

        (line.X + (line.Width / 2)).Should().BeApproximately(cell.Bounds.Left + (cell.Bounds.Width / 2), 0.001);
        cell.TextLayout.Clip.Should().BeNull("centered text fits the merged width");
    }

    [Fact]
    public void BlackAndWhite_DropsFillsAndPrintsBlackText()
    {
        var workbook = new Workbook("BW");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintBlackAndWhite = true;
        Set(workbook, sheet, 1, 1, new TextValue("ink"), new CellStyle
        {
            FillColor = new CellColor(255, 255, 0),
            FontColor = new CellColor(0, 0, 255),
        });

        var cell = PageLayoutFor(workbook, sheet).Cells.Single();

        cell.Fill.Should().BeNull();
        cell.Font.Color.Should().Be(new PresentationRgb(0, 0, 0));
    }

    [Fact]
    public void Gridlines_SkipMergedAreasAndSpilledText()
    {
        var workbook = new Workbook("Grid");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintGridlines = true;
        Set(workbook, sheet, 1, 1, new TextValue("A long label that needs several columns of room"));
        Set(workbook, sheet, 1, 4, new TextValue("stop"));
        Set(workbook, sheet, 2, 1, new TextValue("Merged"));
        sheet.AddMergedRegion(new GridRange(new CellAddress(sheet.Id, 2, 1), new CellAddress(sheet.Id, 2, 2)));
        Set(workbook, sheet, 3, 1, new TextValue("short"));

        var layout = PageLayoutFor(workbook, sheet);
        var cellA1 = layout.Cells.Single(c => c.Row == 1 && c.Column == 1).Bounds;
        var cellA2 = layout.Cells.Single(c => c.Row == 2 && c.Column == 1).Bounds;
        var cellA3 = layout.Cells.Single(c => c.Row == 3 && c.Column == 1).Bounds;
        var columnB = cellA1.Right;
        bool VerticalCovers(double x, LayoutRect row) => layout.GridLines.Any(line =>
            line.Start.X == x && line.End.X == x &&
            line.Start.Y <= row.Top + 0.01 && line.End.Y >= row.Bottom - 0.01);

        VerticalCovers(columnB, cellA1).Should().BeFalse("the spilled label covers the A|B gridline");
        VerticalCovers(columnB, cellA2).Should().BeFalse("no gridline is printed inside a merged area");
        VerticalCovers(columnB, cellA3).Should().BeTrue("a cell whose text fits keeps its gridline");
    }

    [Fact]
    public void DynamicArrayMembersPrintValuesAndConditionalFormatting()
    {
        var workbook = new Workbook("Spill");
        var sheet = workbook.AddSheet("Sheet1");
        var anchor = new CellAddress(sheet.Id, 1, 1);
        var member = new CellAddress(sheet.Id, 1, 2);
        sheet.SetFormula(anchor, "SEQUENCE(1,2)");
        sheet.SetSpillRange(anchor, new RangeValue(new ScalarValue[,] { { new NumberValue(1), new NumberValue(2) } }, 1, 1));
        sheet.SetStyleOnly(1, 2, workbook.RegisterStyle(new CellStyle { NumberFormat = "0.00" }));
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            RuleType = CfRuleType.CellValue, Operator = CfOperator.GreaterThan, Value1 = "1",
            AppliesTo = new GridRange(member, member),
            FormatIfTrue = new CellStyle { FillColor = new CellColor(255, 0, 0) }
        });

        var printed = PageLayoutFor(workbook, sheet).Cells.Single(c => c.Row == 1 && c.Column == 2);
        printed.Text.Should().Be("2.00");
        printed.Fill.Should().Be(new PresentationRgb(255, 0, 0));
    }

    private static PageContentLayout PageLayoutFor(Workbook workbook, Sheet sheet)
    {
        PrintPreviewPaginationContext.TryCreate(workbook, sheet, Measurer, out var context).Should().BeTrue();
        return context.BuildPage(0)!;
    }
}
