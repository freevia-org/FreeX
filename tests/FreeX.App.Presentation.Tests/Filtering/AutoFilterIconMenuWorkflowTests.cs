using FluentAssertions;
using FreeX.App.Presentation.Filtering;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Filtering;

public sealed class AutoFilterIconMenuWorkflowTests
{
    [Fact]
    public void CreateMenuPlan_OffersEffectiveIconsInGalleryOrderAndNoCellIconLast()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        SetText(sheet, 1, "Score");
        SetNumber(sheet, 2, 90);
        SetNumber(sheet, 3, 50);
        SetNumber(sheet, 4, 10);
        SetNumber(sheet, 5, 0); // No icon-set rule applies to this filterable row.
        var iconRule = new ConditionalFormat
        {
            AppliesTo = new GridRange(Address(sheet, 2), Address(sheet, 4)),
            Priority = 1,
            RuleType = CfRuleType.IconSet,
            IconSetStyle = "3Arrows"
        };
        iconRule.IconOverrides.AddRange(
        [
            new CfIconOverride("5Arrows", 4),
            new CfIconOverride("3TrafficLights1", 1),
            new CfIconOverride("3Arrows", 0)
        ]);
        sheet.ConditionalFormats.Add(iconRule);

        var menu = AutoFilterDropdownMenuPlanner.CreateMenuPlan(
            workbook,
            sheet,
            Plan(sheet, 5),
            InvariantAutoFilterMenuTextProvider.Instance,
            InvariantAutoFilterMenuTextProvider.BlankDisplayText);

