using FluentAssertions;
using Free.Shared.Pdf;
using FreeX.Core.Model;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Text;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Workbook-to-document coverage before any platform font lookup: authored cell
/// faces and point sizes must reach the actual PDF draw operations, as on WPF.
/// </summary>
public sealed class WorkbookPdfAuthoredFontTests
{
    private const string FontFamily = "Times New Roman";
    private const double RowHeightPoints = 32;
    private static readonly string[] Markers = ["Regular", "Bold", "Italic", "BoldItalic"];

    [Theory]
    [InlineData("Regular", PdfFontFace.Regular)]
    [InlineData("Bold", PdfFontFace.Bold)]
    [InlineData("Italic", PdfFontFace.Italic)]
    [InlineData("BoldItalic", PdfFontFace.BoldItalic)]
    public void BuildWithPageSetup_Authored18PointFace_ReachesDocument(
        string marker, PdfFontFace expectedFace)
    {
        var (workbook, _) = CreateFourFaces();

        var page = BuildDocument(workbook, legacy: false);

        var text = FindText(page, marker);
        text.Face.Should().Be(expectedFace, "the cell's authored face must reach the renderer");
        text.FontFamily.Should().Be(FontFamily);
        text.FontSize.Should().BeApproximately(18, 0.001, "the authored point size is not a print-only 10pt cap");
        AssertRowGeometry(page, scale: 1);
    }

    [Theory]
    [InlineData("Regular", PdfFontFace.Regular)]
    [InlineData("Bold", PdfFontFace.Bold)]
    [InlineData("Italic", PdfFontFace.Italic)]
    [InlineData("BoldItalic", PdfFontFace.BoldItalic)]
    public void Build_Legacy_Authored18PointFace_ReachesDocument(
        string marker, PdfFontFace expectedFace)
    {
        var (workbook, _) = CreateFourFaces();

        var page = BuildDocument(workbook, legacy: true);

        var text = FindText(page, marker);
        text.Face.Should().Be(expectedFace);
        text.FontFamily.Should().Be(FontFamily);
        text.FontSize.Should().BeApproximately(18, 0.001);
        AssertRowGeometry(page, scale: 1);
    }

    [Theory]
    [InlineData(50, 9)]
    [InlineData(200, 36)]
    public void BuildWithPageSetup_PageScale_ScalesAuthoredFontAndRowGeometryTogether(
        int scalePercent, double expectedFontSize)
    {
        var (workbook, sheet) = CreateFourFaces();
        sheet.ScaleToFit = new WorksheetScaleToFit(scalePercent, null, null);

        var page = BuildDocument(workbook, legacy: false);

        foreach (var marker in Markers)
        {
            var text = FindText(page, marker);
            text.FontSize.Should().BeApproximately(expectedFontSize, 0.001,
                "page scaling applies to the authored 18pt size before drawing");
            text.FontFamily.Should().Be(FontFamily);
        }
        AssertRowGeometry(page, scalePercent / 100.0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Build_FillOnlyConditionalFormat_PreservesAuthoredItalic(bool legacy)
    {
        var (workbook, sheet) = CreateFourFaces();
        var address = new CellAddress(sheet.Id, 31, 1);
        var cell = Cell.FromValue(new NumberValue(150));
        cell.StyleId = sheet.GetCell(31, 1)!.StyleId;
        sheet.SetCell(address, cell);
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            RuleType = CfRuleType.CellValue,
            Operator = CfOperator.GreaterThan,
            Value1 = "100",
            AppliesTo = new GridRange(address, address),
            FormatIfTrue = new CellStyle { FillColor = new CellColor(0, 255, 0) },
        });

        var page = BuildDocument(workbook, legacy);

        page.Ops.OfType<PdfFillRect>().Should().Contain(fill => fill.Color == new PdfColor(0, 255, 0),
            "the rule must actually match, rather than testing an unstyled cell");
        var text = FindText(page, "150");
        text.Face.Should().Be(PdfFontFace.Italic,
            "a fill-only conditional rule must not erase the base cell's italic face");
        text.FontSize.Should().BeApproximately(18, 0.001);
        text.FontFamily.Should().Be(FontFamily);
    }

    [Theory]
    [InlineData(false, 6, 6)]
    [InlineData(true, 6, 6)]
    [InlineData(false, 0, 11)]
    [InlineData(true, 0, 11)]
    [InlineData(false, -2, 11)]
    [InlineData(true, -2, 11)]
    [InlineData(false, double.NaN, 11)]
    [InlineData(true, double.NaN, 11)]
    [InlineData(false, double.PositiveInfinity, 11)]
    [InlineData(true, double.PositiveInfinity, 11)]
    public void Build_FontSize_PreservesPositiveAuthoredValueOrUsesDefault(
        bool legacy, double authoredSize, double expectedSize)
    {
        var (workbook, _) = CreateFourFaces(authoredSize);

        var page = BuildDocument(workbook, legacy);

        var text = FindText(page, "Regular");
        text.FontSize.Should().BeApproximately(expectedSize, 0.001,
            "positive finite sizes are authored values; unset/invalid sizes use the workbook's 11pt default");
        text.Face.Should().Be(PdfFontFace.Regular);
        AssertRowGeometry(page, scale: 1);
    }

