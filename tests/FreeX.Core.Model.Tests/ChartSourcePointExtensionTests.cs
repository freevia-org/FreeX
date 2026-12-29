using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class ChartSourcePointExtensionTests
{
    [Theory]
    [InlineData(false, "A1:C4", "A1:C6")]
    [InlineData(true, "A1:D3", "A1:F3")]
    public void ExtendingOnlyPointsPreservesSeriesFormattingAndUndo(bool inRows, string before, string after)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        var original = GridRange.Parse(before, sheet.Id);
        new AddChartCommand(sheet.Id, original, ChartType.Column, "Sales").Apply(context);
        var chart = sheet.Charts[0];
        chart.SeriesInRows = inRows;
        chart.ComboLineSeriesIndexes = [1];
        chart.SecondaryAxisSeriesIndexes = [1];
        chart.SeriesDataLabelFormats = [new ChartSeriesDataLabelFormat(1, ShowValue: true)];
        chart.PointDataLabelFormats = [new ChartPointDataLabelFormat(1, 0, IsDeleted: true)];
        chart.SeriesNameOverrides = [new ChartSeriesNameOverride(1, "Sheet1!$Z$1")];

        var command = new ChangeChartSourceCommand(sheet.Id, chart.Id, GridRange.Parse(after, sheet.Id));
        command.Apply(context).Success.Should().BeTrue();
        chart.DataRange.Should().Be(GridRange.Parse(after, sheet.Id));
        chart.ComboLineSeriesIndexes.Should().Equal(1);
        chart.SecondaryAxisSeriesIndexes.Should().Equal(1);
        chart.SeriesDataLabelFormats.Should().ContainSingle().Which.SeriesIndex.Should().Be(1);
        chart.PointDataLabelFormats.Should().ContainSingle().Which.PointIndex.Should().Be(0);
        chart.SeriesNameOverrides.Should().ContainSingle();

        command.Revert(context);
        chart.DataRange.Should().Be(original);
        chart.SeriesInRows.Should().Be(inRows);
        chart.ComboLineSeriesIndexes.Should().Equal(1);
        chart.SeriesDataLabelFormats.Should().ContainSingle();
    }

    [Fact]
    public void ExtendingAnExplicitImportedSourceStillClearsStaleFormulasAndFormatting()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        new AddChartCommand(sheet.Id, GridRange.Parse("A1:C4", sheet.Id), ChartType.Column, "Sales").Apply(context);
        var chart = sheet.Charts[0];
        chart.VerbatimSeriesFormulas = [new ChartSeriesVerbatimFormulas(1, "Sheet1!$C$2:$C$4", null, null)];
        chart.SeriesDataLabelFormats = [new ChartSeriesDataLabelFormat(1, ShowValue: true)];

        var command = new ChangeChartSourceCommand(sheet.Id, chart.Id, GridRange.Parse("A1:C6", sheet.Id));
        command.Apply(context).Success.Should().BeTrue();
        chart.VerbatimSeriesFormulas.Should().BeNull();
        chart.SeriesDataLabelFormats.Should().BeEmpty();
        command.Revert(context);
        chart.VerbatimSeriesFormulas.Should().ContainSingle();
        chart.SeriesDataLabelFormats.Should().ContainSingle();
    }
}
