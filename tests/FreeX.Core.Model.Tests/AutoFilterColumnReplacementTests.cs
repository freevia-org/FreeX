using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class AutoFilterColumnReplacementTests
{
    [Theory]
    [InlineData("custom")]
    [InlineData("average")]
    [InlineData("top")]
    [InlineData("bottom")]
    public void ReplacingValueList_ReleasesItsRowsAndRestoresThemOnUndo(string kind)
    {
        var (sheet, ctx, range) = CreateSheet();
        new FilterCommand(sheet.Id, range, 0, ["100"]).Apply(ctx);
        new FilterCommand(sheet.Id, range, 1, ["x"]).Apply(ctx);
        sheet.HiddenRows.Add(5);

        IWorkbookCommand replacement = kind switch
        {
            "custom" => new FilterConditionCommand(sheet.Id, range, 0, new NumberGreaterThanFilterCriterion(50)),
            "average" => new AverageFilterCommand(sheet.Id, range, 0, above: true),
            "top" => new TopBottomFilterCommand(sheet.Id, range, 0, 2, top: true),
            _ => new TopBottomFilterCommand(sheet.Id, range, 0, 2, top: false)
        };
        Assert.True(replacement.Apply(ctx).Success);

        Assert.False(sheet.ActiveValueFilterColumns.ContainsKey(1));
        Assert.True(sheet.ActiveValueFilterColumns.ContainsKey(2));
        Assert.Contains(5u, sheet.HiddenRows);
        uint[] expectedHidden = kind switch
        {
            "custom" => [5],
            "bottom" => [2, 5],
            _ => [4, 5]
        };
        Assert.Equal(expectedHidden, sheet.FilterHiddenRows.OrderBy(row => row));

        // Reapplying a different value-list column must not resurrect the old A selection.
        new FilterCommand(sheet.Id, range, 1, ["x"]).Apply(ctx);
        Assert.Equal(expectedHidden, sheet.FilterHiddenRows.OrderBy(row => row));
        replacement.Revert(ctx);

        Assert.Equal(["100"], sheet.ActiveValueFilterColumns[1]);
        Assert.Equal(["x"], sheet.ActiveValueFilterColumns[2]);
        Assert.Equal(new uint[] { 3, 4, 5 }, sheet.FilterHiddenRows.OrderBy(row => row));
        Assert.Contains(5u, sheet.HiddenRows);
    }

    [Theory]
    [InlineData("fill")]
    [InlineData("noFill")]
    [InlineData("font")]
    public void ColorReplacement_ReleasesValueListAndUndoRestoresIt(string kind)
    {
        var (sheet, ctx, range) = CreateSheet();
        var color = new CellColor(255, 0, 0);
        var fill = ctx.Workbook.RegisterStyle(new CellStyle { FillColor = color });
        var font = ctx.Workbook.RegisterStyle(new CellStyle { FontColor = color });
        sheet.GetCell(2, 1)!.StyleId = fill;
        sheet.GetCell(3, 1)!.StyleId = kind == "fill" ? fill : kind == "font" ? font : StyleId.Default;
        new FilterCommand(sheet.Id, range, 0, ["100"]).Apply(ctx);

        IWorkbookCommand replacement = kind switch
        {
            "fill" => new CellFillColorFilterCommand(sheet.Id, range, 0, color),
            "font" => new CellFontColorFilterCommand(sheet.Id, range, 0, color),
            _ => new CellNoFillColorFilterCommand(sheet.Id, range, 0)
        };
        Assert.True(replacement.Apply(ctx).Success);
        Assert.False(sheet.ActiveValueFilterColumns.ContainsKey(1));
        Assert.DoesNotContain(3u, sheet.FilterHiddenRows);
        replacement.Revert(ctx);
        Assert.Equal(["100"], sheet.ActiveValueFilterColumns[1]);
        Assert.Contains(3u, sheet.FilterHiddenRows);
    }

    private static (Sheet Sheet, TestCommandContext Context, GridRange Range) CreateSheet()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Score"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Group"));
        double[] scores = [100, 90, 60, 1];
        for (uint row = 2; row <= 5; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(scores[row - 2]));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new TextValue(row == 5 ? "y" : "x"));
        }

        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 2));
        sheet.AutoFilter = new WorksheetAutoFilterModel(range.ToString(), null);
        return (sheet, new TestCommandContext(workbook), range);
    }
}