    [Theory]
    [InlineData(false, true, false, PdfFontFace.Italic)]
    [InlineData(true, true, false, PdfFontFace.Italic)]
    [InlineData(false, false, true, PdfFontFace.Bold)]
    [InlineData(true, false, true, PdfFontFace.Bold)]
    [InlineData(false, true, true, PdfFontFace.Regular)]
    [InlineData(true, true, true, PdfFontFace.Regular)]
    public void Build_ExplicitConditionalFontOff_OverridesBaseBoldItalic(
        bool legacy, bool turnOffBold, bool turnOffItalic, PdfFontFace expectedFace)
    {
        var (workbook, sheet, address) = CreateNumericBoldItalicBodyCell();
        sheet.ConditionalFormats.Add(MatchingFontRule(address, priority: 1,
            new CellStyle
            {
                DxfBold = turnOffBold ? false : null,
                DxfItalic = turnOffItalic ? false : null,
                FillColor = new CellColor(0, 255, 0),
            }));

        var page = BuildDocument(workbook, legacy);

        AssertMatchedPdfRule(page);
        var text = FindText(page, "150");
        text.Face.Should().Be(expectedFace,
            "explicit dxf off differs from an unspecified font attribute");
        text.FontFamily.Should().Be(FontFamily);
        text.FontSize.Should().BeApproximately(18, 0.001);
    }

