using FluentAssertions;
using Free.Shared.Pdf;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class PrintCellGradientPdfTests
{
    [Theory]
    [InlineData(CellGradientFillType.Linear)]
    [InlineData(CellGradientFillType.Path)]
    public void ExportPreservesGradientStopsAndSuppressesOverrides(CellGradientFillType type)
    {
        var workbook = new Workbook("Gradients");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        var cell = Cell.FromValue(new NumberValue(1));
        cell.StyleId = workbook.RegisterStyle(new CellStyle
        {
            GradientFill = new CellGradientFill
            {
                Type = type, Degree = 90, Left = .2, Right = .4,
                Stops = [new(0, new CellColor(255, 0, 0)), new(.4, new CellColor(0, 255, 0)), new(1, new CellColor(0, 0, 255))]
            }
        });
        sheet.SetCell(address, cell);
        var ops = Build(workbook).Pages[0].Ops;
        if (type == CellGradientFillType.Linear)
        {
            var fill = ops.OfType<PdfFillRectLinearGradient>().Should().ContainSingle().Subject;
            fill.Gradient.Stops.Should().HaveCount(3);
            fill.Gradient.StartY.Should().BeGreaterThan(fill.Gradient.EndY);
        }
        else
        {
            var fill = ops.OfType<PdfFillRectRadialGradient>().Should().ContainSingle().Subject;
            fill.Gradient.Stops.Should().HaveCount(3);
            fill.Gradient.CenterX.Should().BeApproximately(fill.X + fill.Width * .4, .0001);
        }
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            RuleType = CfRuleType.CellValue, Operator = CfOperator.GreaterThan, Value1 = "0",
            AppliesTo = new GridRange(address, address), FormatIfTrue = new CellStyle { FillColor = new CellColor(255, 0, 0) }
        });
        Build(workbook).Pages[0].Ops.Should().NotContain(o => o is PdfFillRectLinearGradient || o is PdfFillRectRadialGradient);
        sheet.ConditionalFormats.Clear();
        sheet.PrintBlackAndWhite = true;
        Build(workbook).Pages[0].Ops.Should().NotContain(o => o is PdfFillRectLinearGradient || o is PdfFillRectRadialGradient);
    }

    [Fact]
    public void StyledEmptyCellStillExportsItsGradient()
    {
        var workbook = new Workbook("Empty gradient");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetStyleOnly(1, 1, workbook.RegisterStyle(new CellStyle
        {
            GradientFill = new CellGradientFill
            {
                Stops = [new(0, new CellColor(255, 0, 0)), new(1, new CellColor(0, 0, 255))]
            }
        }));
        Build(workbook).Pages[0].Ops.OfType<PdfFillRectLinearGradient>().Should().ContainSingle();
    }

    private static PdfContentDocument Build(Workbook workbook)
    {
        var plan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook, new WorkbookExportPrintIntent(
            WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
        return WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(plan));
    }
}
