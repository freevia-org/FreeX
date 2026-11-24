using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed partial class ChartCommandTests
{
    [Theory]
    [InlineData(ChartType.ThreeDColumn)]
    [InlineData(ChartType.ThreeDBar)]
    public void SetChart3DViewCommand_AppliesExcelRectangularDefaults(ChartType type)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2));
        new AddChartCommand(sheet.Id, range, type, "3-D chart").Apply(context);
        var chart = sheet.Charts[0];
        var command = new SetChart3DViewCommand(sheet.Id, chart.Id, new Chart3DViewModel { RotationY = 45 });

        command.Apply(context).Success.Should().BeTrue();
        chart.ThreeDView.Should().BeEquivalentTo(new Chart3DViewModel
        {
            RotationX = 15,
            RotationY = 45,
            HeightPercent = 100,
            DepthPercent = 100,
            RightAngleAxes = true,
            Perspective = 0,
        });

        command.Revert(context);
        chart.ThreeDView.Should().BeNull();
    }

    [Fact]
    public void SetChart3DViewCommand_UpdatesAndUndoRestoresAllSettings()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2));
        new AddChartCommand(sheet.Id, range, ChartType.ThreeDSurface, "Surface").Apply(context);
        var chart = sheet.Charts[0];
        chart.ThreeDView = new Chart3DViewModel { RotationX = 10, RotationY = 25, HeightPercent = 80, DepthPercent = 120, RightAngleAxes = true, Perspective = 30 };

        var command = new SetChart3DViewCommand(sheet.Id, chart.Id, new Chart3DViewModel
        {
            RotationX = -20,
            RotationY = 90,
            HeightPercent = 160,
            DepthPercent = 240,
            RightAngleAxes = false,
            Perspective = 60,
        });

        command.Apply(context).Success.Should().BeTrue();
        chart.ThreeDView.Should().BeEquivalentTo(new Chart3DViewModel
        {
            RotationX = -20,
            RotationY = 90,
            HeightPercent = 160,
            DepthPercent = 240,
            RightAngleAxes = false,
            Perspective = 60,
        });

        command.Revert(context);
        chart.ThreeDView.Should().BeEquivalentTo(new Chart3DViewModel
        {
            RotationX = 10,
            RotationY = 25,
            HeightPercent = 80,
            DepthPercent = 120,
            RightAngleAxes = true,
            Perspective = 30,
        });
    }

    [Fact]
    public void SetChart3DViewCommand_ClampsAndNormalizesExcelViewRanges()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2));
        new AddChartCommand(sheet.Id, range, ChartType.ThreeDSurface, "Surface").Apply(context);
        var chart = sheet.Charts[0];

        new SetChart3DViewCommand(sheet.Id, chart.Id, new Chart3DViewModel
        {
            RotationX = 120,
            RotationY = -10,
            HeightPercent = 900,
            DepthPercent = 10,
            RightAngleAxes = true,
            Perspective = 300,
        }).Apply(context).Success.Should().BeTrue();

        chart.ThreeDView.Should().BeEquivalentTo(new Chart3DViewModel
        {
            RotationX = 90,
            RotationY = 0,
            HeightPercent = 500,
            DepthPercent = 20,
            RightAngleAxes = true,
            Perspective = 240,
        });
    }

    [Fact]
    public void SetChart3DViewCommand_RejectsProtectedChartEdits()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2));
        new AddChartCommand(sheet.Id, range, ChartType.ThreeDSurface, "Surface").Apply(context);
        var chart = sheet.Charts[0];
        sheet.ProtectionPermissions.Clear();
        sheet.IsProtected = true;

        var result = new SetChart3DViewCommand(sheet.Id, chart.Id, new Chart3DViewModel { RotationY = 90 }).Apply(context);

        result.Success.Should().BeFalse();
        chart.ThreeDView.Should().BeNull();
    }
}
