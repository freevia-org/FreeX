using FluentAssertions;
using Free.Shared.Pdf;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class PrintCellFillPatternPdfTests
{
    [Theory]
    [InlineData(CellFillPatternStyle.LightTrellis)]
    [InlineData(CellFillPatternStyle.MediumGray)]
    public void ExportIncludesPatternOverCellFill(CellFillPatternStyle pattern)
    {
        var (workbook, sheet, _) = Create(pattern);
        var ops = Build(workbook).Pages[0].Ops;
        if (pattern == CellFillPatternStyle.MediumGray)
            ops.OfType<PdfFillRect>().Should().Contain(r => r.Color == new PdfColor(96, 78, 62));
        else
        {
            var hatch = ops.OfType<PdfClipGroup>().Where(g => g.Ops.OfType<PdfLine>()
                .Any(line => line.Color == new PdfColor(200, 150, 100))).ToArray();
            hatch.Should().NotBeEmpty();
            hatch.SelectMany(g => g.Ops.OfType<PdfLine>()).Should().NotBeEmpty();
        }
        sheet.PrintBlackAndWhite = true;
        Build(workbook).Pages[0].Ops.OfType<PdfClipGroup>().SelectMany(g => g.Ops.OfType<PdfLine>())
            .Should().NotContain(line => line.Color == new PdfColor(200, 150, 100));
        Build(workbook).Pages[0].Ops.OfType<PdfFillRect>()
            .Should().NotContain(r => r.Color == new PdfColor(96, 78, 62));
    }

    [Fact]
    public void ConditionalFillSupersedesTheRawPattern()
    {
        var (workbook, sheet, address) = Create(CellFillPatternStyle.LightTrellis);
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            RuleType = CfRuleType.CellValue, Operator = CfOperator.GreaterThan, Value1 = "0",
            AppliesTo = new GridRange(address, address), FormatIfTrue = new CellStyle { FillColor = new CellColor(255, 0, 0) }
        });
        var ops = Build(workbook).Pages[0].Ops;
        ops.OfType<PdfFillRect>().Should().Contain(r => r.Color == new PdfColor(255, 0, 0));
        ops.OfType<PdfClipGroup>().SelectMany(g => g.Ops.OfType<PdfLine>())
            .Should().NotContain(line => line.Color == new PdfColor(200, 150, 100));
    }

    private static (Workbook Workbook, Sheet Sheet, CellAddress Address) Create(CellFillPatternStyle pattern)
    {
        var workbook = new Workbook("Patterns");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);
        var cell = Cell.FromValue(new NumberValue(1));
        cell.StyleId = workbook.RegisterStyle(new CellStyle
        {
            FillColor = new CellColor(10, 20, 30), FillPatternStyle = pattern, FillPatternColor = new CellColor(200, 150, 100)
        });
        sheet.SetCell(address, cell);
        return (workbook, sheet, address);
    }

    private static PdfContentDocument Build(Workbook workbook)
    {
        var plan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook, new WorkbookExportPrintIntent(
            WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
        return WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(plan));
    }
}
