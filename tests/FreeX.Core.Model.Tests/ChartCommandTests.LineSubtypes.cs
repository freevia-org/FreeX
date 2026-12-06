using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>Excel's Line / Stacked Line / 100% Stacked Line subtypes, with or without markers.</summary>
public sealed partial class ChartCommandTests
{
    private static (Workbook Workbook, Sheet Sheet, TestCommandContext Context, GridRange Range) LineSubtypeFixture()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 3));
        return (wb, sheet, new TestCommandContext(wb), range);
    }

    [Fact]
    public void AddChartCommand_WithLineSubtype_InsertsStackedLineWithMarkers()
    {
        var (_, sheet, ctx, range) = LineSubtypeFixture();

        new AddChartCommand(sheet.Id, range, ChartType.Line, "Sales")
            .WithLineSubtype(ChartLineGrouping.PercentStacked, lineMarkers: true)
            .Apply(ctx).Success.Should().BeTrue();

        var chart = sheet.Charts.Single();
        chart.LineGrouping.Should().Be(ChartLineGrouping.PercentStacked);
        chart.SeriesFormats.Should().HaveCount(ChartTypeSupport.GetDataSeriesCount(chart));
        chart.SeriesFormats.Should().OnlyContain(format => format.MarkerStyle == ChartMarkerStyle.Auto);
    }

    [Fact]
    public void AddChartCommand_WithLineSubtype_IsIgnoredForNonLineTypes()
    {
        var (_, sheet, ctx, range) = LineSubtypeFixture();

        new AddChartCommand(sheet.Id, range, ChartType.Column)
            .WithLineSubtype(ChartLineGrouping.Stacked, lineMarkers: true)
            .Apply(ctx).Success.Should().BeTrue();

        var chart = sheet.Charts.Single();
        chart.LineGrouping.Should().Be(ChartLineGrouping.Standard);
        chart.SeriesFormats.Should().BeEmpty();
    }

    [Fact]
    public void ChangeChartTypeCommand_SwitchesLineSubtypeAndUndoRestores()
    {
        var (_, sheet, ctx, range) = LineSubtypeFixture();
        new AddChartCommand(sheet.Id, range, ChartType.Line).Apply(ctx);
        var chart = sheet.Charts[0];

        var command = new ChangeChartTypeCommand(sheet.Id, chart.Id, ChartType.Line, ChartLineGrouping.Stacked, lineMarkers: true);
        var outcome = command.Apply(ctx);

        outcome.Success.Should().BeTrue();
        outcome.IsNoOp.Should().BeFalse();
        chart.LineGrouping.Should().Be(ChartLineGrouping.Stacked);
        ChartTypeSupport.HasVisibleSeriesMarkers(chart).Should().BeTrue();

        command.Revert(ctx);

        chart.Type.Should().Be(ChartType.Line);
        chart.LineGrouping.Should().Be(ChartLineGrouping.Standard);
        chart.SeriesFormats.Should().BeEmpty();
    }

    [Fact]
    public void ChangeChartTypeCommand_PlainLineSubtypeTurnsMarkersOffAndKeepsOtherFormatting()
    {
        var (_, sheet, ctx, range) = LineSubtypeFixture();
        new AddChartCommand(sheet.Id, range, ChartType.Line).WithLineSubtype(ChartLineGrouping.Stacked, true).Apply(ctx);
        var chart = sheet.Charts[0];
        chart.SeriesFormats[0] = chart.SeriesFormats[0] with { StrokeThickness = 3 };

        new ChangeChartTypeCommand(sheet.Id, chart.Id, ChartType.Line, ChartLineGrouping.Standard, lineMarkers: false)
            .Apply(ctx).Success.Should().BeTrue();

        chart.LineGrouping.Should().Be(ChartLineGrouping.Standard);
        ChartTypeSupport.HasVisibleSeriesMarkers(chart).Should().BeFalse();
        chart.SeriesFormats[0].StrokeThickness.Should().Be(3);
    }

    [Fact]
    public void ChangeChartTypeCommand_LeavingLineResetsGroupingAndBareLineKeepsIt()
    {
        var (_, sheet, ctx, range) = LineSubtypeFixture();
        new AddChartCommand(sheet.Id, range, ChartType.Line).WithLineSubtype(ChartLineGrouping.Stacked, false).Apply(ctx);
        var chart = sheet.Charts[0];

        // A caller that only names the type (e.g. a ribbon button) keeps the line chart's subtype.
        new ChangeChartTypeCommand(sheet.Id, chart.Id, ChartType.Line).Apply(ctx).IsNoOp.Should().BeTrue();
        chart.LineGrouping.Should().Be(ChartLineGrouping.Stacked);

        var toColumn = new ChangeChartTypeCommand(sheet.Id, chart.Id, ChartType.Column);
        toColumn.Apply(ctx).Success.Should().BeTrue();
        chart.LineGrouping.Should().Be(ChartLineGrouping.Standard);

        toColumn.Revert(ctx);
        chart.Type.Should().Be(ChartType.Line);
        chart.LineGrouping.Should().Be(ChartLineGrouping.Stacked);

        // 3-D Line has no stacked subtype.
        new ChangeChartTypeCommand(sheet.Id, chart.Id, ChartType.ThreeDLine, ChartLineGrouping.Stacked).Apply(ctx);
        chart.LineGrouping.Should().Be(ChartLineGrouping.Standard);
    }
}
