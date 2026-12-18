using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class ChartSeriesNameReferenceCommandTests
{
    [Fact]
    public void ApplyAndUndo_PreserveOtherSeriesAndVerbatimFormulas()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Data");
        var context = new TestCommandContext(workbook);
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 4));
        new AddChartCommand(sheet.Id, range, ChartType.Column, "Sales").Apply(context).Success.Should().BeTrue();
        var chart = sheet.Charts[0];
        chart.SeriesNameOverrides = [new(0, "Data!$B$1"), new(1, "Data!$C$1")];
        chart.VerbatimSeriesFormulas = [new(1, "Data!$C$2:$C$4", null, "Data!$C$1")];
        var command = new SetChartSeriesNameReferenceCommand(sheet.Id, chart.Id, 1, "='Other Sheet'!$F$2");

        command.Apply(context).Success.Should().BeTrue();
        chart.SeriesNameOverrides.Should().Contain(new ChartSeriesNameOverride(0, "Data!$B$1"));
        chart.SeriesNameOverrides.Should().Contain(new ChartSeriesNameOverride(1, "'Other Sheet'!$F$2"));
        chart.VerbatimSeriesFormulas.Should().ContainSingle().Which.TxFormula.Should().Be("'Other Sheet'!$F$2");

        command.Revert(context);
        chart.SeriesNameOverrides.Should().Equal(new ChartSeriesNameOverride(0, "Data!$B$1"), new ChartSeriesNameOverride(1, "Data!$C$1"));
        chart.VerbatimSeriesFormulas.Should().ContainSingle().Which.TxFormula.Should().Be("Data!$C$1");
    }

    [Fact]
    public void Apply_RejectsUnknownSeries()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Data");
        var context = new TestCommandContext(workbook);
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 4));
        new AddChartCommand(sheet.Id, range, ChartType.Column, "Sales").Apply(context);
        var chart = sheet.Charts[0];
        new SetChartSeriesNameReferenceCommand(sheet.Id, chart.Id, 100, "Data!$A$1").Apply(context).Success.Should().BeFalse();
        chart.SeriesNameOverrides.Should().BeEmpty();
    }
}
