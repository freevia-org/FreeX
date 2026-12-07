using FluentAssertions;
using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PivotUI;

/// <summary>Excel's report filter dropdown: "(All)", one pick, or Select Multiple Items.</summary>
public sealed class PivotReportFilterPlannerTests
{
    private static readonly IReadOnlyList<string> Items = ["East", "North", "West"];

    [Fact]
    public void Capture_ReadsAllSinglePickAndMultipleSelections()
    {
        var all = PivotReportFilterPlanner.Capture(new PivotFieldModel(0), Items);
        all.MultipleItems.Should().BeFalse();
        all.SingleItem.Should().BeNull("an unfiltered field shows (All)");
        all.CheckedItems.Should().Equal(Items);

        var single = PivotReportFilterPlanner.Capture(new PivotFieldModel(0, SelectedItem: "west", SelectedItems: ["west"]), Items);
        single.MultipleItems.Should().BeFalse();
        single.SingleItem.Should().Be("West");

        var multi = PivotReportFilterPlanner.Capture(new PivotFieldModel(0, SelectedItems: ["West", "East"]), Items);
        multi.MultipleItems.Should().BeTrue();
        multi.CheckedItems.Should().Equal("East", "West");

        var multiOne = PivotReportFilterPlanner.Capture(
            new PivotFieldModel(0, SelectedItems: ["North"], MultipleItemSelectionAllowed: true), Items);
        multiOne.MultipleItems.Should().BeTrue();
        multiOne.CheckedItems.Should().Equal("North");
    }

    [Fact]
    public void WithMultipleItems_KeepsThePickWhenTurnedOn_AndALoneCheckWhenTurnedOff()
    {
        var on = PivotReportFilterPlanner.WithMultipleItems(new PivotReportFilterSelection(false, "North", ["North"]), true, Items);
        on.CheckedItems.Should().Equal("North");

        PivotReportFilterPlanner.WithMultipleItems(new PivotReportFilterSelection(false, null, Items), true, Items)
            .CheckedItems.Should().Equal(Items);

        PivotReportFilterPlanner.WithMultipleItems(on, false, Items).SingleItem.Should().Be("North");
        PivotReportFilterPlanner.WithMultipleItems(new PivotReportFilterSelection(true, null, ["East", "West"]), false, Items)
            .SingleItem.Should().BeNull("two checked items go back to (All)");
    }

    [Fact]
    public void SingleChoices_LeadWithAll_AndSearchNarrows()
    {
        PivotReportFilterPlanner.SingleChoices(Items, null).Should().Equal("(All)", "East", "North", "West");
        PivotReportFilterPlanner.SingleChoices(Items, "st").Should().Equal("East", "West");
    }

    [Fact]
    public void TryApply_BuildsExcelsPageFieldShapes()
    {
        var field = new PivotFieldModel(0, SelectedItems: ["East", "West"], MultipleItemSelectionAllowed: true);

        PivotReportFilterPlanner.TryApply(field, Items, new PivotReportFilterSelection(false, "North", ["North"]), out var single, out _)
            .Should().BeTrue();
        single.Should().Match<PivotFieldModel>(model =>
            model.SelectedItem == "North" && model.SelectedItems!.SequenceEqual(new[] { "North" }) &&
            model.MultipleItemSelectionAllowed == false);

        PivotReportFilterPlanner.TryApply(field, Items, new PivotReportFilterSelection(false, null, Items), out var all, out _)
            .Should().BeTrue();
        all.SelectedItem.Should().BeNull();
        all.SelectedItems.Should().BeNull();

        PivotReportFilterPlanner.TryApply(new PivotFieldModel(0), Items, new PivotReportFilterSelection(true, null, ["West", "East"]), out var multi, out _)
            .Should().BeTrue();
        multi.SelectedItems.Should().Equal("East", "West");
        multi.MultipleItemSelectionAllowed.Should().BeTrue();

        PivotReportFilterPlanner.TryApply(new PivotFieldModel(0), Items, new PivotReportFilterSelection(true, null, Items), out var everything, out _)
            .Should().BeTrue();
        everything.SelectedItems.Should().BeNull("every item checked is no filter");
        everything.MultipleItemSelectionAllowed.Should().BeTrue();

        PivotReportFilterPlanner.TryApply(new PivotFieldModel(0), Items, new PivotReportFilterSelection(true, null, []), out _, out var error)
            .Should().BeFalse();
        error.Should().Be(PivotReportFilterPlanner.NoItemsCheckedMessage);
    }

    [Fact]
    public void AppliedSelection_FiltersTheRenderedPivot()
    {
        var workbook = new Workbook("ReportFilter");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(CellAddress.Parse("A1", sheet.Id), new TextValue("Region"));
        sheet.SetCell(CellAddress.Parse("B1", sheet.Id), new TextValue("Amount"));
        string[] regions = ["East", "West", "North"];
        for (var index = 0; index < regions.Length; index++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(index + 2), 1), new TextValue(regions[index]));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(index + 2), 2), new NumberValue(Math.Pow(10, index)));
        }

        var context = new Context(workbook);
        new AddPivotTableCommand(
                sheet.Id,
                new GridRange(CellAddress.Parse("A1", sheet.Id), CellAddress.Parse("B4", sheet.Id)),
                new GridRange(CellAddress.Parse("D1", sheet.Id), CellAddress.Parse("F10", sheet.Id)),
                "PivotTable1",
                [],
                [1])
            .Apply(context).Success.Should().BeTrue();
        var pivot = sheet.PivotTables.Single();
        pivot.PageFields.Add(new PivotFieldModel(0));

        PivotReportFilterPlanner.TryApply(pivot.PageFields[0], Items, new PivotReportFilterSelection(true, null, ["East", "North"]), out var updated, out _);
        new ConfigurePivotTableFieldFiltersCommand(
                sheet.Id, pivot.Name, [], [], PivotReportFilterPlanner.ReplacePageField(pivot, updated), [], [], [])
            .Apply(context).Success.Should().BeTrue();

        var cells = Enumerable.Range(1, 10)
            .SelectMany(row => Enumerable.Range(4, 3).Select(col => sheet.GetValue((uint)row, (uint)col)))
            .ToList();
        cells.Should().Contain(new TextValue("(Multiple Items)"));
        cells.OfType<NumberValue>().Select(number => number.Value).Should().Contain(101d, "East (1) + North (100)");
    }

    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
