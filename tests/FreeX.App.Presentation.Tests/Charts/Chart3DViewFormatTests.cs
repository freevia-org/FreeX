using FluentAssertions;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class Chart3DViewFormatTests
{
    [Fact]
    public void Chart_area_exposes_surface_view_controls_and_omits_them_for_unsupported_charts()
    {
        var surface = Chart(ChartType.ThreeDSurface);
        var pane = ChartFormatPanePlanner.Build(surface, ChartElementRef.ChartArea);

        pane.Rows.Select(row => row.Id).TakeLast(6).Should().Equal(
            ChartFormatPanePlanner.RowThreeDRotationX,
            ChartFormatPanePlanner.RowThreeDHeightPercent,
            ChartFormatPanePlanner.RowThreeDRotationY,
            ChartFormatPanePlanner.RowThreeDDepthPercent,
            ChartFormatPanePlanner.RowThreeDRightAngleAxes,
            ChartFormatPanePlanner.RowThreeDPerspective);
        pane.Rows.Single(row => row.Id == ChartFormatPanePlanner.RowThreeDRotationX).Value.Should().Be("15");
        pane.Rows.Single(row => row.Id == ChartFormatPanePlanner.RowThreeDHeightPercent).Value.Should().Be("100");
        pane.Rows.Single(row => row.Id == ChartFormatPanePlanner.RowThreeDRotationY).Value.Should().Be("20");
        pane.Rows.Single(row => row.Id == ChartFormatPanePlanner.RowThreeDDepthPercent).Value.Should().Be("100");
        pane.Rows.Single(row => row.Id == ChartFormatPanePlanner.RowThreeDRightAngleAxes).Value.Should().Be("false");
        pane.Rows.Single(row => row.Id == ChartFormatPanePlanner.RowThreeDPerspective).Value.Should().Be("0");

        foreach (var type in new[] { ChartType.Column, ChartType.Line, ChartType.Area })
        {
            ChartFormatPanePlanner.Build(Chart(type), ChartElementRef.ChartArea).Rows
                .Should().NotContain(row => row.Id.StartsWith("threeD", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData(ChartType.ThreeDColumn)]
    [InlineData(ChartType.ThreeDBar)]
    [InlineData(ChartType.ThreeDLine)]
    [InlineData(ChartType.ThreeDArea)]
    public void Cartesian_depth_is_editable_and_undoable(ChartType type)
    {
        var (chart, context, sheet) = AddChart(type);
        var area = ChartElementRef.ChartArea;
        ChartFormatPanePlanner.Build(chart, area).Rows
            .Single(row => row.Id == ChartFormatPanePlanner.RowThreeDDepthPercent).Value.Should().Be("100");
        var options = ChartFormatPanePlanner.Plan(chart, area, ChartFormatPanePlanner.RowThreeDDepthPercent, "200");
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, options!);
        command.Apply(context).Success.Should().BeTrue();
        chart.ThreeDView!.DepthPercent.Should().Be(200);
        chart.ThreeDView.RotationX.Should().Be(15);
        chart.ThreeDView.RotationY.Should().Be(20);
        chart.ThreeDView.RightAngleAxes.Should().Be(type is ChartType.ThreeDColumn or ChartType.ThreeDBar);
        command.Revert(context);
        chart.ThreeDView.Should().BeNull();

        var rotation = ChartFormatPanePlanner.Plan(chart, area, ChartFormatPanePlanner.RowThreeDRotationX, "-30");
        var rotate = new SetChartLayoutCommand(sheet.Id, chart.Id, rotation!);
        rotate.Apply(context).Success.Should().BeTrue();
        chart.ThreeDView!.RotationX.Should().Be(-30);
        rotate.Revert(context);
        chart.ThreeDView.Should().BeNull();

        var turn = ChartFormatPanePlanner.Plan(chart, area, ChartFormatPanePlanner.RowThreeDRotationY, "40");
        var turnCommand = new SetChartLayoutCommand(sheet.Id, chart.Id, turn!);
        turnCommand.Apply(context).Success.Should().BeTrue();
        chart.ThreeDView!.RotationY.Should().Be(40);
        turnCommand.Revert(context);
        if (type == ChartType.ThreeDBar)
            ChartFormatPanePlanner.Plan(chart, area, ChartFormatPanePlanner.RowThreeDRotationY, "45").Should().BeNull();
    }

    [Fact]
    public void Pie_area_exposes_elevation_and_edits_are_undoable()
    {
        var (chart, context, sheet) = AddChart(ChartType.ThreeDPie);
        var area = ChartElementRef.ChartArea;
        var rows = ChartFormatPanePlanner.Build(chart, area).Rows;
        rows.Single(row => row.Id == ChartFormatPanePlanner.RowThreeDRotationX).Value.Should().Be("30");
        rows.Should().NotContain(row => row.Id == ChartFormatPanePlanner.RowThreeDDepthPercent);

        var options = ChartFormatPanePlanner.Plan(chart, area, ChartFormatPanePlanner.RowThreeDRotationX, "60");
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, options!);
        command.Apply(context).Success.Should().BeTrue();
        chart.ThreeDView!.RotationX.Should().Be(60);
        ChartFormatPanePlanner.Build(chart, area).Rows
            .Single(row => row.Id == ChartFormatPanePlanner.RowThreeDRotationX).Value.Should().Be("60");
        command.Revert(context);
        chart.ThreeDView.Should().BeNull();
    }

    [Fact]
    public void Pie_rotation_and_first_slice_edits_share_the_same_view_and_undo()
    {
        var (chart, context, sheet) = AddChart(ChartType.ThreeDPie);
        chart.ThreeDView = new Chart3DViewModel { RotationX = 45, RotationY = 120 };
        var area = ChartElementRef.ChartArea;
        ChartFormatPanePlanner.Build(chart, area).Rows
            .Single(row => row.Id == ChartFormatPanePlanner.RowThreeDRotationY).Value.Should().Be("120");
        var options = ChartFormatPanePlanner.Plan(chart, area, ChartFormatPanePlanner.RowThreeDRotationY, "270");
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, options!);
        command.Apply(context).Success.Should().BeTrue();
        chart.ResolveFirstSliceAngle().Should().Be(270);
        chart.ThreeDView!.RotationX.Should().Be(45);
        var firstSlice = new SetChartLayoutCommand(sheet.Id, chart.Id, new ChartLayoutOptions(FirstSliceAngle: 30));
        firstSlice.Apply(context).Success.Should().BeTrue();
        chart.ResolveFirstSliceAngle().Should().Be(30);
        firstSlice.Revert(context);
        command.Revert(context);
        chart.ResolveFirstSliceAngle().Should().Be(120);
    }

    [Fact]
    public void View_rows_parse_only_supported_integer_ranges()
    {
        var chart = Chart(ChartType.ThreeDSurface);
        var area = ChartElementRef.ChartArea;

        ChartFormatPanePlanner.Plan(chart, area, ChartFormatPanePlanner.RowThreeDRotationX, "-90")!.ThreeDRotationX.Should().Be(-90);
        ChartFormatPanePlanner.Plan(chart, area, ChartFormatPanePlanner.RowThreeDHeightPercent, "500")!.ThreeDHeightPercent.Should().Be(500);
        ChartFormatPanePlanner.Plan(chart, area, ChartFormatPanePlanner.RowThreeDRotationY, "360")!.ThreeDRotationY.Should().Be(360);
        ChartFormatPanePlanner.Plan(chart, area, ChartFormatPanePlanner.RowThreeDDepthPercent, "2000")!.ThreeDDepthPercent.Should().Be(2000);
        ChartFormatPanePlanner.Plan(chart, area, ChartFormatPanePlanner.RowThreeDRightAngleAxes, "true")!.ThreeDRightAngleAxes.Should().BeTrue();
        ChartFormatPanePlanner.Plan(chart, area, ChartFormatPanePlanner.RowThreeDPerspective, "240")!.ThreeDPerspective.Should().Be(240);

        foreach (var invalid in new[]
        {
            (ChartFormatPanePlanner.RowThreeDRotationX, "-91"), (ChartFormatPanePlanner.RowThreeDRotationX, "1.5"),
            (ChartFormatPanePlanner.RowThreeDHeightPercent, "4"), (ChartFormatPanePlanner.RowThreeDHeightPercent, "501"),
            (ChartFormatPanePlanner.RowThreeDRotationY, "361"), (ChartFormatPanePlanner.RowThreeDRotationY, "-1"),
            (ChartFormatPanePlanner.RowThreeDDepthPercent, "19"), (ChartFormatPanePlanner.RowThreeDDepthPercent, "2001"),
            (ChartFormatPanePlanner.RowThreeDPerspective, "241"), (ChartFormatPanePlanner.RowThreeDPerspective, "2.5"),
        })
        {
            ChartFormatPanePlanner.Plan(chart, area, invalid.Item1, invalid.Item2).Should().BeNull();
        }
    }

    [Fact]
    public void Layout_command_undo_restores_the_complete_three_d_view_snapshot()
    {
        var (chart, context, sheet) = AddChart(ChartType.ThreeDSurface);
        chart.ThreeDView = new Chart3DViewModel
        {
            RotationX = -10,
            HeightPercent = 125,
            RotationY = 250,
            DepthPercent = 140,
            RightAngleAxes = true,
            Perspective = 40,
        };
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, new ChartLayoutOptions
        {
            ThreeDRotationX = 30,
            ThreeDRightAngleAxes = false,
        });

        command.Apply(context).Success.Should().BeTrue();
        chart.ThreeDView.Should().BeEquivalentTo(new Chart3DViewModel
        {
            RotationX = 30,
            HeightPercent = 125,
            RotationY = 250,
            DepthPercent = 140,
            RightAngleAxes = false,
            Perspective = 40,
        });

        command.Revert(context);
        chart.ThreeDView.Should().BeEquivalentTo(new Chart3DViewModel
        {
            RotationX = -10,
            HeightPercent = 125,
            RotationY = 250,
            DepthPercent = 140,
            RightAngleAxes = true,
            Perspective = 40,
        });
    }

    [Fact]
    public void Layout_command_undo_restores_an_absent_view_model()
    {
        var (chart, context, sheet) = AddChart(ChartType.ThreeDSurface);
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, new ChartLayoutOptions { ThreeDPerspective = 80 });

        command.Apply(context).Success.Should().BeTrue();
        chart.ThreeDView!.Perspective.Should().Be(80);

        command.Revert(context);
        chart.ThreeDView.Should().BeNull();
    }

    private static ChartModel Chart(ChartType type)
    {
        var sheetId = SheetId.New();
        return new ChartModel
        {
            Type = type,
            DataRange = new GridRange(new CellAddress(sheetId, 1, 1), new CellAddress(sheetId, 4, 3)),
        };
    }

    private static (ChartModel Chart, InMemoryCommandContext Context, Sheet Sheet) AddChart(ChartType type)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var chart = new ChartModel
        {
            Type = type,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 3)),
        };
        sheet.Charts.Add(chart);
        return (chart, new InMemoryCommandContext(workbook), sheet);
    }

    private sealed class InMemoryCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
