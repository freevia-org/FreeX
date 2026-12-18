using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Calc.Tests;

public sealed class InheritedViewportStyleTests
{
    [Fact]
    public void PopulatedCellsRenderInheritedFormatsAndExplicitOverrides()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var inherited = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.00", Bold = true });
        var explicitStyle = workbook.RegisterStyle(new CellStyle { NumberFormat = "0", Italic = true });
        sheet.RowStyles[2] = inherited;
        sheet.ColumnStyles[3] = inherited;
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new NumberValue(2));
        var cell = Cell.FromValue(new NumberValue(3));
        cell.StyleId = explicitStyle;
        sheet.SetCell(new CellAddress(sheet.Id, 2, 3), cell);

        var viewport = new ViewportService().GetViewport(workbook, sheet.Id, new ViewportRequest(1, 1, 500, 500));
        foreach (var address in new[] { (Row: 2u, Col: 1u), (Row: 1u, Col: 3u) })
        {
            var display = viewport.Cells.Single(c => c.Row == address.Row && c.Col == address.Col);
            display.StyleId.Should().Be(inherited);
            display.Style!.Bold.Should().BeTrue();
            display.DisplayText.Should().EndWith(".00");
        }
        var overridden = viewport.Cells.Single(c => c.Row == 2 && c.Col == 3);
        overridden.StyleId.Should().Be(explicitStyle);
        overridden.Style!.Italic.Should().BeTrue();
    }

    [Fact]
    public void HiddenRowMigratesInheritedBorder()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.HiddenRows.Add(2);
        sheet.RowStyles[2] = workbook.RegisterStyle(new CellStyle
        {
            BorderBottom = new CellBorder(BorderStyle.Thick, CellColor.Black)
        });
        for (uint row = 1; row <= 3; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));

        var viewport = new ViewportService().GetViewport(workbook, sheet.Id, new ViewportRequest(1, 1, 500, 500));
        viewport.Cells.Single(c => c.Row == 1 && c.Col == 2).Style!.BorderBottom.Style.Should().Be(BorderStyle.Thick);
        viewport.Cells.Single(c => c.Row == 3 && c.Col == 2).Style!.BorderTop.Style.Should().Be(BorderStyle.Thick);
    }

    [Fact]
    public void ChartDataReaderUsesInheritedNumberFormat()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.ColumnStyles[2] = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.00" });
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(12));
        var chart = new ChartModel { DataRange = GridRange.Parse("B1:B2", sheet.Id) };

        var reader = ViewportService.CreateChartDataCellReader(workbook, chart);
        var (value, text) = reader(1, 2);
        value.Should().BeOfType<NumberValue>();
        text.Should().EndWith(".00");
    }
}
