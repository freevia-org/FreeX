using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed partial class PivotTableRefreshServiceTests
{
    [Fact]
    public void Refresh_NumericSummariesIgnoreLogicalAndTextValues()
    {
        var workbook = new Workbook("PivotLogicalAggregation");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(Addr(sheet, "A1"), new TextValue("Group"));
        sheet.SetCell(Addr(sheet, "B1"), new TextValue("Amount"));
        sheet.SetCell(Addr(sheet, "A2"), new TextValue("Logical"));
        sheet.SetCell(Addr(sheet, "B2"), new BoolValue(true));
        sheet.SetCell(Addr(sheet, "A3"), new TextValue("Logical"));
        sheet.SetCell(Addr(sheet, "B3"), new BoolValue(false));
        sheet.SetCell(Addr(sheet, "A4"), new TextValue("Mixed"));
        sheet.SetCell(Addr(sheet, "B4"), new BoolValue(true));
        sheet.SetCell(Addr(sheet, "A5"), new TextValue("Mixed"));
        sheet.SetCell(Addr(sheet, "B5"), new NumberValue(5));

        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "B5"),
            TargetRange = Range(sheet, "D2", "J7"),
            ReportLayout = PivotReportLayout.Tabular
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        foreach (var function in new[] { "sum", "count", "countNums", "min", "max", "product" })
            pivot.DataFields.Add(new PivotDataFieldModel(1, function, function));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "D3").Should().Be("Logical");
        foreach (var column in new[] { "E", "G", "H", "I", "J" })
            Number(sheet, column + "3").Should().Be(0);
        Number(sheet, "F3").Should().Be(2);
        Text(sheet, "D4").Should().Be("Mixed");
        Number(sheet, "E4").Should().Be(5);
        Number(sheet, "F4").Should().Be(2);
        Number(sheet, "G4").Should().Be(1);
        foreach (var column in new[] { "H", "I", "J" })
            Number(sheet, column + "4").Should().Be(5);
    }
}
