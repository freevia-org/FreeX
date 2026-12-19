using FluentAssertions;
using FreeX.App.Presentation.Filtering;

namespace FreeX.App.Presentation.Tests;

public sealed class AutoFilterChecklistHierarchyPlannerTests
{
    private static readonly AutoFilterDialogItem[] Items =
    [
        new("2024-01-03", "2024-01-03", true, 2024, 1),
        new("2024-01-10", "2024-01-10", false, 2024, 1),
        new("2024-02-01", "2024-02-01", true, 2024, 2),
        new("2025-01-01", "2025-01-01", true, 2025, 1),
        new("note", "note", true)
    ];

    [Fact]
    public void CreateRows_LargeDateRangePreservesExpandedGroupsAndSelectionStates()
    {
        var items = new List<AutoFilterDialogItem>();
        var expanded = new HashSet<string>();
        for (var year = 1900; year < 2150; year++)
        {
            expanded.Add(AutoFilterChecklistHierarchyPlanner.YearKey(year));
            for (var month = 1; month <= 12; month++)
            {
                expanded.Add(AutoFilterChecklistHierarchyPlanner.MonthKey(year, month));
                items.Add(new AutoFilterDialogItem($"{year}-{month}-a", $"{year}-{month}-a", true, year, month));
                items.Add(new AutoFilterDialogItem($"{year}-{month}-b", $"{year}-{month}-b", false, year, month));
            }
        }

        var rows = AutoFilterChecklistHierarchyPlanner.CreateRows(items, null, expanded);
        rows.Count(row => row.Kind == AutoFilterChecklistRowKind.Year).Should().Be(250);
        rows.Count(row => row.Kind == AutoFilterChecklistRowKind.Month).Should().Be(3000);
        rows.Count(row => row.Kind == AutoFilterChecklistRowKind.Value).Should().Be(6000);
        rows.Where(row => row.IsGroup).Should().OnlyContain(row => row.IsSelected == null);
    }

    [Fact]
    public void CreateRows_CollapsesYearsAndMonths_AndKeepsNonDateLeavesFlat()
    {
        var rows = AutoFilterChecklistHierarchyPlanner.CreateRows(Items, null);

        rows.Select(row => (row.Kind, row.DisplayText, row.IsSelected)).Should().Equal(
            (AutoFilterChecklistRowKind.Year, "2024", (bool?)null),
            (AutoFilterChecklistRowKind.Year, "2025", (bool?)true),
            (AutoFilterChecklistRowKind.Value, "note", (bool?)true));
    }

    [Fact]
    public void CreateRows_ExpandsToMonthsThenLeaves_WithTriStateGroupChecks()
    {
        var expandedYears = new HashSet<string> { AutoFilterChecklistHierarchyPlanner.YearKey(2024) };
        var monthRows = AutoFilterChecklistHierarchyPlanner.CreateRows(Items, null, expandedYears);
        monthRows.Where(row => row.Kind == AutoFilterChecklistRowKind.Month)
            .Select(row => (row.DisplayText, row.IsSelected))
            .Should().Equal(("January", (bool?)null), ("February", (bool?)true));

        expandedYears.Add(AutoFilterChecklistHierarchyPlanner.MonthKey(2024, 1));
        var leafRows = AutoFilterChecklistHierarchyPlanner.CreateRows(Items, null, expandedYears);
        leafRows.Where(row => row.Kind == AutoFilterChecklistRowKind.Value && row.IndentLevel == 2)
            .Select(row => (row.DisplayText, row.IsSelected))
            .Should().Equal(("2024-01-03", (bool?)true), ("2024-01-10", (bool?)false));
    }

    [Fact]
    public void DateDaysGroupMultipleTimesAndSelectAllMatchingValues()
    {
        AutoFilterDialogItem[] items =
        [
            new("09:00", "serial-a", true, 2024, 1, 3),
            new("15:00", "serial-b", false, 2024, 1, 3),
            new("09:00", "serial-c", false, 2024, 1, 4)
        ];
        var expanded = new HashSet<string>
        {
            AutoFilterChecklistHierarchyPlanner.YearKey(2024),
            AutoFilterChecklistHierarchyPlanner.MonthKey(2024, 1)
        };
        var rows = AutoFilterChecklistHierarchyPlanner.CreateRows(items, null, expanded);
        var day = rows.Single(row => row.Key == AutoFilterChecklistHierarchyPlanner.DayKey(2024, 1, 3));
        day.Kind.Should().Be(AutoFilterChecklistRowKind.Day);
        day.IsSelected.Should().BeNull();
        day.IsGroup.Should().BeTrue();
        day.CanExpand.Should().BeFalse();
        rows.Count(row => row.Kind == AutoFilterChecklistRowKind.Day).Should().Be(2);

        var selected = AutoFilterChecklistHierarchyPlanner.SetGroupSelection(items, day.Key, null, true);
        selected.Select(item => item.IsSelected).Should().Equal(true, true, false);
        var searched = AutoFilterChecklistHierarchyPlanner.SetGroupSelection(items, day.Key, "15:00", true);
        searched.Select(item => item.IsSelected).Should().Equal(true, true, false);
        var cleared = AutoFilterChecklistHierarchyPlanner.SetGroupSelection(selected, day.Key, "15:00", false);
        cleared.Select(item => item.IsSelected).Should().Equal(true, false, false);
    }

