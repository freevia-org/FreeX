using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// The header rows of a pivot with column fields, as Excel draws them (checked against Excel through
/// COM): a caption row, one row per column field, and a Values row when the pivot has several values.
/// </summary>
public sealed class PivotExcelHeaderLayoutTests
{
    private static (Workbook Workbook, Sheet Sheet, PivotTableModel Pivot) Build(
        PivotReportLayout layout, int dataFieldCount, bool rowField = true, bool pageField = false)
    {
        var workbook = new Workbook("Headers");
        var sheet = workbook.AddSheet("Data");
        string[][] rows =
        [
            ["Region", "Qtr", "Amt", "Units"],
            ["East", "Q1", "10", "1"],
            ["West", "Q1", "20", "2"],
            ["East", "Q2", "30", "3"],
            ["West", "Q2", "5", "4"]
        ];
        for (var r = 0; r < rows.Length; r++)
        for (var c = 0; c < rows[r].Length; c++)
        {
            ScalarValue value = r > 0 && c >= 2 ? new NumberValue(double.Parse(rows[r][c])) : new TextValue(rows[r][c]);
            sheet.SetCell(new CellAddress(sheet.Id, (uint)r + 1, (uint)c + 1), value);
        }

        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 4)),
            TargetRange = new GridRange(new CellAddress(sheet.Id, 10, 1), new CellAddress(sheet.Id, 20, 8)),
            ReportLayout = layout
        };
        if (rowField)
            pivot.RowFields.Add(new PivotFieldModel(0));
        if (pageField)
            pivot.PageFields.Add(new PivotFieldModel(0, SelectedItem: "East"));
        pivot.ColumnFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amt", "sum"));
        if (dataFieldCount > 1)
            pivot.DataFields.Add(new PivotDataFieldModel(3, "Sum of Units", "sum"));
        sheet.PivotTables.Add(pivot);
        PivotTableRefreshService.Refresh(workbook, sheet, pivot);
        return (workbook, sheet, pivot);
    }

    private static string[] Row(Sheet sheet, uint row, uint lastCol) =>
        Enumerable.Range(1, (int)lastCol)
            .Select(col => sheet.GetCell(row, (uint)col)?.Value switch
            {
                TextValue text => text.Value,
                NumberValue number => number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                _ => ""
            })
            .ToArray();

    [Fact]
    public void TwoValuesOnColumns_CompactForm_DrawsCaptionItemAndValuesRows()
    {
        var (_, sheet, _) = Build(PivotReportLayout.Compact, dataFieldCount: 2);

        Row(sheet, 10, 7).Should().Equal("", "Column Labels", "", "", "", "", "");
        Row(sheet, 11, 7).Should().Equal("", "Q1", "", "Q2", "", "Total Sum of Amt", "Total Sum of Units");
        Row(sheet, 12, 7).Should().Equal("Row Labels", "Sum of Amt", "Sum of Units", "Sum of Amt", "Sum of Units", "", "");
        Row(sheet, 13, 7).Should().Equal("East", "10", "1", "30", "3", "40", "4");
        Row(sheet, 15, 7).Should().Equal("Grand Total", "30", "3", "35", "7", "65", "10");
    }

    [Fact]
    public void OneValueOnColumns_TabularForm_NamesTheValueAndTheColumnField()
    {
        var (_, sheet, _) = Build(PivotReportLayout.Tabular, dataFieldCount: 1);

        Row(sheet, 10, 4).Should().Equal("Sum of Amt", "Qtr", "", "");
        Row(sheet, 11, 4).Should().Equal("Region", "Q1", "Q2", "Grand Total");
        Row(sheet, 12, 4).Should().Equal("East", "10", "30", "40");
    }

    [Fact]
    public void ColumnFieldWithoutRowFields_SingleValue_LabelsTheValueRow()
    {
        var (_, sheet, _) = Build(PivotReportLayout.Compact, dataFieldCount: 1, rowField: false);

        Row(sheet, 10, 4).Should().Equal("", "Column Labels", "", "");
        Row(sheet, 11, 4).Should().Equal("", "Q1", "Q2", "Grand Total");
        Row(sheet, 12, 4).Should().Equal("Sum of Amt", "30", "35", "65");
    }

    [Fact]
    public void Refresh_RecordsExcelsLocationOffsets()
    {
        var (_, _, pivot) = Build(PivotReportLayout.Compact, dataFieldCount: 2);

        pivot.FirstHeaderRow.Should().Be(1);
        pivot.FirstDataRow.Should().Be(3);
        pivot.FirstDataColumn.Should().Be(1);
    }

    [Fact]
    public void DrillDown_TwoValuesOnColumns_FiltersByTheColumnItemOverTheValueColumn()
    {
        var (workbook, sheet, pivot) = Build(PivotReportLayout.Compact, dataFieldCount: 2);

        // E13 is East / Q2 / Sum of Units: the Q2 caption is written once, over D11.
        var detail = PivotTableRefreshService.ExtractDetailRows(workbook, sheet, pivot, new CellAddress(sheet.Id, 13, 5));

        detail.Rows.Should().ContainSingle();
        detail.Rows[0].Select(value => value is TextValue text ? text.Value : ((NumberValue)value).Value.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Should().Equal("East", "Q2", "30", "3");
    }

    [Theory]
    [InlineData("=GETPIVOTDATA(\"Sum of Units\",$A$10,\"Region\",\"West\",\"Qtr\",\"Q2\")", 4)]
    [InlineData("=GETPIVOTDATA(\"Sum of Amt\",$A$10,\"Qtr\",\"Q1\")", 30)]
    [InlineData("=GETPIVOTDATA(\"Sum of Units\",$A$10,\"Region\",\"East\")", 4)]
    public void GetPivotData_TwoValuesOnColumns_ReadsExcelsHeaderRows(string formula, double expected)
    {
        var (workbook, sheet, _) = Build(PivotReportLayout.Compact, dataFieldCount: 2);

        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
    }

    [Fact]
    public void GetPivotData_PivotWithReportFilter_SkipsTheFiltersArea()
    {
        var (workbook, sheet, _) = Build(PivotReportLayout.Compact, dataFieldCount: 1, rowField: false, pageField: true);

        new FormulaEvaluator().Evaluate("=GETPIVOTDATA(\"Sum of Amt\",$A$10,\"Qtr\",\"Q2\",\"Region\",\"East\")", sheet, workbook)
            .Should().Be(new NumberValue(30));
    }
}
