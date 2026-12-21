using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class ChartAxisFontInheritanceCommandTests
{
    [Fact]
    public void UndoRestoresInheritedAndExplicitSizesSeparately()
    {
        var workbook = new Workbook("Axis fonts");
        var sheet = workbook.AddSheet("Data");
        var context = new TestCommandContext(workbook);
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2));
        new AddChartCommand(sheet.Id, range, ChartType.Column, "Sales").Apply(context).Success.Should().BeTrue();
        var chart = sheet.Charts.Single();
        chart.ChartDefaultFontSize = 18;
        chart.XAxisLabelFontSize = 18;

        var command = new SetChartLayoutCommand(sheet.Id, chart.Id,
            new ChartLayoutOptions(XAxisLabelFontSize: 12, YAxisLabelFontSize: 13));
        command.Apply(context).Success.Should().BeTrue();
        command.Revert(context);
        chart.ChartDefaultFontSize = 24;
        chart.XAxisLabelFontSizeOverride.Should().Be(18);
        chart.YAxisLabelFontSizeOverride.Should().BeNull();
        chart.XAxisLabelFontSize.Should().Be(18);
        chart.YAxisLabelFontSize.Should().Be(24);
    }
}