    [Theory]
    [InlineData(false, true, PdfFontFace.Regular)]
    [InlineData(true, true, PdfFontFace.Regular)]
    [InlineData(false, false, PdfFontFace.BoldItalic)]
    [InlineData(true, false, PdfFontFace.BoldItalic)]
    public void Build_StackedFontRules_HigherPriorityDecisionWinsWithoutStopIfTrue(
        bool legacy, bool higherPriorityTurnsOff, PdfFontFace expectedFace)
    {
        var (workbook, sheet, address) = CreateNumericBoldItalicBodyCell();
        AddOpposingFontRules(sheet, address, higherPriorityTurnsOff);

        var page = BuildDocument(workbook, legacy);

        AssertMatchedPdfRule(page);
        FindText(page, "150").Face.Should().Be(expectedFace,
            "a later-listed higher-priority explicit off/on must beat the opposite lower-priority decision");
    }

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, true, false)]
    [InlineData(true, true, false, false)]
    public void PreviewProjection_ExplicitConditionalFontOff_OverridesBaseBoldItalic(
        bool turnOffBold, bool turnOffItalic, bool expectedBold, bool expectedItalic)
    {
        var (workbook, sheet, address) = CreateNumericBoldItalicBodyCell();
        sheet.ConditionalFormats.Add(MatchingFontRule(address, priority: 1,
            new CellStyle
            {
                DxfBold = turnOffBold ? false : null,
                DxfItalic = turnOffItalic ? false : null,
                FillColor = new CellColor(0, 255, 0),
            }));

        var cell = BuildPreviewCell(workbook, sheet);

        cell.Fill.Should().Be(new PresentationRgb(0, 255, 0), "the numeric rule must actually match");
        cell.Text.Should().Be("150");
        cell.Font.Bold.Should().Be(expectedBold);
        cell.Font.Italic.Should().Be(expectedItalic);
        cell.Font.FontFamily.Should().Be(FontFamily);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void PreviewProjection_StackedFontRules_HigherPriorityDecisionWins(
        bool higherPriorityTurnsOff, bool expectedBoldItalic)
    {
        var (workbook, sheet, address) = CreateNumericBoldItalicBodyCell();
        AddOpposingFontRules(sheet, address, higherPriorityTurnsOff);

        var cell = BuildPreviewCell(workbook, sheet);

        cell.Fill.Should().Be(new PresentationRgb(0, 255, 0));
        cell.Font.Bold.Should().Be(expectedBoldItalic);
        cell.Font.Italic.Should().Be(expectedBoldItalic);
    }

    private static (Workbook Workbook, Sheet Sheet, CellAddress Address) CreateNumericBoldItalicBodyCell()
    {
        var (workbook, sheet) = CreateFourFaces();
        var address = new CellAddress(sheet.Id, 33, 1);
        var cell = Cell.FromValue(new NumberValue(150));
        cell.StyleId = sheet.GetCell(33, 1)!.StyleId;
        sheet.SetCell(address, cell);
        return (workbook, sheet, address);
    }

    private static ConditionalFormat MatchingFontRule(CellAddress address, int priority, CellStyle format) =>
        new()
        {
            RuleType = CfRuleType.CellValue,
            Operator = CfOperator.GreaterThan,
            Value1 = "100",
            AppliesTo = new GridRange(address, address),
            Priority = priority,
            StopIfTrue = false,
            FormatIfTrue = format,
        };

    private static void AddOpposingFontRules(Sheet sheet, CellAddress address, bool higherPriorityTurnsOff)
    {
        // Reverse insertion order deliberately: rule priority, not collection order,
        // chooses the font decisions. Neither rule stops the style stack.
        sheet.ConditionalFormats.Add(MatchingFontRule(address, priority: 2,
            new CellStyle
            {
                DxfBold = higherPriorityTurnsOff,
                DxfItalic = higherPriorityTurnsOff,
                FillColor = new CellColor(255, 0, 0),
            }));
        sheet.ConditionalFormats.Add(MatchingFontRule(address, priority: 1,
            new CellStyle
            {
                DxfBold = !higherPriorityTurnsOff,
                DxfItalic = !higherPriorityTurnsOff,
                FillColor = new CellColor(0, 255, 0),
            }));
    }

    private static void AssertMatchedPdfRule(PdfContentPage page) =>
        page.Ops.OfType<PdfFillRect>().Should().Contain(fill => fill.Color == new PdfColor(0, 255, 0),
            "the matching highest-priority rule's green fill must be emitted");

    private static PageCellBlock BuildPreviewCell(Workbook workbook, Sheet sheet)
    {
        var pagination = PagePaginationPlanner.Paginate(
            sheet.PrintArea!.Value, sheet.ScaleToFit, sheet.PrintTitleRows, sheet.PrintTitleColumns,
            sheet.PaperSize, sheet.PageOrientation, sheet.PageMargins,
            sheet.RowPageBreaks, sheet.ColumnPageBreaks);
        var layout = PageContentRenderModelBuilder.Build(workbook, sheet, pagination, 0,
            new FontDecisionTextMeasurer(), new DateTime(2026, 1, 1));
        layout.Should().NotBeNull();
        return layout!.Cells.Single(cell => cell.Row == 33 && cell.Column == 1);
    }

    private sealed class FontDecisionTextMeasurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic) =>
            string.IsNullOrEmpty(text) ? TextSize.Empty : new TextSize(text.Length * fontSize * 0.5, fontSize);
    }

    private static (Workbook Workbook, Sheet Sheet) CreateFourFaces(double fontSize = 18)
    {
        var workbook = new Workbook("AuthoredFonts");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A27:A33", sheet.Id);
        sheet.ColumnWidths[1] = 24;
        sheet.ScaleToFit = new WorksheetScaleToFit(100, null, null);
        for (uint row = 27; row <= 33; row++)
            sheet.RowHeights[row] = RowHeightPoints * 96.0 / 72.0;

        // Body rows, no print titles: the title-row bold policy must not mask
        // the regular/italic cases. A blank 32pt row separates each marker.
        (uint Row, string Text, bool Bold, bool Italic)[] cells =
        [
            (27, "Regular", false, false),
            (29, "Bold", true, false),
            (31, "Italic", false, true),
            (33, "BoldItalic", true, true),
        ];
        foreach (var entry in cells)
        {
            var style = workbook.RegisterStyle(new CellStyle
            {
                FontName = FontFamily,
                FontSize = fontSize,
                Bold = entry.Bold,
                Italic = entry.Italic,
            });
            var cell = Cell.FromValue(new TextValue(entry.Text));
            cell.StyleId = style;
            sheet.SetCell(new CellAddress(sheet.Id, entry.Row, 1), cell);
        }
        return (workbook, sheet);
    }

    private static PdfContentPage BuildDocument(Workbook workbook, bool legacy)
    {
        var intent = new WorkbookExportPrintIntent(
            WorkbookExportPrintScope.ActiveSheet,
            WorkbookExportPrintOutputKind.Pdf,
            ActiveSheetIndex: 0);
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook, intent);
        printPlan.IsReady.Should().BeTrue(printPlan.StatusText);
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
        pdfPlan.IsReady.Should().BeTrue(pdfPlan.StatusText);
        var document = legacy
            ? WorkbookPdfContentBuilder.Build(workbook, pdfPlan,
                new PortablePdfDocumentOptions(RowHeightPoints: RowHeightPoints,
                    MinimumColumnWidthPoints: 180, MaximumColumnWidthPoints: 180))
            : WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan);
        return document.Pages.Should().ContainSingle("this bounded seven-row fixture fits one page").Which;
    }

    private static PdfText FindText(PdfContentPage page, string marker) =>
        page.Ops.OfType<PdfText>().Should().ContainSingle(text => text.Text == marker).Which;

    private static void AssertRowGeometry(PdfContentPage page, double scale)
    {
        var text = Markers.Select(marker => FindText(page, marker)).ToArray();
        foreach (var op in text)
        {
            op.X.Should().BeGreaterThanOrEqualTo(0).And.BeLessThan(page.WidthPoints);
            op.Y.Should().BeGreaterThan(0).And.BeLessThan(page.HeightPoints);
        }
        for (var index = 1; index < text.Length; index++)
            (text[index - 1].Y - text[index].Y).Should().BeApproximately(2 * RowHeightPoints * scale, 0.01,
                "font preservation must not change the authored row spacing or legitimate page scale");
    }
}
