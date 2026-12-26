using FluentAssertions;
using Free.Shared.Pdf;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class CameraSnapshotGradientPdfTests
{
    [Fact]
    public void WorksheetCell_ExportsGradientWithGrayPatternAsOpacityOverlay()
    {
        var workbook = new Workbook("Worksheet gradient");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        var cell = Cell.FromValue(new NumberValue(1));
        cell.StyleId = workbook.RegisterStyle(new CellStyle
        {
            GradientFill = new CellGradientFill
            {
                Stops = [new(0, new CellColor(255, 0, 0)), new(1, new CellColor(0, 0, 255))]
            },
            FillPatternStyle = CellFillPatternStyle.Gray125,
            FillPatternColor = new CellColor(0, 0, 0)
        });
        sheet.SetCell(address, cell);

        var plan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook, new WorkbookExportPrintIntent(
            WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
        plan.IsReady.Should().BeTrue(plan.StatusText);
        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(plan, workbook))
            .Pages.Should().ContainSingle().Subject.Ops;

        var gradient = ops.OfType<PdfFillRectLinearGradient>().Should().ContainSingle().Subject;
        var overlay = ops.OfType<PdfOpacityGroup>()
            .Should().ContainSingle(group => group.Ops.OfType<PdfFillRect>()
                .Any(rect => rect.Color == new PdfColor(0, 0, 0))).Subject;
        overlay.Opacity.Should().BeApproximately(0.18, 0.0001);
        var rect = overlay.Ops.OfType<PdfFillRect>().Should().ContainSingle().Subject;
        (rect.X, rect.Y, rect.Width, rect.Height).Should().Be((gradient.X, gradient.Y, gradient.Width, gradient.Height));
        var ordered = ops.ToList();
        ordered.IndexOf(overlay).Should().BeGreaterThan(ordered.IndexOf(gradient));
    }

    [Theory]
    [InlineData(CellGradientFillType.Linear)]
    [InlineData(CellGradientFillType.Path)]
    public void CameraSnapshot_ExportsGradientAndOverlaysGrayPattern(CellGradientFillType type)
    {
        var ops = BuildSnapshot(new CellStyle
        {
            FillColor = new CellColor(23, 45, 67),
            GradientFill = new CellGradientFill
            {
                Type = type,
                Degree = 90,
                Stops = [new(0, new CellColor(255, 0, 0)), new(1, new CellColor(0, 0, 255))]
            },
            FillPatternStyle = CellFillPatternStyle.Gray125,
            FillPatternColor = new CellColor(0, 0, 0)
        });

        if (type == CellGradientFillType.Linear)
            ops.OfType<PdfFillRectLinearGradient>().Should().ContainSingle()
                .Which.Gradient.Stops.Should().HaveCount(2);
        else
            ops.OfType<PdfFillRectRadialGradient>().Should().ContainSingle()
                .Which.Gradient.Stops.Should().HaveCount(2);

        ops.OfType<PdfFillRect>().Should().NotContain(rect => rect.Color == new PdfColor(23, 45, 67));
        var overlay = ops.OfType<PdfOpacityGroup>()
            .Should().ContainSingle(group => group.Ops.OfType<PdfFillRect>()
                .Any(rect => rect.Color == new PdfColor(0, 0, 0))).Subject;
        overlay.Opacity.Should().BeApproximately(0.18, 0.0001);
        var ordered = ops.ToList();
        var gradientIndex = ordered.FindIndex(op => op is PdfFillRectLinearGradient or PdfFillRectRadialGradient);
        ordered.IndexOf(overlay).Should().BeGreaterThan(gradientIndex);
    }

    [Fact]
    public void CameraSnapshot_EmptyGradientFallsBackToSolidAndPreservesHatching()
    {
        var ops = BuildSnapshot(new CellStyle
        {
            FillColor = new CellColor(23, 45, 67),
            GradientFill = new CellGradientFill(),
            FillPatternStyle = CellFillPatternStyle.DarkDown,
            FillPatternColor = new CellColor(180, 20, 40)
        });

        ops.OfType<PdfFillRectLinearGradient>().Should().BeEmpty();
        ops.OfType<PdfFillRectRadialGradient>().Should().BeEmpty();
        ops.OfType<PdfFillRect>().Should().Contain(rect => rect.Color == new PdfColor(23, 45, 67));
        ops.OfType<PdfClipGroup>().Should().Contain(group => group.Ops.OfType<PdfLine>()
            .Any(line => line.Color == new PdfColor(180, 20, 40)));
    }

    private static IReadOnlyList<PdfDrawOp> BuildSnapshot(CellStyle style)
    {
        var workbook = new Workbook("Camera gradient");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Pictures.Add(new PictureModel
        {
            Kind = PictureKind.CellRangeSnapshot,
            Anchor = new CellAddress(sheet.Id, 3, 3),
            Width = 120,
            Height = 60,
            SourceRowCount = 1,
            SourceColumnCount = 1,
            Cells = { new PictureCellSnapshot(0, 0, "", style) }
        });

        var plan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook, new WorkbookExportPrintIntent(
            WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
        plan.IsReady.Should().BeTrue(plan.StatusText);
        return WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(plan, workbook))
            .Pages.Should().ContainSingle().Subject.Ops;
    }
}
