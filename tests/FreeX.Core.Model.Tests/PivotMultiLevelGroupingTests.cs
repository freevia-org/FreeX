using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Multi-level date grouping (Years + Quarters + Months ...), Hours/Minutes/Seconds levels, and manual
/// "Group Selection" of items. Excel models each extra level / manual group as an extra cache field that is
/// not in the source data (fieldGroup base = the source field); the refresh engine resolves those fields
/// like source columns.
/// </summary>
public sealed class PivotMultiLevelGroupingTests
{
    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }

    [Fact]
    public void Refresh_ExcelStyleYearsFieldOverMonthGroupedDate_NestsMonthsUnderYears()
    {
        var (workbook, sheet, pivot) = CreateDatePivot();
        var cache = workbook.PivotCaches.Single();
        cache.Fields[0] = cache.Fields[0] with { Grouping = PivotFieldGrouping.Month, GroupParentFieldIndex = 3 };
        cache.Fields.Add(new PivotCacheFieldModel("Years", IsDatabaseField: false, Grouping: PivotFieldGrouping.Year, GroupBaseFieldIndex: 0));
        pivot.RowFields.Clear();
        pivot.RowFields.Add(new PivotFieldModel(3, Grouping: PivotFieldGrouping.Year));
        pivot.RowFields.Add(new PivotFieldModel(0, Grouping: PivotFieldGrouping.Month));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        RowLabels(sheet, pivot).Should().Equal(
            ("2025", "Nov", 5d),
            ("2026", "Jan", 30d),
            ("2026", "Feb", 30d),
            ("2026", "Apr", 40d));
    }

    [Fact]
    public void GroupPivotFieldCommand_YearsQuartersMonths_AddsLevelFieldsLikeExcel_AndUndoRestores()
    {
        var (workbook, sheet, pivot) = CreateDatePivot();
        var ctx = new Context(workbook);
        var cache = workbook.PivotCaches.Single();
        var fieldsBefore = cache.Fields.ToList();

        var command = new GroupPivotFieldCommand(
            sheet.Id,
            pivot.Name,
            0,
            [PivotFieldGrouping.Year, PivotFieldGrouping.Quarter, PivotFieldGrouping.Month]);
        command.Apply(ctx).Success.Should().BeTrue();

        cache.Fields.Select(field => field.Name).Should().Equal("Order Date", "Region", "Amount", "Years", "Quarters");
        cache.Fields[0].Grouping.Should().Be(PivotFieldGrouping.Month);
        cache.Fields[3].Should().Match<PivotCacheFieldModel>(field =>
            !field.IsDatabaseField && field.Grouping == PivotFieldGrouping.Year && field.GroupBaseFieldIndex == 0);
        cache.Fields[4].Should().Match<PivotCacheFieldModel>(field =>
            !field.IsDatabaseField && field.Grouping == PivotFieldGrouping.Quarter && field.GroupBaseFieldIndex == 0);
        // par chain: months -> quarters -> years
        cache.Fields[0].GroupParentFieldIndex.Should().Be(4);
        cache.Fields[4].GroupParentFieldIndex.Should().Be(3);
        cache.Fields[3].GroupParentFieldIndex.Should().BeNull();
        pivot.RowFields.Select(field => (field.SourceFieldIndex, field.Grouping)).Should().Equal(
            (3, PivotFieldGrouping.Year),
            (4, PivotFieldGrouping.Quarter),
            (0, PivotFieldGrouping.Month));
        RowLabels(sheet, pivot).Should().Equal(
            ("2025", "Qtr4", "Nov", 5d),
            ("2026", "Qtr1", "Jan", 30d),
            ("2026", "Qtr1", "Feb", 30d),
            ("2026", "Qtr2", "Apr", 40d));

        command.Revert(ctx);

        cache.Fields.Should().Equal(fieldsBefore);
        pivot.RowFields.Should().ContainSingle().Which.SourceFieldIndex.Should().Be(0);
    }

    [Fact]
    public void Refresh_MonthsAlone_UseExcelLabels_MergeYears_AndSortByCalendar()
    {
        var (workbook, sheet, pivot) = CreateDatePivot();
        Set(sheet, "A8", DateTimeValue.FromDateTime(new DateTime(2025, 1, 31)));

        new GroupPivotFieldCommand(sheet.Id, pivot.Name, 0, [PivotFieldGrouping.Month])
            .Apply(new Context(workbook)).Success.Should().BeTrue();

        // Like Excel: "Jan" covers January 2025 and 2026, and months sort Jan, Feb, Apr, Nov (not Apr first).
        RowLabels(sheet, pivot).Should().Equal(
            ("Jan", 60d),
            ("Feb", 30d),
            ("Apr", 10d),
            ("Nov", 5d));
    }

    [Fact]
    public void GroupPivotFieldCommand_RegroupAndUngroup_RemoveOldLevelFields()
    {
        var (workbook, sheet, pivot) = CreateDatePivot();
        var ctx = new Context(workbook);
        var cache = workbook.PivotCaches.Single();
        new GroupPivotFieldCommand(sheet.Id, pivot.Name, 0, [PivotFieldGrouping.Year, PivotFieldGrouping.Quarter, PivotFieldGrouping.Month])
            .Apply(ctx).Success.Should().BeTrue();

        new GroupPivotFieldCommand(sheet.Id, pivot.Name, 0, [PivotFieldGrouping.Year, PivotFieldGrouping.Month])
            .Apply(ctx).Success.Should().BeTrue();
        cache.Fields.Select(field => field.Name).Should().Equal("Order Date", "Region", "Amount", "Years");
        pivot.RowFields.Select(field => field.SourceFieldIndex).Should().Equal(3, 0);

        new GroupPivotFieldCommand(sheet.Id, pivot.Name, 0, []).Apply(ctx).Success.Should().BeTrue();
        cache.Fields.Select(field => field.Name).Should().Equal("Order Date", "Region", "Amount");
        cache.Fields[0].Grouping.Should().Be(PivotFieldGrouping.None);
        cache.Fields[0].GroupParentFieldIndex.Should().BeNull();
        pivot.RowFields.Should().ContainSingle().Which.Grouping.Should().Be(PivotFieldGrouping.None);
    }

    [Fact]
    public void GroupPivotFieldCommand_DaysHours_GroupsTimesByHour()
    {
        var workbook = new Workbook("Hours");
        var sheet = workbook.AddSheet("Data");
        Set(sheet, "A1", new TextValue("Stamp"));
        Set(sheet, "B1", new TextValue("Amount"));
        Set(sheet, "A2", DateTimeValue.FromDateTime(new DateTime(2026, 3, 1, 9, 15, 0)));
        Set(sheet, "B2", new NumberValue(1));
        Set(sheet, "A3", DateTimeValue.FromDateTime(new DateTime(2026, 3, 1, 9, 45, 30)));
        Set(sheet, "B3", new NumberValue(2));
        Set(sheet, "A4", DateTimeValue.FromDateTime(new DateTime(2026, 3, 1, 14, 0, 0)));
        Set(sheet, "B4", new NumberValue(4));
        var ctx = new Context(workbook);
        new AddPivotTableCommand(sheet.Id, Range(sheet, "A1", "B4"), Range(sheet, "D1", "F10"), "PivotTable1", [0], [1])
            .Apply(ctx).Success.Should().BeTrue();
        var pivot = sheet.PivotTables.Single();
        pivot.ReportLayout = PivotReportLayout.Tabular;
        pivot.ShowSubtotals = false;
        pivot.RepeatItemLabels = true;

        new GroupPivotFieldCommand(sheet.Id, pivot.Name, 0, [PivotFieldGrouping.Day, PivotFieldGrouping.Hour])
            .Apply(ctx).Success.Should().BeTrue();

        RowLabels(sheet, pivot).Should().Equal(
            ("1-Mar", "9 AM", 3d),
            ("1-Mar", "2 PM", 4d));
    }

    [Fact]
    public void GroupPivotItemsCommand_GroupSelection_AddsGroupFieldBeforeSource_AndUngroupRemovesIt()
    {
        var (workbook, sheet, pivot) = CreateDatePivot();
        var ctx = new Context(workbook);
        var cache = workbook.PivotCaches.Single();
        pivot.RowFields.Clear();
        pivot.RowFields.Add(new PivotFieldModel(1));
        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        var group = new GroupPivotItemsCommand(sheet.Id, pivot.Name, 1, ["East", "West"]);
        group.Apply(ctx).Success.Should().BeTrue();

        var groupField = cache.Fields[3];
        groupField.Name.Should().Be("Region2");
        groupField.Grouping.Should().Be(PivotFieldGrouping.Discrete);
        groupField.GroupBaseFieldIndex.Should().Be(1);
        cache.Fields[1].GroupParentFieldIndex.Should().Be(3);
        pivot.RowFields.Select(field => field.SourceFieldIndex).Should().Equal(3, 1);
        RowLabels(sheet, pivot).Should().Equal(
            ("Group1", "East", 40d),
            ("Group1", "West", 30d),
            ("North", "North", 35d));

        new GroupPivotItemsCommand(sheet.Id, pivot.Name, 3, ["Group1"], ungroup: true).Apply(ctx).Success.Should().BeTrue();

        cache.Fields.Select(field => field.Name).Should().Equal("Order Date", "Region", "Amount");
        cache.Fields[1].GroupParentFieldIndex.Should().BeNull();
        pivot.RowFields.Should().ContainSingle().Which.SourceFieldIndex.Should().Be(1);

        group.Revert(ctx);
    }

    [Fact]
    public void Refresh_WithRescan_KeepsGroupingFields()
    {
        var (workbook, sheet, pivot) = CreateDatePivot();
        var ctx = new Context(workbook);
        new GroupPivotFieldCommand(sheet.Id, pivot.Name, 0, [PivotFieldGrouping.Year, PivotFieldGrouping.Month])
            .Apply(ctx).Success.Should().BeTrue();

        PivotTableRefreshService.Refresh(workbook, sheet, pivot, rescanCacheSharedItems: true);

        var cache = workbook.PivotCaches.Single();
        cache.Fields.Select(field => field.Name).Should().Equal("Order Date", "Region", "Amount", "Years");
        cache.Fields[3].GroupBaseFieldIndex.Should().Be(0);
        cache.Fields[0].GroupParentFieldIndex.Should().Be(3);
        RowLabels(sheet, pivot).Should().HaveCount(4);
    }

    [Fact]
    public void ShowDetails_OnGroupedCell_ListsOnlySourceColumns()
    {
        var (workbook, sheet, pivot) = CreateDatePivot();
        new GroupPivotFieldCommand(sheet.Id, pivot.Name, 0, [PivotFieldGrouping.Year, PivotFieldGrouping.Month])
            .Apply(new Context(workbook)).Success.Should().BeTrue();

        var firstDataRow = pivot.TargetRange.Start.Row + 1;
        var valueColumn = pivot.TargetRange.Start.Col + 2;
        var details = PivotTableRefreshService.ExtractDetailRows(workbook, sheet, pivot, new CellAddress(sheet.Id, firstDataRow, valueColumn));

        details.Headers.Should().Equal("Order Date", "Region", "Amount");
        details.Rows.Should().ContainSingle().Which.Should().HaveCount(3);
    }

    private static (Workbook Workbook, Sheet Sheet, PivotTableModel Pivot) CreateDatePivot()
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
            (new DateTime(2026, 2, 2), "West", 10),
            (new DateTime(2026, 2, 3), "East", 20),
            (new DateTime(2026, 4, 28), "East", 10),
            (new DateTime(2026, 4, 29), "North", 30),
        };
        for (var index = 0; index < rows.Length; index++)
        {
            var row = index + 2;
            Set(sheet, $"A{row}", DateTimeValue.FromDateTime(rows[index].Date));
            Set(sheet, $"B{row}", new TextValue(rows[index].Region));
            Set(sheet, $"C{row}", new NumberValue(rows[index].Amount));
        }

        var ctx = new Context(workbook);
        new AddPivotTableCommand(sheet.Id, Range(sheet, "A1", "C8"), Range(sheet, "E1", "I20"), "PivotTable1", [0], [2])
            .Apply(ctx).Success.Should().BeTrue();
        var pivot = sheet.PivotTables.Single();
        pivot.ReportLayout = PivotReportLayout.Tabular;
        pivot.ShowSubtotals = false;
        pivot.RepeatItemLabels = true;
        pivot.ShowGrandTotals = false;
        pivot.ShowRowGrandTotals = false;
        pivot.ShowColumnGrandTotals = false;
        return (workbook, sheet, pivot);
    }

    // Tabular rows below the header: one label per row field, then the first value.
    private static List<object> RowLabels(Sheet sheet, PivotTableModel pivot)
    {
        var result = new List<object>();
        var fieldCount = pivot.RowFields.Count;
        var range = pivot.LastRenderedRange ?? pivot.TargetRange;
        for (var row = range.Start.Row + 1; row <= range.End.Row; row++)
        {
            var labels = Enumerable.Range(0, fieldCount)
                .Select(offset => sheet.GetValue(row, range.Start.Col + (uint)offset) is TextValue text ? text.Value
                    : sheet.GetValue(row, range.Start.Col + (uint)offset) is NumberValue number ? number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "")
                .ToList();
            if (labels.All(label => label.Length == 0) || labels[0] == "Grand Total")
                continue;
            var value = sheet.GetValue(row, range.Start.Col + (uint)fieldCount) is NumberValue amount ? amount.Value : double.NaN;
            result.Add(fieldCount switch
            {
                1 => (object)(labels[0], value),
                2 => (labels[0], labels[1], value),
                _ => (labels[0], labels[1], labels[2], value),
            });
        }

        return result;
    }

    private static void Set(Sheet sheet, string a1, ScalarValue value) => sheet.SetCell(CellAddress.Parse(a1, sheet.Id), value);

    private static GridRange Range(Sheet sheet, string start, string end) =>
        new(CellAddress.Parse(start, sheet.Id), CellAddress.Parse(end, sheet.Id));
}
