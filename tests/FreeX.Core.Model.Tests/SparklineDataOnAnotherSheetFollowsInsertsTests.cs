using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// A sparkline on one sheet plotting data on another (Dashboard!H1 showing Data!B2:D2) follows row
/// and column inserts and deletes on the data sheet, as Excel's does. FreeX only shifted the edited
/// sheet's own sparklines, so after inserting a row above the data the sparkline plotted the wrong row.
/// </summary>
public sealed class SparklineDataOnAnotherSheetFollowsInsertsTests
{
    private static (Workbook Workbook, Sheet Data, SparklineModel Sparkline, GridRange DataRange) Build()
    {
        var workbook = new Workbook("test");
        var dashboard = workbook.AddSheet("Dashboard");
        var data = workbook.AddSheet("Data");
        var dataRange = new GridRange(new CellAddress(data.Id, 2, 2), new CellAddress(data.Id, 2, 4)); // Data!B2:D2
        var sparkline = new SparklineModel
        {
            DataRange = dataRange,
            Location = new CellAddress(dashboard.Id, 1, 8),
            Kind = SparklineKind.Line,
        };
        dashboard.Sparklines.Add(sparkline);
        return (workbook, data, sparkline, dataRange);
    }

    private static GridRange Range(Sheet sheet, uint row1, uint col1, uint row2, uint col2) =>
        new(new CellAddress(sheet.Id, row1, col1), new CellAddress(sheet.Id, row2, col2));

    [Fact]
    public void InsertRowAboveTheData_MovesTheDataRangeDown_AndUndoPutsItBack()
    {
        var (workbook, data, sparkline, dataRange) = Build();
        var ctx = new TestCommandContext(workbook);
        var insert = new InsertRowsCommand(data.Id, beforeRow: 1, count: 1);

        insert.Apply(ctx).Success.Should().BeTrue();
        sparkline.DataRange.Should().Be(Range(data, 3, 2, 3, 4));

        insert.Revert(ctx);
        sparkline.DataRange.Should().Be(dataRange);
    }

    [Fact]
    public void InsertColumnBeforeTheData_MovesTheDataRangeRight()
    {
        var (workbook, data, sparkline, _) = Build();

        new InsertColumnsCommand(data.Id, beforeCol: 2, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        sparkline.DataRange.Should().Be(Range(data, 2, 3, 2, 5));
    }

    [Fact]
    public void DeleteRowAboveTheData_MovesTheDataRangeUp()
    {
        var (workbook, data, sparkline, _) = Build();

        new DeleteRowsCommand(data.Id, startRow: 1, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        sparkline.DataRange.Should().Be(Range(data, 1, 2, 1, 4));
    }

    [Fact]
    public void InsertRowOnTheSparklinesOwnSheet_LeavesDataOnAnotherSheetAlone()
    {
        var (workbook, _, sparkline, dataRange) = Build();
        var dashboard = workbook.Sheets[0];

        new InsertRowsCommand(dashboard.Id, beforeRow: 1, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        sparkline.DataRange.Should().Be(dataRange);
        sparkline.Location.Should().Be(new CellAddress(dashboard.Id, 2, 8));
    }
}