        menu.IconOptions!.Select(option => (option.IconSet, option.IconId, option.IsNoIcon))
            .Should().Equal(
                ("3Arrows", 0, false),
                ("5Arrows", 4, false),
                ("3TrafficLights1", 1, false),
                ("NoIcons", 0, true));
        menu.IconOptions!.Last().Label.Should().Be("No Cell Icon");
        menu.Entries.Should().Contain(entry => entry.Kind == AutoFilterMenuEntryKind.FilterByIcon);
    }

    [Fact]
    public void CreateMenuPlan_UsesFilterableRowsAndIncludesIconsOnRowsHiddenByAnotherFilter()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        SetText(sheet, 1, "Score");
        SetNumber(sheet, 2, 90);
        SetNumber(sheet, 3, 50);
        SetNumber(sheet, 4, 10);
        AddIconRule(sheet, 1, "4Arrows"); // Header is not a filterable row.
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(Address(sheet, 2), Address(sheet, 4)),
            Priority = 2,
            RuleType = CfRuleType.IconSet,
            IconSetStyle = "3TrafficLights1"
        });
        sheet.FilterHiddenRows.Add(2);

        var menu = AutoFilterDropdownMenuPlanner.CreateMenuPlan(
            workbook,
            sheet,
            Plan(sheet, 4),
            InvariantAutoFilterMenuTextProvider.Instance,
            InvariantAutoFilterMenuTextProvider.BlankDisplayText);

        menu.IconOptions!.Select(option => option.IconSet)
            .Should().Equal("3TrafficLights1", "3TrafficLights1", "3TrafficLights1");
        menu.IconOptions!.Select(option => option.IconId).Should().Equal(0, 1, 2);
        menu.IconOptions.Should().NotContain(option => option.IconSet == "4Arrows");
        menu.IconOptions.Should().Contain(option => option.IconSet == "3TrafficLights1");
    }

    [Theory]
    [InlineData("3TrafficLights1", 2, new uint[] { 2, 3, 5 })]
    [InlineData("NoIcons", 0, new uint[] { 2, 3, 4 })]
    public void IconMenuResult_FlowsThroughWorkflowAndReapplies(
        string iconSet,
        int iconId,
        uint[] expectedHiddenRows)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        SetText(sheet, 1, "Score");
        SetNumber(sheet, 2, 10);
        SetNumber(sheet, 3, 50);
        SetNumber(sheet, 4, 90);
        SetNumber(sheet, 5, 0); // No icon-set rule applies to this filterable row.
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(Address(sheet, 2), Address(sheet, 4)),
            Priority = 1,
            RuleType = CfRuleType.IconSet,
            IconSetStyle = "3TrafficLights1"
        });
        var range = Range(sheet, 5);
        sheet.AutoFilter = new WorksheetAutoFilterModel(range.ToString(), null);
        var session = new WorksheetFilterWorkflowSession();
        var context = new TestCommandContext(workbook);
        var result = AutoFilterMenuPlanner.BuildResult(
            [],
            string.Empty,
            string.Empty,
            iconFilter: new AutoFilterIconFilter(iconSet, iconId));

        var plan = session.PlanDialogResult(sheet, range, 0, result);

        plan.Success.Should().BeTrue();
        plan.CreateCommand().Apply(context).Success.Should().BeTrue();
        sheet.FilterHiddenRows.Should().BeEquivalentTo(expectedHiddenRows);
        sheet.AutoFilter!.FilterColumns.Single().IconFilter.Should().Be(
            new WorksheetAutoFilterIconFilterModel(
                iconSet,
                string.Equals(iconSet, "NoIcons", StringComparison.OrdinalIgnoreCase) ? null : iconId));

        var reapply = session.CreateReapplyPlan(sheet);
        reapply.Should().NotBeNull();
        reapply!.CreateCommand("Reapply Filters").Apply(context).Success.Should().BeTrue();
        sheet.FilterHiddenRows.Should().BeEquivalentTo(expectedHiddenRows);
    }

    [Fact]
    public void SortByIcon_MovesMatchingRowsToTopWithoutFiltering()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        SetText(sheet, 1, "Score");
        SetNumber(sheet, 2, 10);
        SetNumber(sheet, 3, 50);
        SetNumber(sheet, 4, 90);
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(Address(sheet, 2), Address(sheet, 4)),
            Priority = 1,
            RuleType = CfRuleType.IconSet,
            IconSetStyle = "3TrafficLights1"
        });
        var range = Range(sheet, 4);
        sheet.AutoFilter = new WorksheetAutoFilterModel(range.ToString(), null);
        var session = new WorksheetFilterWorkflowSession();
        var context = new TestCommandContext(workbook);
        var result = AutoFilterDialogCriteriaPlanner.BuildSortByIconResult(new AutoFilterIconFilter("3TrafficLights1", 2));
        var plan = session.PlanDialogResult(sheet, range, 0, result);
        plan.Kind.Should().Be(WorksheetFilterMutationKind.SortByIcon);
        plan.CreateCommand().Apply(context).Success.Should().BeTrue();
        sheet.GetValue(Address(sheet, 1)).Should().Be(new TextValue("Score"));
        sheet.GetValue(Address(sheet, 2)).Should().Be(new NumberValue(90));
        sheet.FilterHiddenRows.Should().BeEmpty();
        plan.CreateCommand().Apply(context).Success.Should().BeTrue();
    }

    [Theory]
    [InlineData("NoIcons", 0)]
    [InlineData("", 0)]
    [InlineData("3Arrows", -1)]
    public void SortByIcon_RejectsInvalidTargets(string set, int id)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var plan = new WorksheetFilterWorkflowSession().PlanDialogResult(sheet, Range(sheet, 4), 0,
            AutoFilterDialogCriteriaPlanner.BuildSortByIconResult(new AutoFilterIconFilter(set, id)));
        plan.Success.Should().BeFalse();
        plan.Error.Should().Be(WorksheetFilterMutationError.UnsupportedIcon);
    }

    private static AutoFilterDropdownPlan Plan(Sheet sheet, uint lastRow) =>
        new(Range(sheet, lastRow), FilterColumnOffset: 0);

    private static GridRange Range(Sheet sheet, uint lastRow) =>
        new(Address(sheet, 1), Address(sheet, lastRow));

    private static void AddIconRule(Sheet sheet, uint row, string style) =>
        sheet.ConditionalFormats.Add(new ConditionalFormat
        {
            AppliesTo = new GridRange(Address(sheet, row), Address(sheet, row)),
            Priority = (int)row,
            RuleType = CfRuleType.IconSet,
            IconSetStyle = style
        });

    private static void SetText(Sheet sheet, uint row, string value) =>
        sheet.SetCell(Address(sheet, row), new TextValue(value));

    private static void SetNumber(Sheet sheet, uint row, double value) =>
        sheet.SetCell(Address(sheet, row), new NumberValue(value));

    private static CellAddress Address(Sheet sheet, uint row) => new(sheet.Id, row, 1);

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId sheetId) => Workbook.GetSheet(sheetId)!;
    }
}
