using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class AutoFilterRankedDateMaterializationTests
{
    [Theory]
    [InlineData("average")]
    [InlineData("top")]
    [InlineData("bottom")]
    [InlineData("percent")]
    public void RankedFilterWithoutSavedVisibility_MatchesLiveDateSerialRanking(string kind)
    {
        var (sheet, _, range) = CreateSheet();
        var column = new WorksheetAutoFilterColumnModel(0, [])
        {
            DynamicFilter = kind == "average" ? new WorksheetAutoFilterDynamicFilterModel("aboveAverage") : null,
            Top10 = kind switch
            {
                "top" => new WorksheetAutoFilterTop10Model(Top: true, Value: 1),
                "bottom" => new WorksheetAutoFilterTop10Model(Top: false, Value: 2),
                "percent" => new WorksheetAutoFilterTop10Model(Top: true, Percent: true, Value: 50),
                _ => null
            }
        };
        sheet.AutoFilter!.FilterColumns.Add(column);
        XlsxWorksheetAutoFilterMaterializer.MaterializeFilters(sheet);

        var (liveSheet, context, liveRange) = CreateSheet();
        IWorkbookCommand command = kind switch
        {
            "average" => new AverageFilterCommand(liveSheet.Id, liveRange, 0, above: true),
            "top" => new TopBottomFilterCommand(liveSheet.Id, liveRange, 0, 1, top: true),
            "bottom" => new TopBottomFilterCommand(liveSheet.Id, liveRange, 0, 2, top: false),
            _ => TopBottomFilterCommand.Percent(liveSheet.Id, liveRange, 0, 50, top: true)
        };
        Assert.True(command.Apply(context).Success);

        uint[] expected = kind switch
        {
            "average" => [2, 3, 4, 9],
            "top" => [2, 3, 4, 5, 6, 9],
            "bottom" => [4, 5, 6, 7, 8, 9],
            _ => [2, 3, 4, 5, 9]
        };
        Assert.Equal(expected, liveSheet.FilterHiddenRows.OrderBy(row => row));
        Assert.Equal(expected, sheet.FilterHiddenRows.OrderBy(row => row));
    }

    private static (Sheet Sheet, TestCommandContext Context, GridRange Range) CreateSheet()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Date"));
        for (uint row = 2; row <= 8; row++)
        {
            var serial = row == 8 ? 45050 : 45000 + (row - 2) * 10;
            ScalarValue value = row == 4 ? new NumberValue(serial) : new DateTimeValue(serial);
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), value);
        }
        sheet.SetCell(new CellAddress(sheet.Id, 9, 1), new TextValue("not a date"));
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 9, 1));
        sheet.AutoFilter = new WorksheetAutoFilterModel(range.ToString(), null);
        return (sheet, new TestCommandContext(workbook), range);
    }
}
