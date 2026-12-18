using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

public sealed class ShowFormulasColumnGeometryTests
{
    [Fact]
    public void FormulaView_ScalesVisibleColumnsWithoutChangingSavedWidths()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ColumnWidths[2] = 15;
        sheet.HiddenCols.Add(3);
        var service = new ViewportService();
        var request = new ViewportRequest(1, 1, 100, 500);
        var normal = service.GetViewport(workbook, sheet.Id, request);
        var formulas = service.GetViewport(workbook, sheet.Id, request with { ShowFormulasOverride = true });

        formulas.ColMetrics.Select(c => c.Col).Should().NotContain(3u);
        foreach (var column in formulas.ColMetrics)
        {
            var original = normal.ColMetrics.Single(c => c.Col == column.Col);
            column.Width.Should().Be(original.Width * 2);
            column.LeftOffset.Should().Be(original.LeftOffset * 2);
        }

        sheet.ShowFormulas.Should().BeFalse();
        sheet.ColumnWidths[2].Should().Be(15);
        service.GetViewport(workbook, sheet.Id, request with { ShowFormulasOverride = false })
            .ColMetrics.Should().Equal(normal.ColMetrics);
    }

    [Fact]
    public void FormulaView_ScalesFrozenAndSplitBands()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var service = new ViewportService();
        var request = new ViewportRequest(1, 3, 100, 500,
            FrozenColsOverride: 1, SplitOverride: new SplitPaneStateOverride(2, 2));
        var normal = service.GetViewport(workbook, sheet.Id, request);
        var formulas = service.GetViewport(workbook, sheet.Id, request with { ShowFormulasOverride = true });

        formulas.ColMetrics[0].Width.Should().Be(normal.ColMetrics[0].Width * 2);
        formulas.SplitPanes!.LeftColumns[0].Width.Should().Be(normal.SplitPanes!.LeftColumns[0].Width * 2);
        formulas.SplitPanes.TopRightColumns[0].Width.Should().Be(normal.SplitPanes.TopRightColumns[0].Width * 2);
    }

    [Fact]
    public void HitTest_UsesFormulaViewWidth()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var service = new ViewportService();
        var width = service.GetViewport(workbook, sheet.Id, new ViewportRequest(1, 1, 100, 300)).ColMetrics[0].Width;
        sheet.ShowFormulas = true;
        service.HitTest(workbook, sheet.Id, width * 1.5, 1, 1)!.Value.Col.Should().Be(1);
        sheet.ShowFormulas = false;
        service.HitTest(workbook, sheet.Id, width * 1.5, 1, 1)!.Value.Col.Should().Be(2);
    }
}
