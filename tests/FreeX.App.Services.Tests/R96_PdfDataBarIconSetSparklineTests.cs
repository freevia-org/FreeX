using FluentAssertions;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.Core.Model;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using SkiaSharp;

namespace FreeX.App.Services.Tests;

/// <summary>
/// R96-render-cf-databar-iconset-1 / R96-render-sparkline-pdf-1: the Avalonia/portable PDF export path
/// (<see cref="PortablePdfPageContentPlanner"/> + <see cref="WorkbookPdfContentBuilder"/>) previously
/// carried only a cell's fill-color conditional format (R72) and completely dropped data-bar and
/// icon-set conditional formats, plus every in-cell sparkline, even though all three render correctly
/// on screen (ConditionalDataBarPanel.cs / ConditionalFormatIconGlyphFactory.cs / SparklineCellPanel.cs).
/// These tests drive the real product entry point -- <c>WorkbookExportPrintPlanner</c> →
/// <c>PortablePdfExportPlanner</c> → <see cref="WorkbookPdfContentBuilder.BuildWithPageSetup"/> -- the
/// same call chain <c>SkiaPdfDocumentExporter</c>/<c>AvaloniaPdfDocumentExporter</c> use, and assert ink
/// is actually emitted, not merely that state is readable.
/// </summary>
public sealed class R96_PdfDataBarIconSetSparklineTests
{
    [Fact]
    public void CreatePlan_ZeroLengthDataBarStillHidesValue()
    {
        var (workbook, sheet) = CreateWorkbook();
        var first = new CellAddress(sheet.Id, 1, 1);
        var last = new CellAddress(sheet.Id, 2, 1);
        sheet.SetCell(first, new NumberValue(0));
        sheet.SetCell(last, new NumberValue(100));
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(first, last), RuleType = CfRuleType.DataBar,
            DataBarMinThresholdType = CfThresholdType.AutoMin,
            DataBarMaxThresholdType = CfThresholdType.AutoMax,
            DataBarShowValue = false
        });
        var cell = CreateSinglePagePlan(workbook, sheet, "A1:A2").Cells.Single(c => c.Row == 1 && c.Column == 1);
        cell.DisplayText.Should().BeEmpty();
        cell.DataBar!.Value.ShowValue.Should().BeFalse();
    }

    [Fact]
    public void CreatePlan_FormulaThresholdsAndShowValueMatchWorksheet()
    {
        var (workbook, sheet) = CreateWorkbook();
        var target = new CellAddress(sheet.Id, 1, 1);
        var range = new GridRange(target, target);
        sheet.SetCell(target, new NumberValue(50));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(20));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(100));
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = range, Priority = 1, RuleType = CfRuleType.DataBar,
            DataBarMinThresholdType = CfThresholdType.Formula, DataBarMinThresholdValue = "$B$1",
            DataBarMaxThresholdType = CfThresholdType.Formula, DataBarMaxThresholdValue = "$B$2",
            DataBarShowValue = false
        });
        var icon = new ConditionalFormat
        {
            AppliesTo = range, Priority = 2, RuleType = CfRuleType.IconSet,
            IconSetStyle = "3Arrows", IconSetShowValue = false
        };
        icon.IconSetThresholds.AddRange([
            new CfThresholdModel(CfThresholdType.Formula, "$B$1"),
            new CfThresholdModel(CfThresholdType.Formula, "$B$2")
        ]);
        sheet.ConditionalFormats.Add(icon);

        var cell = CreateSinglePagePlan(workbook, sheet, "A1:A1").Cells.Single(c => c.Row == 1 && c.Column == 1);
        cell.DisplayText.Should().BeEmpty();
        cell.DataBar!.Value.EndFraction.Should().BeApproximately(0.375, 1e-9);
        cell.IconSet!.Value.BucketIndex.Should().Be(1);
    }

    [Fact]
    public void CreatePlan_DataBarRuleIsCarriedOnThePortablePdfPageCell()
    {
        var (workbook, sheet) = CreateWorkbook();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var a2 = new CellAddress(sheet.Id, 2, 1);
        sheet.SetCell(a1, new NumberValue(0));
        sheet.SetCell(a2, new NumberValue(100));

        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            RuleType = CfRuleType.DataBar,
            AppliesTo = new GridRange(a1, a2),
            DataBarMinThresholdType = CfThresholdType.AutoMin,
            DataBarMaxThresholdType = CfThresholdType.AutoMax,
        });

        var plan = CreateSinglePagePlan(workbook, sheet, "A1:A2");

        var minCell = plan.Cells.Single(c => c.Row == 1);
        var maxCell = plan.Cells.Single(c => c.Row == 2);
        // The minimum value legitimately resolves to a zero-length bar -- Excel (and
        // ConditionalFormatEvaluator.EvaluateDataBar, the same evaluator PageContentRenderModelBuilder's
        // print-preview path uses) reports that as "no bar" (null), not a bar of length zero.
        minCell.DataBar.Should().BeNull();
        maxCell.DataBar.Should().NotBeNull();
        maxCell.DataBar!.Value.EndFraction.Should().BeApproximately(1.0, 1e-9,
            "the max-value cell's bar should span the full width of the auto min/max range");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildWithPageSetup_DataBarGradientFollowsDirection(bool rtl)
    {
        var (workbook, sheet) = CreateWorkbook();
        var first = new CellAddress(sheet.Id, 1, 1);
        var last = new CellAddress(sheet.Id, 2, 1);
        sheet.SetCell(first, new NumberValue(0));
        sheet.SetCell(last, new NumberValue(100));
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            RuleType = CfRuleType.DataBar,
            AppliesTo = new GridRange(first, last),
            DataBarGradient = true,
            DataBarDirection = rtl ? "rightToLeft" : "leftToRight",
            DataBarMinThresholdType = CfThresholdType.AutoMin,
            DataBarMaxThresholdType = CfThresholdType.AutoMax,
        });

        var doc = BuildDocument(workbook);
        var gradient = doc.Pages[0].Ops.OfType<PdfFillRectLinearGradient>().Should().ContainSingle().Which;
        var solid = new PdfColor(99, 142, 198);
        var faded = new PdfColor(200, 215, 235);
        gradient.Gradient.Stops.Select(stop => stop.Color).Should().Equal(rtl ? [solid, faded] : [faded, solid]);
        gradient.Gradient.StartX.Should().Be(gradient.X);
        gradient.Gradient.EndX.Should().Be(gradient.X + gradient.Width);
    }

    [Fact]
    public void BuildWithPageSetup_DataBarFadeCompositesOverCellFill()
    {
        var (workbook, sheet) = CreateWorkbook();
        var first = new CellAddress(sheet.Id, 1, 1);
        var last = new CellAddress(sheet.Id, 2, 1);
        var style = workbook.RegisterStyle(new CellStyle { FillColor = new CellColor(10, 20, 30) });
        var cell = Cell.FromValue(new NumberValue(100));
        cell.StyleId = style;
        sheet.SetCell(first, new NumberValue(0));
        sheet.SetCell(last, cell);
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            RuleType = CfRuleType.DataBar, AppliesTo = new GridRange(first, last),
            DataBarGradient = true, DataBarShowValue = false, DataBarMinThresholdType = CfThresholdType.AutoMin,
            DataBarMaxThresholdType = CfThresholdType.AutoMax
        });

        var document = BuildDocument(workbook);
        var gradient = document.Pages[0].Ops.OfType<PdfFillRectLinearGradient>().Should().ContainSingle().Which;
        gradient.Gradient.Stops[0].Color.Should().Be(new PdfColor(41, 63, 89));
        gradient.Gradient.Stops[1].Color.Should().Be(new PdfColor(99, 142, 198));
        var portablePdf = System.Text.Encoding.Latin1.GetString(PortablePdfWriter.WriteToBytes(document));
        portablePdf.Should().Contain("/ShadingType 2");
        using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(document, dpi: 72).Single());
        var y = (int)(document.Pages[0].HeightPoints - gradient.Y - gradient.Height / 2);
        var left = bitmap.GetPixel((int)(gradient.X + gradient.Width * 0.1), y);
        var right = bitmap.GetPixel((int)(gradient.X + gradient.Width * 0.9), y);
        right.Red.Should().BeGreaterThan(left.Red);
        right.Green.Should().BeGreaterThan(left.Green);
        right.Blue.Should().BeGreaterThan(left.Blue);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildWithPageSetup_NegativeDataBarReversesTheGradient(bool rtl)
    {
        var (workbook, sheet) = CreateWorkbook();
        var first = new CellAddress(sheet.Id, 1, 1);
        var last = new CellAddress(sheet.Id, 2, 1);
        sheet.SetCell(first, new NumberValue(-100));
        sheet.SetCell(last, new NumberValue(100));
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            RuleType = CfRuleType.DataBar, AppliesTo = new GridRange(first, last),
            DataBarGradient = true, DataBarNegativeFillSameAsPositive = true,
            DataBarDirection = rtl ? "rightToLeft" : "leftToRight",
            DataBarMinThresholdType = CfThresholdType.AutoMin, DataBarMaxThresholdType = CfThresholdType.AutoMax
        });

        var gradients = BuildDocument(workbook).Pages[0].Ops.OfType<PdfFillRectLinearGradient>().ToArray();
        gradients.Should().HaveCount(2);
        var solid = new PdfColor(99, 142, 198);
        gradients[0].Gradient.Stops[rtl ? 1 : 0].Color.Should().Be(solid);
        gradients[1].Gradient.Stops[rtl ? 0 : 1].Color.Should().Be(solid);
    }

    [Fact]
    public void BuildWithPageSetup_DataBarRuleEmitsAnExtraFillRectForTheBarInk()
    {
        var (workbook, sheet) = CreateWorkbook();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var a2 = new CellAddress(sheet.Id, 2, 1);
        sheet.SetCell(a1, new NumberValue(0));
        sheet.SetCell(a2, new NumberValue(100));

        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            RuleType = CfRuleType.DataBar,
            AppliesTo = new GridRange(a1, a2),
            DataBarGradient = false,
            DataBarMinThresholdType = CfThresholdType.AutoMin,
            DataBarMaxThresholdType = CfThresholdType.AutoMax,
        });

        var doc = BuildDocument(workbook);

        // Neither cell has a raw style fill or a matched fill-producing CF rule, so before this fix
        // zero fill rects would appear anywhere on the page; the data-bar rule must draw exactly one
        // fill rect (the max-value cell's bar; the min-value cell legitimately has none) in the rule's
        // configured bar color.
        var fillOps = FlattenInk(doc.Pages[0].Ops).OfType<PdfFillRect>().ToList();
        fillOps.Should().NotBeEmpty("the data bar must produce visible fill ink");
        fillOps.Select(fill => fill.Color).Distinct().Should()
            .ContainSingle().Which.Should().Be(new PdfColor(99, 142, 198));
    }

    [Fact]
    public void CreatePlan_IconSetRuleIsCarriedOnThePortablePdfPageCell()
    {
        var (workbook, sheet) = CreateWorkbook();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var a2 = new CellAddress(sheet.Id, 2, 1);
        var a3 = new CellAddress(sheet.Id, 3, 1);
        sheet.SetCell(a1, new NumberValue(0));
        sheet.SetCell(a2, new NumberValue(50));
        sheet.SetCell(a3, new NumberValue(100));

        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            RuleType = CfRuleType.IconSet,
            AppliesTo = new GridRange(a1, a3),
            IconSetStyle = "3TrafficLights1",
        });

        var plan = CreateSinglePagePlan(workbook, sheet, "A1:A3");

        var topCell = plan.Cells.Single(c => c.Row == 3);
        topCell.IconSet.Should().NotBeNull();
        topCell.IconSet!.Value.IconCount.Should().Be(3);
        topCell.IconSet!.Value.BucketIndex.Should().Be(2, "the maximum value should resolve to the best (highest) bucket");
    }

    [Theory]
    [InlineData(false, HorizontalAlignment.Left, 1)]
    [InlineData(false, HorizontalAlignment.Center, 1)]
    [InlineData(false, HorizontalAlignment.Right, 0)]
    [InlineData(true, HorizontalAlignment.Left, 0)]
    [InlineData(true, HorizontalAlignment.Center, -1)]
    [InlineData(true, HorizontalAlignment.Right, -1)]
    public void PdfIconGutterFollowsSheetDirection(bool rtl, HorizontalAlignment alignment, int movement)
    {
        var (workbook, sheet) = CreateWorkbook();
        sheet.IsRightToLeft = rtl;
        var first = new CellAddress(sheet.Id, 1, 1);
        var middle = new CellAddress(sheet.Id, 2, 1);
        var last = new CellAddress(sheet.Id, 3, 1);
        sheet.SetCell(first, new NumberValue(0));
        sheet.SetCell(middle, new NumberValue(50));
        sheet.SetCell(last, new NumberValue(100));
        sheet.GetCell(middle)!.StyleId = workbook.RegisterStyle(new CellStyle
        {
            HorizontalAlignment = alignment,
            ReadingOrder = rtl ? CellReadingOrder.LeftToRight : CellReadingOrder.RightToLeft
        });
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            RuleType = CfRuleType.IconSet,
            AppliesTo = new GridRange(first, last),
            IconSetStyle = "3TrafficLights1"
        });

        double TextX() => FlattenInk(BuildDocument(workbook, "A1:A3").Pages[0].Ops)
            .OfType<PdfText>().Single(t => t.Text == "50").X;

        var withIcon = TextX();
        sheet.ConditionalFormats.Clear();
        var delta = withIcon - TextX();
        if (movement > 0) delta.Should().BeGreaterThan(0);
        else if (movement < 0) delta.Should().BeLessThan(0);
        else delta.Should().BeApproximately(0, 0.001);
    }

    [Fact]
    public void BuildWithPageSetup_IconSetRuleEmitsGlyphInk()
    {
        var (workbook, sheet) = CreateWorkbook();
        var a1 = new CellAddress(sheet.Id, 1, 1);
        var a2 = new CellAddress(sheet.Id, 2, 1);
        var a3 = new CellAddress(sheet.Id, 3, 1);
        sheet.SetCell(a1, new NumberValue(0));
        sheet.SetCell(a2, new NumberValue(50));
        sheet.SetCell(a3, new NumberValue(100));

        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            RuleType = CfRuleType.IconSet,
            AppliesTo = new GridRange(a1, a3),
            IconSetStyle = "3TrafficLights1",
        });

        var doc = BuildDocument(workbook);

        // "3TrafficLights1" always draws a filled ellipse per cell (FilledEllipse) -- this is the
        // glyph ink a viewer actually sees; before the fix, zero such ops existed anywhere.
        doc.Pages[0].Ops.OfType<PdfFillEllipse>().Should().NotBeEmpty(
            "the traffic-light icon-set glyph must be drawn as filled ellipses, not silently dropped");
    }

    [Fact]
    public void BuildWithPageSetup_QuarterAndStarStyles_PreserveFillFractions()
    {
        foreach (var style in new[] { "5Quarters", "5Stars" })
        {
            var (workbook, sheet) = CreateWorkbook();
            var first = new CellAddress(sheet.Id, 1, 1);
            var last = new CellAddress(sheet.Id, 5, 1);
            for (uint row = 1; row <= 5; row++)
                sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue((row - 1) * 25));
            sheet.ConditionalFormats.Add(new ConditionalFormat
            {
                RuleType = CfRuleType.IconSet,
                AppliesTo = new GridRange(first, last),
                IconSetStyle = style,
            });

            var doc = BuildDocument(workbook);
            var fills = doc.Pages[0].Ops.OfType<PdfPath>().Where(path => path.FillColor is not null).ToList();
            fills.Should().HaveCount(style == "5Quarters" ? 3 : 4);
            if (style == "5Quarters")
                fills.Should().OnlyContain(path => path.Contours.SelectMany(contour => contour.Segments)
                    .Any(segment => segment.Kind == PdfPathSegmentKind.CubicBezier));
            if (style == "5Stars")
                doc.Pages[0].Ops.OfType<PdfPath>().Count(path => path.FillColor is null && path.StrokeColor is not null)
                    .Should().Be(5);
        }
    }

    [Fact]
    public void BuildWithPageSetup_LineSparklineEmitsLineSegmentInk()
    {
        var (workbook, sheet) = CreateWorkbook();
        var dataRow1 = new CellAddress(sheet.Id, 1, 1);
        var dataRow2 = new CellAddress(sheet.Id, 1, 2);
        var dataRow3 = new CellAddress(sheet.Id, 1, 3);
        sheet.SetCell(dataRow1, new NumberValue(1));
        sheet.SetCell(dataRow2, new NumberValue(9));
        sheet.SetCell(dataRow3, new NumberValue(3));

        var location = new CellAddress(sheet.Id, 2, 1);
        sheet.Sparklines.Add(new SparklineModel
        {
            DataRange = new GridRange(dataRow1, dataRow3),
            Location = location,
            Kind = SparklineKind.Line,
        });

        var doc = BuildDocument(workbook, "A1:C2");

        FlattenInk(doc.Pages[0].Ops).OfType<PdfLine>().Should().NotBeEmpty(
            "a line sparkline must be drawn as connected line segments in the exported PDF, matching what the interactive grid shows");
    }

    [Fact]
    public void BuildWithPageSetup_ColumnSparklineEmitsBarFillInk()
    {
        var (workbook, sheet) = CreateWorkbook();
        var dataRow1 = new CellAddress(sheet.Id, 1, 1);
        var dataRow2 = new CellAddress(sheet.Id, 1, 2);
        var dataRow3 = new CellAddress(sheet.Id, 1, 3);
        sheet.SetCell(dataRow1, new NumberValue(1));
        sheet.SetCell(dataRow2, new NumberValue(9));
        sheet.SetCell(dataRow3, new NumberValue(3));

        var location = new CellAddress(sheet.Id, 2, 1);
        sheet.Sparklines.Add(new SparklineModel
        {
            DataRange = new GridRange(dataRow1, dataRow3),
            Location = location,
            Kind = SparklineKind.Column,
        });

        var doc = BuildDocument(workbook, "A1:C2");

        // The sparkline's anchor cell (row 2) has no display text/fill of its own, so any fill rects
        // that land inside that cell's row must be the sparkline's own column bars.
        var fillRectCount = FlattenInk(doc.Pages[0].Ops).OfType<PdfFillRect>().Count();
        fillRectCount.Should().BeGreaterThan(0,
            "a column sparkline must draw its bars as fill rects, not silently disappear from the exported PDF");
    }

    [Fact]
    public void BuildWithPageSetup_SheetWithNoDataBarIconSetOrSparklineIsUnaffected()
    {
        // No-regression sibling: a perfectly ordinary sheet (plain fill/text CF, matching
        // PortablePdfConditionalFormatFillTests's existing coverage) must render byte-for-byte the
        // same op shape as before this change -- one base fill rect, no ellipses/paths/lines beyond
        // what vector-drawing objects (charts/pictures/text boxes) would otherwise add.
        var (workbook, sheet) = CreateWorkbook();
        var address = new CellAddress(sheet.Id, 1, 1);
        var rawStyle = workbook.RegisterStyle(new CellStyle { FillColor = new CellColor(10, 20, 30) });
        var cell = Cell.FromValue(new NumberValue(200));
        cell.StyleId = rawStyle;
        sheet.SetCell(address, cell);

        var doc = BuildDocument(workbook, "A1:A1");

        var fillOps = doc.Pages[0].Ops.OfType<PdfFillRect>().ToList();
        fillOps.Should().ContainSingle()
            .Which.Color.Should().Be(new PdfColor(10, 20, 30));
        doc.Pages[0].Ops.OfType<PdfFillEllipse>().Should().BeEmpty();
        doc.Pages[0].Ops.OfType<PdfPath>().Should().BeEmpty();
    }

    private static IEnumerable<PdfDrawOp> FlattenInk(IEnumerable<PdfDrawOp> ops)
    {
        foreach (var op in ops)
        {
            var children = op switch
            {
                PdfClipGroup clip => clip.Ops,
                PdfOpacityGroup opacity => opacity.Ops,
                _ => null,
            };
            if (children is null)
                yield return op;
            else
                foreach (var child in FlattenInk(children))
                    yield return child;
        }
    }

    private static PdfContentDocument BuildDocument(Workbook workbook, string? selectedRange = null)
    {
        var intent = selectedRange is null
            ? new WorkbookExportPrintIntent(
                WorkbookExportPrintScope.ActiveSheet,
                WorkbookExportPrintOutputKind.Pdf,
                ActiveSheetIndex: 0)
            : new WorkbookExportPrintIntent(
                WorkbookExportPrintScope.SelectedRange,
                WorkbookExportPrintOutputKind.Pdf,
                SelectedRange: GridRange.Parse(selectedRange, workbook.GetSheetAt(0)!.Id));

        var exportPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook, intent);
        exportPlan.IsReady.Should().BeTrue(exportPlan.StatusText);

        var pdfPlan = PortablePdfExportPlanner.CreatePlan(exportPlan);
        pdfPlan.IsReady.Should().BeTrue(pdfPlan.StatusText);

        var doc = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan);
        doc.Pages.Should().NotBeEmpty();
        return doc;
    }

    private static PortablePdfPageContentPlan CreateSinglePagePlan(Workbook workbook, Sheet sheet, string range)
    {
        var exportPrintPlan = WorkbookExportPrintPlanner.CreatePlan(
            workbook,
            new WorkbookExportPrintIntent(
                WorkbookExportPrintScope.SelectedRange,
                WorkbookExportPrintOutputKind.Pdf,
                SelectedRange: GridRange.Parse(range, sheet.Id)),
            new WorkbookExportPrintPageCapacity(RowsPerPage: 10, ColumnsPerPage: 10),
            WorkbookExportPrintSurface.MacOs);

        var exportPlan = PortablePdfExportPlanner.CreatePlan(exportPrintPlan);
        return PortablePdfPageContentPlanner.CreatePlan(workbook, exportPlan.PageRequests.Single());
    }

    private static (Workbook Workbook, Sheet Sheet) CreateWorkbook(string name = "Book1.xlsx")
    {
        var workbook = new Workbook { Name = name };
        var sheet = workbook.AddSheet("Sheet1");
        return (workbook, sheet);
    }
}
