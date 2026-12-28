using FluentAssertions;
using FreeX.Core.Commands;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Row labels of a pivot with two row fields and a column field, in each report layout. The
/// expected grids are what Excel draws for the same data (read through COM; "&gt;" marks one indent
/// level). Compact form puts each outer item on its own row with the inner items indented under
/// it, and Outline form gives the outer item its own row; with subtotals at the top that row
/// carries the group's totals. FreeX used to write "East Total" plus joined "East Apples" labels.
/// </summary>
public sealed class PivotMatrixRowLabelLayoutTests
{
    public static TheoryData<string, PivotReportLayout, PivotSubtotalPlacement, bool, string[]> ExcelGrids => new()
    {
        { "compact-top", PivotReportLayout.Compact, PivotSubtotalPlacement.Top, true, new[] { "Sum of Revenue|Column Labels||", "Row Labels|Jan|Feb|Grand Total", "East|10|20|30", ">Apples|10||10", ">Pears||20|20", "West|70|5|75", ">Apples|30|5|35", ">Pears|40||40", "Grand Total|80|25|105" } },
        { "compact-bottom", PivotReportLayout.Compact, PivotSubtotalPlacement.Bottom, true, new[] { "Sum of Revenue|Column Labels||", "Row Labels|Jan|Feb|Grand Total", "East|||", ">Apples|10||10", ">Pears||20|20", "East Total|10|20|30", "West|||", ">Apples|30|5|35", ">Pears|40||40", "West Total|70|5|75", "Grand Total|80|25|105" } },
        { "outline-top", PivotReportLayout.Outline, PivotSubtotalPlacement.Top, true, new[] { "Sum of Revenue||Month||", "Region|Product|Jan|Feb|Grand Total", "East||10|20|30", "|Apples|10||10", "|Pears||20|20", "West||70|5|75", "|Apples|30|5|35", "|Pears|40||40", "Grand Total||80|25|105" } },
        { "outline-bottom", PivotReportLayout.Outline, PivotSubtotalPlacement.Bottom, true, new[] { "Sum of Revenue||Month||", "Region|Product|Jan|Feb|Grand Total", "East||||", "|Apples|10||10", "|Pears||20|20", "East Total||10|20|30", "West||||", "|Apples|30|5|35", "|Pears|40||40", "West Total||70|5|75", "Grand Total||80|25|105" } },
        { "tabular", PivotReportLayout.Tabular, PivotSubtotalPlacement.Top, true, new[] { "Sum of Revenue||Month||", "Region|Product|Jan|Feb|Grand Total", "East|Apples|10||10", "|Pears||20|20", "East Total||10|20|30", "West|Apples|30|5|35", "|Pears|40||40", "West Total||70|5|75", "Grand Total||80|25|105" } },
        { "compact-nosub", PivotReportLayout.Compact, PivotSubtotalPlacement.Top, false, new[] { "Sum of Revenue|Column Labels||", "Row Labels|Jan|Feb|Grand Total", "East|||", ">Apples|10||10", ">Pears||20|20", "West|||", ">Apples|30|5|35", ">Pears|40||40", "Grand Total|80|25|105" } },
        { "outline-nosub", PivotReportLayout.Outline, PivotSubtotalPlacement.Top, false, new[] { "Sum of Revenue||Month||", "Region|Product|Jan|Feb|Grand Total", "East||||", "|Apples|10||10", "|Pears||20|20", "West||||", "|Apples|30|5|35", "|Pears|40||40", "Grand Total||80|25|105" } },
    };

    [Theory]
    [MemberData(nameof(ExcelGrids))]
    public void TwoRowFieldsAndAColumnField_LabelRowsAsExcelDoes(
        string name, PivotReportLayout layout, PivotSubtotalPlacement placement, bool subtotals, string[] excel)
    {
        var workbook = new Workbook("Rows");
        var sheet = workbook.AddSheet("Data");
        object[][] rows =
        [
            ["Region", "Product", "Month", "Revenue"],
            ["East", "Apples", "Jan", 10.0],
            ["East", "Pears", "Feb", 20.0],
            ["West", "Apples", "Jan", 30.0],
            ["West", "Pears", "Jan", 40.0],
            ["West", "Apples", "Feb", 5.0]
        ];
        for (var r = 0; r < rows.Length; r++)
        for (var c = 0; c < rows[r].Length; c++)
        {
            ScalarValue value = rows[r][c] is double number ? new NumberValue(number) : new TextValue((string)rows[r][c]);
            sheet.SetCell(new CellAddress(sheet.Id, (uint)r + 1, (uint)c + 1), value);
        }

        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 6, 4)),
            TargetRange = new GridRange(new CellAddress(sheet.Id, 10, 1), new CellAddress(sheet.Id, 30, 8)),
            ReportLayout = layout,
            SubtotalPlacement = placement,
            ShowSubtotals = subtotals,
            RepeatItemLabels = false
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.ColumnFields.Add(new PivotFieldModel(2));
        pivot.DataFields.Add(new PivotDataFieldModel(3, "Sum of Revenue", "sum"));
        sheet.PivotTables.Add(pivot);

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Grid(workbook, sheet, pivot.LastRenderedRange!.Value).Should().Equal(excel, name);
    }

    private static List<string> Grid(Workbook workbook, Sheet sheet, GridRange range)
    {
        var lines = new List<string>();
        for (var row = range.Start.Row; row <= range.End.Row; row++)
        {
            var cells = new List<string>();
            for (var col = range.Start.Col; col <= range.End.Col; col++)
            {
                var cell = sheet.GetCell(row, col);
                var text = cell?.Value switch
                {
                    null or BlankValue => "",
                    TextValue textValue => textValue.Value,
                    NumberValue number => number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    var other => other.ToString()
                };
                var indent = cell is null ? 0 : workbook.GetStyle(cell.StyleId).IndentLevel;
                cells.Add(new string('>', indent) + text);
            }

            lines.Add(string.Join("|", cells));
        }

        return lines;
    }
}
