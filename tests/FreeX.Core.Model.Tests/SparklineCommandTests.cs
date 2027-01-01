using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class SparklineCommandTests
{
    [Fact]
    public void AxisOptions_ValidateGroupAndRestoreEachMember()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Host");
        var dates = workbook.AddSheet("Dates");
        var first = new SparklineModel { GroupId = 3, Location = new(sheet.Id, 1, 4), DataRange = GridRange.Parse("A1:C1", sheet.Id) };
        var second = new SparklineModel { GroupId = 3, Location = new(sheet.Id, 2, 4), DataRange = GridRange.Parse("A2:C2", sheet.Id), MaxAxisType = SparklineAxisScaling.Group };
        sheet.Sparklines.AddRange([first, second]);
        var ctx = new TestCommandContext(workbook);
        var original = SparklineAxisOptions.Capture(second);
        var options = new SparklineAxisOptions(SparklineAxisScaling.Custom, -2, SparklineAxisScaling.Custom, 10,
            GridRange.Parse("A1:C1", dates.Id));
        Assert.False(new SetSparklineAxisOptionsCommand(sheet.Id, first.Id, options with { Minimum = 11 }).Apply(ctx).Success);
        Assert.False(new SetSparklineAxisOptionsCommand(sheet.Id, first.Id, options with { DateRange = GridRange.Parse("A1:B2", dates.Id) }).Apply(ctx).Success);
        Assert.False(new SetSparklineAxisOptionsCommand(sheet.Id, first.Id, options with { DateRange = GridRange.Parse("A1:B1", dates.Id) }).Apply(ctx).Success);
        var command = new SetSparklineAxisOptionsCommand(sheet.Id, first.Id, options);
        Assert.True(command.Apply(ctx).Success);
        Assert.Equal(options, SparklineAxisOptions.Capture(second));
        command.Revert(ctx);
        Assert.Equal(original, SparklineAxisOptions.Capture(second));
        Assert.Null(first.DateAxisRange);
    }

    [Fact]
    public void DisplayOptions_UpdateGroupAndRestoreIndividualValues()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Host");
        var first = new SparklineModel { GroupId = 3, Location = new(sheet.Id, 1, 4) };
        var second = new SparklineModel { GroupId = 3, Location = new(sheet.Id, 2, 4), ShowAxis = true };
        var other = new SparklineModel { GroupId = 4, Location = new(sheet.Id, 3, 4) };
        sheet.Sparklines.AddRange([first, second, other]);
        var ctx = new TestCommandContext(workbook);
        var edit = new SetSparklineDisplayOptionsCommand(sheet.Id, first.Id,
            new(false, true, true, SparklineEmptyCellDisplay.Span));
        Assert.True(edit.Apply(ctx).Success);
        Assert.Equal(SparklineDisplayOptions.Capture(first), SparklineDisplayOptions.Capture(second));
        Assert.True(first.DisplayHidden && first.RightToLeft);
        Assert.False(other.DisplayHidden);
        edit.Revert(ctx);
        Assert.False(first.ShowAxis || first.DisplayHidden || first.RightToLeft);
        Assert.True(second.ShowAxis);
        Assert.Equal(SparklineEmptyCellDisplay.Gap, second.DisplayEmptyCellsAs);
        Assert.False(new SetSparklineDisplayOptionsCommand(sheet.Id, first.Id,
            new(false, false, false, (SparklineEmptyCellDisplay)99)).Apply(ctx).Success);
    }

    [Fact]
    public void SetSparklineDataRanges_ValidatesAllMembersAndRestoresOnUndo()
    {
        var workbook = new Workbook("Test");
        var host = workbook.AddSheet("Host");
        var source = workbook.AddSheet("Source");
        var first = new SparklineModel { Location = new(host.Id, 1, 4), DataRange = GridRange.Parse("A1:C1", host.Id) };
        var second = new SparklineModel { Location = new(host.Id, 2, 4), DataRange = GridRange.Parse("A2:C2", host.Id) };
        host.Sparklines.AddRange([first, second]);
        var original = first.DataRange;
        var ctx = new TestCommandContext(workbook);
        var invalid = new SetSparklineDataRangesCommand(host.Id, new Dictionary<Guid, GridRange>
        {
            [first.Id] = GridRange.Parse("E1:G1", source.Id),
            [Guid.NewGuid()] = GridRange.Parse("E2:G2", source.Id)
        });
        Assert.False(invalid.Apply(ctx).Success);
        Assert.Equal(original, first.DataRange);
        var edit = new SetSparklineDataRangesCommand(host.Id, new Dictionary<Guid, GridRange>
        {
            [first.Id] = GridRange.Parse("E1:G1", source.Id),
            [second.Id] = GridRange.Parse("E2:G2", source.Id)
        });
        Assert.True(edit.Apply(ctx).Success);
        Assert.Equal(source.Id, first.DataRange.Start.Sheet);
        edit.Revert(ctx);
        Assert.Equal(original, first.DataRange);
        Assert.Equal(GridRange.Parse("A2:C2", host.Id), second.DataRange);
    }

    [Theory]
    [InlineData(SparklineKind.Line)]
    [InlineData(SparklineKind.Column)]
    [InlineData(SparklineKind.WinLoss)]
    public void AddSparklineCommand_AddsSparklineAndUndoRemovesIt(SparklineKind kind)
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var dataRange = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 1, 5));
        var location = new CellAddress(sheet.Id, 1, 6);

        var command = new AddSparklineCommand(sheet.Id, dataRange, location, kind);

        command.Apply(ctx).Success.Should().BeTrue();

        sheet.Sparklines.Should().ContainSingle();
        sheet.Sparklines[0].DataRange.Should().Be(dataRange);
        sheet.Sparklines[0].Location.Should().Be(location);
        sheet.Sparklines[0].Kind.Should().Be(kind);

        command.Revert(ctx);

        sheet.Sparklines.Should().BeEmpty();
    }

    [Fact]
    public void AddSparklineCommand_ReplacesExistingLocationAndRestoresItOnUndo()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var context = new TestCommandContext(workbook);
        var location = new CellAddress(sheet.Id, 1, 6);
        var original = new SparklineModel
        {
            Location = location, DataRange = GridRange.Parse("A1:E1", sheet.Id),
            Kind = SparklineKind.Line, GroupId = 42, ShowMarkers = true
        };
        var other = new SparklineModel { Location = new CellAddress(sheet.Id, 2, 6) };
        sheet.Sparklines.AddRange([original, other]);
        var command = new AddSparklineCommand(sheet.Id, GridRange.Parse("B1:E1", sheet.Id),
            location, SparklineKind.Column);

        command.Apply(context).Success.Should().BeTrue();
        sheet.Sparklines.Should().HaveCount(2);
        sheet.Sparklines.Single(item => item.Location == location).Kind.Should().Be(SparklineKind.Column);
        command.Revert(context);
        sheet.Sparklines.Should().Equal(original, other);
        command.Apply(context).Success.Should().BeTrue();
        sheet.Sparklines.Count(item => item.Location == location).Should().Be(1);
        command.Revert(context);
        sheet.Sparklines.Should().Equal(original, other);
    }

    [Fact]
    public void AddSparklineCommand_AllowsDataOnAnotherSheetAndRejectsForeignLocations()
    {
        var wb = new Workbook("test");
        var sheet1 = wb.AddSheet("Sheet1");
        var sheet2 = wb.AddSheet("Sheet2");
        var ctx = new TestCommandContext(wb);
        var dataRange = new GridRange(
            new CellAddress(sheet2.Id, 1, 1),
            new CellAddress(sheet2.Id, 1, 5));
        var location = new CellAddress(sheet1.Id, 1, 6);

        var command = new AddSparklineCommand(sheet1.Id, dataRange, location, SparklineKind.Line);

        command.Apply(ctx).Success.Should().BeTrue();
        sheet1.Sparklines.Single().DataRange.Should().Be(dataRange);
        command.Revert(ctx);
        sheet1.Sparklines.Should().BeEmpty();
        new AddSparklineCommand(sheet1.Id, dataRange, new CellAddress(sheet2.Id, 1, 6), SparklineKind.Line)
            .Apply(ctx).Success.Should().BeFalse();
        var missing = SheetId.New();
        new AddSparklineCommand(sheet1.Id, GridRange.Parse("A1:E1", missing), location, SparklineKind.Line)
            .Apply(ctx).Success.Should().BeFalse();
    }

    [Fact]
    public void AddSparklineCommand_RejectsInvalidSparklineKind()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var dataRange = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 1, 5));

        var command = new AddSparklineCommand(
            sheet.Id,
            dataRange,
            new CellAddress(sheet.Id, 1, 6),
            (SparklineKind)99);

        command.Apply(ctx).Success.Should().BeFalse();
        sheet.Sparklines.Should().BeEmpty();
    }

    [Fact]
    public void AddSparklineCommand_RejectsOversizedDataRange()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var dataRange = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, (uint)(SparklineRangeLimits.MaxDataCellCount + 1), 1));

        var command = new AddSparklineCommand(
            sheet.Id,
            dataRange,
            new CellAddress(sheet.Id, 1, 6),
            SparklineKind.Line);

        command.Apply(ctx).Success.Should().BeFalse();
        sheet.Sparklines.Should().BeEmpty();
    }

    private static SparklineModel AddSparkline(Sheet sheet, ICommandContext ctx, SparklineKind kind = SparklineKind.Line)
    {
        var dataRange = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 1, 5));
        var location = new CellAddress(sheet.Id, 1, 6);
        new AddSparklineCommand(sheet.Id, dataRange, location, kind).Apply(ctx).Success.Should().BeTrue();
        return sheet.Sparklines[0];
    }

    [Fact]
    public void ConfigureSparklineCommand_UpdatesGroupAndRestoresEachMember()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Host");
        var first = new SparklineModel { GroupId = 3, Location = new(sheet.Id, 1, 4), Kind = SparklineKind.Line };
        var second = new SparklineModel { GroupId = 3, Location = new(sheet.Id, 2, 4), ShowHighPoint = true };
        var other = new SparklineModel { GroupId = 4, Location = new(sheet.Id, 3, 4) };
        sheet.Sparklines.AddRange([first, second, other]);
        var before = sheet.Sparklines.Select(SparklineSettings.Capture).ToArray();
        var settings = before[1] with { Kind = SparklineKind.Column, SeriesColor = new CellColor(12, 34, 56) };
        var command = new ConfigureSparklineCommand(sheet.Id, second.Id, settings);
        var ctx = new TestCommandContext(workbook);

        var result = command.Apply(ctx);
        Assert.True(result.Success);
        Assert.Equal(settings, SparklineSettings.Capture(first));
        Assert.Equal(settings, SparklineSettings.Capture(second));
        Assert.Equal(before[2], SparklineSettings.Capture(other));
        command.Revert(ctx);
        Assert.Equal(before, sheet.Sparklines.Select(SparklineSettings.Capture));
    }

    [Fact]
    public void ConfigureSparklineCommand_AppliesSettingsAndUndoRestoresThem()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var sparkline = AddSparkline(sheet, ctx, SparklineKind.Line);

        var settings = new SparklineSettings(
            SparklineKind.Column,
            ShowMarkers: true,
            ShowHighPoint: true,
            ShowLowPoint: false,
            ShowFirstPoint: true,
            ShowLastPoint: false,
            ShowNegativePoints: true,
            SeriesColor: new CellColor(10, 20, 30));
        var command = new ConfigureSparklineCommand(sheet.Id, sparkline.Id, settings);

        command.Apply(ctx).Success.Should().BeTrue();
        sparkline.Kind.Should().Be(SparklineKind.Column);
        sparkline.ShowMarkers.Should().BeTrue();
        sparkline.ShowHighPoint.Should().BeTrue();
        sparkline.ShowNegativePoints.Should().BeTrue();
        sparkline.SeriesColor.Should().Be(new CellColor(10, 20, 30));

        command.Revert(ctx);
        sparkline.Kind.Should().Be(SparklineKind.Line);
        sparkline.ShowMarkers.Should().BeFalse();
        sparkline.ShowHighPoint.Should().BeFalse();
        sparkline.ShowNegativePoints.Should().BeFalse();
        sparkline.SeriesColor.Should().BeNull();
    }

    [Fact]
    public void ConfigureSparklineCommand_RejectsInvalidKindAndMissingSparkline()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var sparkline = AddSparkline(sheet, ctx);

        new ConfigureSparklineCommand(
            sheet.Id,
            sparkline.Id,
            SparklineSettings.Capture(sparkline) with { Kind = (SparklineKind)99 })
            .Apply(ctx).Success.Should().BeFalse();

        new ConfigureSparklineCommand(
            sheet.Id,
            Guid.NewGuid(),
            SparklineSettings.Capture(sparkline))
            .Apply(ctx).Success.Should().BeFalse();
    }

    [Fact]
    public void ClearSparklineCommand_RemovesSparklineAndUndoReinsertsAtSamePosition()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        var first = AddSparkline(sheet, ctx);
        var second = new SparklineModel
        {
            DataRange = new GridRange(new CellAddress(sheet.Id, 2, 1), new CellAddress(sheet.Id, 2, 5)),
            Location = new CellAddress(sheet.Id, 2, 6),
            Kind = SparklineKind.Column,
        };
        sheet.Sparklines.Add(second);

        var command = new ClearSparklineCommand(sheet.Id, first.Id);
        command.Apply(ctx).Success.Should().BeTrue();
        sheet.Sparklines.Should().ContainSingle().Which.Should().BeSameAs(second);

        command.Revert(ctx);
        sheet.Sparklines.Should().HaveCount(2);
        sheet.Sparklines[0].Should().BeSameAs(first);
        sheet.Sparklines[1].Should().BeSameAs(second);
    }

    [Fact]
    public void ClearSparklineCommand_RejectsMissingSparkline()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        var ctx = new TestCommandContext(wb);
        AddSparkline(sheet, ctx);

        new ClearSparklineCommand(sheet.Id, Guid.NewGuid()).Apply(ctx).Success.Should().BeFalse();
        sheet.Sparklines.Should().ContainSingle();
    }
}