    [Fact]
    public void SearchByMonthCaption_ExpandsAncestorsAndLimitsRowsToMatchingMonth()
    {
        var rows = AutoFilterChecklistHierarchyPlanner.CreateRows(Items, "January");

        rows.Select(row => (row.Kind, row.DisplayText)).Should().Equal(
            (AutoFilterChecklistRowKind.Year, "2024"),
            (AutoFilterChecklistRowKind.Month, "January"),
            (AutoFilterChecklistRowKind.Value, "2024-01-03"),
            (AutoFilterChecklistRowKind.Value, "2024-01-10"),
            (AutoFilterChecklistRowKind.Year, "2025"),
            (AutoFilterChecklistRowKind.Month, "January"),
            (AutoFilterChecklistRowKind.Value, "2025-01-01"));
    }

    [Fact]
    public void SearchResultsCanCollapseAndReopenMatchingDateGroups()
    {
        var year = AutoFilterChecklistHierarchyPlanner.YearKey(2024);
        var collapsed = new HashSet<string> { year };
        var rows = AutoFilterChecklistHierarchyPlanner.CreateRows(
            Items,
            "January",
            collapsedGroups: collapsed);

        rows.Where(row => row.Key == year).Single().IsExpanded.Should().BeFalse();
        rows.Any(row => row.Kind == AutoFilterChecklistRowKind.Value && row.Value == "2024-01-03").Should().BeFalse();

        collapsed.Clear();
        rows = AutoFilterChecklistHierarchyPlanner.CreateRows(Items, "January", collapsedGroups: collapsed);
        rows.Any(row => row.Kind == AutoFilterChecklistRowKind.Value && row.Value == "2024-01-03").Should().BeTrue();
    }

    [Fact]
    public void CreateRows_LimitsDisplayedUniqueValuesButSearchCanReachValuesBeyondTheLimit()
    {
        var items = Enumerable.Range(0, AutoFilterChecklistHierarchyPlanner.MaximumVisibleValueItems + 1)
            .Select(index => new AutoFilterDialogItem($"Value {index:D5}", $"Value {index:D5}", true))
            .ToArray();

        var rows = AutoFilterChecklistHierarchyPlanner.CreateRows(items, searchText: null);

        rows.Should().HaveCount(AutoFilterChecklistHierarchyPlanner.MaximumVisibleValueItems);
        rows[0].Value.Should().Be("Value 00000");
        rows[^1].Value.Should().Be("Value 09999");
        rows.Should().NotContain(row => row.Value == "Value 10000");

        var searchedRows = AutoFilterChecklistHierarchyPlanner.CreateRows(items, searchText: "Value 10000");
        searchedRows.Should().ContainSingle(row => row.Value == "Value 10000");

        var searchedState = AutoFilterMenuPlanner.PlanChecklistState(items, "Value 10000");
        searchedState.VisibleItems.Should().ContainSingle(item => item.Value == "Value 10000");
    }

    [Fact]
    public void ChecklistDisplayLimit_DoesNotChangeSelectAllOrSearchApplySelection()
    {
        var items = Enumerable.Range(0, AutoFilterChecklistHierarchyPlanner.MaximumVisibleValueItems + 1)
            .Select(index => new AutoFilterDialogItem($"Value {index:D5}", $"Value {index:D5}", true))
            .ToArray();

        AutoFilterMenuPlanner.PlanChecklistState(items, searchText: null)
            .VisibleItems.Should().HaveCount(AutoFilterChecklistHierarchyPlanner.MaximumVisibleValueItems + 1);

        var deselected = AutoFilterMenuPlanner.SetSelectionForSearch(items, "Value 10000", isSelected: false);
        var result = AutoFilterMenuPlanner.BuildResult(deselected, "Value 10000", criteriaText: null);
        result.SelectedValues.Should().BeEmpty();

        var selected = AutoFilterMenuPlanner.SetSelectionForSearch(deselected, "Value 10000", isSelected: true);
        var searchedResult = AutoFilterMenuPlanner.BuildResult(selected, "Value 10000", criteriaText: null);
        searchedResult.SelectedValues.Should().Equal("Value 10000");

        AutoFilterMenuPlanner.BuildResult(selected, searchText: null, criteriaText: null)
            .SelectedValues.Should().HaveCount(AutoFilterChecklistHierarchyPlanner.MaximumVisibleValueItems + 1);
    }

    [Fact]
    public void SetGroupSelection_UnderSearchChangesOnlyVisibleDescendantLeaves()
    {
        var items = new[]
        {
            Items[0] with { IsSelected = false },
            Items[1],
            Items[2] with { IsSelected = false },
            Items[3] with { IsSelected = false },
            Items[4] with { IsSelected = false }
        };
        var updated = AutoFilterChecklistHierarchyPlanner.SetGroupSelection(
            items,
            AutoFilterChecklistHierarchyPlanner.YearKey(2024),
            "January",
            isSelected: true);

        updated.Select(item => item.IsSelected).Should().Equal(true, true, false, false, false);
    }

    [Fact]
    public void SetGroupSelection_PreservesSelectionsOutsideTargetGroup()
    {
        var updated = AutoFilterChecklistHierarchyPlanner.SetGroupSelection(
            Items,
            AutoFilterChecklistHierarchyPlanner.MonthKey(2024, 1),
            searchText: null,
            isSelected: false);

        updated.Select(item => item.IsSelected).Should().Equal(false, false, true, true, true);
    }
}
