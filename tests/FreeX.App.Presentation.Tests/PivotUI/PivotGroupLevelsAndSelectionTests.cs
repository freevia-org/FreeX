using FluentAssertions;
using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PivotUI;

/// <summary>
/// The Grouping dialog's multi-select levels (Excel: Years + Quarters + Months ...) and Group Selection of
/// the text items selected in a rendered PivotTable.
/// </summary>
public sealed class PivotGroupLevelsAndSelectionTests
{
    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }

    [Fact]
    public void GroupLevels_FollowExcelsDialogOrder()
    {
        PivotGroupFieldPlanner.GroupLevels.Select(level => level.Label).Should().Equal(
            "Seconds", "Minutes", "Hours", "Days", "Months", "Quarters", "Years", "Number range");
    }

    [Fact]
    public void TryCreateLevelsSubmission_DateLevelsCombine_NumberRangeStandsAlone_NoneUngroups()
    {
        PivotGroupFieldPlanner.TryCreateLevelsSubmission(
                "Order Date", 0, [PivotFieldGrouping.Year, PivotFieldGrouping.Month], ungroup: false,
                "", "", "", out var dates, out var error)
            .Should().BeTrue();
        error.Should().BeNull();
        dates!.Levels.Should().Equal(PivotFieldGrouping.Month, PivotFieldGrouping.Year);
        dates.Interval.Should().BeNull();

        PivotGroupFieldPlanner.TryCreateLevelsSubmission(
                "Order Date", 0, [PivotFieldGrouping.Year, PivotFieldGrouping.NumberRange], ungroup: false,
                "", "", "10", out _, out error)
            .Should().BeFalse();
        error.Should().Be(PivotGroupFieldPlanner.InvalidLevelsMessage);

        PivotGroupFieldPlanner.TryCreateLevelsSubmission(
                "Amount", 2, [PivotFieldGrouping.NumberRange], ungroup: false,
                "0", "100", "", out _, out error)
            .Should().BeFalse();
        error.Should().Be(PivotGroupFieldPlanner.InvalidIntervalMessage);

        PivotGroupFieldPlanner.TryCreateLevelsSubmission(
                "Amount", 2, [PivotFieldGrouping.NumberRange], ungroup: false,
                "0", "100", "25", out var range, out _)
            .Should().BeTrue();
        range!.Should().Match<PivotGroupLevelsSubmission>(submission =>
            submission.Start == 0 && submission.End == 100 && submission.Interval == 25 && !submission.Ungroup);

        PivotGroupFieldPlanner.TryCreateLevelsSubmission(
                "Order Date", 0, [PivotFieldGrouping.Year], ungroup: true, "x", "", "", out var ungroup, out _)
            .Should().BeTrue();
        ungroup!.Ungroup.Should().BeTrue();
    }

    [Fact]
    public void CaptureLevels_ReadsTheSourceFieldAndItsExtraLevelFields()
    {
        var (workbook, sheet, pivot) = CreatePivot(rowField: 0);
        new GroupPivotFieldCommand(sheet.Id, pivot.Name, 0,
                [PivotFieldGrouping.Year, PivotFieldGrouping.Quarter, PivotFieldGrouping.Month])
            .Apply(new Context(workbook)).Success.Should().BeTrue();

        PivotGroupFieldPlanner.CaptureLevels(pivot, workbook.PivotCaches.Single(), 0).Should().Equal(
            PivotFieldGrouping.Month, PivotFieldGrouping.Quarter, PivotFieldGrouping.Year);
        PivotGroupFieldPlanner.CaptureLevels(pivot, workbook.PivotCaches.Single(), 1).Should().BeEmpty();
    }

    [Fact]
    public void ResolveGroupSelection_SelectedTextItems_ThenTheirGroup()
    {
        var (workbook, sheet, pivot) = CreatePivot(rowField: 1);
        var range = pivot.LastRenderedRange ?? pivot.TargetRange;

        // Select from the header down to North (rows are East, North, West): the header caption is ignored.
        var selection = new GridRange(range.Start, new CellAddress(sheet.Id, FindRow(sheet, range, "North"), range.Start.Col));
        var target = PivotGroupSelectionPlanner.Resolve(workbook, sheet, pivot, selection);
        target.Should().NotBeNull();
        target!.SourceFieldIndex.Should().Be(1);
        target.IsGroupField.Should().BeFalse();
        target.Items.Should().BeEquivalentTo(["East", "North"]);

        new GroupPivotItemsCommand(sheet.Id, pivot.Name, target.SourceFieldIndex, target.Items)
            .Apply(new Context(workbook)).Success.Should().BeTrue();

        range = pivot.LastRenderedRange ?? pivot.TargetRange;
        var groupRow = FindRow(sheet, range, "Group1");
        var groupCell = new CellAddress(sheet.Id, groupRow, range.Start.Col);
        var group = PivotGroupSelectionPlanner.Resolve(workbook, sheet, pivot, new GridRange(groupCell, groupCell));
        group.Should().NotBeNull();
        group!.IsGroupField.Should().BeTrue();
        group.Items.Should().Equal("Group1");
        workbook.PivotCaches.Single().Fields[group.SourceFieldIndex].Name.Should().Be("Region2");
    }

    [Fact]
    public void ResolveGroupSelection_OutsideThePivotOrOnNumbers_ReturnsNull()
    {
        var (workbook, sheet, pivot) = CreatePivot(rowField: 1);
        var outside = CellAddress.Parse("Z50", sheet.Id);
        PivotGroupSelectionPlanner.Resolve(workbook, sheet, pivot, new GridRange(outside, outside)).Should().BeNull();
        PivotGroupSelectionPlanner.Resolve(workbook, sheet, pivot, null).Should().BeNull();
    }

    private static uint FindRow(Sheet sheet, GridRange range, string text)
    {
        for (var row = range.Start.Row; row <= range.End.Row; row++)
        {
            for (var col = range.Start.Col; col <= range.End.Col; col++)
            {
                if (sheet.GetValue(row, col) is TextValue { Value: var value } && value == text)
                    return row;
            }
        }

        throw new InvalidOperationException($"'{text}' is not in the pivot.");
    }

    private static (Workbook Workbook, Sheet Sheet, PivotTableModel Pivot) CreatePivot(int rowField)
    {
        var workbook = new Workbook("Grouping");
        var sheet = workbook.AddSheet("Data");
        Set(sheet, "A1", new TextValue("Order Date"));
        Set(sheet, "B1", new TextValue("Region"));
        Set(sheet, "C1", new TextValue("Amount"));
        var rows = new (DateTime Date, string Region, double Amount)[]
        {
            (new DateTime(2025, 11, 10), "North", 5),
            (new DateTime(2026, 1, 5), "East", 10),
            (new DateTime(2026, 1, 20), "West", 20),
            (new DateTime(2026, 4, 29), "North", 30),
        };
        for (var index = 0; index < rows.Length; index++)
        {
            var row = index + 2;
            Set(sheet, $"A{row}", DateTimeValue.FromDateTime(rows[index].Date));
            Set(sheet, $"B{row}", new TextValue(rows[index].Region));
            Set(sheet, $"C{row}", new NumberValue(rows[index].Amount));
        }

        new AddPivotTableCommand(
                sheet.Id,
                new GridRange(CellAddress.Parse("A1", sheet.Id), CellAddress.Parse("C5", sheet.Id)),
                new GridRange(CellAddress.Parse("E1", sheet.Id), CellAddress.Parse("H20", sheet.Id)),
                "PivotTable1",
                [rowField],
                [2])
            .Apply(new Context(workbook)).Success.Should().BeTrue();
        return (workbook, sheet, sheet.PivotTables.Single());
    }

    private static void Set(Sheet sheet, string a1, ScalarValue value) => sheet.SetCell(CellAddress.Parse(a1, sheet.Id), value);
}
