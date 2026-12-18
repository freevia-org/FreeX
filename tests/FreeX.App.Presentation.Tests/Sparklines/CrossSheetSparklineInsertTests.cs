using FreeX.App.Presentation.SparklineUI;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Sparklines;

public sealed class CrossSheetSparklineInsertTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GroupSourceEditPreservesMemberLocationsAndSourceSheet(bool columns)
    {
        var host = SheetId.New();
        var source = SheetId.New();
        var replacement = SheetId.New();
        var initial = GridRange.Parse(columns ? "A1:B3" : "A1:C2", source);
        var locations = GridRange.Parse(columns ? "D1:E1" : "D1:D2", host);
        Assert.Equal(SparklineInputValidation.Valid,
            SparklinePlanner.ValidateInsertGroup(initial.ToString(), locations.ToString(), source, out var members));
        var group = members.Select(member => new SparklineModel
        {
            DataRange = member.DataRange,
            Location = member.Location with { Sheet = host },
            GroupId = 7
        }).ToArray();
        Assert.True(SparklinePlanner.TryGetGroupEditRanges(group[0], group, out var data, out var anchors));
        Assert.Equal(initial, data);
        Assert.Equal(locations, anchors);
        var newData = GridRange.Parse(columns ? "F4:G7" : "F4:I5", replacement);
        Assert.True(SparklinePlanner.TryPlanGroupSourceEdit(group[0], group, newData, out var ranges));
        Assert.Equal(GridRange.Parse(columns ? "G4:G7" : "F5:I5", replacement), ranges[group[1].Id]);
        Assert.False(SparklinePlanner.TryPlanGroupSourceEdit(group[0], group, GridRange.Parse("A1:A1", replacement), out _));
        group[1].Location = group[0].Location;
        Assert.False(SparklinePlanner.TryGetGroupEditRanges(group[0], group, out _, out _));
    }

    [Theory]
    [InlineData("A1:C2", "D1:D2", "A2:C2", "D2")]
    [InlineData("A1:B3", "D1:E1", "B1:B3", "E1")]
    public void GroupKeepsSourceSheetForEveryMember(string source, string destination, string secondRange, string secondCell)
    {
        var host = SheetId.New();
        var data = SheetId.New();
        var result = SparklinePlanner.ValidateInsertGroup($"'O''Brien'!{source}", destination, host, out var members,
            name => name == "O'Brien" ? data : null);
        Assert.Equal(SparklineInputValidation.Valid, result);
        Assert.Equal(2, members.Count);
        Assert.All(members, member => Assert.Equal(data, member.DataRange.Start.Sheet));
        Assert.All(members, member => Assert.Equal(host, member.Location.Sheet));
        Assert.Equal(GridRange.Parse(secondRange, data), members[1].DataRange);
        Assert.Equal(CellAddress.Parse(secondCell, host), members[1].Location);
        Assert.Equal(SparklineInputValidation.InvalidDataRange,
            SparklinePlanner.ValidateInsertGroup($"Missing!{source}", destination, host, out _, _ => null));
        Assert.Equal(SparklineInputValidation.InvalidLocation,
            SparklinePlanner.ValidateInsertGroup($"'O''Brien'!{source}", $"'O''Brien'!{destination}", host, out _, _ => data));
    }
}
