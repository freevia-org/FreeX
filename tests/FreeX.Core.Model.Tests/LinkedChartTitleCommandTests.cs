using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class LinkedChartTitleCommandTests
{
    [Fact]
    public void EditingTitleRemovesLinkAndUndoRestoresIt()
    {
        var workbook = new Workbook("Title editing");
        var sheet = workbook.AddSheet("Data");
        var context = new TestCommandContext(workbook);
        new AddChartCommand(sheet.Id, GridRange.Parse("A1:B3", sheet.Id), ChartType.Line, "Original").Apply(context);
        var chart = sheet.Charts[0];
        chart.TitleFormula = "Data!$C$1";
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, new ChartLayoutOptions(Title: "Edited"));
        Assert.True(command.Apply(context).Success);
        Assert.Null(chart.TitleFormula);
        command.Revert(context);
        Assert.Equal("Original", chart.Title);
        Assert.Equal("Data!$C$1", chart.TitleFormula);
    }
}
